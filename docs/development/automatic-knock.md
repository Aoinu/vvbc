# Automatic knock (fielding practice)

`Runtime/Prefabs/AutomaticKnock.prefab` hits fly balls, line drives and grounders to fielders in a
loop, with no player at the plate. It reuses the Ball, its flight model, its network sync and the
glove catch unchanged; the only Ball addition is a way to start a batted flight from a shared
schedule (`BallBehaviour.LaunchKnockLocal`).

**One Ball on the main field.** The knock has no Ball of its own: `Knock.ball` is the main
HomePlateSet's shared Ball, the one the batting pitcher, manual pitching and every match system
use (`MatchBallQueryAdapterBehaviour.ball`, the dead-ball zones' `Attach`, `UmpirePitchReporter`).
Only bullpens keep Balls of their own. Sharing one Ball is safe because:

- the knock runs only in the field's **practice mode** ([match state](match-state.md#field-mode)):
  entering match mode stops it, and START is refused there, so a match never sees a knock shot;
- the knock and the batting pitcher never run together ([below](#main-field-knock-and-batting-pitcher));
- the practice umpire treats a knock shot as a knock: it detects and calls fly outs only
  ([practice umpire](practice-umpire.md#knock-shots));
- the knock never takes the ball from a hand or from a manual pitch in flight ([reset rule](#reset-rule)).

## Placement

```text
AutomaticKnock            AutomaticKnockSetBehaviour (no sync: the knocker's presentation and gates)
├── Origin                launch point and basis (+Z centre field, +Y up)
│   └── DisplayBall       the ball shown while a shot waits at the origin (no collider)
├── Knock                 AutomaticKnockBehaviour (Manual sync), `ball` = the main HomePlateSet's Ball
├── BatterAnchor          optional pose of a batter model
└── PresetTable           KnockPresetTableBehaviour (27 presets of this field)
```

The knock's controls are the main menu's Practice / Fielding page ([menu](menu.md#pages)); the prefab
has no world panel.

Place the root like a HomePlateSet: at the rear tip of home plate, +Z toward the mound, scale 1 and
yaw-only rotation. **Tools > VVBC > Knock > Place In Open Scene** puts it on the scene's main
`HomePlateSet` and wires `Knock.ball` to that lane's shared Ball, the set's `lane` to that
HomePlateSet (and the lane's `knock` to this set), and the set's `fieldMode` to the MatchManager's
field-mode adapter. `Origin` sits 1 m
above the ground, 0.6 m in front of the plate tip; move it to change the launch point. Only its yaw
counts: a direction of 0 is the origin's horizontal forward, never a world axis.

Optional batter (Inspector of `Knock`): `batterModel` (any GameObject, placed at `batterAnchor` at
Start), `batterAnimator`, `swingState` (layer 0 state played for the swing), `impactSeconds` (from
the start of that state to the impact) and `swingSeconds` (its length, used to join a swing already
under way). The swing starts `impactSeconds` before the shared launch time. With no model, no
Animator or an empty state name the knock works the same. The animation is presentation only: the
ball is launched by the schedule, never by a bat.

The batter may use Apply Root Motion (a swing whose feet stay planted needs it), as the batting
pitcher does ([batting pitcher](batting-pitcher.md)): at Start, after placing the model, the knock
keeps the Animator's local pose; each swing starts from it, and `swingSeconds` after the swing
starts every client puts the Animator back at that pose and plays `idleState` (layer 0, default
`Idle`; empty keeps the swing's last frame). Root motion therefore never accumulates across swings,
even when a swing was joined late or a frame-rate error left it off. A client that joins a swing
under way first moves the batter by the swing's baked root motion up to that point
(`rootMotionPositions` / `rootMotionRotations` every `rootMotionStep` seconds, relative to the
start pose because the model is placed at Start). **Tools > VVBC > Knock > Bake Batter Root Motion**
(the `Knock` Udon component selected, Edit Mode) bakes them and sets `swingSeconds` to the clip
length; rebake after changing the clip. Without a bake a late swing starts from the start pose.
The Animator's default state should be the idle pose, so loading or re-showing the batter does
not swing.

**Tools > VVBC > Knock > Build Prefab** rebuilds the prefab (and the Program Assets if missing).

## Shot cycle

1. **Reset / stage**: the Owner draws the shot, stages the Ball at the origin (`QueueState(Stage)`:
   kinematic, hidden, no collider, not catchable or hittable) and publishes the shot schedule.
   Every client shows `DisplayBall` in its place while the staged ball waits, so the waiting ball
   never falls, never collides and is never shown twice.
2. **Hold**: the ball waits `holdSeconds` (default 2). The launch time is the confirmed send +
   `leadSeconds` (0.5) + the hold.
3. **Swing** (optional): `impactSeconds` before the launch.
4. **Launch**: at the shared launch time every client calls `LaunchKnockLocal`, which catches the
   flight up by its lateness with the shared model and starts it as a batted flight (batted spin
   decay, `BattedFlight`, no bat contact, no wake). The Owner then publishes the formal Hit snapshot
   with the same time; a client that launched it already does not launch it again, and a Stage
   older than the launch cannot reset it. A client more than `maximumLocalLaunchLateness` (1 s)
   late (a late joiner) does not launch it itself and follows the Ball's own Hit snapshot.
5. **Catch / bounce / timeout**, then back to 1 while running.

### Landing indicator

The Landing Indicator perk works on knock shots like on hits: a knock is a batted flight
(`BattedFlight`, `_OnBallBattedFlightStarted`) of the main Ball, so the main HomePlate's own
`LandingIndicator` ([Landing Indicator](landing-indicator.md)) shows it. The knock has no indicator
of its own. Without the perk it stays off, as everywhere.

### Hit sound

At the launch every client that launched the shot itself (at most the Ball's `maximumHitAudioAge`,
0.75 s, late) plays the bat contact sound at the launch point through **its local player's own
PlayerObject Bat**: `BallBehaviour.PlayBatContactAudio`, the same lookup a remote hit uses, which
moves that Bat's `Contact Audio` source to the point and plays the scene's `bat.contact` clip with its
volume and pitch range (`FeedbackImpactAudioBehaviour`, [common config](config-system.md)). The knock therefore has no clip or source of its own:
it always sounds like the world's bat. The strength is the launch speed over
the common config's `knockHitSoundFullSpeedKmh` (160), so slower knocks are softer and lower. A cancelled shot, a ball that
could not be launched here (held) and a late joiner are silent, and the knock's Hit snapshot carries
no batter, so receivers never play it a second time. `playHitSound` turns it off. Without a
PlayerObject Bat (no `VVBCPlayerObjectTemplate`) or without a contact clip in the config, the knock
is silent and works the same.

Only one loop mode exists (continuous). START begins it; STOP guarantees no new shot: an unsent
preparation ends, and a committed shot that has not launched is cancelled everywhere (the synced
`_shotCancelled`; a client that already launched it puts its ball back at the origin, as the Owner
shows it). A flight already under way is not removed: the ball stays where it ends and is reset by
the next START.

### Reset rule

Every shot captures its reset rule at the reservation, so setting changes apply from the next shot.
Times are seconds after the launch (`KnockMath.ResetAfterLaunch`):

| Event | Reset |
|---|---|
| first catch (a glove or hand hold, also after a bounce) | catch + `catchResetSeconds` (2) |
| first ground bounce, no catch | bounce + `bounceResetSeconds` (8) |
| none | launch + `timeoutSeconds` (30) |

The timeout from the launch caps both, so lost events never stop the loop. A catch after a bounce
replaces the bounce timer; later bounces, repeated catches and a bounce after the catch (a throw)
are ignored. One reset per shot: the reset is the next preparation, entered from a single gate
(`TryAdvanceCycle`) that arms one check for the earliest time it can open. The gate never takes
the ball away from a player:

- **held**: as with the batting pitcher, a ball someone holds is never taken away: the gate waits
  until it is released (thrown, dropped), and a timer that has already run out then resets at once;
- **manually pitched**: the main Ball is shared with manual pitching, so a fielder may pitch the
  knocked ball. When the Ball's newest accepted state after the shot's launch is a manual pitch
  (`HandPitch`), the gate also waits until that pitch's flight ends: its first catch (then the
  held rule) or its first ground contact. A hit off that pitch continues its flight and is waited
  for the same way. The wait is judged on the knock Owner from the Ball's accepted state and its
  presentation events (`_OnBallPitchReleased`, `_OnBallGroundContact`, `_OnBallPresentationChanged`);
  nothing new is synced. A new Owner reads the Ball's current accepted state and local flight.
  Throws are not waited for (unchanged).

Every client records the first catch and bounce of the shot in play from the Ball's presentation
listener (`_OnBallPresentationChanged`, `_OnBallGroundContact`); the Owner syncs them with the launch
time of their shot (`_eventLaunch`) for a new Owner and late joiners. Events count only for the
shot in play: launched, not cancelled, at or after its launch. Shots are told apart by ShotId
(`_shotId`) and ordered by launch time, so a reused id after an Ownership change still counts and a
repeated or older schedule is ignored; a new shot clears the events of the previous one.

## Parameters

| Parameter | Range (Inspector `min*` / `max*`) | Unit | Meaning |
|---|---|---|---|
| Speed | 20 - 200 | km/h | launch speed |
| Launch angle | -10 - 85 | deg | 0 horizontal, + upward |
| Direction | -180 - 180 | deg | 0 centre field (origin forward), + right field, - left field |
| Spin rate | 0 - 3500 | rpm | |
| Spin axis roll | -180 - 180 | deg | about the flight: 0 backspin, 180 topspin, +90 breaks right, -90 breaks left |

The velocity and spin are built from the origin's basis (`KnockMath.LaunchDirection`,
`KnockMath.SpinVector`). The roll turns the Magnus force `kM (w x v)` of the shared model about the
flight: the force points along `lift cos(roll) + side sin(roll)`, where lift is up made
perpendicular to the flight and side is the flight's right, and the spin axis is `d x force`.
`+90` therefore curves the ball toward the right as seen from behind it (toward the right field
side for a ball hit to centre); this is checked against `BallAerodynamics.Acceleration` in
`KnockMath.Tests.cs`.

Each parameter is a range, MIN and MAX (`speedMinKmh` / `speedMaxKmh`, `angleMin` / `angleMax`,
`directionMin` / `directionMax`, `spinMinRpm` / `spinMaxRpm`, `rollMin` / `rollMax`): the shot uses
`Uniform(MIN, MAX)` (`KnockMath.DrawRange`), drawn independently per parameter for every shot by the
Owner (an owner-local LCG seeded at Start; the high bits give the unit). Equal bounds draw that value
exactly. Each bound is kept inside the parameter's range (`KnockMath.LimitBound`; direction and roll
are clamped to -180 .. 180, never wrapped). For speed, angle, direction and spin MIN is never above
MAX: the Owner swaps a pair that arrives the wrong way round. The roll is the exception: a MIN above
MAX is the range that passes through +-180 (170 .. -170 is topspin +-10 deg), so it is never swapped.
The drawn values are then made valid: speed inside its range (never negative), spin rate 0 or more,
launch angle inside its range and short of vertical, direction and roll wrapped to [-180, 180). The
Owner syncs the drawn shot (velocity, spin and the five values for the menu); no client draws its own
and no seed is synced.

## Presets

`KnockPresetTableBehaviour` holds 27 presets (`P C 1B 2B 3B SS LF CF RF` x `Fly Liner Grounder`,
index `position * 3 + type`), each the five MIN and five MAX values. Loading one (choosing a
position or a type in the menu) sends its ten values in one edit; it never launches anything, and
every value stays editable afterwards (the menu shows `EDITED`). The table is per field: adjust
its arrays in the Inspector of the scene instance.

The defaults are fixed values tuned in advance (no target solving at runtime). Each preset aims at
its position's usual fielding spot (`KnockMath.PresetTarget`, origin frame, metres: x toward the
right-field side, y toward centre field). The table below gives each range as its centre and
half-width `w` (MIN = centre - w, MAX = centre + w, inside the parameter's range); the topspin of a
grounder (roll 180, w 10) is stored as MIN 170, MAX -170:

| Preset | Target (x, y) m | Speed km/h | Angle deg | Direction deg | Spin rpm | Roll deg | Half-widths (speed / angle / dir / spin / roll) |
|---|---|---|---|---|---|---|---|
| P Fly | (0, 17) | 70 | 70 | 0 | 2500 | 0 | 3 / 2 / 5 / 200 / 10 |
| P Liner | (0, 17) | 90 | 8 | 0 | 1500 | 0 | 3 / 2 / 3 / 150 / 10 |
| P Grounder | (0, 17) | 68 | -8 | 0 | 1200 | 180 | 4 / 1 / 4 / 150 / 10 |
| C Fly | (2, -6) | 81 | 80 | 161.6 | 2500 | 0 | 3 / 2 / 8 / 200 / 10 |
| C Liner | (0, 8) | 47 | 16 | 0 | 1500 | 0 | 3 / 2 / 3 / 150 / 10 |
| C Grounder | (1, 8) | 20 | -10 | 7.1 | 300 | 180 | 2 / 2 / 8 / 50 / 10 |
| 1B Fly | (21, 26) | 86 | 62 | 38.9 | 2500 | 0 | 3 / 3 / 4 / 200 / 10 |
| 1B Liner | (21, 26) | 121 | 8 | 38.9 | 1500 | 0 | 3 / 2 / 3 / 150 / 10 |
| 1B Grounder | (21, 26) | 78 | -5 | 38.9 | 1200 | 180 | 4 / 1 / 4 / 150 / 10 |
| 2B Fly | (11, 41) | 103 | 62 | 15 | 2500 | 0 | 3 / 3 / 4 / 200 / 10 |
| 2B Liner | (11, 41) | 136 | 8 | 15 | 1500 | 0 | 3 / 2 / 3 / 150 / 10 |
| 2B Grounder | (11, 41) | 89 | -5 | 15 | 1200 | 180 | 4 / 1 / 4 / 150 / 10 |
| 3B Fly | (-20, 25) | 83 | 62 | -38.7 | 2500 | 0 | 3 / 3 / 4 / 200 / 10 |
| 3B Liner | (-20, 25) | 118 | 8 | -38.7 | 1500 | 0 | 3 / 2 / 3 / 150 / 10 |
| 3B Grounder | (-20, 25) | 76 | -5 | -38.7 | 1200 | 180 | 4 / 1 / 4 / 150 / 10 |
| SS Fly | (-11, 41) | 103 | 62 | -15 | 2500 | 0 | 3 / 3 / 4 / 200 / 10 |
| SS Liner | (-11, 41) | 136 | 8 | -15 | 1500 | 0 | 3 / 2 / 3 / 150 / 10 |
| SS Grounder | (-11, 41) | 89 | -5 | -15 | 1200 | 180 | 4 / 1 / 4 / 150 / 10 |
| LF Fly | (-45, 80) | 129 | 30 | -29.4 | 2200 | 0 | 4 / 3 / 3 / 200 / 10 |
| LF Liner | (-45, 80) | 186 | 9 | -29.4 | 1500 | 0 | 3 / 2 / 3 / 150 / 10 |
| LF Grounder | (-45, 80) | 132 | -3 | -29.4 | 1200 | 180 | 4 / 1 / 3 / 150 / 10 |
| CF Fly | (0, 95) | 132 | 30 | 0 | 2200 | 0 | 4 / 3 / 3 / 200 / 10 |
| CF Liner | (0, 95) | 190 | 9 | 0 | 1500 | 0 | 3 / 2 / 3 / 150 / 10 |
| CF Grounder | (0, 95) | 134 | -3 | 0 | 1200 | 180 | 4 / 1 / 3 / 150 / 10 |
| RF Fly | (45, 80) | 129 | 30 | 29.4 | 2200 | 0 | 4 / 3 / 3 / 200 / 10 |
| RF Liner | (45, 80) | 186 | 9 | 29.4 | 1500 | 0 | 3 / 2 / 3 / 150 / 10 |
| RF Grounder | (45, 80) | 132 | -3 | 29.4 | 1200 | 180 | 4 / 1 / 3 / 150 / 10 |

Infield flies are pop-ups (62 deg, P 70, C 80 behind the plate), outfield flies 30 deg; liners 8-9 deg (C 16); grounders are hit down (-3 to -10 deg) with topspin. The catcher's liner and grounder are short balls in front of the plate (a bunt-like dribbler for the grounder).

Verification:

- `KnockPresetTableBehaviour.Tests.cs` flies every preset with `BallFlightModel` (Ball defaults,
  origin 1 m high) and checks: flies land within 4 m of the target after an apex of 8 m or more;
  liners keep their apex under 6 m, reach an infielder's depth between 0.3 and 3 m high, or first
  bounce within 8 m of an outfielder; grounders touch down within the first 40 % of the way with an
  apex under 2.5 m; every shot leaves in its target's direction.
- **Tools > VVBC > Knock > Verify Presets** (`KnockPresetVerifier`) runs every preset of the scene's
  table twice: the flight model to the first contact, and an isolated PhysX scene that repeats the
  Ball's FixedUpdate (aerodynamic force each step, batted spin decay, spin retention and rolling
  drag at a bounce) on a ground with the field's PhysicMaterial (`NaturalGrass`), for the bounces
  and the roll. It reports apex, first contact, the nearest pass to the target with height and
  speed there, and the resting point.

Result on TestStadium (ground `NaturalGrass`, Ball defaults; "nearest" is the PhysX pass nearest the target, with height and speed there; "rest" is where the ball is after 20 s or when it stops — this turf gives little rolling resistance, so an unfielded grounder rolls on to the fence):

| Preset | km/h | angle | dir | rpm | roll | apex m | 1st contact (model) m / s | 1st contact (PhysX) m | nearest to target m (height, speed) | rest m | verdict |
|---|---|---|---|---|---|---|---|---|---|---|---|
| P FLY | 70 | 70 | 0.0 | 2500 | 0 | 17.2 | 16.9 / 3.78 | 16.9 | 0.0 (0.2 m, 7.5 m/s) | 36.7 | OK (lands 0.1 m off) |
| P LINER | 90 | 8 | 0.0 | 1500 | 0 | 1.7 | 24.6 / 1.08 | 24.6 | 0.2 (1.4 m, 22.4 m/s) | 100.1 | OK (1.4 m high) |
| P GROUNDER | 68 | -8 | 0.0 | 1200 | 180 | 1.0 | 4.4 / 0.24 | 4.4 | 0.1 (0.0 m, 14.7 m/s) | 66.6 | OK (14.7 m/s at target) |
| C FLY | 81 | 80 | 161.6 | 2500 | 0 | 23.1 | 6.3 / 4.31 | 6.3 | 0.0 (0.2 m, 7.1 m/s) | 17.3 | OK (lands 0.0 m off) |
| C LINER | 47 | 16 | 0.0 | 1500 | 0 | 1.7 | 12.1 / 1.01 | 12.1 | 0.0 (1.4 m, 12.1 m/s) | 53.7 | OK (1.4 m high) |
| C GROUNDER | 20 | -10 | 7.1 | 300 | 180 | 1.0 | 1.9 / 0.35 | 1.9 | 0.0 (0.0 m, 3.0 m/s) | 20.4 | OK (3.0 m/s at target) |
| 1B FLY | 86 | 62 | 38.9 | 2500 | 0 | 22.6 | 33.4 / 4.42 | 33.4 | 0.0 (0.0 m, 9.9 m/s) | 67.5 | OK (lands 0.0 m off) |
| 1B LINER | 121 | 8 | 38.9 | 1500 | 0 | 2.4 | 40.6 / 1.40 | 40.6 | 0.1 (1.4 m, 27.2 m/s) | 131.9 | OK (1.4 m high) |
| 1B GROUNDER | 78 | -5 | 38.9 | 1200 | 180 | 1.0 | 5.8 / 0.28 | 5.8 | 0.0 (0.0 m, 12.1 m/s) | 76.8 | OK (12.1 m/s at target) |
| 2B FLY | 103 | 62 | 15.0 | 2500 | 0 | 30.6 | 42.4 / 5.17 | 42.4 | 0.1 (0.2 m, 10.7 m/s) | 79.4 | OK (lands 0.1 m off) |
| 2B LINER | 136 | 8 | 15.0 | 1500 | 0 | 2.8 | 49.5 / 1.56 | 59.5 | 0.2 (1.4 m, 29.0 m/s) | 136.6 | OK (1.4 m high) |
| 2B GROUNDER | 89 | -5 | 15.0 | 1200 | 180 | 1.0 | 6.3 / 0.26 | 12.4 | 0.0 (0.0 m, 9.8 m/s) | 80.9 | OK (9.8 m/s at target) |
| 3B FLY | 83 | 62 | -38.7 | 2500 | 0 | 21.2 | 31.8 / 4.28 | 31.8 | 0.0 (0.3 m, 9.5 m/s) | 60.0 | OK (lands 0.3 m off) |
| 3B LINER | 118 | 8 | -38.7 | 1500 | 0 | 2.3 | 38.9 / 1.36 | 47.1 | 0.1 (1.3 m, 26.8 m/s) | 119.6 | OK (1.3 m high) |
| 3B GROUNDER | 76 | -5 | -38.7 | 1200 | 180 | 1.0 | 5.7 / 0.28 | 5.7 | 0.1 (0.0 m, 11.8 m/s) | 75.0 | OK (11.8 m/s at target) |
| SS FLY | 103 | 62 | -15.0 | 2500 | 0 | 30.6 | 42.4 / 5.17 | 42.4 | 0.1 (0.2 m, 10.7 m/s) | 79.4 | OK (lands 0.1 m off) |
| SS LINER | 136 | 8 | -15.0 | 1500 | 0 | 2.8 | 49.5 / 1.56 | 59.5 | 0.2 (1.4 m, 29.0 m/s) | 136.6 | OK (1.4 m high) |
| SS GROUNDER | 89 | -5 | -15.0 | 1200 | 180 | 1.0 | 6.3 / 0.26 | 12.4 | 0.0 (0.0 m, 9.8 m/s) | 80.9 | OK (9.8 m/s at target) |
| LF FLY | 129 | 30 | -29.4 | 2200 | 0 | 18.7 | 91.5 / 4.30 | 91.5 | 0.1 (0.1 m, 17.4 m/s) | 152.1 | OK (lands 0.3 m off) |
| LF LINER | 186 | 9 | -29.4 | 1500 | 0 | 5.2 | 87.6 / 2.31 | 87.6 | 0.1 (0.3 m, 28.7 m/s) | 192.4 | OK (first bounce 4.2 m off) |
| LF GROUNDER | 132 | -3 | -29.4 | 1200 | 180 | 1.0 | 9.5 / 0.27 | 9.5 | 0.1 (0.0 m, 8.0 m/s) | 123.0 | OK (8.0 m/s at target) |
| CF FLY | 132 | 30 | 0.0 | 2200 | 0 | 19.5 | 94.4 / 4.39 | 94.3 | 0.0 (0.3 m, 17.4 m/s) | 164.6 | OK (lands 0.6 m off) |
| CF LINER | 190 | 9 | 0.0 | 1500 | 0 | 5.4 | 90.5 / 2.36 | 90.4 | 0.1 (0.4 m, 28.7 m/s) | 191.7 | OK (first bounce 4.5 m off) |
| CF GROUNDER | 134 | -3 | 0.0 | 1200 | 180 | 1.0 | 9.6 / 0.27 | 9.6 | 0.0 (0.0 m, 8.1 m/s) | 126.7 | OK (8.1 m/s at target) |
| RF FLY | 129 | 30 | 29.4 | 2200 | 0 | 18.7 | 91.5 / 4.30 | 91.5 | 0.1 (0.1 m, 17.4 m/s) | 152.1 | OK (lands 0.3 m off) |
| RF LINER | 186 | 9 | 29.4 | 1500 | 0 | 5.2 | 87.6 / 2.31 | 87.6 | 0.1 (0.3 m, 28.7 m/s) | 192.4 | OK (first bounce 4.2 m off) |
| RF GROUNDER | 132 | -3 | 29.4 | 1200 | 180 | 1.0 | 9.5 / 0.27 | 9.5 | 0.1 (0.0 m, 8.0 m/s) | 123.0 | OK (8.0 m/s at target) |

27 / 27 presets reach their target as their type.

The flight model and PhysX give the same first contact to within 0.1 m; where the PhysX column shows a later one (2B / 3B / SS liners and grounders) the shallow first skip was below the verifier's bounce detector.

## Network

`AutomaticKnockBehaviour` is Manual sync, modelled on `BattingPitcherBehaviour`: it syncs the
settings, Running, the preset id and its edited flag, the committed shot (ShotId, launch server
time, position, velocity, spin, the drawn values, the shot's reset rule, its cancel flag) and the
first catch / bounce of the shot in play. Nothing is sent per frame.

- Any player may edit. Edits are queued (`RequestSetting`, `RequestRange` for both bounds of a
  parameter, `RequestRunning`, `RequestShown`, `RequestPreset`) and
  applied by the Owner in order, then sent once. A non-Owner takes Ownership with
  `Networking.SetOwner` only once it holds the synced state; without it, it asks the Owner to
  resend (`ResendState`, three times, 2 s apart) and drops the queue if nobody answers. Ownership
  won by someone else first drops the queue. The initial Owner sends the state once at Start, so a
  late joiner always receives it.
- The Owner commits a shot only after `OnPostSerialization` confirms its send (directly when alone,
  as in ClientSim). A failed send is retried with a fresh launch time.
- `_shown` and `_shownSince` (server time of the request that showed it) are synced; the
  [knock / batting pitcher gate](#main-field-knock-and-batting-pitcher) compares them.
- Every client copies a new shot once (ordered by launch time) and arms its swing and launch events,
  which read the server clock when they run and re-arm themselves for the time still to go.
- A new Owner waits `ownerSettleSeconds` and for a synced state before preparing; the committed
  shot, its flight and its synced contacts continue. It publishes the Hit only while the Ball still
  holds the Stage.
- Times use `Networking.GetServerTimeInSeconds`, and differences fold the 32-bit wrap like
  `Networking.CalculateServerDeltaTime`: the same base as the batting pitcher and the Ball.
- Diagnostics: every client writes `[VVBC-EVT]` lines of comp `knock` (always on, only at events)
  for what it received, applied, showed, swung, launched and sounded
  ([diagnostic logging](diagnostic-logging.md#311-自動ノックknock全クライアント)). They were
  added (2026-12-19) to find out why players other than the Owner see no knocker, swing or hit
  sound.
- `_syncCarrier` is an empty synced array that must stay. Without a synced array or string this many
  fixed-size fields never reach the other clients, although the send is reported as successful: the
  likely cause of #100 ([details](udon-pitfall-hardening.md#synced-fields-that-never-arrive-2026-12-30)).

## Main field: knock and batting pitcher

The knock has no local copy: practice uses the shared knock only.
`AutomaticKnockSetBehaviour` keeps no synced state; it holds the references (`knock`, `lane` = the
main `HomePlateSetBehaviour`, `fieldMode` = the field-mode source) and applies the knocker's
presentation on this client.

**Display.** The knock has a synced display switch (`_shown`, `OpShown`, default OFF), set from the
menu's Practice / Fielding page. OFF hides the batter model and the display ball on every client and
stops the knock (the usual STOP); START is refused while it is OFF. Settings stay editable while it
is OFF and apply from the next shot.

**Practice mode only.** START and display ON are accepted only while the field is in practice mode
(`FieldModeSourceBehaviour.IsPracticeMode()`; an unset source counts as practice, for fields
without a MatchManager). When the field enters match mode, the knock's Owner turns the display OFF
(which stops it) itself: on the field-mode notification, and again whenever it receives the knock's
state or becomes Owner while the field is in match mode, so a lost notification or a late join
cannot leave it shown. Stopping is the usual STOP (an unlaunched shot is cancelled; a flight under
way ends where it ends). The menu then covers the Fielding page with its match-mode overlay.

**One of the two.** The knock and the main field's batting pitcher are never shown together. The
batting pitcher counts as shown while its lane state is not Hidden (`HomePlateSetBehaviour.IsMachineShown`);
the lane syncs `_shownSince` when it leaves Hidden. Turning one side ON from the menu turns the other
side OFF (`AutomaticKnockSetBehaviour.RequestKnockShown` / `RequestPitcherShown`). Two ON requests
sent at nearly the same time can both be accepted: each Owner, seeing both shown, hides its own side
when its `shownSince` is the later one (the knock on a tie). Both start OFF.

| Shown | On every client |
|---|---|
| neither | no knocker, no machine |
| the knock | the knocker (batter model, display ball); the machine is hidden |
| the batting pitcher | the machine; no knocker |

The main field's batting pitcher has no world SHOW / HIDE switch and no world settings panel: both
are in the menu's Practice / Batting page. Bullpen lanes keep theirs.

## Verification status

Done (Unity 2022.3.22f1, Worlds SDK 3.10.6, Tsukimi 0.10.2):

- Unity C# compilation, T# `inspect` (clean, extern database resolved), and T# tests on the default
  Udon path: `AutomaticKnockBehaviour` (reset rule, catch / bounce / timeout, duplicate and stale
  events, ShotId ordering, STOP / cancel, settings and presets, independent uniform draws, phases,
  Shared sync, non-Owner edits, late joiner, an edit waiting for the state), `KnockMath`
  (basis, roll and Magnus sign against the shared model, side spin, jitter, limits),
  `KnockPresetTableBehaviour` (27 presets present, loadable, in range, typed, flight-model check)
  and the panel. Reversing the catch / bounce priority turns the reset tests red. The existing
  `BallBehaviour` and `BattingPitcherBehaviour` suites stay green.
- **Verify Presets** on TestStadium: 27 / 27.
- The min / max ranges, the display switch and the exclusive display with the batting pitcher:
  T# tests (`ARangeSetByOneRequestKeepsItsOrderAndTheRollMayWrap`, `EqualBoundsDrawThatValueExactly`,
  `ATopspinRangeIsDrawnThroughOneEighty`, `StartIsRefusedWhileHiddenAndHidingStopsTheKnock`, the
  `KnockMath` range tests). Not yet run in ClientSim or with several clients.
- ClientSim, TestStadium: hold at the origin with the display ball, launch at the scheduled time,
  bounce reset, next shot with a new draw, STOP during the hold (the shot never launches), START,
  a glove hold after a bounce (catch timer, BALL HELD, reset on release). These ran with the
  knock's own Ball and the Local mode, before the knock moved to the main Ball; the main-Ball
  design (field mode, the gate with the batting pitcher, the manual-pitch wait, fly-out calls) is
  not verified yet.

Not done here (needs VRChat clients): two or more clients (the launch seen at the same time, the
formal Hit not relaunching, Ownership changes and late joiners during a flight, concurrent edits),
a real glove catch and throw in VR, and the menu tab's readability and reach in VR.

## Known limits

- A held ball and a manual pitch in flight are never taken away; the loop waits (above). A throw
  is not waited for: a timer that has run out resets the ball while a throw is on its way.
- With the PhysX turf of TestStadium an unfielded grounder rolls on to the fence; the reset still
  comes 8 s after its first bounce.
- A client that receives a STOP after launching the cancelled shot itself puts its ball back at the
  origin; between the two the ball can be seen in flight there.
- The swing animation is played from the shared schedule; with network delay it can lag the ball by
  the delivery time of the schedule (the flight is caught up, the animation joins under way).
- The return to the start pose at the end of a swing can be visible if the clip's last frame and
  root differ from its first.
