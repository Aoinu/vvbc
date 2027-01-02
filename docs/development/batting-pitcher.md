# Batting pitcher development setup

## Prefabs

Every prefab below depends only on `org.vvbc.core`, `org.vvbc.assets` and the VRChat SDK
(plus the SDK's generated `Assets/SerializedUdonPrograms` caches).

- `Runtime/Prefabs/BattingPitcher.prefab` is the gimmick only: the root carries the Manual
  sync `BattingPitcherBehaviour`, `Visual` is the empty model
  slot, `ReleasePoint` and `AimSolver` (`BallAimSolverBehaviour`, no sync) are siblings. Place
  the root on the mound with +Z toward home plate and assign `strikeZone`. It has no model, so
  `animator` is assigned by the variant that adds one.
- `Runtime/Prefabs/BattingPitcherMachine.prefab` is a variant with the assets
  package `PitchingMachine.fbx` under `Visual` (turned 180 degrees so its exit faces +Z). Its
  Animator uses `Runtime/Animations/BattingMachine/Batting Machine.controller`, whose
  `Pitch Idle` and `Pitching` states play `Machine Idle` and `Machine Pitching`. The animated
  `Ball` inside the model is `animationBall`; `ReleasePoint` sits where that ball is at the
  release frame. `releaseOffsetSeconds` (4.0) and `motionSeconds` (5.0) follow the clip. When
  the clip changes, update both values and `ReleasePoint`; the clip carries no Animation Event.
- `Runtime/Prefabs/HomePlateSet.prefab` is the complete lane: `HomePlate` (models under its
  `Visual`), `Ball`, `BattingPitcherMachine`, the two `BatSpawnSwitch` and a
  `PitchSettingsPanel`, all wired: the shared lane. Placement and layout are in
  [HomePlateSet](home-plate-set.md). `LocalPracticeLane.prefab` is the lane every player has to
  themselves, with a local-only copy of the same machine ([Local practice lane](local-practice-lane.md)). The switches stay
  outside `HomePlate` because only the two batter-box triggers may be colliders under it.
- `PitchSettingsPanel.prefab` (see [Pitch UI](#pitch-ui)) can also be placed on its own with
  its page's `pitcher` assigned. It is not part of the pitcher prefab because it also depends
  on `black.kit.vrcui` and TextMesh Pro Essentials.

A nested prefab instance stores its Udon variables as one table, so adding or removing
children of `HomePlate.prefab` can drop references held by instances (`frame` was lost
once). After such a change, compare the instance references with their source and run the
HomePlate validation below.

## Visual (model and motion)

The model is optional presentation. `BattingPitcherBehaviour` needs `strikeZone` (its Ball),
`AimSolver` and `ReleasePoint`; without `animator` it runs the same schedule unseen: the motion
start, the release from `ReleasePoint`, the ready and the next preparation all follow the
synced server times, and only the playback and the idle pose are skipped. No message is
logged for a missing model. The machine prefab is the standard visual. A Humanoid pitcher is
the same gimmick with another model, either with one motion, like the machine, or with several
[pitching forms](#pitching-forms) to choose from, like the Ballpark main pitcher.

To use another model with one motion, change only the following, all on the instance:

| Item | Machine (`BattingPitcherMachine`) | Humanoid with one motion |
|---|---|---|
| Model under `Visual` | `PitchingMachine.fbx` | A Humanoid avatar |
| Animator controller | `Pitch Idle` and `Pitching` states, no automatic transitions | The same two states |
| Apply Root Motion | Off | On |
| `animator`, `animationBall` | The model's Animator and its inner `Ball` | The avatar's Animator and a ball under its hand |
| `releaseOffsetSeconds`, `motionSeconds` | 4.0, 5.0 | From the clip |
| `ReleasePoint` | Where the inner ball is at the release frame | Where the hand ball is at the release frame |
| Bake Root Motion | Not needed (clear the baked arrays when switching from a Humanoid) | Run after every clip change |

The Ballpark main pitcher (`Assets/VirtualVenueBaseballComponents/Scene/Ballpark.unity`,
`HomePlateSet/SharedRig/BattingPitcherMachine`) uses a local Humanoid
(`Assets/VVBCPrivate/Development/Prefabs/Shinano pitching.prefab`, a licensed avatar in the private submodule)
with the assets package `VVBCBattingPitcher.controller` and its clips. In a clone
without that avatar the reference is missing and the pitcher runs without a model.

Configure the `BattingPitcherBehaviour` Udon component on the prefab root. Players
change the shared settings through the pitch UI (see [Pitch UI](#pitch-ui)); the Inspector
values are only the initial state:

- `speedKmh` (90-160, default 120), `spinRpm` (0-3000, default 2500) and `resetSeconds`
  (Reset Delay, 3-15 s, default 3) apply from the next pitch. Speed and spin are the 4-Seam's
  base values; every pitch type derives its own speed, spin, axis and wake from them and its
  build (see [Pitch types](ball-flight-model.md#pitch-types)). The pitcher starts **Stopped** and
  never pitches on its own at startup.
- `contactFallbackSeconds` (default 15) is the On Event fallback described below.
- The 3-by-3 courses are arranged from the batter's view: columns run from batter-left to
  batter-right and rows run from high to low (zone 1 top-left, zone 5 center, zone 9
  bottom-right), matching `StrikeZoneGeometry`. `courseColumn`, `courseRow`,
  `selectedCourse`, `selectedPitchType` and `selectedItemId` show the current choice.
- `ReleasePoint` is a fixed child of the prefab root, independent of the
  Animator. Assign the target HomePlate's `StrikeZoneBehaviour` to `strikeZone`.
  Its assigned Ball and the HomePlate geometry supply the pitcher target; no
  separate target Transform, width or height is needed.

The solver aims at the front edge plane, `plateDepth` from the rear tip toward
the pitcher. Columns use the plate's horizontal right axis from left to right
as viewed by the batter; rows run high to low. Each cell center uses one third
of the configured width and height, including `zoneCenterOffset`. The plane
normal points opposite the HomePlate forward direction.

The solver captures the settings, the playlist item and the transforms before each motion.
Changes made during a cycle take effect on the next one. If the solver cannot converge,
the pitcher still uses its best direction. The Rigidbody is a sibling of the
animated Humanoid; only the display ball follows its hand.

The HomePlate root is the rear tip of the plate, with local +Z toward the
pitcher and +X to its right. Height is world vertical. Place it with unit
effective scale and yaw-only rotation, including any parent Transform. For a
visual presentation, `Runtime/Prefabs/HomePlateVisual.prefab` is a
Prefab Variant using models and materials from `org.vvbc.assets`; the base
gimmick prefab does not include a home-base or batter-box model or Collider.
Use **Tools > VVBC > HomePlate > Validate Open Scenes** to report missing or
inconsistent connections and invalid plate poses. An unassigned Ball on the
generic prefab asset is expected.

`Runtime/Prefabs/Ball.prefab` contains the Rigidbody, collider, Pickup,
Manual Sync BallBehaviour, speed trail, world-space flight path and bounce and
wind sources. `Visual/BallModel` uses the assets package ball model; the wind and bounce
clips come from the scene's [common config](config-system.md). The trail appears at 80 km/h by default; the path records
actual flight and is cleared on Stage. Its threshold, sampling distance and
point limit are adjustable on BallBehaviour.

### Pitching forms

A Humanoid pitcher can have several motions, and the players choose one on the settings page
(**Details > Pitching form**). `formStates` lists them; an empty list is a machine or a model with one
motion, and nothing in this section applies to it. The bullpens keep the machine.

`PitchingForms.All` (`Editor/PitchingForms.cs`) is the one list: the settings page draws a button for
each form, and the menu command below writes them into the pitcher. Forms have a side and a number
(Overhand R1, Overhand L1, Underhand R1), so more of a kind can follow. To add one:

1. Put the clip beside the controller as `Pitch<State without spaces>.anim` (`PitchOverhandR6.anim`). It runs
   from the still set position to a still standing position after the follow-through, with the root
   transform baked into the pose (orientation, Y and XZ): the model itself never moves. Its axes
   are the pitcher's: origin at the middle of the front edge of the pitcher's plate, +Z toward home.
2. Add a row to `PitchingForms.All` (state, throwing hand, seconds to the release) and its name to
   `Editor/MenuTexts.tsv` (`pitchForm.`), in the same order; run `menu_texts.py`.
3. Run **Tools > VVBC > Pitcher > Set Up Pitching Forms** with the scene open. It adds the two controller
   states, the motion and its set pose (`<State> Idle`, the first moment of the same clip at speed 0),
   and writes `formStates`, `formLeftHanded`, `formReleaseSeconds`, `formMotionSeconds` and
   `formReleasePositions`, the last measured from the ball in the model's hand.
4. Rebuild the menu for the new button, connect it in the scene and link its network IDs again
   (see **Network IDs** in [Menu](menu.md#old-world-uis)). There is room for 15, in three lines; the synced number
   has four bits.

**Validate Open Scenes** and the pitcher's Inspector report forms that are not those of the table.

Runtime rules (`BattingPitcherBehaviour.Forms.cs`):

- The chosen form is shared state like the speed (bits 17-20 of the packed playlist state) and
  counts from the next preparation. The Owner captures it there, and it travels in the committed
  snapshot (`_pitchForm`), so every client plays the same motion to the same release point.
- The release point, the release time and the motion length are the form's own. `ReleasePoint`,
  `releaseOffsetSeconds` and `motionSeconds` are not used by a pitcher with forms.
- A left-handed form pitches the mirror image of every pitch type (`MirrorForLeftHand`), as a
  left-handed player does.
- The model is made as a right-hander: the glove on its left hand with the fingers inside scaled away,
  `animationBall` in its right hand. For a left-handed form the pitcher switches to the mirrored glove
  (`leftHanderGlove`) and ball (`leftAnimationBall`) on the other hands and swaps the scales of the
  finger roots. This happens only when the throwing hand changes.
- The ball in the hand is hidden while the real one flies or is held, and until the real one is staged
  for the next pitch: the hand stays empty after the release.
- After the motion its end pose stays. `setPoseLeadSeconds` (1 s) before the next pitch may be prepared,
  the model blends into the set pose of the chosen form over `setPoseBlendSeconds` (0.6 s). Each client
  times this itself from the schedule and the contact; nothing is synced for it. A new choice
  changes the set pose at once when no pitch is in play.

### Root motion of a single motion

The Humanoid Animator uses Apply Root Motion so the pitching motion retains its
translation and rotation. At the start of the next preparation the Behaviour
restores the Humanoid's local position and rotation captured at startup. This
prevents motion accumulating across pitches while preserving the placed parent
transform. The return to the set position can be visible if the clip's ending
pose differs from its beginning.

The ball release no longer depends on the clip. The pitcher releases at the
synced release time (`releaseOffsetSeconds` after the motion start); an Animation
Event on the clip is not used and the old `_OnPitchRelease` event was removed, so
delete it from copied clips. The controller's two states keep their automatic
transitions removed. If the animation is replaced, update `releaseOffsetSeconds`,
the fixed `ReleasePoint`, and run **Tools > VVBC > Pitcher > Bake Root Motion**
with the pitcher Udon component selected (Edit Mode). The bake stores the clip
length and the animator's local pose every `rootMotionStep` seconds so a client
that receives a schedule late can jump to the middle of the clip.

## Pitch playlist

The playlist holds at most `PitchPlaylist.MaxItems` (10) items. Each item is one packed
`int` (see `Runtime/Gameplay/Ball/PitchPlaylist.cs`): bits 0-8 course mask, 9-12 pitch type (the
`PitchType` id), 13-28 a 16-bit item id, 29-31 reserved. Its build is a second packed `int`
at the same index of the synced `_playlistBuilds`: parameters A, B and C in 10 bits each
(0-1022, so 0.5 is exact), unused parameters stored at 0.5. Every playlist operation (append,
edit, move, delete, shuffle, sanitize) moves or clears both arrays together; a freed slot
holds 0, so a new item never inherits an old build. Both arrays travel in the same
serialization. The order of the synced array is
the playlist order. A second packed `int` holds the count, a done bit per array index, the
mode (Random/Sequence), Start/Stop and the reset mode (On Event/On Timer). The next item is
always the first not-done item from the top, so no separate cursor is stored. The same `int`
holds the chosen [pitching form](#pitching-forms).

Pitch types are the ten `PitchType` ids, listed in id order by the UI. An unknown type
pitches as the 4-Seam. A course mask of 0 is kept and pitches to zone 5. An empty list
pitches the fallback 4-Seam (default build) to zone 5; it is not a list item and marks
nothing.

At each preparation the Owner reads the chosen item and its build, runs
`PitchPropertiesCalculator` with the current base speed and spin, and for a Rotating wake
(Knuckle) draws the initial phase once from its own phase seed, separate from the shuffle
seed (see [Ball flight model](ball-flight-model.md#rotating-wake-phase)). The resulting
speed, spin and wake go into the snapshot that the solver and the schedule use, so a later
playlist edit never changes a prepared pitch, and receivers never run the calculator.

- **Random**: the Owner shuffles the array itself (local seeded LCG; the result is synced),
  so the UI shows the real order. Every item is pitched once per lap. A new lap reshuffles
  when every item is done, when Random is selected, and on Start while nothing of the lap has
  been pitched. A multi-course item picks one of its courses at random for each pitch.
- **Sequence**: top to bottom, wrapping to the top. Switching modes starts a new lap from the
  next unconfirmed pitch; Random to Sequence keeps the current order.
- Add appends a not-done item with a new id and its build. Edit keeps the id, position and
  done bit and replaces type, courses and build in one save.
  Move Up/Down swap neighbours, and their done bits move with them. Delete removes the item
  and shifts the done bits. Ids never change and are not reused while present
  (`_nextItemId` is synced). Saving an item that another player deleted meanwhile appends it
  with a new id; a full list reports the failure and the UI keeps the draft.
- The chosen item is marked done in the same send that publishes its reservation. A send
  that finally fails gives the item back; an unconfirmed preparation marks nothing.

## Reset rules

The reset rule (`On Event` or `On Timer`) and the delay are captured into the committed
snapshot (`_resetOnTimer`, `_resetDelay`), so changing them only affects the next pitch.
The next pitch can be prepared once all of these hold:

- the motion has ended (`_readyTime`, also when the animator returns to the idle pose);
- **On Timer**: release + delay has passed;
- **On Event** (default): the first catch or ground bounce after the release + delay has
  passed. Later bounces never restart it. Without any contact, release + 15 s
  (`contactFallbackSeconds`) is used;
- the pitcher is running and the ball is not held (`BallBehaviour.IsHeld`: GloveHeld or
  HandHeld, including an unconfirmed local hold). Releasing the ball does not restart the
  timer: if it has already run out, the next pitch is prepared at once.

Every client detects the contact itself: a new hold after the release arrives through
`_OnBallPresentationChanged`, and a ground bounce through `_OnBallGroundContact`, which
`BallBehaviour.OnCollisionEnter` sends to its presentation listeners for every bounce on
`groundLayers` during a flight. The Owner also syncs the first contact time together with the
start time of its pitch (`_eventTime`, `_eventPitchStart`) so a late joiner or a new Owner
uses the same contact. Stop does not skip any of this: Start re-enters the same gate, which
still waits for the committed pitch's reset.

## Network synchronization

`BattingPitcherBehaviour` is Manual sync and the only synchronized state of the pitcher. It
syncs the settings (speed, spin, reset delay), the packed playlist and state, the id counter,
the committed pitch snapshot (id, start, release and ready server times, release position,
velocity and spin, its reset rule and its pitching form) and the first contact. Settings never alter a
committed snapshot; they apply at the next preparation. Settings and pitching are not owned
separately: there is no settings object.

- Any player may edit. A request (Start/Stop, mode, form, settings, item save/move/delete) is
  queued locally and Ownership is taken with `Networking.SetOwner`. Once Owner with a synced
  state (`OnOwnershipTransferred`, `_OwnerSettled` or `OnDeserialization`), the client
  applies the queue in order to the synced arrays and sends the whole state once. Item edits
  name the item by id, never by index. If someone else wins Ownership first, the queue is
  dropped and a pending save reports *interrupted*; concurrent edits converge to the last
  state sent. A failed send is retried `maximumSerializationRetries` times, then retried
  every 5 x `serializationRetrySeconds` until it succeeds, so Start/Stop always converges.
- Ownership is taken only by a client that has received the synced state. An Owner never
  receives the state, so taking Ownership without it would leave the queue unapplied for
  good (and the pitcher never ready). A late joiner may not get the state callback at all,
  so a client without it keeps its queue, asks the Owner with a network event
  (`ResendState`, which re-sends a known state) and takes Ownership when the state arrives.
  The request is repeated every 2 s, at most three times; Ownership moving between other
  players sends it to the new Owner. Unanswered, the queue is dropped and a pending save
  reports *unavailable*. Ownership that reaches a client without the state unasked (its
  Owner left) also drops the queue as *unavailable*. A dropped edit is never applied later,
  and each save token keeps its own result, so a failed save never reads as done after a
  later one succeeds.
- The Owner stages the ball, solves the aim, writes a snapshot starting
  `leadSeconds` ahead and calls `RequestSerialization`. The Owner starts that pitch
  only after `OnPostSerialization` succeeds for that snapshot's id and start time. A schedule
  that left the client is also played there after Ownership moved on, so every receiver and
  the sender play the same pitch. A failed send retries a bounded number of times with fresh
  times and a new id; after the limit the item is given back and the preparation is retried
  later.
- Every client, on receiving a new id, arms three delayed events from server
  time: motion start (plays `Pitching` from the elapsed position, restoring the
  baked root pose when late), release, and cycle ready. Events ignore themselves
  when their target time has not arrived, so a leftover event cannot disturb a newer
  pitch. Finished motions are not played.
- Every client launches its local ball flight at the shared release time with
  `BallBehaviour.LaunchPitchLocal`, advancing it by the lateness. Only the Owner then
  publishes the formal Pitch snapshot, carrying the same release time, so receivers
  and the Ball's own publication do not launch it again; a Stage older than that pitch
  cannot reset the flight. A new Owner publishes the Pitch only while the Ball
  still holds the Stage. Release velocity, spin and the seam-shifted wake come only from
  the snapshot; a non-Owner never runs the aim solver. The wake model and its data flow
  are in [Ball flight model](ball-flight-model.md).
- Cycle ready plays the idle pose on every client (a model with pitching forms has already returned
  to its set pose by a fourth event, `_OnReturnDue`). The Owner then enters one cycle gate
  (`TryAdvanceCycle`) from every trigger (Start, ready, contact, ball release, Ownership);
  when the gate is not open yet it arms a single check for the earliest time it can open,
  replacing a later one.
- Ownership changes only drop the Owner's unfinished preparation. The motion,
  release schedule and ball flight continue. A new Owner waits
  `ownerSettleSeconds` and until it has received a synced state before reserving a
  pitch. Schedules are ordered by start time rather than id, so an id reused from
  stale state is still accepted when newer, and repeats are ignored.
- Stop cancels only a preparation that has not been sent. A reservation in flight, the
  motion and the flight always complete.
- The Behaviour is never disabled (a disabled Udon Behaviour may not run delayed
  events); `Update` returns at once unless the aim solver is iterating. Delayed
  events that run early re-arm themselves for the remaining time.

Server time differences inside the gate use `ServerDelta`, which folds the 32-bit
millisecond wrap as `Networking.CalculateServerDeltaTime` does, so the gate can be tested
without the server clock.

## Pitch UI

`Runtime/Prefabs/PitchSettingsPage.prefab` is the UI itself: a 1280 x 720 (16:9)
`RectTransform` without a Canvas, carrying the `PitchSettingsBehaviour` Udon component.
Assign the pitcher's `BattingPitcherBehaviour` to its `pitcher` field. It can be placed as a
page inside any other Canvas; several pages may watch the same
pitcher. `Runtime/Prefabs/PitchSettingsPanel.prefab` is a standalone host: a World Space
Canvas (scale 0.0012, about 1.54 m x 0.86 m) with `GraphicRaycaster`, `VRCUiShape` and a
trigger `BoxCollider`, containing one page instance; set `pitcher` on that nested page.
The look comes from
`black.kit.vrcui` and the `black.kit.launchpadicons` icons (both VPM dependencies of core); VRCUI
prefabs are nested, never copied.

The page is drawn by `UnifiedMenuBuilder.BuildMachine`, for the menu's Batting page and for
`PitchSettingsPage.prefab` alike (**VVBC > Menu > Build Pitch Settings Page** rebuilds the prefab). Everything below is on one sheet, and the rarer settings on
a second one (**Details**):

- The pitch list (up to ten): number, type and a small map of its courses. Pressing a row chooses the pitch the
  right side edits; the chosen row has up, down and remove. **Add a pitch** adds one after the last. The next pitch is
  marked while the machine runs.
- Speed: a slider with − / +. The pitch's type (ten buttons) and its courses, a 5 x 5 grid in the batter's view whose
  nine middle cells are the strike zone; the courses outside it are balls.
- Details: the [pitching form](#pitching-forms) (only on the menu's page; "Machine" for a pitcher without
  forms), spin rate (default 2000 rpm), order (random or in order), what starts the next pitch (after a catch or on
  a timer) and the wait; then one row per parameter the chosen type uses, with the meaning of both ends.
- An edit is a local draft, sent as one request `commitDelaySeconds` after the last change (Udon has no
  pointer-up event); there is no save button. A full list, a refused or an interrupted change shows its reason.
- State (in the menu's language): stopped, waiting for the hit (seconds to the fallback), resetting
  (seconds until the next pitch can be *prepared*, not the pitch itself), somebody holds the ball,
  preparing (elapsed time), the pitch is scheduled (seconds to the
  committed motion start, the only true start countdown) and synchronizing. Values are computed
  locally from the synced state; nothing about the display is synced. The page's `Update`
  refreshes them every `displayInterval` only while the page is active, and rewrites the
  seconds only when the shown tenth changes. Playlist rows are rebuilt only on state
  changes, and a reshuffle never scrolls the list.

Tabs, scroll position, drafts and countdowns are local. The UI never writes the pitcher's
synced fields; it calls the request methods.

The scene-independent Ball integration fixture uses a disposable Unity preview
scene. Run the following to check Stage, Pitch, Hit, reset and snapshot
reconstruction. It supplements the T# tests and does not replace ClientSim or
multi-client VRChat validation.

```powershell
isuzu-unity-cli call execute_code --file Tools/VVBC.Toolchain/Fixtures/BallIntegration.cs.txt
```

## Strike result and phantom

`Runtime/Prefabs/HomePlate.prefab` is a reusable core prefab. Place its root at the rear
tip of home plate, with forward pointing toward the pitcher. The root's
`StrikeZoneBehaviour` provides plate depth, width, and the bottom and top
heights above the plate surface. Heights can be changed during play; the
crossing component copies the dimensions and pose when a pitch is released.
The front edge is at `plateDepth`, and pitches are judged there (since 2026-12-27; before, at
half that distance): a pitch is a strike when any part of the ball touches the zone's rectangle on
that plane. The strike zone frame, the ball phantom, the pitcher's aim and the catcher's target
are on the same plane, so what the frame and the phantom show is what was judged. Where the ball
goes behind the front edge no longer matters; a pitch that bounces on the plate behind it has
passed the front edge and is not a bounced pitch. Height is measured in the world's vertical
direction.

`StrikeZoneFrameBehaviour` draws the frame from the zone's own values (`frontOffset` 0 = on the
judgment plane). The white line is centred on the zone's edges. Its black border, a second
LineRenderer (`Border`, width and colour on it), runs just outside the white line and is off until
the player turns it on ([Settings / Ball](ball-visibility.md#strike-zone-frame-border)). The frame is
redrawn only when the batter or the batter's height changes; it then redraws the
[broadcast's frame](broadcast-camera.md#strike-zone-frame) of the same zone (`follower`) and tells
`shapeListener` (`_OnZoneFrameChanged`, the [TIME cross](batter-box-match.md#displays)).

The default vertical zone follows MLB's 2026 ABS proportions for a 1.80 m
batter: bottom at 27% (0.486 m), top at 53.5% (0.963 m), for a 0.477 m zone
centered at 0.7245 m above the plate origin. The Contact Zone has its own local
position and half extents; changing the strike zone does not move it. This is a fixed,
height-based approximation; MLB's traditional umpire-called zone is determined
from the batter's stance and body landmarks.

The prefab's `BallPhantom` uses the assets package's `Ball.fbx` mesh and core's
`Runtime/Materials/MT_BallPhantom.mat` material. Its `meshDiameter` is 0.0720021948 in the mesh's
unscaled coordinates. If replacing the mesh, set `meshDiameter` to the new
mesh's unscaled diameter. The three display colours, including alpha, are
adjustable on the behaviour. The ball's SphereCollider supplies
the displayed diameter and geometric radius, including its world scale.

The Ball prefab binds its own `ballCollider`. Place Ball and HomePlate as
independent scene instances and assign the BallBehaviour to the HomePlate's
`ball` field. The Editor connects BatContact, PitchCrossing and Ball's
`motionObserver` through the T# prefab authoring data. A Ball already assigned
to another observer is reported instead of being silently reassigned. Configure `groundLayers` to include
ground and mound colliders but exclude the bat and backstop. In the local
Sandbox the ground plane uses Environment; the backstop remains on Default.
The Sandbox assigns the mesh from `org.vvbc.assets` on the prefab instance.

`BallBehaviour.Launch` snapshots and starts the observer, sends it the
same fixed-time samples used by flight history, and reports ground contacts.
The observer judges where the ball crosses the front edge (`resultCrossing`, equal to
`frontCrossing` except for a bounced pitch, which has only the predicted front crossing);
it displays the previous phantom until a new result is available. A future
contact source can call `NotifyContact` with the pre-contact time, position,
velocity and angular velocity, or `NotifySwing` to change the display colour
without changing the geometric result. Contact detection is provided by the
separate optional component described below.

The optional local Bat Contact connection and its setup, tuning and validation
are described in [bat contact](bat-contact.md). The Ball
uses the [network prototype](ball-network-prototype.md) to share committed snapshots.
