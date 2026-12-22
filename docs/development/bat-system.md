# Bat system design

This document records the initial Bat baseline implemented in
`Packages/org.vvbc.core/Runtime/Gameplay/Bat` and the packaged prefabs. The T# source,
Prefab and Inspector values are authoritative. Desktop testing with two clients
has found no major functional problem; this is not a claim of complete VR or
physics validation. Scene instances may override prefab settings.

## Composition and responsibilities

Each player gets a Bat under their `VVBCPlayerObjectTemplate`. The owner alone
can spawn, pick up and drive it; other players see its synchronized Body, or,
while it is held, its Visual on the owner's hand bones from the synchronized
hand-relative grip pose. The Bat represents a held or released object and owns
the local player's batting parameters; HomePlate's Contact evaluates geometry
and applies the ball result.

| Code | Responsibility |
|---|---|
| `BatBehaviour` | Manual Sync state and authorized transitions, input, spawn and automatic stow, physics and presentation changes, pickup reconciliation, Motion lifecycle, the hand-relative grip pose and the relayed impact-sound event. |
| `BatGripBehaviour` | One relay per Pickup: resolves the holding hand and forwards Pickup/Drop to Bat. |
| `BatMotionBehaviour` | Active `PostLateUpdate` work, Bat batting settings and active contact-listener history: local Body pose and release velocity, available proxy following, owner capture of the hand-relative grip pose, observer Visual from hand bones and release interpolation. |
| `BatBodyOwnershipBehaviour` | Relays Body ownership changes to Bat; Body's callback is separate from Bat's. |
| `BatSpawnSwitchBehaviour` | On interaction, resolve exactly one locally owned Bat among local PlayerObjects and request Respawn. |
| `BatGripLogic`, `BatGripConstants` | Pure grip transitions and stable integer identifiers. |
| `BatPoseSolver`, `BatKinematics`, `BatVisualCorrection` | Pose/offset and hand-relative math, driven-pose velocity, and rotation-angle calculation. |

Five corresponding Tsukimi Program Assets live in
`Packages/org.vvbc.core/Runtime/TsukimiProgramAssets/`; Grip uses the same
program for both relays. Source is compiled directly by Tsukimi, with no T# to
UdonSharp export. See [toolchain](tsharp-toolchain.md).

```text
VVBCPlayerObjectTemplate (VRCPlayerObject)
└── Bat (BatBehaviour, Manual Sync)
    ├── Body (Rigidbody, CapsuleCollider, VRCObjectSync, BatBodyOwnershipBehaviour)
    │   ├── Visual
    │   │   └── BatModel (nested assets-package model)
    │   ├── LowerGrip
    │   └── UpperGrip
    ├── GripA (Rigidbody, SphereCollider, renderer, VRCPickup, BatGripBehaviour)
    │   └── ExactGrip
    ├── GripB (Rigidbody, SphereCollider, renderer, VRCPickup, BatGripBehaviour)
    │   └── ExactGrip
    └── Motion (BatMotionBehaviour; initially inactive)
```

`BatSpawnSwitch` is a separate interactable prefab with collider, renderer and
`BatSpawnSwitchBehaviour`. The packaged switch has no `spawnTransform` assigned:
it uses its own position plus 0.2 m up and `Bat.DefaultSpawnRotation()`; an
assigned transform supplies both position and rotation. It ignores zero or
multiple locally owned Bat candidates. Respawn requires all references, local
ownership of both Bat and Body, idle state and neither Pickup held. It zeroes
dynamic velocity, makes Body kinematic without gravity, teleports it, flags an
ObjectSync discontinuity, enables spawned presentation and places proxies at
their anchors. Repeated respawn does not resend an unchanged spawn flag.

### Automatic stow

A spawned Bat is stowed by its owner when it was never held for
`unheldStowSeconds` (30 s) after Respawn, or `releasedStowSeconds` (10 s) after
the last grip was released. Motion or rest does not matter; any held state
(one hand, two hands, Locked) cancels the reservation, and changing hands,
Lock/Unlock or promotion never starts it. Only the transition to Idle does, and
Respawn always starts a fresh 30 s reservation.

The timer is owner-local, without Update polling: Respawn and the last release
each record a deadline and schedule `_StowTimerElapsed` with
`SendCustomEventDelayedSeconds`. The deadline identifies the newest
reservation, so an older event that fires earlier finds the deadline ahead and
does nothing. When the event fires the owner re-checks: reservation present,
spawned, Idle, deadline reached, Bat and Body owned by the local player, and
neither Pickup held. A refused stow keeps its reservation and the existing
60-frame pickup-recovery tick retries it. Stowing clears Body velocity, makes
Body and ObjectSync kinematic without gravity, sets `isSpawned = false` and
requests serialization; the existing spawn presentation then disables the model
renderers, the Body collider and both Pickups (guide, collider, `pickupable`),
and Motion stops. Observers apply the same presentation from the synchronized
`isSpawned`. GameObjects are never destroyed or deactivated; Respawn works as
before.

Body starts at Bat's local origin and identity rotation. Visual also starts at
Body's local origin/identity; LowerGrip and UpperGrip are separate Body children
at local `(0, 0.1, 0)` and `(0, 0.2, 0)` respectively. GripA and GripB are Bat
siblings, initially at those same positions; their physical proxy roles can swap.
Each ExactGrip has local rotation -90 degrees about X. The Body capsule is along
local Y, radius 0.035 m, height 0.85 m, center `(0, 0.43, 0)`; Body mass is
1 kg, initially kinematic, gravity off and capsule disabled. The model's nested
collider is disabled. The visual model requires the assets-package Bat model.
Body carries physical and synchronized position; Visual is its independently
correctable render child. Grip anchors remain on Body, outside Visual.

See [PlayerObject validation](bat-player-object.md) for the scene descriptor
Network ID requirement, including initially inactive Motion.

## Grip, input and recovery

The synced state uses `GripIdle = 0`, `GripLowerHeld = 1`,
`GripTwoHandHeld = 2`, `GripLocked = 3`; hands are `None = 0`, `Left = 1`,
`Right = 2`. GripA/B identify physical pickups; Lower/Upper describe their
current roles. Initially A is Lower and B Upper. The Lower proxy is available
when spawned and authorized; Upper is available only while a grip is held.
Other players cannot pick up this Bat. Visible proxy guides and colliders follow
the same availability.

| Event | Result |
|---|---|
| Lower picked up from idle | LowerHeld with the holding hand; Body becomes held. Locked instead when a saved lock resumes (see [Saved lock](#saved-lock)). |
| Other hand picks up Upper | TwoHandHeld in FreeGrip; the same hand cannot fill both roles. |
| Held hand presses Use | FreeGrip changes to Locked only if the local lock offset can be captured. Locked changes to LowerHeld or TwoHandHeld according to current pickups. |
| Upper drops | Lower remains; FreeGrip becomes LowerHeld, or Locked remains Locked. |
| Lower drops while Upper remains | Upper is promoted to Lower and proxy roles swap; state becomes LowerHeld, including from Locked. The old lock offset is discarded and ObjectSync discontinuity is flagged. |
| Last grip drops | Idle; Body becomes dynamic with gravity and receives the tracked release velocities. |

`InputUse` is the only Use source for desktop and VR, not the Pickup Use
callbacks. Before each UseDown Bat refreshes both actual pickups, then accepts a
held hand's first down until that hand's up/drop. Desktop Pickup Use callbacks
depend on Auto Hold, which is why they are not a second input source. Both modes
use the same state machine; desktop does not establish VR two-hand tracking
behavior. The relevant device input mapping is supplied by VRChat.

Grip relays attempt hand resolution immediately, then retry after 1 frame for
the first three retries and 10 frames for the remaining retries, up to eight
total attempts. Drop cancels pending resolution and reports the drop directly,
even if the SDK still says the pickup is held. Recently dropped proxies are
masked from SDK reconciliation until events have been quiet for two frames;
another Pickup clears its mask. Bat also reconciles on ownership changes and
UseDown. As missed-event recovery, a spawned, locally authorized Bat schedules
reconciliation every 60 frames, skipping the event-settlement window. These are
recovery paths, not a guarantee of every possible SDK event ordering.

## Motion and physics

In `PostLateUpdate`, a locally held Bat follows the actual Lower proxy. For one
hand, `BatPoseSolver.Lower` aligns Body's LowerGrip anchor pose to the proxy.
For two-hand FreeGrip, Body local +Y points from Lower to Upper, preserving a
roll basis derived from Lower rotation; Body position places LowerGrip at Lower.
If the proxy separation is below 0.04 m or Upper is unavailable, the local
solver falls back to the one-hand pose. Lock captures Body position and rotation
relative to the Lower proxy, and applies that offset to Lower each frame; Upper
does not drive the locked pose. Unlock, promotion, stopping Motion and authority
recovery follow the code's offset reset/recapture paths.

### Saved lock

The owner keeps the last lock it chose in PlayerData, so a Bat that was put
down while Locked is picked up again in that same lock. Both proxies have the
same ExactGrip and VRCPickup orientation Grip, so the Lower-proxy offset is
hand-relative and independent of which proxy is Lower or where it was grabbed;
it holds both the angle and the grip position along the Bat.

| Key | Value |
|---|---|
| `vvbc.bat.lock.left.position` / `.rotation` | Lock offset captured with the left hand as Lower. |
| `vvbc.bat.lock.right.position` / `.rotation` | Lock offset captured with the right hand as Lower. |
| `vvbc.bat.lock.resume` | Whether the next pickup from Idle resumes the lock. |

- **Save.** A successful Use lock (`CaptureLock`) writes the offset under the
  Lower hand and sets `resume` true. A Use unlock sets `resume` false. Releasing
  the last grip while Locked keeps `resume` true. Promotion of the Upper grip,
  authority-recovery recapture and a resumed lock write nothing.
- **Resume.** When the Lower proxy is picked up from Idle, `resume` is true and
  the offset for the holding hand is present and valid, the state becomes Locked
  with that offset, and ObjectSync discontinuity is flagged for the jump to the
  locked pose. Otherwise the pickup becomes LowerHeld as before. Valid means
  finite values, a unit rotation and an offset position within 1 m.
- **Unchanged.** All other transitions keep their rules: Use from a resumed
  lock unlocks, an Upper drop keeps Locked, and promotion becomes LowerHeld
  and discards the offset. Observers see the resumed lock through the existing
  hand-relative grip pose; nothing new is synchronized.
- **Timing.** PlayerData is read at `OnPlayerRestored` and written only after
  it. A lock chosen before then is kept for the session until the stored
  values replace it.
- There is no reset item; a new lock overwrites the hand's offset. VR and
  desktop share the per-hand offsets.

The local owner runs Motion even while spawned and idle so the available Lower
proxy follows a Body that can move under physics. While held, Motion also keeps
an unheld Upper proxy on its anchor. Remote Motion runs while held and, if needed,
until visual return interpolation finishes; the stop callback is delayed one
frame. Unspawned, unauthorized or mismatched ownership makes Motion inactive.

On first hold, ObjectSync and Rigidbody are made kinematic and gravity disabled;
Body velocity is cleared. On last release they become dynamic with gravity.
The Body collider is enabled only when spawned and idle, so it is disabled
while held. Release linear and angular velocity are the latest differences of
successive locally driven Body poses over `Time.deltaTime` (angular velocity in
rad/s, using the shortest signed angle); tracking is reset on first hold and
promotion. Spawn/respawn is a separate kinematic, gravity-off placement; it does
not immediately make the newly spawned idle Body dynamic. Exact release physics
and interaction with other objects still require real-client validation.

### Bat geometry and swing reference

`BatMotionBehaviour` owns the batting shape in Body local coordinates: local +Y
runs from the root at 0 to the tip at `batLength`. The packaged length is
0.855 m. `radiusCurve` maps normalized position `localY / batLength` to the
physical Bat radius in metres; it may grow and then narrow. The default curve
holds 0.0084 m through `0.100 / 0.855` and increases linearly to 0.0334 m at
the tip. The contact range starts at 11.7% and ends at 100%; the default sweet
spot is 79.5%. These values affect only sampled batting geometry and do not
change the model, Rigidbody, or physical Collider transforms.

Contact adds the scaled radius of the Ball's assigned SphereCollider and the
nonnegative `contactMargin` to the evaluated Bat radius. Ball radius is not
stored on the Bat. `minimumQuality` still defines the linear falloff from 1.0
at the sweet spot to the minimum at either contact-range end; the Radius Curve
does not affect quality. Swing reference velocity is measured at the sweet
spot. Changing `batLength` or `sweetSpotNormalized` through the runtime API
clears contact and measured-speed history before recording at the new point.
The local contact plane remains based on the sampled Body origin and rotation,
independent of Rigidbody center of mass and the observer's Visual correction.

The packaged Bat previously saved its sweet spot at 0.72 m. Its migration keeps
that saved value as 84.2% of 0.855 m; newly authored settings use the 0.68 m
default. See [bat contact](bat-contact.md) for the conversion details and
Inspector workflow.

## Synchronization and authority

`BatBehaviour` uses Manual Sync for `isSpawned`, `gripState`, `lowerHand`,
`upperHand`, `stateRevision` and the hand-relative grip pose
(`gripPoseRevision`, `gripLowerOffsetPosition`, `gripLowerOffsetRotation`,
`gripUpperOffsetPosition`). Changed grip states increment revision and
request serialization; unchanged states do not. Spawn and stow request
serialization only when `isSpawned` changes. Proxy assignments, input, lock
offsets, samples and visual transitions are local, not synchronized.
`VRCObjectSync` separately transports Body state. Local Motion drives Body;
observer Motion changes Visual only. While the Bat is held, Visual follows the
owner's observed hand bones with the synchronized hand-relative pose; while it
is not held, Visual is the ObjectSync Body. The two paths never carry the same
pose every frame: ObjectSync carries Body, Manual Sync carries the hand-relative
pose only when it changes.

The SDK PlayerObject ownership guarantee covers objects with synced
UdonBehaviours. Body instead combines VRCObjectSync with a no-sync relay: the
documentation does not explicitly establish the same guarantee for that
combination. Bat checks both owners and requires the local player to own both,
and ObjectSync to be on Body, before changing state or driving physics. A Bat /
Body owner mismatch logs an error, disables pickup and Body control and stops
Motion; ownership callbacks cause re-evaluation and pickup reconciliation on
recovery. There is no automatic ownership transfer in this implementation.
Real-client forced drops and ownership ordering remain to be verified.

## Remote grip pose

The owner computes the grip pose relative to its own avatar's hand bones
(`GetBonePosition` / `GetBoneRotation` of `LeftHand` / `RightHand`) and
synchronizes it; observers apply it to the bones they observe. Nothing is
estimated or calibrated on the observer.

| Grip state | Synchronized (owner) | Observer Visual |
|---|---|---|
| LowerHeld | Body relative to the lower hand bone | lower bone × offset |
| Locked | Body relative to the lower hand bone (an Upper hand is ignored) | lower bone × offset |
| TwoHandHeld (FreeGrip) | Lower Pickup pose relative to the lower bone; Upper Pickup position relative to the upper bone | both Pickups rebuilt on the observed bones, then the owner's two-hand geometry (`BatPoseSolver.TwoHand`), with the one-hand fallback below 0.04 m |
| Idle | — | ObjectSync Body |

For a hand bone `h` and a pose `p`, `relativePosition = Inverse(h.rotation) *
(p.position - h.position)` and `relativeRotation = Inverse(h.rotation) *
p.rotation`; the observer applies `h.position + h.rotation * relativePosition`
and `h.rotation * relativeRotation` (`BatPoseSolver.CaptureLock` /
`ApplyLock`, `ToHandLocal` / `FromHandLocal`). All values are world poses, so
parent transforms and scale are already included. The owner's own Body pose,
batting history and release velocity are unchanged.

**When the owner captures.** Motion captures after `SolveOwnerPose` in the
same `PostLateUpdate`, so the pose is that of the frame's solved Bat. A
capture is requested when local holding starts, on every grip-state revision
(one/two hands, FreeGrip/Lock, promotion of the Upper grip, swapping hands),
when the Lower/Upper proxy roles change and when the owner's own avatar
changes. The existing 60-frame pickup-recovery tick also asks Motion to compare
the current hand-relative pose with the last one sent; it is sent again only
when it moved more than `gripPoseResyncDistance` (0.03 m) or turned more than
`gripPoseResyncAngle` (10°), which covers a Pickup offset changed without a grip
event (desktop, IK). A capture that fails because the bones are not available
yet is retried by that tick. Swings themselves are never streamed.

**Ordering.** A grip change serializes the new `stateRevision` immediately;
the pose for it is stored with `gripPoseRevision = stateRevision` in the same
or a later frame. Observers use the pose only while `gripPoseRevision ==
stateRevision`, so a pose captured for an earlier state is never applied to a
later one; until the matching pose arrives they show the ObjectSync Body.

**Fallback.** The observer shows the ObjectSync Body when the owner is not
valid (left), when the pose revision does not match, when the synchronized pose
has non-finite values or a non-unit rotation, or when a needed hand bone is
missing, zero, non-finite or has an invalid rotation (avatar loading, a
non-humanoid avatar). Differences between the owner's and the observer's view
of a Fallback avatar's bones are accepted and not corrected.

**Display switching.** Starting to hold switches straight to the hand bones,
without interpolation. Releasing the last grip returns Visual from its current
pose to the ObjectSync Body over `visualTransitionDuration` (0.15 s, Lerp /
Slerp toward the moving Body); Motion then stops one frame later. A regrip
during that return cancels it and follows the hand bones again; a stow,
ownership change or owner mismatch stops Motion and puts Visual back on Body
at once. Tracking data is observer-specific and never modifies Body or
ObjectSync.

The earlier observer-side calibration (hand/Body stillness detection, speed
sample windows, stable-duration capture, uncalibrated position correction and
speed-based transition cancellation) and its Inspector settings were removed.

### Current parameters

These are the source defaults used by the packaged prefab; the prefab also
explicitly serializes `minimumTwoHandSeparation = 0.04`.

| Parameter | Value |
|---|---:|
| Minimum two-hand separation | 0.04 m |
| Visual return duration (`visualTransitionDuration`) | 0.15 s |
| Grip pose resend distance / angle | 0.03 m / 10 degrees |
| Unheld stow / released stow (`BatBehaviour`) | 30 s / 10 s |

## Validation limits and subsystem boundary

The reported Desktop two-client exercise is a user-provided result; it does not
cover comprehensive VR hardware testing. Real-client release dynamics, forced
drops, multiple-client ownership ordering, tracking loss, avatar variation and
the hand-relative grip pose on real clients need further validation; do not
infer their success from static compilation or simulated tests.

The optional local Ball integration records a separate driven-pose history
after the held Bat pose update. Contact uses that physical Body history rather
than the observer Visual or the Rigidbody's held velocity. Its setup, limits and
validation steps are in [bat contact](bat-contact.md).

## Bat sounds and haptics

The Body's existing `FeedbackImpactAudioBehaviour` owns drop audio, contact
audio and local haptics. The contact and drop clips, volume and pitch ranges and
the drop speed range come from the scene's [common config](config-system.md)
(`bat.contact`, `bat.drop`); the haptic settings stay on the Behaviour. `Contact Audio` is a direct child of the Bat root
(not Body), so it does not follow the swing; it is moved once to the contact
position when a hit is played and is never moved during playback. It is a
separate spatial AudioSource from `Body/Drop Audio`, so the two effects do not
interrupt each other. Remote hits use the synchronized player's Bat and do not vibrate the
observer.

The contact clip depends on the contact: a Bunt plays `batBuntContactClip`, any other hit
whose batted ball leaves at or above `batCriticalContactSpeedKmh` (150 km/h) plays
`batCriticalContactClip`, and the rest play `batContactClip` (also the fallback for an empty special
clip). Volume follows the strength as before; the special clips play at their own pitch. Remote
clients take the speed from the Hit snapshot's launch velocity, and the Bunt from the Hit strength
float, which carries a Bunt as `-1 - strength` (no extra synced field). The automatic knock is
never a Bunt and uses its shot speed. The package default config uses the provisional sounds in
`org.vvbc.assets` `Runtime/Sounds/`. See
[batting feedback](batting-feedback.md) and the
[Ball network prototype](ball-network-prototype.md).

**Drop and collision sound.** Only the Body owner detects Body collisions
(`OnCollisionEnter` with the existing layer mask, speed threshold and volume
mapping, and a `cooldown` of 0.2 s). The owner plays the sound at once at the
first contact point, then calls `BatBehaviour.SendImpact(position, volume)`,
which sends the parameterized network event `ReceiveImpact(Vector3, float)` to
`Others` (the owner never hears it twice). Each observer checks that the
sender owns the Bat, that the Bat is spawned and that the values are finite,
then plays the same clip, pitch and spatial settings at that position with
that volume through `PlayRemoteImpact` on the Body's audio Behaviour
(`vvbcBatContactEffects`). Observers never detect Bat collisions themselves.
A stowed Bat has no Body collider and neither sends nor plays. Network events
are not replayed to late joiners. `maxEventsPerSecond` is 10, above the
cooldown's 5 per second. The contact (hit) sound is a separate path and is
unchanged.
