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
`BallResultMath` use the corrected coordinates. The Ball and Bat are not moved,
and the hand-off, sound and `contactPosition` keep the physical Ball position.
With Homing disabled or at rate 0, the calculation is the previous one exactly.
Intended steps are 0, 0.25, 0.50 and 0.75 (Homing I–III); the default is off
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
