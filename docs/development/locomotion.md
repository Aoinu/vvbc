# Locomotion

`VVBC.Locomotion.LocomotionBehaviour` limits the local player's **actual horizontal
world speed** while keeping VRChat's standard locomotion. It only calls
`SetRunSpeed`, `SetStrafeSpeed`, `SetWalkSpeed` and, for the jump limit,
`SetJumpImpulse`; it never uses Stations, `SetVelocity` or repeated teleports, and
never moves or turns the player. Turning, IK, animation, grounding, jump physics
and networking stay with VRChat. Releasing the
stick stops the player at once as usual; no coasting is reproduced. A push that
starts from rest is given a small initial speed so the first step reacts quickly.

The Behaviour is local only (`BehaviourSyncMode.None`), one per world
(`Runtime/Prefabs/Locomotion.prefab`). It activates one frame after the local
player joins, so the speeds `WorldSettingsBehaviour` applied on join are saved
first; disabling the Behaviour restores them.

## Measurement

The controlled quantity is the position delta, not `GetVelocity()`:

```
v_t = horizontal(P_t - P_prev) / elapsed        V_t = |v_t|
```

Room-scale walking therefore counts against the speed budget. It is never
counteracted: only the speed given to the stick is reduced.

Measurement and control run in `FixedUpdate` with `Time.fixedDeltaTime`. The
player controller moves on physics steps; sampled per rendered frame, the delta
aliases into alternating zero and doubled values (observed in ClientSim:
0 and about 4 m/s while running at 2 m/s, which kept the budget near 2 m/s).
An unchanged position is held, accumulating elapsed time, for up to 0.1 s, so a
physics step the controller skipped is not read as a stop. A delta faster than
15 m/s is a discontinuity (teleport) and resets measurement and inertia, as do
join, respawn, enabling the Behaviour and the validation toggles.
`GetVelocity()` is shown and logged for comparison only.

## Control

`u` is the speed actually applied to Run/Strafe in the previous step; `K` is
Feedback Gain. `Vmax = Maximum Speed × Speed Multiplier` (clamped to 0.1–12 m/s).
Maximum Speed, Acceleration and Initial Speed are those of the active
[profile](#profiles) (runner or fielder); everything else is shared.

**Speed-dependent acceleration.** Speeding up uses `a(v) = a0 (1 − v / Vmax)` with
`a0 = Acceleration × Acceleration Multiplier × Speed Multiplier`. Speed Multiplier scales
`Vmax` and `a0` together, so the time constant `Vmax / a0` (the shape of the curve) is kept and
only Acceleration Multiplier changes it. It is integrated exactly over each step,
`v' = Vmax − (Vmax − v) e^(−a0 dt / Vmax)`, so the result does not depend on the step
length; within 0.01 m/s the maximum counts as reached. Slowing down and turning use
Deceleration `a_dec`, which does not depend on `Vmax` or the acceleration multiplier.

**Initial speed.** When the stick leaves the deadzone, the applied speed is raised at
once to `u_init = min(u_first, Vmax, u_fb)`, never lowering it, where
`u_first = Initial Speed × Initial Speed Multiplier`, at most Initial Speed Cap when the cap
is set (default 3 m/s, multiplier 1, no cap; not scaled by Speed Multiplier, the first step is
its own setting), if all of these hold:

- the player is grounded;
- a position sample was taken since the last reset (join, respawn, enable, toggles,
  discontinuity), so an unknown speed is not taken as rest;
- at least Restart Delay (default 0.3 s) has passed since the stick last returned to the
  deadzone;
- the inertia `|v_i|` is below Rest Speed Threshold (default 0.2 m/s);
- the applied speed is below `u_init`.

The measured speed is not checked. In VR the body usually moves before the stick (leaning, a
room-scale step), and a measured-speed condition refused the initial speed for most real
starts. Such movement cannot build inertia either, because inertia gains speed only under
stick input (see Inertia below), so it neither blocks the initial speed nor earns it. What the
rule has to exclude is caught by the other two conditions: quick stop-and-go by Restart Delay,
a cut or a moving start by the inertia (a run of even 0.5 s leaves more than 2 m/s of it).

It is evaluated in the physics step in which the stick crosses the deadzone, after
`Step` when a sample came in that step, so it neither waits for a new sample nor is
undone by that step's control. It happens at most once per push:
holding the stick, changing its direction, turning, or landing from a jump is no new
push. Releasing does not clear the inertia, which decays at `a_dec` (8 m/s is gone in
0.8 s), so a quick release and re-push, or a release during a turn, gets no initial
speed; a push from rest after the delay and the inertia have run out does. From `u_init` the
speed follows the same `a(v)`, so no separate start curve exists.

The defaults (`Vmax` 8 m/s, `a0` 6.24 m/s², initial speed 3 m/s, time constant
`Vmax / a0` ≈ 1.28 s) cover the 27.43 m from home to first base in 4.20 s
(analytically; about 4.25 s with one step of measurement delay), 4.5 s from contact with
0.3 s of reaction. `a0` was solved for that time after the initial speed was raised from
2 m/s; the first base time is the same as with the previous defaults (2 m/s, 7.5 m/s²),
while the first metres are quicker:

| Distance | 1 m | 3 m | 5 m | 10 m | 20 m | 27.43 m |
|---|---:|---:|---:|---:|---:|---:|
| Initial 3 m/s, `a0` 6.24 (analytic) | 0.28 s | 0.72 s | 1.08 s | 1.86 s | 3.24 s | 4.20 s |
| Previous: initial 2 m/s, `a0` 7.5 | 0.35 s | 0.80 s | 1.15 s | 1.92 s | 3.26 s | 4.21 s |

8 m/s is close to measured professional top speeds (about 8.0–8.2 m/s). The running perks
(Max Speed, Acceleration) and the measurements behind these targets are in
[Player perks: Running balance](player-perks.md#running-balance). These are model values;
check the effective speeds on real clients.

1. **Feedback** (never `Vmax - V`, which subtracts the stick's own speed twice):
   `u_fb = clamp(u + K (Vmax - V), u_min, Vmax)`.
2. **Inertia**: `v_i` (horizontal, Y = 0) follows the measured velocity in two parts.
   First it moves toward `dir(v_t) × min(|v_t|, |v_i|)` at `a_dec dt` (turning and
   slowing down); only once it is there, `|v_t| > |v_i|` and the stick is out of the
   deadzone does its speed grow along `v_t` at `a(|v_i|)`. Using `a(v)` for turning
   would leave inertia unable to turn at top speed, where `a(v)` is zero. With the stick
   released, room-scale movement can only turn or slow it. It is not cleared when input
   is released, only on the resets above.
3. **Inertia penalties**, the larger one is used, never the sum:
   - `B_accel = max(0, |v_t| - |v_i|)` (what inertia could not follow this step);
   - `B_turn = k_turn |v_i_prev| (1 - cos θ)`, where `v_i_prev` is the inertia
     carried into the step (before it is updated), θ the horizontal angle between
     `v_t` and `v_i_prev` and `k_turn` Turn Braking Strength (default 1). At 8 m/s
     of inertia: 30° 1.07, 60° 4, 90° 8, 120° 12, 180° 16 m/s. It is continuous in
     θ, so small repeated turns or a rotating stick cannot slip under a threshold.
     Skipped while either speed is at or below Direction Minimum Speed (default
     0.05 m/s, kept below the minimum applied speed so braking does not toggle at
     the floor); near-zero inertia gives at most `2 k_turn |v_i|`.
   - `u_inertia = clamp(Vmax - max(B_accel, B_turn), u_min, Vmax)`.
4. `u_target = min(u_fb, u_inertia)`.
5. **Acceleration limit**: an increase follows `a(u)` over `dt` (see above); a
   decrease, including a lower `Vmax` from a debuff, applies at once. With input
   released (below the deadzone) `u = u_min`, so the next push starts from the
   floor; there is no stored, unapplied increase.
6. Apply `Run = Strafe = u`, `Walk = u × Walk Speed Ratio` when a value changes.

With one step of measurement delay, gain 1 holds the steady state within one
acceleration step of the target; lower the gain if real clients show oscillation.

| Inspector | Default |
|---|---:|
| Runner: Maximum Speed / Acceleration (at rest) / Initial Speed | 8.0 m/s / 6.24 m/s² / 3.0 m/s |
| Fielder: Maximum Speed / Acceleration (at rest) / Initial Speed | 8.0 m/s / 6.24 m/s² / 3.0 m/s |
| Deceleration | 10.0 m/s² |
| Rest Speed Threshold | 0.2 m/s |
| Restart Delay | 0.3 s |
| Turn Braking Strength | 1.0 |
| Speed Multiplier / Acceleration Multiplier / Initial Speed Multiplier | 1.0 / 1.0 / 1.0 |
| Initial Speed Cap | 0 (none) |
| Minimum Applied Speed | 0.1 m/s |
| Feedback Gain | 1.0 |
| Input Deadzone | 0.15 |
| Walk Speed Ratio | 0.5 |
| Direction Minimum Speed | 0.05 m/s |
| Jump Cooldown | 0.5 s |
| Landing Speed Ratio | 0.70 (0–1) |
| Speed Limit Enabled / Inertia Enabled | on / on |
| Log Enabled / Log Interval | on / 0.2 s |

The toggles are validation switches (`ToggleSpeedLimit`, `ToggleInertia` custom
events, or `SetSpeedLimitEnabled` / `SetInertiaEnabled`). With inertia off there is
no acceleration limit either.

## Profiles

Maximum Speed, Acceleration and Initial Speed are defined twice, for a **runner** (no glove
worn: batter, runner, anyone off the field) and a **fielder** (glove worn), so the two sides can
be tuned apart. Both start at the same values; the fielder's are tuned against the
[fielding balance report](fielding-balance.md). Deceleration, Turn Braking Strength, the rest
and restart conditions, the feedback and the jump limit are shared, and inertia applies to both.

The local player fields while their glove is worn (`GloveBehaviour.equipped`, whether the match
roster or the locker put it on, including calibration). `GloveBehaviour` tells the
`PerkEffectsBehaviour` of its PlayerObject when the owner's worn state changes
(`_OnGloveEquippedChanged`; Ball/ cannot see Locomotion/), which calls `SetFielding`; nothing
polls. `IsFielding` reads it.

The multipliers (Speed, Acceleration, Initial Speed) and Initial Speed Cap apply to whichever
profile is active, so a perk scales the fielder's own values; the cap is one absolute speed for
both. Switching resets nothing (inertia and measurement are kept; a lower maximum applies at
once, as with a debuff) and is logged (`profile fielder; …` / `profile runner; …`).
`GetRunnerMaximumSpeed`, `GetRunnerAcceleration` and `GetRunnerInitialSpeed` return the runner
profile's values after the multipliers whichever profile is active; the perk screen shows those.

Every parameter can also be changed at runtime by another Behaviour (abilities,
buffs, settings): `SetMaximumSpeed`, `SetAcceleration`, `SetDeceleration`,
`SetInitialSpeed`, `SetFielderMaximumSpeed`, `SetFielderAcceleration`,
`SetFielderInitialSpeed`, `SetInitialSpeedMultiplier`, `SetInitialSpeedCap` (0 = none),
`SetRestSpeedThreshold`, `SetRestartDelay`, `SetTurnBrakingStrength`,
`SetSpeedMultiplier`, `SetAccelerationMultiplier`, `SetMinimumAppliedSpeed`,
`SetFeedbackGain`, `SetInputDeadzone`, `SetWalkSpeedRatio`,
`SetDirectionMinimumSpeed`, `SetJumpCooldown`, `SetLandingSpeedRatio`,
`SetLogInterval`, `SetLogEnabled`. Values are sanitised,
measurement and inertia are kept, and a `parameters changed` line is logged.
`GetEffectiveMaximumSpeed` and `GetAppliedSpeed` read the current values, `GetJumpImpulse` the
impulse jumps use (0 before activation). The [player perks](player-perks.md) use
`SetSpeedMultiplier` (Max Speed), `SetAccelerationMultiplier` and `SetInitialSpeedMultiplier`
(Acceleration), `SetInitialSpeedCap` (Max Speed Debuff) and `SetJumpImpulse` (Jump).
`SetFielding` is described under [Profiles](#profiles).

## Jump limit

Repeated jumping in standard VRChat locomotion is slightly faster than running. The
jump itself (height, gravity, take-off speed, air control) is left to VRChat; the
Behaviour only blocks the next jump and cuts the applied speed once on landing.

**Fence jump zones.** `FenceJumpZoneBehaviour` (trigger colliders) counts the local player in
(`EnterFenceZone` / `ExitFenceZone`). Inside one, a jump uses the fence impulse when a system set
one (`SetFenceJumpImpulse`; the Jump I perk: 1.30 m), else the normal one; it is applied like
`SetJumpImpulse` (at once while jumping is allowed, otherwise when the lockout ends), and the
fence impulse it applied is never saved as another system's normal one. See
[Player perks](player-perks.md#jump-i-and-fence-jump-zones).

- **Ready → Airborne (take-off).** Grounded (`IsPlayerGrounded`) changes to airborne
  while the jump button is held or was pressed within 0.3 s (`InputJump`). Nothing is
  blocked at the press, so the first jump always happens; `SetJumpImpulse(0)` is called
  once the take-off is seen. Walking off a ledge has no press and is not a jump; a
  press that did not lift off expires after 0.3 s. Holding the button while walking
  off a ledge is counted as a jump.
- **Airborne → Cooldown (landing).** The first grounded step at least 0.1 s after
  take-off, so grounded flicker cannot land early or twice. The applied Run/Strafe
  speed is cut once to `min(u, max(u_min, Vmax × Landing Speed Ratio))` (8 → 5.6 m/s
  by default; a lower speed is never raised), after `Step` in the same physics step so
  it is what is applied. Inertia and measurement are kept, and the existing
  acceleration `a(u)` brings the speed back; the cut is not held during the cooldown.
- **Cooldown → Ready.** Jump Cooldown after landing, on a grounded step (if the
  player is in the air then, it waits for the next grounded step). The saved
  JumpImpulse is restored. A press during the cooldown does not count; a held button
  jumps again, as VRChat repeats jumps while it is held.

JumpImpulse is saved on activation (after `WorldSettingsBehaviour` has applied it)
and again at each take-off, so a value another system set while jumping was allowed
is kept. A system that changes JumpImpulse during a lockout calls `SetJumpImpulse`,
which applies at once when allowed and otherwise after the lockout. Respawn and
disabling restore the saved value only while the impulse is locked (an unlocked value
is left alone); respawn, enabling and activation start from Ready and ignore a
take-off until a grounded step is seen. Discontinuities do not reset the jump state.

## Teleport gates and climbable fences

**Teleport gates.** `TeleportGateBehaviour` (`Runtime/Gameplay/Locomotion`, Sync None) sits on a
GameObject with a collider and moves the local player to `destination` (its position and
facing, `TeleportTo`) when they walk into it (`teleportOnEnter`, a trigger collider,
`OnPlayerTriggerEnter` for the local player only) or interact with it (`teleportOnInteract`;
when off, `Start` turns the collider's interaction off). It is event driven and syncs nothing:
every client moves its own player. There is no restriction by team, role or match state, and
a ball held in a hand moves with the player. Keep every destination outside every gate's
collider, so an arrival never sends the player straight back. Unlike `LocomotionBehaviour`,
which never moves the player, a gate teleports once per entry or interaction. After it, the
gate sends `_LocalTeleported` to its `teleportListener`, the [dugout voice](dugout-voice.md). A place with
several entrances and one exit sets `returnGate` (the exit) and `returnDestination` on each entrance: a teleport
through it makes the exit lead there, on that client only. The [streaming room](broadcast-camera.md) uses it.

**Ballpark.** The corridor behind each dugout can be walked freely (its two doorways are open) and has a
door at each end. Nothing teleports on entry: every door is a gate that only answers to an interaction
(a trigger collider 1.05 × 2.1 × 0.2 m on the door leaf), and a player comes out of the same door on its
other side, facing away from it. `DugoutBullpenAccess/<Side>/` (`<Side>` is `FirstBase` or `ThirdBase`;
first base leads to the first-base bullpen and camera well):

| Gate | Where | Text | Destination |
| --- | --- | --- | --- |
| `CorridorBullpenDoorGate` | corridor, outfield end | `To Bullpen` | `BullpenDoorArrival`, in front of the door in the bullpen's rear wall |
| `BullpenDoorGate` | bullpen, rear wall | `To Dugout` | `DugoutArrival`, in the corridor, in front of its outfield-end door |
| `CorridorCameraWellDoorGate` | corridor, home end | `To Camera Well` | `CameraWellArrival`, in front of the door in the camera well's rear wall |
| `CameraWellDoorGate` | camera well, rear wall | `To Dugout` | `CorridorCameraWellArrival`, in the corridor, in front of its home-end door |

The door models are part of `BallparkDugouts` in `org.vvbc.assets`; the walls, floor and ceiling of the
corridor that players stand against are box colliders of the same prefab. `BullpenArrival`, behind the
middle of the two bullpen mounds, has no gate at present.

The start room has one more gate, from the clubhouse to the field, and three more lead to the
tutorial space, back, and from there to the field ([clubhouse](clubhouse.md)).

**Climbable fences.** VRChat's player steps up onto any collider edge lower than about
0.4 m (community measurements; 0.5 m in a row is not climbed). A stack of box colliders, each
step at most 0.30 m higher and 0.05 m narrower than the one below, centred on a fence, lets a
player climb over it from either side by walking into it, without jumping. The boxes are on
the `MirrorReflection` layer, which collides with players but not with the Pickup layer, so
balls, bats and gloves still hit only the fence itself; the collision matrix is unchanged. In
the Ballpark (`DugoutBullpenAccess/<Side>/`):

- `BullpenFenceSteps`: the bullpen's field-side fence (1.18 m with its pad) between the two
  bullpen nets, steps at 0.295 / 0.59 / 0.885 m, 0.47 / 0.37 / 0.27 m wide.
- `DugoutRailSteps`: the dugout's padded rail (0.75 m), steps at 0.15 / 0.45 m, 0.35 / 0.25 m
  wide, down to the dugout floor so the inside steps meet the dugout stairs.

**Dugout stairs.** The four stairs between the dugouts and the field have an invisible flat slope each
(`DugoutBullpenAccess/<Side>/DugoutStairSlopes/Home` and `Outfield`), so that players do not catch on the steps
(#174). It is a box collider on `MirrorReflection`, 1.2 m wide like the stairs, whose top runs from the field
(y 0) to the dugout floor (y -0.45) over 0.9 m, 27°, 5 mm above the steps' edges. Balls do not touch it and
still meet the steps of the visible mesh. Feet stand up to 0.15 m above the treads.

ClientSim's player collider differs from VRChat's, so step climbing, comfort (view bobbing)
and the interaction prompt are checked on real clients; if a step is not climbed, widen the
0.05 m offset to 0.10 m first, then lower the steps.

## Diagnostics and logs

`Samples/Scenes/Locomotion.unity` has a world-space panel (`LocomotionDiagnostics`)
updated at 10 Hz with Position Speed, GetVelocity, inertial speed and direction,
direction difference, both limits, the applied speed, both penalties (with Turn
Braking Strength), the effective and set initial speed, its rest threshold and restart delay, how often it
was given and the outcome of the last push (applied, or why it was skipped), the maximum,
and for the jump limit: grounded, jump state (Ready / Airborne / Cooldown), cooldown
remaining, current and saved JumpImpulse, landing ratio and cap, and the last landing
cut (applied before -> after).

Every line in the VRChat output log (`%USERPROFILE%\AppData\LocalLow\VRChat\VRChat\output_log_*.txt`)
or the Unity Console starts with `[VVBC Locomotion]`:

| Line | When |
|---|---|
| `activated; saved walk/run/strafe=…; max=… accel=… …` | after join, with every setting |
| `input started; initial=… grounded=…; …` | stick leaves the deadzone; `initial` is `applied N` or `skipped: <reason>` (no sample since reset, airborne, released N s ago, inertia, applied already higher) |
| `initial speed applied; A -> B count=N` | the initial speed was given |
| `input released; segment Ns dist peakPos meanPos overMax braking; …` | stick returns; summary of the push: duration, measured distance, peak and mean position speed, time above `Vmax + 0.05`, time with turn braking |
| `maximum reached; elapsed dist; …` | the applied speed first reaches `Vmax` in a push |
| `base distance 27.43m covered; elapsed dist; …` | a push covers the home-to-first distance (checks the 4.5 s target) |
| `parameters changed; …` | a `Set…` method changed a parameter |
| `turn braking started/ended; …` | `B_turn` rises above 0.25 m/s / falls to 0.1 m/s or below (hysteresis, so direction noise does not log every step) |
| `jump started; …`, `jump landing; applied A -> B`, `jump cooldown started; Ns`, `jump cooldown ended; impulse restored N` | jump limit transitions |
| `jump impulse set; …` | `SetJumpImpulse` was called |
| `profile fielder; …`, `profile runner; …` | `SetFielding` switched the profile (glove worn or taken off), with every setting |
| `sample; …` | every Log Interval while input is active or the player or inertia is moving |
| `position discontinuity; …`, `respawn; …`, `enabled; …`, `disabled; …`, `mode changed; …` | resets and restores |

Sample fields: `t` time, `input` stick x,y, `dt` sample interval (ms), `pos`
position speed, `vel` GetVelocity, `inertial` and `inertialDir` (yaw, 0 = +Z,
90 = +X), `dirDiff` angle between the two velocities, `fb`, `inertiaLim`,
`target`, `applied`, `a` the current acceleration `a(applied)`, `Baccel`, `Bturn`, `max`, `rsw` the Run/Strafe/Walk values read
back from the API, `grounded`, `jump` state, `p` position.

## Known behaviour

- Desktop movement without Shift uses Walk speed (`u × 0.5`), so the feedback
  sees less than `Vmax` and keeps `u` at the maximum.
- `B_turn` replaced the earlier rule (`|v_t - v_i|` only at 90° or more), under which
  small repeated turns were not braked. In a 2-D model at top speed the mean applied
  speed over 2 s is now, previous rule / this rule / no turn braking: stick rotating
  at 360°/s 4.25 / 3.34 / 5.62, at 720°/s 3.76 / 3.23 / 5.40, reversing 360°/s every
  0.25 s 6.89 / 5.07 / 6.89, 30° every 0.1 s 3.90 / 2.59 / 6.10. Around 180°/s the
  new rule brakes slightly less (5.23 against 4.94); steering at 30°/s and ±2°
  jitter keep the maximum. A 90° cut at 8 m/s now stays braked while the forward
  inertia decays (about 0.8 s) instead of only on the first step.
- Snap turning while running changes the movement direction too and is braked like
  any turn (45° at 8 m/s: 2.3 m/s); check comfort on real clients.
- Inertia decays at `a_dec` while input is released, so 8 m/s of inertia is gone
  after 0.8 s; a reversal within that time is braked.
- Speeds above 5 m/s are beyond what VRChat's defaults use; check on real clients
  that the controller and remote players behave, and comfort in VR.
- Speed may exceed `Vmax` briefly because of measurement and application delay;
  sustained excess is removed by the feedback.

ClientSim and the model tests cannot establish real VR stick behaviour, room-scale
walking, client movement timing or comfort; verify on real clients.
