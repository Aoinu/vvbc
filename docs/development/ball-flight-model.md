# Ball flight model and seam-shifted wake

Pitches, batted balls and throws share one aerodynamic model
(`Runtime/Gameplay/Ball/Model`). The Ball's `FixedUpdate`, the aim solver, network catch-up,
contact reconstruction and the strike observer's prediction all evaluate it.

```text
a = g - kD |v| v + kM (w x v) + aWake(t)
```

`v` is the velocity (m/s), `w` the angular velocity (rad/s), `kD` the Ball's
`dragCoefficient` and `kM` its `magnusCoefficient`. The Rigidbody applies `g` itself at
runtime; prediction adds it. The course is the one of semi-implicit Euler steps of
`BallFlightModel.ReferenceStep` (1/90 s): the acceleration is taken from the velocity at the start
of the step, as PhysX integrates the force added in `FixedUpdate`. `BallFlightModel.Step` and the
Ball's Rigidbody reproduce that course with any other fixed step
([batted ball agreement](batted-ball-agreement.md#part-1-one-course-for-every-fixed-step)).

## Seam-shifted wake (SSW)

`aWake` exists only for a pitch (the scheduled Pitch and the manual HandPitch of
[Manual pitching](manual-pitching.md)). Batted balls, throws and drops have none.

`WakeProfile` describes one pitch and never changes in flight:

| Field | Meaning |
|---|---|
| `mode` | `WakeNone` 0, `WakeFixed` 1, `WakeRotating` 2 (`BallAerodynamics`) |
| `coefficient` | s⁻¹, clamped to `MaxWakeCoefficient` (0.055) |
| `direction` | Fixed: force direction. Rotating: the axis the force turns about |
| `coneAngle` | Rotating: radians between the axis and the force direction |
| `initialPhase` | Rotating: radians at flight time 0 |

`direction` is pitch-local (x right, y up, z forward, as `PitchSpin`) before the aim is
solved, and world space in the schedule and on the Ball.

`BallAerodynamics.PrepareWake(profile, spin)` validates it once at the release and returns
a `BallWake`: an invalid mode, a non-positive, NaN or infinite coefficient (only a finite value above the cap is clamped), a zero or
non-finite direction, or a non-finite cone or phase gives None. Fixed stores the unit
direction. Rotating stores `axis cos(cone)`, `sin(cone)` times the basis
`x = up × axis` (`axis × forward` for a vertical axis) and `y = axis × x`, the initial
phase and the rate `w · axis` (the spin component about the axis, so the force turns with
the ball and in its sense). `WakeAcceleration(wake, v, t)` then is

```text
d(t) = direction                                     (Fixed)
d(t) = axis cos(cone) + sin(cone)(x cos(p) + y sin(p)),  p = phase + rate t   (Rotating)
aWake = k |v| (d - (d · vHat) vHat)
```

The component along the velocity is removed, so the wake never speeds the ball up or slows
it down; the remainder is not renormalized, so its strength also depends on the angle
between `d` and the flight. Below 0.01 m/s, or for a non-finite velocity, it is zero.
None costs one comparison; Fixed uses no trigonometry; Rotating evaluates one `Cos` and
one `Sin` per step. Nothing is random in flight.

`t` is the flight time since the release: 0 at the release in the solver and in the
Ball, advanced by the fixed step. Catch-up integrates from 0 to the lateness with the same
function and the Ball's flight continues from the time reached (`BallFlightState.time`).
No client clock or Unity start time is a phase reference, and no client draws a phase.

## Data flow

1. The pitcher computes the prepared item's `PitchProperties` (see [Pitch types](#pitch-types))
   and snapshots its speed, pitch-local spin and pitch-local profile with the other settings,
   then passes them to `BallAimSolverBehaviour.BeginSolveRelativeSpin`. A Rotating profile's
   initial phase is drawn here, once per pitch, by the preparing Owner from its own phase
   seed (see [Rotating wake phase](#rotating-wake-phase)).
2. Every solver trial turns the spin and the wake direction into world space for its
   direction and steps `BallFlightModel.Step` with the prepared wake from flight time 0.
   The result is `launchDirection`, `launchSpin` and `launchWakeDirection`.
3. The Owner writes the world-space profile into the schedule
   (`_releaseWake*` synced fields). Every client copies it into the pitch it plays
   (`AcceptPitch`) and never recomputes it.
4. At the release every client calls `LaunchPitchLocal(..., wake)`, which catches up by the
   lateness with that wake and starts the flight at the reached flight time. The Owner then
   publishes the Pitch snapshot with the same profile (`QueuePitch`); a receiver that already
   launched that release does not launch it again.
5. A Ball snapshot carries the profile in `_wakeMode`, `_wakeCoefficient`,
   `_wakeDirection`, `_wakeConeAngle` and `_wakePhase` (28 bytes). Pending, Accepted and
   each Candidate slot keep it with the rest of the snapshot, so republishes, Ownership
   hand-overs and conflict resolution keep it; `SameAsAccepted` compares it. Only a Pitch
   snapshot carries a wake: any other kind is recorded, sent and read as None.

Cross-Behaviour calls take the profile as five primitive arguments because T# cannot pass
a struct to another Behaviour.

## Lifecycle

The wake is applied only between `LaunchPitch` and the first of:

- `StartFlight` (throw, drop, remote hit, any non-pitch flight), `Stage` and a glove or
  hand hold (`StopFlightForHold`), which every Reset, catch and release passes through;
- the local hit (`ApplyPendingContact`), which does not pass through `StartFlight`;
- the first collision with a `groundLayers` Collider. Walls and fences on other layers
  keep it. The spin retention and ground notification are unchanged.

All of them call one `ClearWake`. Stage time never enables a wake.

The strike observer (`PitchCrossingBehaviour.SetPitchWake`) receives the profile after
`BeginPitch`, which always ends the previous pitch's wake, and continues it in its contact
and ground-contact predictions. The first FixedUpdate sample of a launched state is normally
at `Time.fixedTime + fixedDeltaTime`; the Ball passes that time with the flight
time `elapsed`, and a state at fixed time `t` is at flight time `elapsed + (t - sampleTime)`.
A launch between FixedUpdate and the physics has already flown one step by then: the
[first step](#first-step-of-a-flight) is done again and the observer gets the later flight time.
In the Ball itself `_wakeTime` is the flight time of the next FixedUpdate step and
`_wakeSampleTime` that of the newest motion sample, which contact extrapolation and the
ground-contact reconstruction read. The batting
feedback trail (`BattingFeedbackBehaviour.PredictTrailExit`) still predicts the incoming
pitch through the zone without the wake (visual only, a few centimetres at most).

## First step of a flight

Issue #125. VRChat hands a client its network events and deserializations between the
Behaviours' FixedUpdate and the physics of the same fixed step (every reception in the device
logs of 2026-12-27; ClientSim Net delivers in Update). A flight started there runs its first
step before the Ball has added its aerodynamic force, and a pitch still in flight has already
queued its own: the batted ball got the pitch's force and not its own, so the receivers' ball
flew farther and higher than the batter's, by 0.45-0.6 m at the centre fence in the simulation
(90 Hz, 50 m/s). A ball just over the fence for one client hit it for another.

Every flight start (`StartFlight`, `ApplyPendingContact`, a bounce at the start) keeps its
state (`WatchLaunchStep`). The next FixedUpdate compares the ball with it: still there, the
flight starts as usual; where one physics step takes it, that step is done again from the kept
state with `BallFlightModel.Step`, wake included (`RedoLaunchStep`). A collision in that step,
or a release restored by `ReassertRelease`, leaves the step as it is. Nothing is sent and
nothing runs after the first FixedUpdate of a flight.

With the common course of all fixed steps
([batted ball agreement](batted-ball-agreement.md)) every client's flight is the same up to its
first contact.

## Ground bounce

Issue #41 (agreed 2026-12-12). A ground bounce is computed by script
(`BallFlightModel.GroundBounce`, pure), not taken from the physics engine. PhysX resolves a
ground contact in two ways: a ball that reaches the ground within one step is stopped by
continuous collision detection with **no friction at all** (measured: the forward speed of a fly
or a fast grounder did not change at its first bounce, and the effective restitution was the
smaller of the Ball's 0.58 and the turf's 0.45), while a step that starts within the contact
offset is solved as a contact with friction. Which one a bounce gets depends on the step phase.

```text
closing = -v . n                       (n: ground normal, away from the ground)
slip    = (v + closing n) - r (w x n)  (velocity of the contact point along the ground)
J       = min(friction (1 + restitution) closing, 2/7 |slip|)
v'      = v + closing n - J slipHat + restitution closing n
w'      = (w + 2.5 J / r (n x slipHat)) spinRetention
```

Along the normal the closing speed keeps `restitution` of itself. Along the ground friction takes
at most `friction x (1 + restitution) x closing` from the forward speed and never more than what
ends the slip (a solid sphere: 2/7 of it), where the ball grips and leaves rolling; what the centre
loses becomes forward spin. `bounceSpinRetention` (0.4) still scales the spin after the bounce, as
before. With restitution 0.30 and friction 0.35, no spin: 25 m/s forward / 20 m/s down leaves
17.9 forward and 6 up (1.8 m high, about 22 m to the next landing; before: 25 forward, 4.3 m high,
47 m); 30 / 8 leaves 26.4 forward and 2.4 up.

**In the Ball** (`BallBehaviour.Flight.cs`). On `OnCollisionEnter` with a `groundLayers` collider
`PrepareCollisionBounce` reads the newest motion sample (recorded in `FixedUpdate` before the step
that met the ground), adds one step of gravity and aerodynamic acceleration as PhysX integrates it
before resolving the contact, and bounces that state on the contact's normal. `ApplyGroundBounce`
writes the result to the Rigidbody in place of whatever PhysX produced. The engine only detects
the contact and keeps the ball out of the ground; the position is left to it. The restitution and
friction are the ground collider's own `PhysicMaterial` (`bounciness`, `dynamicFriction`: the
turf, the mound), or the Ball's `groundRestitution` (0.3) and `groundFriction` (0.35) for a
collider without one. `Physics/Materials/ArtificialTurf` is 0.30 (was 0.45).

Only a contact closing at `scriptedBounceMinSpeed` (1 m/s) or faster is computed; a slower one
(rolling, the last small hops) and every collision with a fence or wall stay with the engine. A
received flight that starts touching the ground and moving into it (`ApplyGroundAtStart`) is
bounced from its own start state on level ground with the Ball's two values. A bounce PhysX
resolved without reporting a collision (`ApplyExpectedGround`) keeps the engine's result.

**A hit known late** (issue #160). The batter's client knows a contact 24 to 82 ms after it
happened and flies the batted ball on by that time (`ApplyPendingContact`). A ball hit down reaches
the ground within it, so this catch-up is the receivers' (`AdvanceToGround`): it stops at the last
step before the ground, and the bounce follows from there (`ExpectGroundBounce`, or
`ApplyGroundAtStart` for a contact that starts on the ground). The ball is then late by the time it
was stopped; its course is the same. The hit goes on in the pitch's flight, so a ground contact the
pitch made before the contact was known is forgotten there (`ForgetPitchGround`).

**Remote agreement.** The bounce depends only on the state before the contact. Every client holds
that state on the same step grid ([ball network](ball-network-prototype.md#limits)), so the
velocity and spin after each bounce agree whichever PhysX branch a client took. Acceptance
(simulation, latency 0 / 100 / 300 ms and a join in mid-flight): at every ground bounce every
remote ball within 0.1 m of the sender's at the same flight time and within 0.5 m/s right after
the bounce. Unit tests cover the function and the equal result for a sender and a receiver of one
snapshot; the simulation criterion has not been run yet. The first
contact of a batted ball is also sent by its batter, and a ball that made another one follows it
([batted ball agreement](batted-ball-agreement.md#part-2-the-batters-contact-decides)).

The AI's path prediction (`BallPathPrediction.Fill`) calls the same function with the Ball's
`groundRestitution` and `groundFriction` on the level of home plate.

**Leaving through the stands.** A flight that falls `fallStopDepth` (30 m) below where it started
is stopped where it is (`StopFlightForHold`, on every client by its own copy, nothing is sent): a
ball that passed through the stands' player-only colliders does not keep the flight step running
until the next reset. 0 switches it off.

## Pitch types

Ten pitch types (`PitchType`: 0 4-Seam, 1 2-Seam, 2 Sinker, 3 Cutter, 4 Slider, 5 Sweeper,
6 Curve, 7 Split, 8 Change, 9 Knuckle) are the only pitch definitions. A `PitchBuild` is a
type and up to three normalized parameters A, B, C (0-1, default 0.5; unused ones stay at
0.5). `PitchPropertiesCalculator.Calculate(build, baseSpeed, baseSpin)` is a pure function
that returns `PitchProperties`: release speed, spin rpm, a unit pitch-local spin axis and a
pitch-local `WakeProfile`. The base speed and spin are the pitcher's `speedKmh` and
`spinRpm`, the 4-Seam's. Nothing else defines a pitch: the flight model has no per-type
branch, and only the inputs below change between types.

Directions are for a right-handed pitcher: pitch-local +x is the arm side, -x the glove side.
They are written as a clock angle `t` in degrees, seen from behind the pitcher: 0 up, 90 arm
side, 180 down, -90 glove side, i.e. the unit vector `(sin t, cos t, 0)`. A Magnus break
toward angle `t` with spin efficiency `e` is the spin axis `(-cos(t) * e, sin(t) * e,
sqrt(1 - e^2))`; the rest is gyro spin. A Fixed wake toward angle `t` has the direction
`(sin t, cos t, 0)`.

NaN or infinite parameters read as 0.5, others are clamped to 0-1; an unknown type is the
4-Seam. The base spin is clamped to 0-3000 rpm; with 0 rpm the axis stays unit and the spin
vector is zero. Wake coefficients are capped at `MaxWakeCoefficient` (0.055 1/s).

### Speed range

Only the base speed is limited, to `MinBaseSpeedKmh`-`MaxBaseSpeedKmh` (90-160 km/h; a
non-finite base reads as 120). The release speed is exactly `base * multiplier`, with no
further clamp, so every speed slider keeps its full effect at every base.

The base minimum is a reachability limit, not a gameplay choice. With the HomePlateSet
geometry (release 1.451 m high, 18.23 m to the plate front plane) and the shared model
(drag 0.00622, Magnus 0.00045-0.00063, 0.02 s step), no launch angle carries a pitch to the
top of the zone below about 53 km/h: the Curve with full topspin is the worst case, and the
limit hardly moves with the zone top (0.96-1.15 m) because drag limits the range. The slowest
multiplier is the Knuckle's 0.65, so the 90 km/h minimum gives 58.5 km/h, about 5 km/h above
that floor. `BallAimSolverBehaviour` tests aim every type at both parameter ends at the
minimum base at the zone corners and centre, and check that a 45 km/h Curve is reported as
not converged (`lastAimConverged` false) rather than reached. A faster pitch is never
substituted for an unreachable one.

### Types

All values are provisional; they live in `PitchPropertiesCalculator.cs` only. "A: x <-> y"
names the slider ends (0 <-> 1).

| Type | A | B | C | Speed x base | Spin | Magnus angle t, efficiency e | Wake |
|---|---|---|---|---|---|---|---|
| 4-Seam | - | - | - | 1 | base, at most 2800 rpm | t = 30, e = 1 | Fixed 0.020, t = -15 |
| 2-Seam | run: small <-> large | - | - | 0.99 - 0.04A | 0.92 x base | t = 30 + 20A, e = 0.95 | Fixed 0.008 + 0.025A, t = 90 |
| Sinker | break: small <-> large | run <-> sink | - | 0.95 | 0.82 x base | t = 65, e = 0.9 | Fixed 0.030 + 0.025A, t = 90 + 90B |
| Cutter | cut: small <-> large | - | - | 0.98 - 0.07A | 0.90 x base | t = -(10 + 25A), e = 0.7 | Fixed 0.005 + 0.020A, t = -90 |
| Slider | velocity: slow <-> fast | break: small <-> large | horizontal <-> vertical | 0.79 + 0.13A | 0.90 x base | t = -(90 + 90C), e = 0.15 + 0.65B | None |
| Sweeper | sweep <-> lift | - | - | 0.84 | 0.90 x base | t = -90, e = 0.85 | Fixed 0.045, t = -90 + 90A |
| Curve | drop <-> slurve | tempo: normal <-> slow | - | 0.81 - 0.15B | 0.95 x base | t = -(170 - 55A), e = 0.9 | None |
| Split | arm-side run: small <-> large | - | - | 0.89 | 0.18 x base | t = 20 + 50A, e = 0.6 | None |
| Change | tempo: firm <-> slow | arm side <-> down | - | 0.88 - 0.15A | 0.75 x base | t = 50, e = 0.85 | Fixed 0.012, t = 90 + 90B |
| Knuckle | flutter rate: slow <-> fast | glove side <-> arm side | flutter size: small <-> large | 0.65 | 12.5 + 87.5A rpm (not scaled by base) | spin about the wake axis | Rotating 0.040 |

Knuckle: the wake axis is `normalize(forward * cos(30 deg) + d * sin(30 deg))`, where `d` is
the direction at clock angle `t = -90 - 180B` (glove side through down to arm side). The cone
angle is `15 + 65C` degrees. The spin axis is that same axis, so the force turns at the full
spin rate (A). The calculator returns initial phase 0; the pitcher draws the phase (below).
The Sinker, Sweeper and Change wakes are one unit vector turned by their parameter, so their
two components trade off and cannot both be at their maximum.

### Rotating wake phase

The phase is per pitch, not part of the type. When the Owner prepares a pitch whose wake is
Rotating, it advances its own phase seed (`_phaseSeed`, an LCG drawn once at Start, never
synced) and sets `initialPhase = PhaseFromSeed(seed)` (a pure function, 0 to 2 pi). Other
types do not touch that seed, and preparing a pitch never touches the playlist's shuffle
seed, so Knuckles in a playlist do not change its Random order. The phase travels in the
schedule (`_releaseWakePhase`) and the Ball snapshot; receivers, late joiners and a new Owner
replaying a schedule use it as sent. A new Owner draws later phases from its own seed.

The Ball defaults are `magnusCoefficient` 0.00055 and `battedSpinHalfLife` 5 s.
Pitches keep their release spin. Fielding throws use a 1 s spin half-life
through launch, aim prediction and network catch-up.

The 4-Seam calibration uses the [Scherzer](https://baseballsavant.mlb.com/savant-player/max-scherzer-453286)
and [Gausman](https://baseballsavant.mlb.com/savant-player/kevin-gausman-592332)
Statcast season averages for speed, spin rate, extension and spin-based direction
and efficiency. The small upward 4-Seam wake accounts for part of the residual
between the modeled Magnus break and the observed movement. The Sinker wake has
more arm-side and downward force, consistent with
[Wheeler's spin and observed movement](https://baseballsavant.mlb.com/savant-player/zack-wheeler-554430?stats=statcast-r-zones-mlb).
The TestStadium fly-ball benchmark uses its authored spin curve and checks
whether 90% power and 90% contact quality can clear the roughly 5 m fence about
94 m from home near the foul poles.
