# Fielding system design

This document defines the glove, calibration, catch, hand transfer and throw
subsystem. T# source in `Packages/org.vvbc.core/Runtime/Gameplay/Ball` and
`Runtime/Gameplay/Ball/Fielding` is authoritative; this file records the responsibilities,
state, synchronization and validation limits that the code must keep.

## Goals and constraints

- Local fielding actions (catch, transfer to the throwing hand, release) take
  effect immediately on the acting client. Ownership is requested in parallel
  and never gates the local action.
- The world keeps one shared Ball with Manual sync. No VRCObjectSync, no
  per-frame Transform stream, no Ball per player.
- Bone following, aim markers and ball presentation while held are local
  visuals derived from synced settings and observed bones.
- Continuous Udon work exists only where the experience needs it and is gated
  by state (see [Performance](#performance)).
- No new layer and no Collision Matrix change. The SDK Pickup layer is reused
  for pickups; the catch trigger uses Default.

## Module layout

Tsukimi compiles a Behaviour together with the sources in its own folder and
the folders below it. Ball must call the glove and the aim helper directly, so
the fielding Behaviours live in a subfolder of `Ball`:

| Code | Responsibility |
|---|---|
| `Ball/BallBehaviour.Fielding.cs` | Possession state (Free / GloveHeld / HandHeld), local catch, pickup and release handling, applying accepted possession and throw snapshots. |
| `Ball/BallBehaviour.Network.cs` | Snapshot publication and acceptance, extended with possession, publisher identity, per-publisher candidates, settling a contest and conflict recovery. |
| `Ball/BallBehaviour.Flight.cs` | Existing flight; calls the catch check from the existing `FixedUpdate`. |
| `Ball/BattingPitcherBehaviour.cs` | Waits for the ball to be released before staging. |
| `Ball/BallBehaviour.CatchEffects.cs` | Local-only flight origin, catch-effect decision (local and remote) and duplicate suppression. |
| `Fielding/GloveBehaviour` | Per-player glove: synced fitting, bone following, calibration, PlayerData persistence, open/closed state, catch volume, presentation of a ball held by its owner. `GloveBehaviour.CatchEffects.cs`: catch sound and haptics. |
| `Fielding/GloveLockerBehaviour` | The VVBC Main Menu's glove switch (header) and fitting (Glove page): drives the local player's glove. |
| `Fielding/ThrowAimBehaviour` | Local-only throw targets (variable count, distance culling), player targets (glove-hand Grip), aim markers, release-hand sampling and release computation. |
| `Fielding/CatcherSourceBehaviour` | Abstract source of the defense's catcher, the only roster answer player targets use. |
| `CatcherAdapterBehaviour` (Runtime root) | Implements it from MatchController and RosterManager (`Match/` is not visible from `Ball/Fielding`); on `MatchManager/CatcherAdapter`. |
| `Fielding/FieldingMath` | Pure math: swept catch test, offsets, aim elevation, arm-speed curve, throw-flight prediction and launch-elevation solver, control error. |

## Prefabs

```text
VVBCPlayerObjectTemplate (VRCPlayerObject)
├── Bat …                                  (unchanged)
└── Glove (GloveBehaviour, Manual Sync)    root is never moved
    ├── Mount                              written in PostLateUpdate: hand bone x fitting
    │   ├── GloveVisual (Animator, placeholder mesh; the glove worn on the left hand)
    │   ├── (optional) a right-hand visual (the glove worn on the right hand)
    │   ├── BallSocket
    │   └── TagSensor (no collider; tag region, see player-event-collector.md)
    ├── CatchTrigger                       written in PostLateUpdate on the owner: base on the glove-hand
    │   │                                  controller, axis along Mount's local X
    │   │                                  (CapsuleCollider trigger along local Z, kinematic Rigidbody; Default layer)
    │   └── CatchVolume (debug capsule mesh, no collider, inactive)
    ├── CatchAudio1, CatchAudio2           3D AudioSources, moved only when a catch sound starts
    └── CalibrationHandle (VRCPickup, kinematic Rigidbody, collider; Pickup layer, inactive)

ThrowAim (scene, local only; root active and named ThrowAim)
├── Targets/FirstBase, SecondBase, ThirdBase, HomePlate   (TargetBehaviour each, placed by the
│                                                          world author; relay targets go here)
└── Tracker (ThrowAimBehaviour, inactive until local HandHeld)
    ├── Marker1B, Marker2B, Marker3B, MarkerHome          (Marker Roots, one per target)
    │   ├── Reticle (Quad MeshFilter + MeshRenderer, MT_ThrowAimReticle)
    │   └── Label (TextMeshPro, 3D)
    ├── PlayerMarker (inactive template of the player-target Marker Root, same children;
    │                 copied locally as PlayerMarker1, 2, … when needed, see Player targets)
    └── Feedback (debug, see Release feedback)
        ├── AimPoint, LaunchDirection, SelectedHighlight  (inactive until shown)
        └── Label (world-space Canvas + UI Text, inactive until shown)

VVBCMainMenu (scene)
├── Menu/Logic/GloveLocker (GloveLockerBehaviour; draws the Fielding page's Glove section)
└── Menu/Logic/VVBCFieldingSettings (FieldingPlayerSettingsBehaviour; see Player settings)
```

`Mount` exists so that bone following and the calibration Pickup never write
the same Transform: the glove writes `Mount`; VRCPickup writes
`CalibrationHandle` only while it is held. While held, the glove copies the
handle pose to `Mount` and derives the fitting from it; while not held, it
places the handle on `Mount`.

The placeholder visual is a primitive and a two-state Animator controller
(`Runtime/Animations/GloveAnimator.controller`) with a `Closed` bool. A real
glove model replaces `GloveVisual` children; the controller only needs the same
parameter.

**Left and right gloves.** `visual` is the glove worn on the left hand (a right-handed thrower's).
`rightHandVisual`, optional, is the glove worn on the right hand (a left-handed thrower's): a
separate model, the mirror image of the left one, with its own pose under `Mount`. Every client
shows the one for the hand the glove is on (`throwHand`, synced; while calibrating the draft hand)
and hides the other; without a right-hand visual `visual` is shown on both hands. Nothing else
depends on the hand's visual: the catch capsule, `BallSocket` and `TagSensor` are unchanged. The
development template places `Assets/VVBCPrivate/Development/Models/Glove.fbx` as `visual` and its mirrored
mesh (`Assets/VVBCPrivate/Development/Models/Glove_RightHand.asset`, private like the FBX: a copy of its mesh
with X negated, normals and tangents mirrored and the triangles reversed) as `rightHandVisual`, posed as the mirror image of the left one through
the plane of the hand bone's X (fingers) and Z (thumb) axes, which are the same on both hands
([hand tracking axes](manual-pitching.md)).

A replacement model is oriented so that its fingertips point along `Mount`'s local
+X, which is the catch capsule's axis. `CatchTrigger` is not under `Mount`: its base follows the
glove-hand controller and only its direction follows `Mount`, so neither the glove scale nor the
calibration offset changes the catch volume's size or base (see [Catch detection](#catch-detection)). The `Glove` root must stay unscaled. The Catch Radius
[perk](player-perks.md) sets `SetCatchRadiusMultiplier(m)`: the capsule's radius and height both
become the authored values times `m` (local, owner only, not synced); the base stays on the
controller.

## Scene setup

1. Use the updated `VVBCPlayerObjectTemplate` (it now contains `Glove`). In
   every scene, check that the scene descriptor's Network ID collection includes
   the `Glove` object, as for the Bat (see [PlayerObject validation](bat-player-object.md));
   add the missing entry without regenerating existing IDs.
2. Place `Runtime/Prefabs/ThrowAim.prefab` with its root on the rear tip of
   home plate (+Z toward the pitcher, like HomePlate). Move `Targets/*` (each a
   TargetBehaviour) to the receiving point of each base (prefab default: 27.43 m base paths, every
   target 0.66 m above the ground; `Ballpark` raises all four to 1.5 m). Relay targets are added as described in
   [Throw targets](#throw-targets). The Ball finds it by itself: with `throwAim` left
   empty, it looks up the active scene object named `ThrowAim` with
   `GameObject.Find` and takes the `ThrowAimBehaviour` below it, including the
   inactive `Tracker` (`GetComponentInChildren(true)`). Udon has no
   `FindObjectsOfType` or scene root listing, so the root must stay active and
   keep its name, and only one instance is supported. The search runs at
   `Start` and again when the ball is taken into the hand, at most three times
   in all; a found reference is kept. An assigned `throwAim` always wins and is
   never searched for. Without one, throws go straight ahead at the fallback speed.
3. Place the VVBC Main Menu and connect it (see [menu](menu.md)); its header and its Glove page
   drives the local player's glove. The world `GloveLocker.prefab` was deleted.
4. `Ball.prefab` binds its own `pickup`; scene instances saved before this field
   existed resolve the Ball's own VRCPickup at Start.
5. Do not add VRCObjectSync to the Ball and do not change the Collision Matrix.

## Glove

Glove types (models by id, a catcher's mitt with a pocket sphere), skins and the display settings are
in [glove variants](glove-variants.md); the fitting below is the base glove's (type 0).

### Synced fitting (Manual, PlayerObject owner)

| Field | Meaning |
|---|---|
| `equipped` | The glove is worn. Unequipped gloves are hidden and do no per-frame work. |
| `throwHand` | 1 Left, 2 Right. The glove is worn on the other hand. |
| `offsetPosition`, `offsetRotation` | Glove pose relative to the glove-hand bone. |
| `gloveScale` | Uniform scale of `Mount`. |

The owner serializes only when the player equips/unequips, confirms a
calibration or a restore from PlayerData changes the values. Remote clients
rebuild the pose from the owner's observed bone and these fields every frame.

`equipped` is not in the original request; it exists because an always-worn
glove would catch pitches in the batter's hands and make the batting gimmick
unusable. It defaults to false and is not persisted. On the owner's client a worn glove also
switches Locomotion to its fielder profile ([Locomotion: Profiles](locomotion.md#profiles)).

### Bone following

Remote clients bind the holder's glove on the frame after a possession arrives
(and retry for a late-joining holder), and an ownership change that may mean
the holder left is checked one frame later, after the player list settles.

`PostLateUpdate` returns immediately unless the glove is equipped, calibrating
or presenting a held ball. Otherwise it reads the glove-hand bone. A zero,
non-finite or non-normalized bone pose is invalid: `Mount` keeps its last
value. On the owner's client, while worn or calibrating, it also reads the
glove-hand controller's tracking data and places the catch volume; an invalid
tracking pose leaves the published catch volume at its last values and disables
catching for that frame. No automatic per-avatar correction is done.

### Calibration

1. The menu's Adjust button starts calibration (and equips the glove); the adjust panel opens.
2. Bone following continues. The handle becomes pickupable.
3. A VR pickup by the glove hand is dropped immediately. Desktop has no hand
   restriction.
4. While held, `Mount` = handle pose and the draft offset is continuously
   `inverse(bone) * handle`. Moving the glove hand does not move the held glove.
5. On release, `Mount` returns to bone following with the last draft offset.
6. Save validates and commits; Cancel restores the committed fitting. The menu also saves by
   itself ([menu](menu.md#pages), Glove): when the page hides, and after a quiet wait with the
   glove released, only a valid change (`DraftChanged`, `DraftValid`) with the handle not held.
   Every path calls `_ConfirmCalibration`, which leaves calibration, so one adjustment is saved
   at most once.

Limits (Inspector): maximum offset distance 0.30 m, scale 0.8–1.2 in steps of
0.05. Save is refused while the draft is outside the limits. Changing the
throwing hand during calibration resets the draft offset to the defaults,
because left and right bone frames are not mirror images in general.

### Persistence

PlayerData keys `vvbc.glove.throwHand`, `vvbc.glove.position`,
`vvbc.glove.rotation`, `vvbc.glove.scale` are written on Save and read in
`OnPlayerRestored` for the local player. Invalid stored values are ignored. No
version field is stored. Remote clients never read PlayerData for the glove;
they use the synced fitting.

### Tag sensor

`Mount/TagSensor` (`tagSensor`, `tagSensorRadius` 0.10 m, not scaled with the glove) is the glove's tag
region for `TagContactDetectorBehaviour` ([player event collector](player-event-collector.md#tag-contact)).
It is separate from `CatchTrigger`, which keeps its behaviour (off while the ball is in the glove).
`TagSensorReady()` is true only while worn, with the ball in the socket and a valid hand pose;
`TagSensorCenter()` follows the calibrated mount; `TagSensorRadius()` is `tagSensorRadius` whatever
the glove scale. A hand
hold uses a sphere around the ball instead (`MatchBallQueryAdapterBehaviour.handTagRadius`). The
match ball query also exposes `ConfirmedHoldSequence()` and `ConfirmedHoldPublisher()`. Nothing of
the ball's possession, sync, collider, layer or pickup changed.

### Possession history (tag verification)

`BallBehaviour.PossessionHistory.cs` keeps, on every client, the last 8 accepted states it has seen
(sequence, publisher, possession or not, hold, holder, server time), recorded wherever the
accepted state changes (own publish, a received snapshot, an accepted candidate, an adoption or
conflict republish). It is local and read-only for the match (the tag hold check in
[player event collector](player-event-collector.md#tag-hold-verification)); it is never synced and
changes nothing of possession, ownership or the network protocol.

### Automatic equipment (match roster)

During a match `RosterGloveEquipmentBehaviour` decides who wears the glove
([roster glove equipment](roster-glove-equipment.md)) through `SetAutomaticEquipment`. While it is
active `SetEquipped` (the locker) is refused, unequipping waits while the ball is in the glove or
calibration is open and is applied by `_ReleaseBall` / the end of calibration, and `BeginCalibration`
is allowed only when the automatic control allows it (a fielder of the defense with the ball dead).
Saved fittings are untouched. The menu's header shows the reason beside the glove switch.

## Ball possession

### States

`Free` (flight, rolling or resting), `GloveHeld`, `HandHeld`, with a holder
player id. They are exclusive. Possession is a separate synced field and is not
encoded in the snapshot kind.

Snapshot kinds: Stage 1, Pitch 2, Hit 3, **Throw 4**, **Possession 5**, **HandPitch 6**.
Possession snapshots carry the hold state and holder; Throw is a Free flight
released by a fielder. Pitch and Hit logic never runs for Throw or Possession.
HandPitch is a manual pitch released by the hand: a pitch flight, launched from the mound's
release point rather than the ball centre, published as a fielding action (see
[Manual pitching](manual-pitching.md)).

| Transition | Trigger | Local effect |
|---|---|---|
| Free → GloveHeld | Local swept catch or trigger enter on the local glove | Flight stopped, kinematic, ball follows `BallSocket`, glove closes, contact consumed. |
| GloveHeld → HandHeld | VRCPickup by the throwing hand | Glove opens, VRCPickup drives the ball, aim markers shown. |
| Free → HandHeld | VRCPickup by the throwing hand | Same as above. |
| HandHeld → Free | `OnDrop`, or `OnPickupUseDown` then `OnPickupUseUp` | Release computed once per hold, Throw (or HandPitch) flight starts. |
| any held → Free | Holder leaves | Ball dropped in place; the Ball owner publishes. |

A pickup by the other hand in VR is dropped: a ball from the local glove
returns there, and a free ball is published as dropped in place (VRCPickup has
already moved Ball ownership to that player). Both release paths go through one
gate, `TryReleaseBall`: Pickup Use (`OnPickupUseDown`, then `OnPickupUseUp`, which
VRCPickup sends only for the holding hand) and `OnDrop` (grip let go; the Ball's
pickup keeps `AutoHold = No`). A hold session starts when the ball is taken into
the hand; the first release of a session is accepted and every later one,
including the `OnDrop` that the release's own `pickup.Drop()` causes, is ignored.
The Ball no longer implements `InputUse`. A VR player who turned **Release with the trigger** off
([player settings](#player-settings)) releases by the grip only: `OnPickupUseDown` does not arm the
release (it reads ThrowAim's `triggerReleaseDisabled`), so the trigger neither pitches nor throws;
desktop players always release with Use. A thrower cannot catch its own throw for
`selfCatchDelay` (0.3 s, from the VVBC config). Whether the release is a throw
or a drop in place is decided by the arm speed (see [Release](#release)); both
are Throw flights.

### Presentation

The Ball owns possession state. The holder's glove presents the held ball in
its existing `PostLateUpdate`: at `BallSocket` for GloveHeld, and at the
holder's throwing-hand bone plus the synced grab offset for a remote HandHeld.
The local HandHeld ball is moved by VRCPickup only. VRChat moves a grabbed ball
into the hand over a few frames after `OnPickup`, so the grab offset published
with the Possession can still be the pre-grab position (reported on real clients:
a remote pitcher's ball shown away from the hand for the whole hold; ClientSim
places the pickup before `OnPickup`, so simulations do not show it). The holder therefore samples the
offset once a frame until it changes by at most 2 mm for 3 frames in a row (at
most 60 frames) and, when the settled offset differs from the published one by
more than 1 cm, publishes the same Possession (event time, position, hand
session) again with that offset. The sampling ends with the hand session or the
local hand hold. The glove's Animator
`Closed` is derived from possession (GloveHeld by the glove owner); no separate
open/closed state is synced.

The ball collider stays enabled only for a local holder (needed for the
pickup); `VRCPickup.pickupable` is true for a Free visible ball and for a ball
in the local player's glove, and false while anyone else holds it.

## Synchronization and speculative ownership

For Possession snapshots, `_hold` is the hold state, `_batterOrHolderId` is the
holder ID, and `_publisherId` is the publisher ID. The snapshot carries the ball
position at the event in `_position` and the holder-local grab offset in
`_velocity`. See [ball network](ball-network-prototype.md) for the synced layout.

The Ball keeps three kinds of state apart:

| State | Meaning | Ends when |
|---|---|---|
| Accepted | The current owner's snapshot as this client knows it; what the owner serializes. | Replaced by a newer snapshot of the owner, or by a new owner's candidate. |
| Pending / speculation | The newest local fielding action (Possession or Throw), already shown locally, not yet published. | Published by this client as owner, or abandoned (below). A later local action replaces it. |
| Candidates | Snapshots that could not be accepted yet: their publisher is not the owner, or the owner is unknown. | Taken when that publisher becomes owner, replaced by a newer snapshot of the same publisher, superseded by this client's own publication, or evicted. |

### Acting client

Every fielding action applies locally first, then calls `QueueSnapshot`, which
records it as the pending action and publishes it at once when this client is
owner (including VRChat's immediate local `SetOwner`: right after the request, when this
client already owns the ball, the pending action is published without waiting for
`OnOwnershipTransferred`, which may come inline, later, or after the serialization
elsewhere; the same holds for pitcher and hit requests, so a Hit struck on a ball owned
by another player is not one notification late). Otherwise ownership is
requested once; further actions while the request is outstanding only replace
the pending action, so a catch, a transfer to the hand and a throw made before
ownership arrives publish only the final Throw. The winner publishes
`max(accepted, seen) + 1` with its own `_publisherId`.

A pending fielding action is never discarded because a snapshot arrived: the
snapshot becomes Accepted but the local presentation is left alone until the
contest is settled. The base-sequence check that discards a superseded request
applies only to pitcher and hit requests (Stage, Pitch, Hit), as before, except
that a Hit is not superseded by the Pitch it was struck on, or a Stage before that
pitch, arriving after the contact (see [ball network](ball-network-prototype.md#limits)).

### Receivers: owner-qualified acceptance

1. Sequences are compared only within one publisher's stream (sequence, then
   the existing state priority). An older or equal snapshot of the accepted
   publisher is ignored, so a delayed Possession cannot undo that publisher's
   later Throw, and a duplicate is not applied twice.
2. A snapshot is accepted only when its publisher is the owner as seen by the
   receiver. This also holds for a late joiner with nothing accepted yet.
3. Anything else becomes its publisher's candidate. The table has four slots,
   one per publisher; an older snapshot never replaces a newer candidate of the
   same publisher, and a full table evicts the slot that arrived first.
4. With the owner unknown on arrival, nothing is accepted; candidates are
   checked again after `ownershipCheckSeconds`, at most
   `maximumSerializationRetries` times.

An ownership notification is settled against the owner as it is now
(`Networking.GetOwner`), not against the player it names: notifications can
arrive late or out of order. When the current owner is another player O, the
newest candidate of O becomes Accepted, so a snapshot that arrived before its
ownership notification is not lost and a lower sequence of the confirmed owner
wins over a higher one of another player. That applies to fielding actions only:
a Stage, Pitch or Hit candidate with a lower sequence than the Accepted state is
that state's history and is dropped, so an old Hit never undoes a later catch or
throw. A late notification for a player who
no longer owns the ball takes nothing from that player's candidates and drops
no local speculation; when the owner is this client, the notification runs the
local-owner path (publish the pending action, or adopt). With the owner
unreadable, the settlement is retried after `ownershipCheckSeconds`, at most
`maximumSerializationRetries` times.

A new owner that obtained ownership without a local action (an automatic
transfer, or VRCPickup taking ownership before `OnPickup`) republishes its
Accepted state once under its own publisher ID, because late joiners accept
only the owner's snapshots. The owner serializes the Accepted snapshot in
`OnPreSerialization`.

A received snapshot whose meaningful fields (kind, time, position, velocity or
grab offset, spin, batter, strength, hold, holder) equal the Accepted state, such
as that republish or a conflict republish, becomes Accepted but is applied again
only when the local ball does not show it: a possession with another hold or
holder (or another remote grab offset), or a motion state while the ball is
held. A ball that diverged (for example after a dropped speculation) therefore
converges, and a ball already showing the state is not restarted. A pitcher or
hit request is still superseded by it. An exact duplicate of the same
publisher's sequence is ignored as before. The same holds for a publisher's
candidate taken when that publisher becomes the owner (a conflict republish stashed while another
player owned the ball): it is not applied again while the ball shows it.

### Hand-over without an Accepted state

A new owner that never accepted a state (typically a late joiner whose first
snapshot was still a candidate) has nothing to adopt. It takes over only a
snapshot of the player it last saw as owner (`_lastRemoteOwner`, noted when a
snapshot or notification is handled with another player as owner). Every
snapshot was serialized by its publisher while that publisher held ownership, so
the last seen owner's newest snapshot is the hand-over; a candidate of any other
player is never taken. The take-over happens when ownership arrives, when that
snapshot reaches the new owner later, or at the bounded candidate check, and is
then republished as the new owner's own (`max(accepted, seen) + 1`), which late
joiners receive. With no previous owner known, nothing is adopted and nothing is
published. No synced field was added for this; the residual limit is that an
owner seen before an unseen intermediate owner would be taken as the source.

### A pitch catch against a hit of the same pitch

A catcher can catch a pitch on its own client before the batter's Hit of that pitch reaches it, and
then win ownership. Ownership alone would let that catch replace the hit everywhere. A Possession
or Throw therefore carries whether it continues a catch (or pickup) of the pitch flight itself (the
pitch, or a throw of a ball caught from it) in the [catch code](#the-catch-code).

The order of a Hit and a catch of the same pitch is where they happened along the pitch's path, not
their server-time stamps: a hand pitch is shown on each client later by that client's view of the
pitcher's avatar (manual-pitch-sync.md), so stamps made on two clients do not compare. A pitch can be
hit only inside the plate's contact zone (BatContactBehaviour `contactZone`, `zoneHalfSize`), and a
pitch flight is never caught while its centre is inside that zone (below): every catch of the pitch
lies past every point where it can be struck, so **a Hit of a pitch always comes before every catch
of that pitch's flight**. With its PitchLineage:

- every client notes the newest Hit of a pitch it accepted or struck; a pitch catch (or its throw)
  of that lineage is ignored on receipt and never taken from the candidates;
- a Hit received while this client shows, holds or waits to publish a pitch catch of its lineage
  wins whoever owns the ball: the local hold or unpublished throw is dropped, the batted flight shown
  from its contact, and an owner republishes the Hit as its own, so every client converges on it;
- the client that published the accepted state (that Hit, or a later play such as a recall) and
  receives such a catch takes the ball back and publishes its state again (`ReassertAccepted`,
  bounded like a conflict republish): the catcher may never receive the original Hit, since data a
  player sent while owning the ball can be dropped once another player owns it, and nobody takes
  what that catcher publishes as owner (issues #14, #15);
- a Hit of the pitch whose release is still the accepted state here is taken even from a player who
  does not own the ball on this client (`HitOfAcceptedPitch`): the catcher's ownership can reach a
  third client before the batter's Hit does, and the Hit was otherwise kept as a candidate that
  nothing used while the owner's catch was shown (issue #14);
- an accepted Hit withdraws such catches from the ball history (they never happened);
- a pitch catch that would be accepted while this client's own pitch of that lineage is still ahead
  of it (its hand pitch not released here yet, or the ball here still short of the catch position
  along the pitch's release direction and moving along it faster than 0.5 m/s: a bounced pitch on
  its way still counts, a pitch that went past the catcher and rolls back, or creeps to rest, does
  not) is kept as its publisher's candidate and accepted once the ball here reaches it
  (checked each fixed step, and only while that publisher owns the ball), so the batter keeps the
  chance to hit the pitch as shown on its client; a hit struck in the meantime drops it.
- a received pitch catch is also held back until `pitchCatchHitWaitSeconds` (default 0.3 s) after
  the time it was made, so that a third client rarely shows the catch before the batter's Hit (which
  travels from another player) replaces it. While it waits, this client's pitch that reached the
  catch position stops there instead of flying on past the catcher. A Hit of that pitch drops the
  held catch; otherwise the catch is accepted once the wait ends (and its publisher owns the ball).
  The wait is presentation only: convergence comes from the rules above.

The catcher's own client may show the catch (and its effects) until the Hit arrives.

**The Hit also travels without ownership (issue #19).** Only the ball's owner can send a snapshot.
When the catcher and the batter take the ball within a moment of each other, VRChat can leave the
batter's client seeing the batter as the owner while every other client sees the catcher: nothing
the batter serializes arrives anywhere, and nothing the others send arrives at the batter (device
test 2026-12-12: the Hit reached the others 3.4 s after the contact, after the ruling and the return
throw). So:

- the batter sends each Hit of a pitch once more as one network event to the other clients
  (`HitEvent`: position, velocity, spin, contact time, sound code, pitch lineage, sequence; the
  batter is the calling player). A receiver handles it as the Hit snapshot it is, by the rules
  above: a catch of that pitch is cancelled, and a client that owns the ball republishes the Hit as
  its own state. A Hit this client already knows is ignored. A knock (no pitch lineage) and a
  local-only ball (a local practice lane's) send no event. A Hit snapshot of the accepted Hit's pitch by its batter is that Hit
  again whatever its values (one pitch is hit once; the two paths need not carry bit-identical
  values), so it is accepted without starting the flight or its contact sound again;
- a client that saw itself as the owner when the event arrived and still does
  `HitOwnerCheckSeconds` (0.3 s) later answers the batter with one event (`HitAnswer`). In ordinary
  play the batter's ownership has arrived by then and nothing is sent. On `split` a batter that sees
  itself as the owner hands its view of the ball to the answering player, which has published the Hit
  as its own state (asking for the ball again had no effect there, issue #60); otherwise it requests
  the ball and sends its Hit again (`RepairHitOwnership`, bounded like a conflict republish). This
  works with diagnostics off;
- a Hit struck within `RetakeDelaySeconds` of another player's transfer waits for its ownership
  request ([ball network](ball-network-prototype.md#diagnostics)), not for its event. When the owner's
  copy of that Hit arrives first, it is accepted without a request and without starting the flight
  again;
- **a Hit that does not arrive within `HitAcceptSeconds` (2 s) of its contact is discarded.** A Hit
  event older than that is not applied; a Hit snapshot that reaches a client showing a catch of that
  pitch (or what followed it) later than that does not replace it, and the publisher of the
  accepted state takes the ball back (`RefuseLateHit`). The owner that refused a Hit event answers
  `refused` and sends its state once more; the batter then gives up its Hit, hands its view of the
  ball to that owner and takes the owner's state, so the batter's screen follows the catch side. On
  a client that knows the Hit, a catch of that pitch still arriving later than 2 s after the contact
  means the Hit never reached the catch side: the Hit is given up there as well and the catch side's
  state is judged by the ordinary rules. The ball therefore never turns into a batted ball after
  the ruling and the return throw. Ages are wrap-aware server-time differences
  ([server time](server-time.md)); a snapshot handled without a reception clock, and a late Hit
  that meets no catch of its pitch, are not discarded.

The split itself can only be confirmed on devices; the simulation covers the batter's
snapshots never arriving ([simulation](clientsim-simulation.md), `F5_Catcher_HitSnapshotLost_*`).

**The catcher's own catch waits for a new owner's state (issue #14).** VRChat drops what other
players send for an object on the client that owns it. When the catcher catches the pitch after the
batter's ownership arrived but before the batter's Hit did, taking the ball back at once would make
the catcher drop that Hit for good. So a local catch of the pitch flight (or its move to the hand)
made while the ball's owner is another player whose state has not been accepted here
(`owner != accepted publisher`, `HoldsOwnPitchCatch`) is shown locally but neither requested nor
published: the catcher sees the ball in the glove, nobody else sees a catch, and no ruling reads
it. The wait ends when

- a Hit of that pitch arrives: the catch is cancelled and the batted ball shown (`YieldToHit`);
- that owner's own catch of the same pitch (or its throw) arrives, even while it is itself held back
  here: the player who published first keeps the ball. The catch is given up without a request, and
  the ball stays in this glove until the other catch is shown (issue #60: requesting it at the end of
  the wait, moments after the transfer, split the views of the owner);
- any other state of that owner is accepted: the catch is requested and contested as usual;
- `OwnPitchCatchHoldSeconds` (0.75 s) pass: the catch is requested and published.

The ordinary case (the pitcher who published the pitch still owns the ball) never waits. The wait
is longer than `pitchCatchHitWaitSeconds` because it costs only in that contested case, and a Hit
that arrives after it is lost on the catcher's client.

### No pitch catch inside the contact zone

Each lane's BatContactBehaviour hands its `contactZone` and `zoneHalfSize` to the lane's Ball at
Start, on every client. A flight launched as a pitch (machine or hand pitch, `_flightOrigin` Pitch)
is not caught, by the swept test or the trigger, while the ball's centre is inside that box (the
same box test as the contact scan). A ball met by the glove inside the zone is caught on the first
fixed step after it leaves the zone while still in the capsule (the swept test from inside the
capsule meets at once). Throws, batted balls and any other flight are caught inside the zone as
anywhere else. A pitch below, above or wide of the box (in the dirt, for example) cannot be hit and
is caught as usual. The rule holds on every lane, bullpens included. The main plate's zone ends
0.70 m behind the plate's rear tip, so the catcher receives the pitch behind that.

### The catch code

A Possession or Throw carries how its publisher came to the ball in the float that Hit and Pitch use
for strength and wake (`CatchCode`; no synced field was added):

| Code | Meaning |
|---|---|
| 0 | neither of the below |
| 1 | from the pitch flight itself, not on the ground before |
| 2 | from the pitch flight itself, after it had touched the ground |
| 3 | any other ball, after it had touched the ground |

"Touched the ground" is what the publisher's own flight showed when the ball was taken (glove, hand or
AI actor). It stays with the ball from the glove to the hand and into the throw, and is cleared by a
recall, a departed holder, a rejected pickup, a hit that replaces the catch and every pitch or hit.
The umpire reads it for third strikes and foul tips only
([automatic-umpire.md](automatic-umpire.md#third-strike)).

### A hit that starts inside a glove

The contact point can lie inside the catcher's catch capsule (issue #69: a fair or foul ball was
caught at flight time 0 on the catcher's client). A batted ball that starts inside this client's
capsule is caught there only when it moves toward the capsule's axis (a foul tip); one that moves away
is not caught, neither in the catch-up nor in the free flight, before it has left the capsule once
(`FieldingMath.LeavingCapsule`, `_leavingFlight`). It holds for every fielder's glove.

AI actors have the same rule with their own reach (`AiPlanRules.LeavingReach`, `_aiLeaving`): each AI
actor whose reach the batted ball starts in and heads out of does not catch it before it has left that
reach once. "Out" is away from the vertical line through the feet, above the shoulder away from the
shoulder. From the first touch of the ground on the rule ends, so that a ball that drops and stays at
the AI catcher's feet is fielded.

### Catches during network catch-up

A received Hit or Throw is launched where it is after its age (catch-up). The stretch it skips is
still tested against this client's glove as it is now (the same swept capsule test and radius as a
free flight); a flight that passed through it is caught there, at that point and at the snapshot's
time plus the flight time to it, instead of flying on past the fielder.

**A throw held back before its receiver.** A short throw (a rundown) would otherwise appear right
in front of, or past, its receiver after the catch-up. The catch-up of a received Throw therefore
stops, on the fixed-step grid, at the first step from which the flight reaches this client's ready
glove (the same glove the skipped stretch is tested against: worn, a valid pose, the ball not held
here, no self-catch block) within `throwReactionLeadSeconds` (0.3 s) and passes within
`throwReceiverReach` (1.5 m) of the glove's capsule centre there. The approach time is the straight
line's, the miss at that time includes the gravity drop. There is no destination in the Throw: the
path's distance from the glove alone decides who the receiver is, so on every other client (the
runners, the spectators, fielders the throw passes far from) the throw is caught up in full as
before. A throw released closer than the lead is not caught up at all. On the receiver's client the
flight then runs behind the real one by the time it did not catch up (at most the snapshot's age);
a glove catch of that flight (the swept test or the trigger) is stamped at the flight's own time
(the time it was caught minus that hold-back, the snapshot's time plus the flight time), not when
this client showed it, so the Possession sits on the same server time line as the publisher's
release and the runners' base touches. Pick-ups and every later action are stamped as before.
Both settings are on BallBehaviour (Network); a lead of 0 turns it off. `networkDiagnostics` logs
the hold-back on the `apply` line (`heldBack=`).

### Settling a contest

A notification that another player owns the ball does not by itself decide a
contest; it can be an earlier transfer reported late. While a fielding action
is pending or the ball is held locally, the notification takes that player's
candidate into Accepted and marks the outcome as unresolved; one check after
`ownershipCheckSeconds` settles it. A ball that is only held (the hold was published before, no
action is pending) does not wait for that check once the owner's newer state is accepted, from the
notification's candidate or from a later snapshot: the ball leaves the hand or glove at once and
shows that state, and the local pitch lineage becomes that state's, so a regrip or throw made
afterwards is not published as a continuation of the old pitch (issues #14, #15: a catcher who
kept showing its own catch after the pitcher's recall published a throw that everyone ignored).
Otherwise the check decides:

- this client is owner: publish the pending action (or show its own accepted
  possession again);
- a pending action that was never granted and no other owner was reported:
  request ownership again, at most `maximumSerializationRetries` times;
- otherwise abandon: drop the pending action and show the owner's Accepted
  state, or release the ball in place as a non-authoritative free ball until
  the owner's state arrives. Teleporting on convergence is accepted. This also
  covers a speculation that already ended in a local throw: the unpublished
  flight is stopped where it is (its release re-assertion is cancelled) before
  the owner's state is applied, or it falls as a free ball until that state
  arrives. The throw is never published; the owner's later snapshots apply
  normally.

Local actions are never blocked while a contest is unresolved.

### Owner-side recovery

An owner that receives data from a non-owner (a contender, or a new owner
whose notification has not arrived yet) keeps it as a candidate and checks
once after `ownershipCheckSeconds`. If it is still the owner of its own
accepted snapshot, it republishes that state with a higher sequence, at most
`maximumSerializationRetries` times per local action. No periodic sync exists
outside this path, the adoption above and the existing serialization retry.

## Player settings

`FieldingPlayerSettingsBehaviour` (`Gameplay/Ball`, on the Main Menu's `Logic/VVBCFieldingSettings`,
Sync None) holds the local player's fielding options, shown on the menu's Pitch & throw and Display pages
([menu](menu.md#pages)) and kept in PlayerData like the other player settings (a change is
saved only after the stored values were read; `OnPlayerRestored` of the local player replaces
the defaults):

| Setting | Key | Default | Effect |
|---|---|---|---|
| Glove grip throws to: Players / Bases | `vvbc.throw.invertTarget` (bool) | off (Players) | ThrowAim's `invertTargetMode` ([player targets](#player-targets)). VR only. |
| Release the ball with: Trigger / Grip | `vvbc.throw.triggerRelease` (bool) | on (Trigger: the trigger or the grip) | Off: ThrowAim's `triggerReleaseDisabled`, read by every Ball at `OnPickupUseDown` (pitches and throws; VR only). The mound's own trigger uses (course lock, the hold that sets the release plate) stay. |
| OUT / SAFE barrier (not on the menu since #46) | `vvbc.view.umpireBarrier` (bool) | on | Off: `UmpireCallEffectBehaviour` plays only the OUT / SAFE text of a call, not the barrier, shards, sparks or motes ([automatic umpire](automatic-umpire.md#call-effects)). The call voice is not affected. |

The settings write the two ThrowAim fields on every change (the scene's ThrowAim: assigned
`throwAim`, else the Tracker under the active object named `ThrowAim`, as the Ball finds it);
nothing else is pushed. The call effect reads the barrier switch by name (the effect is in
`Match/`, which cannot see `Gameplay/`) when it shows a call. Nothing is synced.

## Throwing

### Throw targets

Each throw target is a `TargetBehaviour` (`Ball/Fielding/TargetBehaviour`, no
sync, no per-frame work) on the target's own object, for example
`ThrowAim/Targets/FirstBase`. `ThrowAimBehaviour` (Inspector on
`ThrowAim/Tracker`) only lists them in `targets` (`TargetBehaviour[]`); its
length is the number of targets and an empty entry is skipped. Responsibilities:

- **TargetBehaviour** holds one target's settings and references, below. It is
  never disabled to switch a target off; its settings decide.
- **ThrowAimBehaviour** reads every target once at the first hold
  (`EnsureTargets`) into its own per-target arrays, so no call into another
  Behaviour is made per frame, then places, shows and hides the markers, culls
  by distance and mode, selects the target and computes the launch. The array is
  not resized while playing; Inspector changes to a target during play take
  effect from the next scene load.

| Field | Meaning | Unset |
|---|---|---|
| `targetPoint` (Transform) | The point a throw is aimed at, at receiving height | the target is skipped |
| `displayName` (string) | Written to the Label and used by the feedback | the Target Point's name |
| `marker` (Transform) | Marker Root: moved, turned and shown/hidden by ThrowAim | no marker shown; the target is still selectable while in range |
| `reticleRenderer` (MeshRenderer) | Reticle quad | no colour applied |
| `labelText` (TextMeshPro) | Label | no text set |
| `markerColor` (Color) | Reticle colour | white |
| `minDistance`, `maxDistance` (float, m) | Distance culling range | 0 = no limit |
| `targetEnabled` (bool) | Whether the target is used at all | on |
| `allowDuringPitcherMode` (bool) | Whether it is offered while the local player is in pitcher mode | on |

`ThrowAim.prefab` sets the four bases this way: `Targets/FirstBase`,
`SecondBase`, `ThirdBase` and `HomePlate` each carry a TargetBehaviour whose
`targetPoint` is that object itself and whose marker references are the
matching `Tracker/Marker1B` … `MarkerHome` with their `Reticle` and `Label`;
all are enabled, the colour is RGBA (1, 0.85, 0.1, 0.95), no distance limits,
and `allowDuringPitcherMode` is on for the three bases and **off for
HomePlate**. The Marker Roots stay under `Tracker` and are the only objects
ThrowAim shows or hides; the TargetBehaviours on `Targets/*` are never toggled.
`PracticeSpace.unity` uses these values unchanged. `Bullpen.unity` (no bases) keeps
every target off, as its earlier `targetEnabled` override did: each of its four
TargetBehaviours overrides `targetEnabled` to off, so its throws are no-target throws.

The earlier layout, one index across nine parallel arrays on ThrowAim
(`baseTargets`, `targetNames`, `markers`, `reticleRenderers`, `labelTexts`,
`markerColors`, `minDistances`, `maxDistances`, `targetEnabled`), was replaced
by this component: the values were moved onto the TargetBehaviours of the
prefab unchanged, and the arrays were removed. A list of components is used
rather than an array of a `[Serializable]` struct because Tsukimi stores such a
struct as one Udon variable per member under names that are not a stable
interface.

The label is a 3D `TextMeshPro` (no canvas), not the Unity `TextMesh` the
original specification named: the Udon node registry of the declared Worlds SDK
has no `UnityEngine.TextMesh` node at all (checked with
`UdonEditorManager.GetNodeDefinitions`, and T# does not resolve the type), so a
`TextMesh` could neither be referenced nor named at runtime,
while `TMPro.TextMeshPro.set_text` is exposed. `MaterialPropertyBlock` (ctor,
`SetColor`) and `MeshRenderer.SetPropertyBlock` are exposed and appear in the
generated UdonProgram.

**When a target is offered.** A target is shown and selectable when all hold:
its entry and `targetPoint` are set; `targetEnabled` is on and its distance
range is valid; the local mode allows it
(`FieldingMath.TargetUsable`: `targetEnabled && (!pitcherMode ||
allowDuringPitcherMode)`); and the thrower is inside its distance range.

**Pitcher mode.** (With [rubber contact](manual-pitching.md#rubber-contact) only with the pivot foot on the pitcher's plate.) While the local player is in pitcher mode on a mound (see
[Manual pitching](manual-pitching.md#pitcher-mode)), only targets with
`allowDuringPitcherMode` on are offered. A held ball whose release is not
recognized as a pitch falls back to the ordinary throw; with this setting the
fallback can be a pickoff throw to first, second or third base (a `ThrowState`,
never a `HandPitch`) but never a throw home. If no allowed target is in range,
the release is the usual no-target throw along the arm or head. The exclusion
follows each TargetBehaviour's setting, never an array index or a name, so
reordering or renaming targets changes nothing. Outside pitcher mode the
setting is ignored and HomePlate is a normal target.

The mode is local, not synced. The Ball knows it (its mound calls
`SetManualPitcher` / `ClearManualPitcher`) and passes it to
`ThrowAimBehaviour.SetPitcherMode`: before each hold (`BeginAim`), at once when
the mound enters or leaves pitcher mode while the ball is held in the hand, and
again before each fallback throw. A change marks the markers stale, so the next
`PostLateUpdate` places them again even when the eye point has not moved (the
2 cm movement gate does not hold it back), and the forced pass before the
release does the same. `ComputeRelease` also checks the mode for each candidate
itself, so a target that is not allowed is never chosen even from markers
placed in the other mode.

**Distance culling.** The distance is the horizontal (XZ) distance from the
thrower (player position) to the Target Point. A target is shown and
selectable when `minDistance <= distance <= maxDistance` (squared distances
are compared; 0 means no limit on that side). A negative or non-finite limit is
logged and read as 0. A maximum below the minimum is logged and disables the
target. Visibility and selection read one flag per target, computed in the
same pass that places the markers, so a hidden target can never be chosen.
The pass runs in the existing `PostLateUpdate` when the eye point moved more
than 2 cm, and again (forced) immediately before each release. There is no
hysteresis or fade: a marker switches at the boundary. The defaults (all
limits 0, all enabled) show the four bases as before (HomePlate not in pitcher
mode).

**Relay targets.** Add an object under `ThrowAim/Targets` at the relay
point and receiving height, add a `TargetBehaviour` to it (its `targetPoint`
can be the object itself), duplicate a Marker Root (for example `MarkerHome`)
under `Tracker` and assign it with its `Reticle` renderer and `Label`, set a
name, a colour, the distance range (for example a cutoff shown only beyond
45 m) and whether it is offered in pitcher mode, then append it to
`ThrowAim.targets`. Relay targets use the same selection, culling and launch
computation as the bases. No coordinates are built in; the world author places
them.

The target position is read from the Target Point in one place
(`ReadTargetPositions`); culling, markers, selection and launch use only the
positions it produced. Player targets (below) use the same selection and launch with
positions read from the players; movement prediction is not implemented.

With no target, an empty or missing (null) `targets` array, only empty entries or
Target Points, every target disabled, not allowed in the current mode or
culled, the release is `NoTarget` and uses the head/arm direction
fallback as before.

### Player targets

While the ball is in the throwing hand, holding the **glove hand's Grip** switches the throw from
the fixed targets above to the players who wear a glove (**player mode**); letting go switches back.
A VR player who turned **Throw target: grip for bases** on ([player settings](#player-settings))
has it the other way round: each hold starts in player mode and holding the grip aims at the fixed
targets (ThrowAim's `invertTargetMode`, `PlayerMode() == grip held XOR inverted`).

| Item | Rule |
|---|---|
| Input | `InputGrab(value, args)` on `ThrowAimBehaviour`, for `args.handType` = the hand that does not hold the ball. The Tracker is active only during a hand hold, so nothing runs otherwise. VR only (`IsUserInVR` read at `BeginHold`); desktop players never enter player mode. A Grip already held when the ball enters the throwing hand (for example a catch made with the glove-hand Grip held) sent its `InputGrab` to the inactive Tracker, so `BeginHold` reads the glove hand's grip axis once (`Input.GetAxisRaw`, `Oculus_CrossPlatform_PrimaryHandTrigger` left / `SecondaryHandTrigger` right; held at 0.75 or more) and starts the mode from it. No per-frame polling. |
| Lifetime | Off at every `EndHold`. At every VR `BeginHold` set from the glove hand's grip axis read then (`held XOR inverted`); off on desktop. The threshold is high because a grip VRChat did not count as held sends no release, which would leave the mode on until the next press. A lost release event (for example while a menu is open) lasts until the next press, release or hold. Switching is meant to happen after the ball is in the throwing hand; a glove-hand grip near the ball can still take it into that hand (VRChat), which the existing other-hand rules handle and the minimum arm speed keeps from becoming a throw. |
| Receivers | Every other player whose glove (`GloveBehaviour.equipped`, the synced worn state) is on, listed once each time player mode starts (`CollectReceivers`: `VRCPlayerApi.GetPlayers`, each player's glove through their PlayerObjects). No roster or team condition and no upper limit. A player who puts a glove on later is listed at the next grip. |
| Each placement | For every listed receiver: still valid and still wearing the glove (a cross-Behaviour field read), else not offered. A receiver closer than 1 m (horizontal) has no direction and is not offered. |
| Aimed point | The receiver's `GetPosition()` plus 1.5 m up (`throwReceiverHeight`, [config](config-system.md#fielding-settings)). The glove's pose is never used: a fielder rarely holds the glove up at the release. |
| Catcher | In pitcher mode (the thrower on a mound, see [manual pitching](manual-pitching.md#pitcher-mode)) the defense's catcher is not offered, as HomePlate is not. The catcher is the only roster answer used: `CatcherSourceBehaviour.CatcherPlayerId()`, asked once each time player mode starts. Its implementation `CatcherAdapterBehaviour` (Runtime root, on `MatchManager/CatcherAdapter`) reads the defense team (`AdjDefenseTeam`, practice included) and its C from the play's roster snapshot while live and from the current roster while dead, as the glove's automatic equipment does; unknown (match state not received, no C) is 0 and leaves nobody out. It registers itself on ThrowAim at `Start` (assigned `throwAim`, else the active object named `ThrowAim`). |
| No receiver | Player mode shows nothing (the base markers are hidden too); a release is the usual no-target throw (or a drop below the minimum arm speed). |
| Selection and launch | As for fixed targets: the shown marker closest to the arm ray, the elevation solver at the aimed point, the same speed, spin, control error and minimum arm speed. A selected receiver's index is `TargetCount() + j`; `TargetName` gives the player's display name. |
| Sync | Nothing added. The throw is the usual Throw snapshot; who it was meant for is not sent. |

**Markers.** Each receiver has a Marker Root copied from `Tracker/PlayerMarker` (`receiverMarkerTemplate`,
inactive in the prefab) with `Object.Instantiate` when more receivers are listed than copies exist;
copies are local, kept and reused, never destroyed or synced. Each copy's reticle gets
`receiverMarkerColor` (RGBA 0.2, 0.85, 1, 0.95, so player targets read differently from the yellow
bases) with a `MaterialPropertyBlock`, and its Label the player's display name. They are placed like
the base markers, on the `aimDistance` sphere toward the receiver at the game-cue elevation.

**Updates.** In player mode ThrowAim's `PostLateUpdate` reads every listed receiver each frame
(validity, glove field, `GetPosition`) and places the markers again when the eye point moved more than
2 cm, a receiver moved more than 5 cm, left or took the glove off, or a mode changed; the release
forces it once more. Movement is not predicted: the throw goes to where the receiver is at the release.

### Aim markers

Shown only during local HandHeld. The marker origin is the player position
plus the eye height captured at grab time
(`Player.GetPosition() + up × eyeHeight`). It deliberately does not follow the
HMD position or rotation: head motion during the throwing motion would move the
markers and make them harder to aim at. For each shown target the Marker Root
lies `aimDistance` (1.5 m) from the origin toward the target's horizontal
direction, raised by

`elevation = min(maxAimElevation (30°), aimElevationGain (1.5) × ½ asin(g·d / vRef²))`

with `vRef` = 110 km/h. The root is turned to face away from the origin
(`LookRotation` of the unit marker direction), so the quad (visible from its −Z
side) and the TextMeshPro text (read along +Z) face the thrower unmirrored;
the reticle material keeps back-face culling rather than hiding a wrong facing; this happens in the same
gated pass, not every frame. This is a game cue, not the launch angle.
`BallAimSolverBehaviour` is not used.

**Marker prefab.** Each Marker Root holds `Reticle`, a Unity Quad with
`MT_ThrowAimReticle` (`VVBC/Unlit Transparent`, `Runtime/Textures/reticle.png`:
white ring with four ticks on a transparent background, no colour baked in
(planned: with a dark outline, see Outline below),
Cull Back, imported at 256 px), and `Label`, a 3D TextMeshPro above it (LiberationSans SDF from TMP
Essentials, which VRChat projects include). Size and offset of reticle and
label are set on those children in the prefab; replacing the texture keeps the
setup. The texture and material are shared by every target; each target's `markerColor`
is applied once per reticle with a `MaterialPropertyBlock` (`_Color`), so no
material is instantiated and one target's colour never changes another's. The
label colour is the TextMeshPro's own and is independent of the reticle and of
the debug highlight. Text and colours are applied once at the first hold. A
hidden Marker Root hides both Reticle and Label.

**Outline** (decided and implemented 2026-12-14). The reticle and the
target name get a dark outline, so both read against the sky, the stands, the
grass and the dirt; the colours (yellow bases, cyan players, white names) stay.
No code changes:

- **Reticle**: `reticle.png` is replaced by the same ring and ticks with a dark
  outline baked in, (0.03, 0.04, 0.06, 0.9), about 0.7 x the line width outside
  every stroke. The shader multiplies the texture by `_Color`, so the white body
  takes `markerColor` / `receiverMarkerColor` as now and the outline stays dark.
  The texture is shared with the [manual pitching](manual-pitching.md#course)
  cursor and the [catcher lead](catcher-lead.md#display-local) cursor (same look
  everywhere) and with the debug `MT_ThrowAimPoint`, which takes the outline too
  (decided 2026-12-14; it uses the same texture, so nothing else changes).
- **Label**: a font material `LiberationSans SDF - VVBC Outline` (a material
  preset of the TMP Essentials font, saved under `Runtime/Materials`) with the
  outline on: colour (0.03, 0.04, 0.06, 1), width about 0.2 and a small face
  dilate so the glyphs keep their weight. Every `Label` of `ThrowAim.prefab`
  (`Marker1B`, `Marker2B`, `Marker3B`, `MarkerHome` and the `PlayerMarker`
  template, so every player marker copy) uses it; the text stays white.
- Width and strength are to be checked on devices (Quest included) at the
  marker distance.

### Release

All values are decided once on the releasing client:

- **Arm motion**: from a 16-sample fixed ring buffer of the **throwing
  controller's** position (VRChat tracking data of the hand holding the ball,
  sampled in `PostLateUpdate` and once more at the release), never the ball's
  Transform. `FieldingMath.EstimateArmMotion`, shared with the manual pitch,
  reads the newest three segments with their real sample times: the arm speed
  is the weighted mean of the segment speeds (weights 1, 2, 3, oldest first)
  and the direction the normalized weighted mean of the segment velocities. No
  sample is discarded for its speed; a gap longer than `maxSampleGapSeconds`
  (0.1 s) restarts the buffer, and non-finite or older samples are not stored.
  Difference from the earlier specification (changed on purpose): the ball's
  position was sampled, averaged over 0.08 s, and a sample faster than
  `maxTrackingSpeed` (40 m/s) was discarded, which dropped real fast arms.
- **Player movement removed**: every controller sample also stores the
  player's `GetVelocity()` (locomotion velocity, vertical included). The
  throw's arm motion subtracts, from each segment's velocity, the mean of the
  player velocities stored at its two ends, so running while throwing does not
  add to the arm speed or turn the arm ray. Turning (snap or smooth turn) and
  room-scale walking are not removed. The corrected motion drives the minimum
  arm speed check, the speed curve and the arm ray. The manual pitch keeps the
  uncorrected motion (a pitch is thrown standing still).
- **Minimum arm speed** (`minThrowArmSpeed`, 2.5 m/s, below the slow arm speed: an arm
  between them throws at `minThrowSpeedKmh`): a release whose
  corrected arm speed is below it is not a throw. The ball leaves with the
  **uncorrected** arm velocity (the weighted mean segment velocity, player
  movement included) and no spin; no target is chosen, no elevation is solved
  and no control error applies. It is still a Throw flight in every other
  respect (synced as a Throw, `selfCatchDelay`, the mound's launch display,
  the throw catch margin below). A motion that was not measured (fewer than two
  samples, for example right after the grab or after a gap restart) is a throw.
  The check also applies in pitcher mode when the release is not recognized as
  a pitch. Desktop players cannot swing an arm, so their releases drop the
  ball; this is accepted.
- **Speed**: corrected arm speed ≤ `slowArmSpeed` (5 m/s) → `minThrowSpeedKmh`
  (90 km/h), ≥ `fastArmSpeed` (20 m/s) → `maxThrowSpeedKmh` (120 km/h, the
  perk standard; 145 before the perk system), smoothstep in between. With the
  minimum arm speed equal to the slow arm speed, a throw starts at 90 km/h: the
  jump from a drop to a 90 km/h throw at 5 m/s is accepted. With the player perk system the top is the thrower's Ball Speed perk
  limit (120 km/h standard, 90-155; `perkMaxThrowSpeedKmh`, given by the Ball per throw) and the
  minimum never exceeds it ([Player perks](player-perks.md#ball-speed-pitch-and-throw-limits-one-perk)).
- **Target**: among the shown targets, the one whose marker is closest to the
  forward (corrected) arm ray (perpendicular distance). Below `minDirectionSpeed`
  (1 m/s) the ray uses the head's horizontal forward; it is kept although the
  minimum arm speed above makes it reachable only for an unmeasured motion.
- **Control**: error cone `lerp(minError, maxError, (miss − perfectRadius) /
  (wildRadius − perfectRadius))`, sampled once with `Random`.
  `minErrorDegrees` and `maxErrorDegrees` are **0** (the shared config, every
  scene) for the current real-client verification: with a target
  selected, the launch does not depend on the random numbers. The Ball still
  draws them, in the same order. This is a provisional balance setting for
  real-client verification, not the removal of the error system: the cone code
  is kept, the ray distance (`releaseMiss`) is still measured and shown, and
  setting for example 0.5 / 8 (the earlier tuning) in the config asset
  restores it, which a test covers. With a non-zero error the miss, and so the
  error, grows when the arm ray is estimated poorly: at a low frame rate the
  three segments span a longer part of a fast, curved arm path, and below
  10 fps the `maxSampleGapSeconds` restart leaves the head direction as the ray.
- **Launch**: azimuth toward the selected target; elevation from the solver
  below, within ±`maxLaunchElevation` (30°). Backspin `throwSpinRpm` (1500).

The Throw flight uses the existing Ball flight and catch-up model. Remote
clients reproduce the synced release; they do not draw random numbers.

**Settings.** The throw settings above (`aimDistance`, `maxAimElevation`,
`aimElevationGain`, `referenceSpeedKmh`, `min/maxThrowSpeedKmh`,
`slow/fastArmSpeed`, `minThrowArmSpeed`, `maxLaunchElevation`, `throwSpinRpm`,
`perfectAimRadius`, `wildAimRadius`, `min/maxErrorDegrees`,
`maxSampleGapSeconds`, `minDirectionSpeed`) and the Ball's
`fallbackThrowSpeedKmh`, `selfCatchDelay` and `throwCatchRadiusMultiplier` come
from the scene's VVBC config ([fielding settings](config-system.md#fielding-settings)):
ThrowAim reads them at its first hold, the Ball at `Start`. They are no longer
Inspector fields; the values in the source are the package defaults, used when a
scene has no root. Targets, markers and the release feedback stay on the
prefab and the scene.

### Launch elevation

The earlier closed form (`t = (e^{kd} − 1)/(k v)`, gravity and drag only)
ignored the Magnus lift of the 1500 rpm backspin (about 4 m/s² at 115 km/h),
so throws passed the target too high. The elevation is now solved against the
Ball's own flight model; the flight itself is unchanged.

- **Prediction** (`FieldingMath.PredictThrowHeight`): the Ball's semi-implicit
  Euler step (`BallFlightModel.Step`: aerodynamics from the velocity before the
  step, `v += (g + a)·dt`, then `x += v·dt`), with the throw's spin decayed by
  `0.5^(dt / ThrowSpinHalfLife)` after every step, as `AdvanceDecayingSpin` and
  the Rigidbody `angularDrag` set by `StartFlight` do. `FieldingMath.Backspin`
  gives a horizontal axis perpendicular to the heading, so drag and Magnus stay
  in the vertical plane and the flight is computed in 2D: Magnus =
  `magnus · ω · (−vy, vx)` in (along, up), ω in rad/s (positive backspin lifts).
  The Ball passes `dragCoefficient`, `magnusCoefficient`, `ThrowSpinHalfLife` (1 s),
  `−Physics.gravity.y` and `BallFlightModel.ReferenceStep`
  ([batted ball agreement](batted-ball-agreement.md#part-1-one-course-for-every-fixed-step)). The height at the target's
  horizontal distance is interpolated between the two fixed steps around it.
  The target point is the TargetBehaviour's Target Point position.
- **Solver** (`FieldingMath.SolveLaunchElevation`): the closed form gives the
  first guess, one step along the geometric slope `d / cos²θ` follows, then
  secant steps inside a bracket (bisection when a secant leaves it). It stops
  within 5 mm. At most 6 predictions of at most 512 fixed steps; a prediction
  stops early, as short, when the ball descends below the ground plane (the
  thrower's feet: eye point minus eye height; the target's own height if that is
  lower), or 20 m below the target when no eye point is known.
- **What `reached` guarantees**: the predicted free flight crosses the target's
  horizontal distance within 5 mm of its height without first descending below
  that ground plane. Terrain above the plane (the mound, fences, slopes) and
  colliders are not modelled, so a bounce on them is not excluded. With the
  current coefficients the Magnus lift (≈4 m/s² at 115 km/h) stays below
  gravity, so the path is concave and a reached flight to a target above the
  plane cannot touch the plane first; the floor makes this explicit and ends
  short predictions sooner. Over
  84 cases (90/115/145 km/h, 6–80 m, release 1.5 m above to 0.5 m below the
  target) it needed at most 3 predictions.
- **Reach** (`releaseReach`): `reached`; `short at max elevation` (even
  `maxLaunchElevation` passes below the target or never gets there: the throw
  uses that limit and bounces); `high at min elevation` (even −`maxLaunchElevation`
  passes above, for example close and far below); `not converged` (every
  prediction used, the best is taken; not seen in testing). Unreachable throws
  are not forced to the target; NaN, zero speed, zero distance and a zero fixed
  step give a finite angle within the limits. The limit is 30° in the shared
  config (12° before). The reach figures that follow were measured at 12°: a
  release 0.7 m above the target reaches catch height to about 27 m at 90 km/h,
  45 m at 115 km/h and 63 m at 145 km/h; 30° reaches further.
- It runs once per release, never per frame, and allocates nothing.

The Ball tests `ThePlanarThrowPredictionMatchesBallFlightModel`,
`SolvedThrowsPassTheTargetAtItsHeightInTheBallFlightModel` and
`TheClosedFormThrewHighAndTheSolverDoesNot` fly the launch in 3D with
`BallFlightModel.Step`; solved throws must pass within 1 cm of the target
height. The remaining difference to the real Rigidbody (PhysX integration and
angular damping, release between fixed steps) is reported in
[Validation limits](#validation-limits).

### Release feedback (debug, local only)

`ThrowAimBehaviour.showReleaseFeedback` (default off; Inspector on
`ThrowAim/Tracker`) shows the result of each release for
`releaseFeedbackSeconds` (3 s). Every release records, whether shown or not:

| Value | Meaning |
|---|---|
| `releaseThrown` | True for a throw, false for a drop in place (corrected arm speed below `minThrowArmSpeed`). A drop records `NoTarget`, no aim point, no solver result and the uncorrected arm velocity as `releaseVelocity`; the label's first line reads `Drop` |
| `releaseArmSpeed` | The corrected arm speed (player movement removed) |
| `selectedTarget` | Index of the selected target (`TargetName(i)` gives its name), or `NoTarget` |
| `releaseAimPoint`, `releaseAimValid` | Input aim: where the aim ray (release position along the arm-velocity direction, or the head fallback) leaves the marker sphere: centre = marker origin above, radius = `aimDistance`. From inside the sphere this is the only forward crossing; from outside, the far one (the side the ray travels toward, where the markers are); a tangent touches once. No crossing, or no marker origin, is recorded as invalid; no point is made up and nothing non-finite is kept. |
| `releaseDirectionPoint`, `releaseDirectionValid` | Final launch direction: the same sphere crossing (`RaySphereExit`) for the ray from the release position along the final `releaseVelocity` (target choice, solved elevation and control error applied), with the same invalid handling. A direction only: it is not where the curved flight arrives. |
| `releaseAimError` | Distance on that sphere from the aim point to the selected marker; −1 without a crossing or a target. |
| `releaseMiss` | Unchanged: perpendicular distance from the ray to the selected marker (`RayDistance`), the input of the control error. |
| `releaseDistance`, `releaseElevation`, `releasePredictedHeight`, `releaseHeightError`, `releaseReach`, `releaseSolverEvaluations` | Solver result for the selected target: horizontal distance, solved elevation (before control error), predicted height at the target's distance, its difference to the target height, reach and number of predictions. |

When shown, `Feedback/AimPoint` (small magenta sphere) marks the input aim
point, `Feedback/LaunchDirection` (small cyan cube) marks the final launch
direction, `Feedback/SelectedHighlight` (translucent green sphere) surrounds
the selected marker, and `Feedback/Label` (a world-space canvas turned toward
the player) lists the target name, sphere error, ray distance, arm speed,
throw speed and elevation, and the target distance with the predicted height
error and reach; the same line goes to the log. These debug colours are
independent of the targets' `markerColor`. Markers, points and label stay where they were
at release while the player moves. Tracker stays active until the feedback
ends (a later release replaces it, a new hold hides it), then deactivates
itself; without feedback it deactivates at once, as before. All objects are
reused, only the local player sees them, nothing is synced, and the
computation runs once per release after the release values: the feedback
setting does not change speed, direction, spin or the order of `Random` draws
(tested).

**Real-client check.** Turn on `showReleaseFeedback`, hold the ball and throw
at each base: the cyan point should lie on the selected marker's azimuth and
above or below it by the solved elevation versus the marker's game-cue
elevation; the label should say `reached` with a height error of a few
millimetres for reachable throws, and the ball should arrive at the glove
height of a fielder standing at the base. Then throw from beyond the reach
listed above and check `short at max elevation` and a bounce.

## Catch detection

The catch volume is a capsule whose base is on the glove-hand controller and
whose long axis points where the fitted glove's fingertips point (`Mount`'s
local +X, i.e. the hand bone rotation × the Adjust rotation), so a glove lowered
to the ground reaches a grounder and turning the glove in Adjust turns the
capsule with it. It catches from every side of that capsule (face or back of the
glove alike, no normal test). The capsule does not turn toward the ball: a
capsule that always pointed at the ball would only be a larger sphere.

| Setting | Value |
|---|---|
| Basis | base: `GetTrackingData(RightHand/LeftHand)` of the glove hand; direction: `Mount`'s world rotation as written this frame. Owner's client only |
| Tip direction | `Mount`'s local +X (the glove model's fingertips). It follows the saved fitting, the defaults (`defaultOffsetEuler`) before any Adjust, and the draft live during Adjust. The hand bone comes from the avatar's IK, so the direction can differ slightly from the controller's; it matches what the player sees. While the bone pose is invalid `Mount` is not moved and the last valid direction is kept |
| Base | the base hemisphere's centre is the controller position plus `catchBaseOffset` (tracking frame, default zero; unchanged by the glove direction) |
| Size | the `CatchTrigger` CapsuleCollider (direction Z): radius 0.18 m, height 0.72 m including both hemispheres, so the tip reaches 0.54 m ahead of the controller (1.5 × the first 0.12 m / 0.48 m, 2026-12-06). The Glove writes the collider's `center` (0, 0, height / 2 − radius) so that the base sits on its pivot |
| Not applied | glove scale and calibration offset (position); the calibration rotation turns the axis only |
| Perk | radius and height × the Catch Radius multiplier |

The Glove publishes for the local Ball `catchReady`, `catchCenter` (midpoint of
the capsule axis), `catchHalfAxis` (from the midpoint to the tip hemisphere's
centre) and `catchRadius`. Ball's existing `FixedUpdate` runs only while a free
ball is flying. When the local player's glove is ready (owner, equipped, not
calibrating, valid controller pose), it tests the segment from the previous
recorded fixed position to the current one, relative to the capsule-midpoint
motion since the previous check, against the capsule axis segment with radius
`catchRadius + ballRadius` (`R`). The axis is taken at its current orientation;
a turn of the hand between two steps is not swept.

**Throws are easier to catch.** When the flight is a Throw (`_flightOrigin ==
ThrowState`: the local player's own release, an accepted remote throw, a drop
in place, a throw from the mound that was not recognized as a pitch, before and
after it touches the ground), the capsule radius in this test is multiplied by
`throwCatchRadiusMultiplier` (2, from the VVBC config):
`R = catchRadius × multiplier + ballRadius`. `catchRadius` already carries the
Catch Radius perk, so the margin scales with it. The capsule length, the ball
radius, the trigger path below and every other flight (pitches, hits, knocks,
unknown origin) are unchanged. It is one comparison and one multiplication in
the existing test, with no extra collider, synced field or scene query.

1. Broad phase: squared distance between ball and capsule midpoint against
   `(R + |catchHalfAxis| + |relative displacement|)²`. Most steps end here.
2. Narrow phase: closest distance between the relative ball segment and the
   capsule axis segment (segment–segment), against `R`.

At 160 km/h (44.4 m/s) a 20 ms step moves 0.89 m, far more than the catch
radius, which is why the segment test is required. The trigger collider is a
second path for slow balls and is enabled only on the owner's client while the
glove is worn and not calibrating. It is also disabled (`Collider.enabled`, the
GameObject and layer unchanged) while the ball is in that glove, because the
ball then sits inside it while the throwing hand picks it up. The glove derives
this from its ball mode, which every possession change sets through
`HoldBall`/`_ReleaseBall` (catch, recall, transfer to the hand, release, reset,
abandoned speculation), so it does not rely on `OnTriggerExit` and needs no
synced field or event. Re-enabling it over the held or resting ball does not
catch it again: the trigger path accepts only a free, flying, non-kinematic
ball. No
Physics query, scene search or allocation is made. A catch candidate sends
nothing by itself; only an accepted catch queues one snapshot.

### Catch volume display (debug, local only)

`GloveBehaviour.showCatchVolume` (default off; Inspector on the PlayerObject
template's `Glove`; the menu's Glove page catch range switch calls
`SetCatchVolumeVisible(bool)`, see [menu](menu.md)) shows
`CatchTrigger/CatchVolume`, a translucent Unity capsule mesh (rotated 90° about
X so that its length lies along the trigger's Z) without collider or Rigidbody,
to the glove's owner while the glove is worn or calibrating; other players never
see it. As a child of `CatchTrigger` it follows the controller pose. Its local
position is the trigger's `center` and its local scale is
(2 × radius, height / 2, 2 × radius). The Unity capsule mesh is exact for a
height of four radii (the default, kept by the perk, which scales both); other
ratios show slightly stretched ends. While the display is on, the trigger's
radius and height are compared once per frame in the worn glove's existing
update, so perk changes are followed. Catching does not read the display, and
while it is off nothing runs for it. During calibration the capsule keeps its
base on the controller and turns with the glove being adjusted (catching stays
off), so the display shows the direction the fitting will give.

## Catch sound and haptics

A catch plays a 3D sound fixed at the catch position, and vibrates the
catcher's glove-hand controller. No synced field, network event or extra
serialization is added; the Ball still has 11 synced variables.

### Clip, volume and pitch

Two clips, from the scene's [common config](config-system.md) (`gloveCatchClip`,
`gloveFastPitchCatchClip`; the threshold is `gloveFastPitchThresholdKmh`):

| Flight | Ball speed just before the catch | Clip |
|---|---|---|
| Pitch | ≥ threshold (130 by default; the threshold itself included) | fast-pitch catch clip |
| Pitch | below the threshold | normal catch clip |
| Hit, Throw, unknown | any | normal catch clip |

A missing fast-pitch clip falls back to the normal clip; without
a normal clip nothing plays, and catching is unaffected. Speed is
`m/s × 3.6`; a NaN, infinite or negative speed counts as 0 km/h (unknown).

A pitch that bounced is still a pitch: a bounce never changes the flight kind.
The speed is the speed at the catch, so a bounce's slow-down lowers the volume
and pitch and can take a pitch below 130 km/h.

Volume and pitch rise linearly with speed between `gloveCatchSlowSpeedKmh` (30) and
`gloveCatchFastSpeedKmh` (150): volume `gloveCatchMinVolume`..`gloveCatchMaxVolume` (0.35..1,
clamped to 0..1), pitch `gloveCatchMinPitch`..`gloveCatchMaxPitch` (0.9..1.1, clamped to
0.5..2). A non-finite result is replaced by a safe value before it reaches the
AudioSource. An `AnimationCurve` was considered: Udon accepts it, but a field
shown in the Inspector cannot be given a default in T# (TUKI0001) and the test
runner does not model `AnimationCurve.Evaluate`, so the speed range with
min/max values is used and is unit-tested.

### Flight origin

`BallBehaviour._flightOrigin` (local, not synced) records what started the flight
this client shows: `StartFlight` sets Pitch for a pitch and unknown otherwise; a
local hit (`ApplyPendingContact`) sets Hit; an applied Hit/Throw snapshot sets
its kind; a local release sets Throw. Drops (lost speculation, rejected pickup,
holder left) stay unknown and use the normal clip. `_acceptedKind` is not used,
because during an ownership transfer or a stale snapshot it need not describe
the flight on screen.

### Local catch

`LocalCatch` (both SweptCatch and the trigger) reads position and speed before
`EnterHold` stops the flight, applies the hold, queues the possession and then
requests the effect at once, without waiting for ownership or serialization.
The effect is requested after the hold, so a fault in the effect cannot stop
the catch. A catch the client later loses keeps its sound and haptics (accepted
for a low-latency speculative action).

### Remote catch

A client plays a remote catch when it applies (`ApplyPossession`) an accepted
`PossessionState` that is GloveHeld by another player while it still shows the
ball flying freely in a flight it has not played a catch for. The server time
is read only then, and the catch must be at most `maximumCatchAudioAge` (0.75 s;
0.25 s of clock difference tolerated) old. The sound is placed at the
`BallSocket` of the catcher's glove as this client shows it, where the ball is
put: the snapshot's catch position is where the catcher's client judged the
catch (up to one fixed step past the glove, on the catcher's flight and avatar
pose), and can be far from the glove seen here. Before this client shows the
glove (worn state not received) or for a non-finite socket position, the
snapshot's catch position is used. The speed is this client's own flight at the catch
time, from the fixed-step history (current velocity when the catch is newer
than the last sample, otherwise unknown); the clip uses this client's flight
origin. No haptics are played for a remote catch.

### Duplicate suppression

One effect per flight: `_catchEffectFlight` records the flight sequence that
played. This covers SweptCatch plus trigger, and a repeated, republished
(new owner or conflict recovery) or re-applied possession, since after the
first application the ball is held, not flying. A late joiner never saw the
flight, so nothing plays. A stand-in drop after lost speculation is marked as
played, so the winner's catch is not heard again on the loser's client. The
catcher's own possession never plays remotely on the catcher's client.

### Sound placement

`catchAudioSources` (two in `Glove.prefab`: `CatchAudio1`, `CatchAudio2`)
are direct children of the Glove root, which never moves, so no source follows
the ball, `Mount`, `BallSocket` or a hand bone. A catch takes the next idle
source, sets its world position once, then plays; a playing source is never
moved (if every source is busy, that catch is silent). No per-frame position
update, Instantiate or Destroy. Spatial Blend (1), Min/Max Distance and Rolloff
are set on each AudioSource. The remote client uses the catcher's glove found
through their PlayerObjects (once per catch) and reads its socket position once
when the sound starts.

### Haptics

Only for a local catch, only on the glove's owner, only in VR:
`VRCPlayerApi.PlayHapticEventInHand(hand, duration, amplitude, frequency)` on the
glove hand — Left when `throwHand` is Right, Right when it is Left.
`catchHaptics` (on), `catchHapticDuration` (0.05 s, ≤ 0.5),
`catchHapticAmplitude` (0.3, 0..1), `catchHapticFrequency` (0.5, as the bat
contact haptics, 0..320). Strength does not follow speed.

## Batting pitcher

`BallBehaviour.IsHeld()` is true for an accepted or local possession and for a
pending one. The pitcher's preparation and reservation stop while it is true.
Ball notifies its presentation listeners on every possession change (a new hold
after the release is the pitcher's catch event) and sends `_OnBallGroundContact`
for every ground bounce of a flight. When the ball becomes free the pitcher
re-enters its cycle gate without restarting the reset timer; see the reset rules
in [batting pitcher](batting-pitcher.md). `LaunchPitchLocal` refuses while held and when the accepted
Throw/Possession is newer than the pitch release time, so a delayed release
event cannot move a fielded ball. The animated hand ball is shown only while
the physical ball is neither flying nor held.

## Performance

| Work | Frequency | Gate |
|---|---|---|
| Glove `PostLateUpdate` | every frame per glove | early return unless equipped, calibrating or presenting the ball |
| Catch broad phase | Ball fixed step | only flying, Free, local glove ready |
| Catch narrow phase | fixed step | broad phase passed |
| ThrowAim `PostLateUpdate` | every frame | object active only during local HandHeld (and, with release feedback on, until it ends; then returns at once) |
| ThrowAim scene search | Start, hand pickups | only while `throwAim` is unset, at most 3 searches |
| Target culling, marker placement and facing | ThrowAim `PostLateUpdate` | only when the eye point moved > 2 cm, and once before each release |
| Player mode: receiver reads | ThrowAim `PostLateUpdate` | only while the glove-hand Grip is held; per listed receiver a validity check, a glove field read and `GetPosition` |
| Player mode: receiver marker placement | same | only when the eye point moved > 2 cm or a receiver moved > 5 cm, left or took the glove off; 20 receivers: 12.2k steps, 1.9k externs with the test's setup (`PlacementCostTwentyReceivers`, `[CostLimit]`) |
| Player mode: receiver listing and catcher | Grip press, or a hold that starts with the Grip held | once per press: all players, each one's PlayerObjects searched for the glove, one call to the catcher source |
| Target names and reticle colours | first hold | once (`EnsureTargets`) |
| Launch-elevation solver | per release | 1–3 predictions in practice; at most 6 × 512 fixed steps |
| Aim-point and launch-direction crossings | per release | — |
| Catch volume display | worn glove's frame | only while `showCatchVolume` is on |
| Catch sound/haptics | per catch | nothing per frame; remote: server time read only for a flying ball's GloveHeld of another player |
| Network | on change | equip, calibration save/restore, possession change, release, bounded conflict recovery, bounded owner recheck |

Udon instruction and extern counts are held by `[CostLimit]` tests (Tsukimi
test runner, default Udon path). They are not CPU time.

| Path | Steps | Externs |
|---|---:|---:|
| Catch gate per fixed step, glove not worn (most clients) | ~64 | ~4 |
| Swept test rejected by the broad phase | 136 | 14 |
| Swept test reaching the narrow phase | 246 | 27 |
| Idle glove `PostLateUpdate` (not worn, no ball) | 49 | 3 |

The gate is a separate method that never calls another Behaviour; calling the
full check (which can reach other Behaviours) cost about 100 externs per step
because Tsukimi saves locals around such calls. The existing Bat Motion,
Contact and Feedback budgets (`Run-PerformanceTests`) are unchanged. In a
ClientSim run a 150 km/h shot (0.46 m per 90 Hz step) was caught after 8
broad-phase tests, 2 of which reached the narrow phase. Real-client CPU time
was not measured.

### Throw accuracy and cost (measured)

Height error where the throw crosses the target's horizontal distance, release
1.8 m, target 1.1 m (rows) and also 0.3 m and 2.3 m, measured with a real
Rigidbody in an isolated Editor physics scene: `useGravity`, `angularDrag` from
`ThrowSpinHalfLife`, the Ball's `AddForce` before every `Simulate`, backspin
1500 rpm, project fixed step 1/90 s.

| km/h | 8 m | 18 m | 27.43 m | 38.8 m | 50 m | 63 m |
|---|---|---|---|---|---|---|
| 90, closed form (before) | +0.12 | +0.51 | +0.73 | short | short | short |
| 90, solver (now) | 0.000 | −0.001 | −0.001 | short | short | short |
| 115, closed form | +0.10 | +0.44 | +0.89 | +1.48 | short | short |
| 115, solver | 0.000 | +0.005 | −0.001 | −0.002 | short | short |
| 145, closed form | +0.09 | +0.37 | +0.78 | +1.38 | +1.96 | +1.07 |
| 145, solver | 0.000 | +0.001 | 0.000 | −0.002 | −0.003 | −0.005 |

Over all 37 reachable cases per step size the solver's error in the PhysX run
was at most 6 mm at 1/90 s and 10 mm at 0.02 s (prediction itself ≤ 5 mm);
"short" means `short at max elevation` (12° is used and the ball bounces). Not
included: the release happening between fixed steps, and a held ball's
position at release.

The table and the ClientSim times below were measured before the ground-plane
floor was added; that floor does not change any reached case (tests
`AReachedThrowDoesNotGoBelowTheGroundFirst`, `ReachableThrowsPassTheTargetAtItsHeight`)
and only shortens short predictions. Cost: one solve is 1–3 predictions. Tsukimi test runner (default Udon path,
0.02 s step): second base at 115 km/h 3 predictions, about 35.5k instructions,
5.4k externs (`SolveCostSecondBase`, limited by `[CostLimit]`); 145 km/h at 60 m
and the unreachable cases are also limited. Editor ClientSim wall time of the
whole `ComputeRelease` (Udon VM, warm, 1/90 s step) was 0.04–0.47 ms per
release; the first call in a session took 3.7 ms. These are Editor numbers on a
desktop CPU; Quest CPU time was not measured.

## Validation limits

Static compilation and simulated tests do not establish VR behavior. The
following require real clients: VRCPickup ordering of `OnPickup`/`OnDrop`
against hand assignment and SDK throw velocity (the release re-asserts the
computed state on the next fixed step), two simultaneous catches, ownership
notification ordering, late joiners during possession, holder leaving, PlayerData
restore timing, hand-bone frames on varied avatars, and the feel of the aim and
speed curves.

Not verified on real clients either: stale and reordered ownership
notifications and the take-over by an owner without an Accepted state (tested
only with the Tsukimi multi-client simulation, where notifications are called
by hand), how a lost speculative throw looks when it is stopped, the
`GameObject.Find` binding of ThrowAim in an uploaded world, the readability of
the release feedback label in VR, the reticle and label size and readability
on varied headsets, the reticle texture on Quest (and, once implemented, the
outline of reticle and label), the solver's CPU spike on
Quest, whether throws arrive at glove height in a real client (two clients:
the remote client reproduces the synced release), and the catch volume display's transparency
on the target platforms.

Catch effects not verified on real clients: how the clips sound and how strong
the haptics feel; that the glove hand vibrates on varied controllers; the
desktop skip (`IsUserInVR` is not modelled by the test runner); remote clip
choice near 130 km/h and after a bounce, which uses the remote client's own
simulated flight and can differ from what the catcher heard (no data is synced
for it); and the age limit under real latency.
