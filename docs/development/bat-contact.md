# Local bat contact and ball result

`BatContact` connects the local player's Bat to one locally simulated Ball.
It does not itself synchronize contact or arbitrate between clients. BallBehaviour
synchronizes committed snapshots as described in the
[ball network prototype](ball-network-prototype.md).
Place one HomePlate per batting lane and assign its Ball. Position its
`ContactZone` child around the intended hitting area; `zoneHalfSize` is in that
child's local coordinates and remains independent of the strike zone. Its
batting reference direction follows HomePlate toward the pitcher.
The local player enters either `BatterBoxLeft` or `BatterBoxRight` to request
the HomePlate. The boxes share one occupant, and their trigger volumes must not
overlap the triggers of another HomePlate. The occupant obtains HomePlate
ownership before publishing their player ID and zone heights. Leaving both
boxes clears the occupant, without giving up ownership or automatically
transferring the plate to another player already inside. The owner rejects
requests while occupied; ownership changes and departures also trigger repair.
Ownership and synchronized player ID are separate, and neither provides a
strict first-arrival guarantee during concurrent requests.
An entry that saw a vacant plate retains its pending claim until the player
leaves, so an intermediate ownership or occupancy update cannot prevent the
final owner from confirming a competing claim. A player who entered while the
plate was occupied has no pending claim and must re-enter to request it.
An occupant who loses ownership while still inside also retains eligibility if
ownership later returns; the lost owner cannot serialize while it is away.
VRChat documents that [player trigger events](https://creators.vrchat.com/worlds/udon/players/player-collisions/)
can be missed during teleports or very fast movement. This implementation
does not add continuous position polling to recover missed events. The SDK also
evaluates [ownership requests](https://creators.vrchat.com/worlds/udon/networking/network-components/)
on both the requester and current owner, so disagreements and event ordering
must be exercised in a real multi-client instance.

Only a local player inside a box who is both the published occupant and the
HomePlate owner can use its Contact and `occupantOnlyObjects`. Assign only local
presentation or controls to that array, never HomePlate, a BatterBox or Ball.
The local Bat is resolved from the local player's PlayerObject when occupying;
a missing or ambiguous PlayerObject is retried. The listener runs after the
local held Bat's `PostLateUpdate` pose only during its Ball's pitch. When a box already
observes [swings](automatic-umpire.md#swing), Motion keeps the same pose history across pitch
start and catch. Contact starts its scan at or after `_activationTime` even if earlier poses
remain available. The first active contact listener starts fresh history when there is no swing
listener. A confirmed hit deactivates Contact. Feedback takes over only
long enough to collect its trail and peak-speed window. Losing occupancy or
staging the Ball also stops that feedback sampling. Bat pose following and
visual correction continue independently of contact sampling.

HomePlate uses the local occupant's avatar eye height plus 0.10 m as estimated
height, with lower and upper edges at 27% and 53.5%. The owner synchronizes
only the player ID and two edges. Avatar and eye-height changes update future
pitches; a pitch keeps the strike-zone snapshot taken at release. When vacant
or the received height is invalid, the configured default height (1.80 m by
default) supplies the zone. `zoneCenterOffset` remains a separate plate-space
offset. The old standalone StrikeZone retains its Inspector bottom/top values.
The SDK's [avatar events](https://creators.vrchat.com/worlds/udon/avatar-events/)
can report the prefab eye height first and then a persisted scale, so both
avatar and eye-height events refresh the local occupant's value.

Put the Ball SphereCollider on the VRChat Pickup layer (13), set its Exclude
Layers to Pickup, and assign the Core Baseball Physic Material. This keeps the
Ball from physically contacting Bat colliders and other Pickup-layer objects
without changing the collision matrix or using a dedicated layer. Set the
Ball Rigidbody to Continuous collision detection with zero linear and angular
drag. The standard VRChat Pickup layer also does not collide with players;
keep ground and wall colliders on layers that collide with Pickup. A competing
layer override on another collider with a higher priority can change that
decision and must be checked in each consumer world. The runtime also requests
per-collider ignores for available Bats; collider disable/enable and activation
can reset those pairwise ignores, so every launch re-applies them. The players'
Bats are searched in their PlayerObjects only when the set of players changes
(or while a player has no Bat yet), and each Bat looks its colliders up once; a
launch then costs one call per known Bat. Bat Contact itself evaluates sampled histories
geometrically, independently of physics contacts and trigger events.
Keep `groundLayers` on BallBehaviour configured for ground and mound surfaces,
and bind the existing strike observer as described in
[batting pitcher setup](batting-pitcher.md).

Contact geometry is measured in a frame fixed to the Bat model. `BatOrigin` is
the Bat Motion `body` Transform position, and `BatAxis` is that Transform's
local +Y, from root to tip. For a Ball center `P`, `PlaneX = Dot(P - BatOrigin,
BatAxis)`; PlaneY and the contact plane normal keep the orthonormal basis built
from BatAxis and the incoming Ball direction. The Bat origin, its sampled
velocity and the Bat angular velocity also form the rigid-body reference used
for the contact-point velocity in the Ball result, and Feedback places its
phantoms at the same origin. Rigidbody `centerOfMass` is not part of this
frame: with automatic center of mass enabled, PhysX moves it from the model
root to the Body capsule center (local Y 0.43 m) once the released Bat becomes
dynamic with its collider enabled, and kinematic re-grabs and respawns keep
that value. The Bat shape uses the Body local coordinate system, not Rigidbody
center of mass or the separately corrected `Visual` Transform. Body scale is
normally one; when it differs, longitudinal distances are converted through its
Y scale and the Bat radius through its largest transverse scale.

The batting shape is independent of Unity's physical Bat Collider. Its origin is
the Body Transform origin, root is local Y = 0, tip is local Y = `batLength`,
and `batLength` is in metres. The packaged length is 0.855 m. For a Body local
position `localY`, the normalized curve position is
`t = clamp(localY / batLength, 0, 1)`. `radiusCurve` maps `t` to the Bat's
physical radius in metres; Unity's AnimationCurve interpolation is used, so a
profile can grow in the middle and narrow toward the tip.

The default `radiusCurve` has keys `(0, 0.0084)`, `(0.100 / 0.855, 0.0084)`
and `(1, 0.0334)`, with linear tangents. This reproduces the former linear
allowed widths between 0.10 m and 0.855 m for the packaged 0.0366 m Ball.
`contactStartNormalized` defaults to `0.100 / 0.855`, `contactEndNormalized`
to 1.0, and `sweetSpotNormalized` to `0.680 / 0.855` (79.5%). The packaged
Bat had a saved legacy sweet spot of 0.72 m; migration preserves it as 84.2%
instead of replacing the saved setting with the new source default. Contact
range must satisfy `0 <= start < end <= 1`, and the sweet spot must remain
inside it.

At a candidate point, allowed PlaneY distance is
`radiusCurve.Evaluate(t) * BatTransverseScale + ballRadiusWorld + contactMargin`.
`ballRadiusWorld` comes from the target Ball's SphereCollider as
`collider.radius * max(abs(lossyScale))`; it is added once and is not stored on
the Bat. `contactMargin` is an independent, nonnegative value in metres and
defaults to zero. Negative evaluated curve radii clamp to zero. Nonfinite or
missing curve results and invalid settings reject contact. The evaluator still
finds the crossing of the existing contact plane and uses the existing sampled
history, Hermite interpolation, timing gate and confirmation path; the curve is
not a separate 3D collision test.

Contact Quality remains independent of radius: it is 1.0 at the sweet spot and
falls linearly to `minimumQuality` at either contact-range end. The curve does
not affect quality. Timing allows horizontal Bat yaw within 30 degrees of
perpendicular to the configured center direction. The contact zone remains a
local-space box with 1.5 m half extents.

The batting perks (Batted Ball Speed, Sweet Spot Tolerance, Contact Range, Timing Tolerance; see
[Player perks](player-perks.md#new-batting-perks-batting-normal-swing-only)) are Bat Motion
settings on the same path: a normal swing's early / late yaw tolerance, a half width offset with a
weak outer band, and the exit speed of `BallResultMath.ExitSpeed`. Their neutral values give the
previous contact and result exactly; a Bunt keeps the symmetric yaw and the 1.5x width.
Timing Tolerance's timing window is designed but not implemented
([Timing window](#timing-window-line-evaluation)).

In the `BatMotionBehaviour` Inspector, the **Bat Geometry** section edits
`Bat Length (m)`, the standard Unity `Radius Curve (m)` editor, and Sweet Spot,
Contact Range Start and End as percentages, plus `Contact Margin (m)`. Invalid
values are reported and do not produce a hit. Select the Bat root or Body in
Scene view to see the geometry: cyan wire is the physical radius curve, green
translucent geometry is the allowed width (only when the linked Ball collider
is known through a contact component explicitly referencing the selected Bat),
yellow marks the sweet spot, and white marks range start and end. In Prefab
Mode, the green shape is omitted when no such Ball is linked.
The green 3D drawing visualizes the plane allowance; it does not change the
runtime PlaneY test. No physical Bat collider, Rigidbody, pickup, layer,
material, model Transform or model scale is changed by these settings.

`BatMotion` exposes `powerCurve` on the local Bat's UdonBehaviour in the Inspector. Its
horizontal axis is reference-point speed in m/s and its vertical axis is raw
power. Edit keys and tangents directly on the prefab or a prefab instance. The
initial curve passes through 0 at 2.5 m/s, 0.5 at 10 m/s, 0.75 at 20 m/s and
1 at 40 m/s. Speeds outside the key range use the endpoint values regardless
of the curve's wrap mode; output is clamped to 0–1. An explicitly empty curve
produces zero. An older instance with no saved curve builds the same default on
first use. Both contact and miss feedback use this curve.
An existing instance that overrides the whole Udon variable table may not
inherit the new prefab value; copy the curve from the prefab into that instance
to make the default visible and editable in its Inspector. A missing value
uses the runtime default, but a saved empty curve intentionally produces zero.

The curve does not itself change the Power Cap thresholds. In particular, the wrist
flick test still requires raw power of at least 0.55, so its speed threshold
depends on the configured curve. Final power remains the lesser of raw power
and the existing cap.

Local ability code can call `SetBattingPowerCurve(curve)`,
`SetBatGeometry(length, radiusCurve, sweetSpotNormalized, contactStartNormalized,
contactEndNormalized, contactMargin, minimumQuality)`, `SetBattingTiming(yawDegrees)`
and `SetBattingCapSetting(id, value)` on the local Bat Motion. Invalid geometry,
curve, timing or cap inputs return false and leave the previous setting intact.
The geometry API copies the supplied AnimationCurve. A changed length or sweet
spot clears contact and measured-speed history so samples from different swing
reference positions are not combined. `ResetBattingSettings()` restores the
Inspector settings captured before the first accepted change. Settings are local
and are not synchronized. Cap setting IDs are:

| ID | Field |
|---:|---|
| 0 | `invalidWindowSeconds` |
| 1–2 | `oneHandMovingDistance`, `oneHandStillDistance` |
| 3–4 | `wristStillDistance`, `wristRotationDegrees` |
| 5–7 | `pushDistance`, `pushMaximumRotation`, `handSpikeSpeed` |
| 8–9 | `wristMinimumPower`, `pushMinimumDirectionDot` |
| 10–13 | `oneHandPowerCap`, `wristPowerCap`, `pushPowerCap`, `spikePowerCap` |

For example:

```csharp
motion.SetBattingTiming(25f);
AnimationCurve torpedoRadius = AnimationCurve.Linear(0f, 0.008f, 1f, 0.02f);
torpedoRadius.AddKey(0.62f, 0.05f);
motion.SetBatGeometry(0.855f, torpedoRadius, 0.79532f, 0.11696f, 1f, 0f, 0.25f);
motion.ResetBattingSettings();
```

Prefab migration maps the legacy maximum contact position to `batLength`,
normalizes the saved minimum and sweet spot, and converts the legacy allowed
widths to physical curve radii by subtracting the actual scaled Ball SphereCollider
radius. It migrates the Bat prefab's authoring values and processes Prefab
variants and loaded scene instances through the existing T# authoring-data
upgrade path. The obsolete `powerReferenceLocalY` value is removed; swing speed
now follows the normalized sweet spot.

The scene-independent integration fixture creates and disposes a Unity preview
scene; it does not require the local development pitcher or Sandbox scene:

```powershell
isuzu-unity-cli call execute_code --file Tools/VVBC.Toolchain/Fixtures/ContactIntegration.cs.txt
isuzu-unity-cli call execute_code --file Tools/VVBC.Toolchain/Fixtures/PowerCurveIntegration.cs.txt
isuzu-unity-cli call execute_code --file Tools/VVBC.Toolchain/Fixtures/BatGeometryEditor.cs.txt
```

It exercises the C# implementation with synthetic histories. The contact
fixture also records Bat poses from a Rigidbody through grab, release, re-grab
and respawn transitions, with automatic and explicit centers of mass, and
requires the same sweet-spot PlaneX from Contact and Feedback. Run the adjacent
T# tests on the default Udon path as well; the fixture is not a substitute for
the generated UdonProgram or ClientSim checks.
The Editor fixture checks migration from legacy Udon variables, synchronization
to the new Udon variables, the initial curve for new authoring data, and Bat
root and Body selection for the Gizmo.

Bat poses are recorded after the held pose is applied, with an upper extrapolation
limit of 30 ms and a default of 25 ms. Grip/authority changes and unreasonable
pose differences reset the history. The held pose follows the GripA/B pickups,
which on some frames have not moved yet while hand tracking has; the frame
difference then reads a near-zero sweet-spot speed that becomes the raw Power of
a contact (device logs 2026-12-17: about 4% of swing frames, never two in a row).
A pose whose sweet spot moved at most 10% of the larger hand-tracking movement,
when that hand moved at least 1 cm, is left out of the history once, so the next
sample's difference spans both frames. It is still published to the swing
judgment with its own time (`swingTime`), as before. Ball position and Bat origin position use
Hermite reconstruction; candidate roots are considered in time order. At a
legal contact the Ball result and pre-impact values are copied and the flight
generation is consumed. If contact time is ahead of fixed physics time, only
the Rigidbody application waits. Staging a new ball discards a pending result.
If a segment exceeds the extrapolation limit, it is resumed when real samples
become available; scanning is split at both histories' sample boundaries.
Each segment uses four brackets and eight bisection steps. The latter is higher
than the specification's approximately four-step starting point so that the
frozen contact position stays close to the plane in the multi-root fixture.

Before the Ball first enters the contact zone, intervals whose Ball path provably
stays outside the zone are skipped (broad phase: the convex hull of each Hermite
segment, a speed limit for the extrapolated tail). Most of a pitch is far from
the zone, so a cheaper far phase runs first, once per pose, on the whole
unscanned range `[start, end]`. The Ball publishes `latestMotionPosition` and
`motionMaxSpeedSq`, the largest sample speed and sample-to-sample movement speed
since its history restarted. No point of the path in the range can be farther
from the latest sample than
`(1.1 * maxSpeed + 2 m/s) * (reach + 0.04 s) + 0.1 m`, where `reach` is the time
between the latest sample and the farthest end of the range; 0.04 s covers one
history step and its Hermite hull, and the factor and constants cover the
extrapolated tail. When the latest sample is outside the zone box by more than
that along one box axis, the range is skipped and Contact is left in the state
the broad phase would have produced (scanned-until time, last outside time and
the pending direction sample at `end`), without calling into the Ball or the
Bat. Otherwise the per-interval scan runs as before. Feedback applies the same
bound to its own zone-entry and miss scans.

The default hand window is 0.12 s. Provisional clear-case thresholds are 0.10 m
moving versus 0.015 m still for one-handed motion; 0.04 m translation and 25°
rotation at raw Power at least 0.55 for wrist flick; 0.12 m forward translation,
at most 10° hand and Bat rotation and direction dot products above 0.9 for push; and 25 m/s
for a hand tracking spike. Their caps are respectively 0.40, 0.30, 0.35 and
0.20. Missing tracking history does not impose a cap. These are adjustable
starting values, not validated anti-cheat thresholds.

## Bunt and Homing

Bunt and Homing are local batting assists evaluated inside the same contact
path as a normal swing. Neither adds a separate candidate search, quality
curve, ball-result model, synchronization or effect: the candidate time, zone
and timing gates, `ContactQualityAtLocalY`, `ContactPowerCap`,
`BallResultMath.Calculate()`, `ApplyContactResult` and the contact sound are
shared. The pure rules live in `BattingAssist`; their settings are on the
local Bat Motion, and `debugLogging` is on Bat Contact. The
[player perks](player-perks.md) set them on the player's own Bat (`PerkEffectsBehaviour`: off
without the Bunt or Homing perk); without a perk system the Inspector defaults below apply.

For each accepted candidate, Bat Contact:

1. finds the plane-crossing candidate and checks the zone and timing gates as before;
2. evaluates Bunt Pattern A and B (`isBunt = A || B`), only when `buntEnabled`;
3. for a normal swing, applies Homing to the plane coordinates;
4. checks the Bat length range and the width (widened for a Bunt) on those coordinates;
5. computes quality, raw Power and the existing cap as before;
6. for a Bunt, applies the Bunt Power cap and the pull rule;
7. calls the shared result calculation and hand-off.

The standard width is never tested before the Bunt and Homing decisions, so a
candidate either assist would accept is not discarded early.

**Pattern A (waiting bunt).** The sweet spot (`sweetSpotNormalized`, through the
Body axis and axial scale) was inside the contact zone just before the Ball
entered it, and raw Power (before any cap) at the candidate is below
`buntPatternARawPowerThreshold` (0.20). Bat Contact records the last scanned
time the Ball was outside the zone, including broad-phase skips. On the first
candidate of a pitch it bisects the Ball history (eight steps) between that time
and the candidate for the zone boundary, interpolates the Bat history at the
outside side of it and tests the sweet spot. Without an outside sample, or when
the Bat history does not cover that time, Pattern A fails for the pitch. The
state is cleared per pitch and on occupancy changes; a Bat history reset after
the Ball has entered invalidates it.

**Pattern B (bunt grip).** The pose is the two-hand free pose (not Lock Grip, not
one hand, hands at least `minimumTwoHandSeparation` apart) and the upper hand is
at or beyond `buntUpperGripThreshold` (0.65) of Bat length. Because that pose
aligns the Bat axis from the lower to the upper hand, the upper grip is
`lowerGrip.localPosition.y + handDistance / axialScale`. The hand distance of
each recorded contact pose (or -1 for other poses) is stored in the contact
history and interpolated at the candidate time; if either bracketing sample is
not a two-hand free pose the pattern fails. Speed is not limited. Grip and
authority changes already reset that history.

**Bunt contact.** Only the width test changes: the whole `ContactWidthAtLocalY`
result (radius, Ball radius and margin) is multiplied by
`buntContactWidthMultiplier` (1.5). The contact zone, the Bat length range and
quality are unchanged; `normalizedY` is taken against the widened width. Final
Power is `min(raw, existing cap, buntPowerCap)` with `buntPowerCap` 0.30. The
contact-point velocity `batCoreVelocity + Cross(batAngularVelocity, ballPosition
- batOrigin)` is projected on the batting direction; below `buntPullThreshold`
(-0.1 m/s) Power is zero and the contact still occurs. The shared result keeps
its 8 m/s minimum exit speed.

**Homing** applies only to a normal swing (never to a Bunt), to candidates that
already passed the zone and timing gates, whether or not they would have hit.
With rate `r` and the sweet spot plane X `sx`:
`x' = sx + (x - sx)(1 - r)`, `y' = y(1 - r)`; the normal coordinate and the
crossing time are unchanged, so early or late timing is not corrected. The
range, width, quality, `normalizedY`, spin and the contact position given to
`BallResultMath` use the corrected coordinates. A Ball short of the grip end
(physical `x < 0`) is no contact at any rate, for the plane crossing and the line
point alike: until 2026-12-28 Homing III reached 1.76 m behind the grip end, so a
Bat held still in the stance hit pitches it was pointing away from (#108). The tip
side and the width have no such limit, because right hits were up to 0.26 m past the
tip. The Ball and Bat are not moved,
and the hand-off, sound and `contactPosition` keep the physical Ball position.
With Homing disabled or at rate 0, the calculation is the previous one exactly.
Intended steps are 0, 0.40, 0.60 and 0.75 (Homing I–III; 0.25 / 0.50 / 0.75 until 2026-12-24); the default is off
at 0 (no perk), as is Bunt.

| Bat Motion field | Default |
|---|---|
| `buntEnabled` | false |
| `buntPatternARawPowerThreshold` | 0.20 |
| `buntUpperGripThreshold` | 0.65 |
| `buntContactWidthMultiplier` | 1.5 |
| `buntPowerCap` | 0.30 |
| `buntPullThreshold` | -0.1 m/s |
| `homingEnabled` | false |
| `homingRate` | 0 |

Local code can call `SetHoming(enabled, rate)` (rate 0–1, otherwise rejected)
and `SetBuntEnabled(enabled)` on the local Bat Motion; `ResetBattingSettings()`
restores both with the other batting settings. The Bunt numbers are plain
public fields. None of these values is synchronized; the batted result is.

After a contact, Bat Contact exposes `contactIsBunt`, `contactBuntPattern`
(1 A, 2 B, 3 both), `snapshotBuntEntryState` (`BattingAssist.Entry*`) and
`snapshotBuntEntryTime`, `snapshotUpperGripFraction`, `snapshotBuntPowerCap`,
`snapshotContactForwardSpeed`, `snapshotPulled`, `snapshotNormalWidth`,
`snapshotEffectiveWidth`, `snapshotHomingRate` and
`snapshotCorrectedPlaneX/Y`, next to the existing raw Power, cap, final Power,
quality and result. `snapshotPlaneX/Y` stay the physical coordinates;
`snapshotNormalizedX/Y` are those used for the result. Feedback adds the contact
type, Homing rate or Bunt cap and pull to the menu's Batting Info page. `debugLogging` logs
one line per confirmed contact and is off by default.

## Timing window (line evaluation)

**Status: implemented 2026-12-22** (T# tests and the Performance Budget; ClientSim and the device
check are pending). It extends the Timing Tolerance perk
([Player perks](player-perks.md#new-batting-perks-batting-normal-swing-only)); with a window of
0 (no perk) the contact decision and the result are the previous ones exactly.

The contact path above tests one instant per pitch: the time the Ball centre crosses the Bat
plane. A swing whose Bat sweeps through the Ball's path a few milliseconds early or late misses,
although at 120 km/h the Ball moves 33 cm in 10 ms. The timing window `T` (seconds) accepts the
Bat meeting any point of the line the Ball travels within `T` before or after that instant.

**Line point.** At a Bat time `t`, with the Ball position `B`, its velocity `v`, the Bat origin
`C` and the plane normal `n` of the existing `Evaluate(t)`:

```text
tau = -Dot(B - C, n) / Dot(v, n)        (seconds; > 0: the Ball has not arrived, the swing is early)
Q   = B + v * tau                       (the point of the Ball's path in the Bat plane)
```

`tau` is 0 at the existing plane crossing. The line is the tangent at `B`, not the curved path
(within 30 ms gravity moves the Ball about 4 mm off it). `Dot(v, n)` near zero gives no line
point.

**Line candidate.** A scan point (the interval start and the four bracket ends `ScanInterval`
already evaluates; no extra sample times, and an interval start that was the previous interval's
end is not tested twice) is a line candidate when all of these hold:

- `T > 0` and `0 < |tau| <= T`;
- the physical Ball and `Q` are inside the contact zone;
- the Bat yaw passes the normal swing's early / late gate at `t`;
- with `Q` in place of the Ball position, the shared plane tests pass: Homing on `Q`'s plane
  coordinates, the Bat length range, the width with the Contact Range offset;
- it is not a Bunt (with `buntEnabled`, a scan point the Bunt classification accepts is never a
  line candidate; a Bunt is decided at `tau = 0` only).

**Selection.** One contact per pitch, decided in this order:

1. The plane crossing (`tau = 0`) is a legal contact with the yaw within the standard
   `timingYawDegrees` (30 degrees): that contact, as before. Bunts are decided here too.
2. Otherwise the first line candidate in time whose yaw is within `timingSquareYawDegrees`
   (15 degrees) of perpendicular.
3. Otherwise the line candidate closest to perpendicular (smallest `|TimingSine|`).
4. A plane crossing that is legal only through the wider early / late gate of the perk (yaw
   beyond 30 degrees) is one more candidate of step 3, with its own yaw.

Line candidates before the plane crossing (the early side, `tau > 0`) are remembered, one at a
time (the first inside 15 degrees, else the squarest so far), until the crossing has been
evaluated. The decision is made at the first of: the crossing evaluated and step 1 failed while
a remembered candidate is inside 15 degrees; a later candidate inside 15 degrees; `tau < -T`;
the Ball leaving the zone or the opportunity ending otherwise. A Bat history reset, lost
occupancy or a staged Ball drops the remembered candidate.

**Result and hand-off.** The result is computed from the chosen candidate: its Bat origin,
velocities, axes and timing sine at `t`, the incoming velocity, and `Q` (Homing-corrected) as the
contact position; raw Power, the hand-history cap and quality are taken at `t`. No Power or speed
penalty depends on `tau`. As with Homing, the Ball and Bat are not moved: `ApplyContactResult`,
the sound, the haptics, `contactTime` and `contactPosition` use the physical Ball position and
the time of the scan point that decided the contact. The batted Ball therefore starts up to
`|v| * T` away from the Bat (about 1 m at 120 km/h with 30 ms, less than three frames of flight
at 90 fps). A remembered plane crossing (step 4) is the exception: it is handed its own crossing
time and position, where the Ball was on the Bat, as a crossing contact always was; it is only
confirmed later (when the window is over), so the Ball catches up from the crossing as it does
after any contact found a frame late. Synchronization is unchanged (the existing Hit).

A remembered candidate is confirmed from the histories: its time is evaluated again and the
result computed there, so nothing but its time and yaw is stored. If the Ball is caught or the
flight ends before the decision, the remembered candidate is dropped with the opportunity (a
crossing of step 4 included, which without a window would have been a contact at once).

| Bat Motion field | Default | |
|---|---|---|
| `timingWindowSeconds` | 0 | perk-managed (`SetTimingWindow`, 0 to 0.05 s, otherwise rejected; restored by `ResetBattingSettings`) |
| `timingSquareYawDegrees` | 15 | Inspector |

Bat Contact reads both as public fields. After a contact it exposes `snapshotTimingOffset`
(`tau` in seconds, 0 for a plane-crossing contact) next to `snapshotTimingSine`;
`snapshotPlaneX/Y` are `Q`'s coordinates; `snapshotBat*`, the axes and `snapshotIncomingVelocity`
are the candidate's (what the result used). `pitch.swing` adds `hit.tauMs`, the debug line `tau=`,
and the Batting Info page shows the offset after the timing yaw (`+8 ms early`, `-12 ms late`).

Code: the pure rules are in `BattingAssist` (`LineOffset`, `InsideWindow`, `ReplacesCandidate`,
`DecidesHeld`); `BatContactBehaviour` holds the scan hooks (`_LinePoint`, `_AfterCrossing`,
`_AdoptHeld`) and the shared `PrepareCandidate` / `CommitCandidate` both kinds of candidate use.

**Cost.** The batting frame must not get heavier:

- `tau` comes from values `Evaluate` already holds (`_planeValue`, `_ballVelocity`, `_normal`):
  no additional call into the Ball or the Bat.
- With `T = 0` the only added work is one test of a bool field (`_windowOn`) per scan point,
  written as plain nested `if`s (`a && b` on two bools cost one extern more per point).
- A scan point goes on to the yaw test (local, pure) and then to the plane tests (calls into Bat
  Motion) only while `|tau| <= T`, that is while the Ball is within `|v| * T` of the Bat plane:
  about `T / 5 ms` scan points per pitch on each side.
- The plane tests of a line candidate live in a small public method that holds no locals of the
  scan, and the remembered candidate is a set of fields
  ([T# performance](tsharp-performance.md)).

Measured 2026-12-22 (Tsukimi 0.10.2; before = `6d421d7`). `inspect` `cost: true`, Bat Contact:
103,212 instructions / 24,578 static externs before, 90,246 / 21,128 after (the candidate's
values moved from locals to fields, so the calls of the accept path save less). Performance
Budget, externs of one pose event:

| Scenario | Before | After, `T = 0` | After, window set |
|---|---:|---:|---:|
| Out of zone (far phase) | 514 | 522 (+1.6 %) | |
| In zone, no crossing | 8,526 | 8,624 (+1.1 %) | 9,614 (30 ms, no point in the window) |
| Crossing rejected by width | 19,144 | 17,106 (-10.6 %) | 24,209 (30 ms, every point tested and rejected) |
| Crossing rejected by timing | 16,734 | 15,788 (-5.7 %) | |
| Hit, 90 fps | 24,340 | 20,618 (-15.3 %) | 25,077 (10 ms, early line contact) / 21,134 (10 ms, late: decided at the first point past the window) |
| Hit, 30 fps | 31,046 | 27,384 (-11.8 %) | |
| Hit, 0.2 s backlog | 50,740 | 47,218 (-6.9 %) | |
| Rejected by width, 0.2 s backlog | 98,697 | 97,335 (-1.4 %) | |

Without a window the frames before the crossing cost about 100 externs more and the contact
frame about 3,700 fewer. With a window, the heaviest frame measured (an early line contact,
25,077) is 3 % above the former hit frame; a frame whose points are all inside the window and all missed by the Bat costs about
7,100 externs more than the same frame without a window.

**Basis (12-20 match logs, 10 clients).** Batter-side swing traces and the same client's Ball
flight, 222 real swings (120 contacts, 102 misses; bunts left out): 78 % of the misses had the
Bat on the Ball's path at some time of the swing; at the plane crossing the yaw was outside
30 degrees in 71 of them. The spray angle is about twice the yaw, so a yaw gate wider than
about 22 degrees adds fouls only; hence the selection by yaw rather than by `|tau|` or by
quality. Estimate with the rule above, every batter holding the stage (candidates at 5 ms scan
points; 15 degrees, 10, 20 and "always the squarest" gave the same counts):

| | Contact | Fair | Foul |
|---|---:|---:|---:|
| Before (actual) | 120 (54 %) | 110 (50 %) | 10 |
| Yaw 60 / 45 only (the former Timing Tolerance I) | 151 (68 %) | 116 (52 %) | 35 |
| 60 / 45 and 10 ms | 154 (69 %) | 122 (55 %) | 32 |
| 60 / 45 and 20 ms | 164 (74 %) | 133 (60 %) | 31 |
| 60 / 45 and 30 ms | 178 (80 %) | 148 (67 %) | 30 |

The added fair balls are weaker than today's (estimated median exit speed about 95 to 115 km/h
against 132), mostly 15 to 45 degrees off centre and more often to the late side, about half
grounders. Stronger values were considered acceptable; these are the first values to observe.
The same logs showed a contact half width of 11 to 13 cm (Ball radius plus margin about 9.4 cm,
against the 3.66 cm of the packaged Ball above); the source of the difference is not identified.

**Validation.** T# tests of the pure functions in `BattingAssist` (line offset, window, square
yaw, the selection order) and of the Bat Contact hooks (rejected line points, a remembered
candidate kept or replaced, the crossing hand-over, a line point with Homing); the Performance
Budget scenarios `contact_window_*` assert an early and a late line contact end to end through
`OnBatContactPose`. ClientSim and device checks are still to be done.

## Client validation and tuning

1. In ClientSim and in a VRChat test instance, spawn the local Bat and exercise
   one-hand, two-hand, grip swap and Lock Grip before testing contact. Confirm
   both Bat visual correction and released-Bat physics remain unchanged.
2. Run pitches through the zone at several frame rates and fixed time steps.
   Record contact time, sample extrapolation flags, plane coordinates, Power,
   exit velocity and spin. Check the strike phantom both before and after its
   result is established, and check that the next pitch clears old results.
3. Compare centered, edge, root and tip contacts, early/late timing and both
   batting sides. Check that the first legal contact is final and that the ball
   is not accelerated by a second physical collision.
4. Measure normal and clearly abnormal swings on different tracking systems;
   adjust the hand-history thresholds, speed discontinuity limits and caps only
   after examining false positives. Check tracking loss, grip changes and
   extrapolation boundaries for false contacts or speed spikes.
5. Inspect the transition from pitch to batted flight for visible jumps and
   test ground/wall contact close to the hit. Repeat with multiple clients to
   characterize the existing Bat sync and visual correction and the Ball's
   snapshot ownership transitions.

## Confirmed contact effects

After the Ball accepts a computed result, Contact plays the local Bat's contact
sound and VR haptics using the held-hand snapshot. It passes the local batter ID
and `Clamp01(snapshot.power * snapshot.quality)` with the result to Ball before
ownership can change. The optional feedback listener only consumes practice
measurements and visuals; it is not required for the effects or synchronization.
