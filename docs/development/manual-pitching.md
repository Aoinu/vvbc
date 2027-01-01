# Manual pitching (Phase 2: every pitch type)

A VR player standing on a mound pitches any of the ten pitch types with a real throwing motion.
The right stick picks the type, the throwing controller passing the **release plate** decides
whether a release is a pitch and where on the plate gives the control score, its speed decides
how fast (times the type's multiplier), its palm's twist about the arm slot against the type's ideal twist and
the release timing decide the quality, and the HMD forward picks the course. Every pitch leaves
from the mound's fixed release point `P0`, the point the solver aimed from, never from the held
ball or the player's body. Phase 2 pitches every type with its default build: no pitch builder,
abilities or choice of 3-4 registered types yet.

**VVBC Main Menu.** The pitching rows of the [Main Menu](menu.md#pages)'s Pitch & throw page are a
`ManualPitchPanelBehaviour` that serves every mound in `mounds` (each one's `statusListener`): the
release plate's position (`ResolveReleasePlate`: `P0` after the release range, seen from the
pitcher's plate) and Reset, which puts the plate back on its default position. The plate itself is
moved on the mound, by grabbing it ([Moving the release plate](#moving-the-release-plate)). Its PITCHER MODE switch chooses between
standing on the mound and [rubber contact](#rubber-contact). Mounds
have no world panel; Recall Ball is the mound's world switch. The timing cap stays the player's own
([player settings](#player-settings)) but is not on the menu.

T# source in `Packages/org.vvbc.core/Runtime/Gameplay/Ball` is authoritative.

| Code | Responsibility |
|---|---|
| `Ball/ManualPitchMath.cs` | Pure math: pitching frame, the fixed release point `P0` (`FixedReleasePoint`), the fixed 4-Seam axis, the smoothstep, arm direction, control direction, HMD ray and smoothing, and written-out quaternion helpers (the T# test runner does not model Unity's quaternion externs). |
| `Ball/ManualPitchQuality.cs` | Pure functions of the types: ideal flight per hand, common failure mode, arm slot (form display) and slot axis, twist about the slot axis, pose and final quality, blend (Knuckle wake included); `PitchQuality` (one release's quality) and `ManualPitchCourse` (a solved course with its type). |
| `Ball/ManualPitchBehaviour.PoseFeedback.cs` | The pose guide at the release plate, the last pitch's palm laid over it, and the live twist diagnostic. |
| `Ball/ManualPitchBehaviour.PitchTypes.cs` | The mound's type selection (right stick; refused while a course is locked), the type tooltip beside the course cursor, per-type builds and quality settings, courses per type. |
| `Ball/PitchPropertiesCalculator.cs` | The physical definition of every type (shared with the batting pitcher): also `SpeedMultiplier` and `MirrorForLeftHand`. |
| `Ball/ReleasePlateMath.cs` | Pure math of the release plate: plate frame, segment crossing, early-release prediction, position score, binary timing cap, maximum and random control error. |
| `Ball/ManualPitchBehaviour.cs` | Mound component (local, no sync of its own; see [manual pitch sync](manual-pitch-sync.md)): mound trigger, pitcher-mode state, fixed release point and release plate, throwing-controller sampling and crossing, auto release, cursor, glove-hand lock, solver, release resolution, control, feedback, debug. |
| `Ball/ManualPitchBehaviour.Rubber.cs` | [Rubber contact](#rubber-contact): the pivot foot on the pitcher's plate decides whether a player ready on the mound is in pitcher mode. |
| `Ball/ManualPitchPlayerSettingsBehaviour.cs` | The local player's settings for every mound: the timing cap and the PITCHER MODE choice (PlayerData) and sharing a set release plate with every mound. |
| `Ball/ManualPitchBehaviour.Calibration.cs` | The player's release plate position: moving the plate by its grip, the hold that sets it, cancel, reset, the view of the move, PlayerData persistence. |
| `Ball/ReleasePlateGripBehaviour.cs` | The plate's grip (a VRCPickup): hands its pickup events to the mound. |
| `Ball/ManualPitchPanelBehaviour.cs` | The menu's pitching rows (Pitch & throw page) and the values shown on the Pitching page: release plate position, guide, Reset and the pitch types. |
| `Ball/BallBehaviour.Fielding.cs` | Single release gate (Pickup Use / Drop / the mound's auto release, `AutoReleaseHand`), pitch-or-throw branch, launch (a pitch from the mound's `releasePosition`, `P0`), release re-assertion. |
| `Ball/BallBehaviour.Network.cs` | `HandPitch` snapshot kind. |
| `Ball/Fielding/FieldingMath.cs` | `SampleMotion` / `EstimateArmMotion`: the arm sampler (no speed rejection, gap restart; weighted speed and direction of the newest three segments) shared by ThrowAim (throws) and the mound (pitches), both from the throwing controller. |

The Behaviours live in `Ball/` because the mound needs the Ball, the aim solver, the strike
zone and the glove, and Tsukimi compiles a Behaviour with its own folder and the folders below.

## Responsibilities

The Ball keeps possession, ownership, launch and network, as before. The mound decides,
when the Ball reports a release, whether it is a pitch and with which flight. The releasing
client decides the final flight, and receivers use it; hand pose and the release plate position are never
re-evaluated over the network. Nothing is published before the release
([manual pitch sync](manual-pitch-sync.md)).

```text
OnPickupUseUp (after Use down) --+
OnDrop --------------------------+
mound auto release (AutoReleaseHand, plate crossed + N frames) --+--> TryReleaseBall (once per hand hold)
                                        |
                                        v
                       manualPitcher.ResolveRelease(...)
                         | true                       | false
                         v                            v
              HandPitch: pitch flight + wake     existing ThrowAim throw
                         \                            /
                          LaunchRelease -> QueueSnapshot (existing network)
```

A release that is not recognized as a pitch stays the ordinary throw (`ThrowState`). In pitcher
mode that throw offers only the targets whose `TargetBehaviour.allowDuringPitcherMode` is on:
first, second and third base (pickoff throws), never HomePlate, so a failed pitch is never thrown
home as a throw. With no allowed target in range it is the usual no-target throw. The Ball passes
the local mode to ThrowAim (see [Fielding: throw targets](fielding-system.md#throw-targets));
nothing about it is synced, and the recognition itself is unchanged.

## Pitcher mode

`ManualPitchBehaviour` sits on the mound's trigger collider (Default layer, no new layer).
Pitcher mode is on while all of these hold: the local player is inside the trigger
(`OnPlayerTriggerEnter`/`Exit`), is in VR (read at enter), wears the glove
(`GloveBehaviour.equipped`), the mound has a `strikeZone` whose `ball` is set, and pitching is not
held. On the main field (`fieldMode`: the MatchManager's `FieldModeAdapterBehaviour`; on a
[local practice lane](local-practice-lane.md) the lane itself, which holds pitching unless the
player turned Pitching on) pitching is held while the live play has a batted ball whose batter-runner is not ruled
yet, safe or out (`PlayRules.BatterRunnerOpen`): the mound then acts as if its trigger were gone, so
a release is an ordinary throw (home included) and never a pitch. The source tells the mound when
this changes (`RegisterPitchingHeldListener`, `_OnPitchingHeldChanged`); nothing is polled. While the
local player is inside the trigger, `Update` compares the glove's `equipped` and `throwHand`
each frame (field reads); outside it returns at once (29 Udon steps, 1 extern, held by
`IdleUpdateOutsideTheMoundCost`). There is no position polling.

Each mound has its own `strikeZone` (its HomePlate) and its own `BallAimSolverBehaviour`;
the active mound registers itself on that HomePlate's Ball (`SetManualPitcher`) and clears
it on leaving (`ClearManualPitcher`, only if it is still the registered one).

States (local only): `Inactive`, `Targeting`, `Solving`, `LockedReady`. Leaving the mode
clears the lock and the cursor and lets a held release plate go (it goes back); it never drops,
stops or moves the ball. Every release (pitch or throw) returns to `Targeting` while the mode holds.

### Rubber contact

The conditions above make the player **ready** on the mound (`state` is not `Inactive`). By default
(PITCHER MODE: Mound) being ready is pitcher mode, and this section changes nothing. With PITCHER MODE:
Plate (issue #127, for foot tracking; VRChat has no documented way to tell whether feet are tracked, so
the player chooses) a ready player is in pitcher mode only while the **pivot foot** touches the pitcher's plate: the foot on the throwing arm's
side, right for a right-hander and left for a left-hander (`PivotFoot`, from the glove's throwing hand). The other
foot is never read, so standing on the rubber with it alone is off the rubber.
Otherwise `offRubber` is on:

| | Ready, off the rubber | Pitcher mode |
|---|---|---|
| Type, cursor, lock, the catcher's lead, the default course | as in pitcher mode | yes |
| Recall Ball | yes | yes |
| A release | an ordinary throw, to home and the catcher too (`ReleasedOffRubber` only frees the lock) | a pitch, or a throw to a base |
| Release plate, its grip and the pose guide | hidden (a plate being moved stays) | shown |
| The hand passing the release plate | no crossing | a crossing |

Elsewhere in this document "pitcher mode" means ready for the first two rows and pitcher mode proper for
the others. Both choices share every condition above: outside the mound, on desktop, without the glove or
while pitching is held the foot is not read at all.

The tutorial's mound (`guided`, set by its lane) is always Mound, whatever the player chose: its lesson is
about a release plate that Plate would hide. The choice itself is not changed.

**Contact.** `TrackRubberAt` reads the pivot foot's ankle bone once per frame while ready. It touches within
`rubberMargin` (0.10 m) around the rubber (`rubberWidth` x `rubberDepth`, 0.61 x 0.15 m) and up to
`rubberHeight` (0.20 m) above it. `MoundCenter` lies on the rubber's front edge, so its centre is
`rubberBehindCentre` (0.076 m) behind it. Once touching, it keeps touching `rubberKeepMargin` (0.03 m) farther
out and up. Pitcher mode starts after it touched for `rubberEnterSeconds` (0.15 s). All are first values,
to be tuned on devices. When the throwing hand changes on the mound, pitcher mode ends until the new pivot foot
touches.

**Leaving.** The pivot foot usually leaves the rubber before the ball leaves the hand. When it
touches no more, its place decides (`FootZone`):

| Case | |
|---|---|
| It is behind the rubber or beside it | pitcher mode ends at once |
| The throwing hand holds no ball | ends at once |
| It is toward home, or lifted above the rubber, with the ball in the hand | stays on for `rubberGraceSeconds` (0.5 s): the pitching motion |
| The hand has crossed the release plate in this hold | stays on until the release or the auto release, wherever the foot is |
| It touches again within the 0.5 s | goes on, without the 0.15 s |
| The 0.5 s are over, the ball is released, or it goes behind or beside the rubber | ends |

A foot both ahead of the rubber and beside it counts as toward home. When pitcher mode ends the ball stays in the
hand and ThrowAim's targets change at once (`_UpdateAimPitcherMode`); a crossing is forgotten. The lock stays, the
pitcher's own and the catcher's lead alike, until any release, leaving the mound or pitching being held. The last
pitch's result, its palm and the arrival measurement stay too.

**Sync.** The [catcher lead](catcher-lead.md)'s authority follows ready, not contact, and contact never calls `Notify`:
feet cause no serialization.

**No feet.** Without the pivot foot's bone (`GetBonePosition` gives zero) the mound works as with PITCHER MODE: Mound, and the
menu says so.

A pickoff with the pivot foot on the rubber can still be a pitch (the arm's direction never refuses one); stepping off first
makes it a throw.

## Moving the release plate

The player owns one thing here: **where the release plate stands**, that is the depth, height
and side of the fixed release point `P0` the plate is centred on. It is an offset from the
mound's `ReleaseAnchor` (toward the plate, up, toward the throwing arm's side), limited to the
[release range](#release-range) (see [Launch point and direction](#launch-point-and-direction)).
Nothing has to be set before pitching: a player who never moved the plate pitches from the
**default position** (`defaultReleaseFromRubber`, default `(0.3, 1.6, 0.5)`: 0.3 m to the arm side
of the anchor's line, 1.6 m above `MoundCenter`, a 0.5 m extension; limited to the range like any
other position; to be tuned on device).

**Grabbing the plate.** The plate carries a grip, `PlateGrip`: a `VRCPickup` (6 cm sphere, 9 cm
trigger collider, `AutoHold = No`, interaction text `Move release plate`, local, nothing synced)
that rests on the plate centre. It is there in pitcher mode while the throwing hand holds no ball
and no pitch of this mound is being followed, and either hand may take it. Pickup events reach
only the Behaviours on the pickup's own object, so `ReleasePlateGripBehaviour` on the grip hands
them to the mound (`_OnPlateGrabbed`, `_OnPlateDropped`, `_OnPlateUseDown`, `_OnPlateUseUp`).

While the grip is held (`Adjusting`):

- the plate follows the grip every frame (`MoveAdjustAt`): no snapping, the grip's rotation is
  ignored (the plate stays upright, facing home), and each axis stops at the release range
  (`AMovedAndSetPlateSetsP0OnEveryAxis`, `TheReleaseRangeStopsAMovedPlate`);
- the view shows the plate's outline (`plateOutlineColor`; `plateLimitColor` while the range stops
  the plate), the release range as a box (`Feedback/ReleaseRange`), the hold gauge's track around
  the grip and a label above the plate: `Hold trigger to set` and the plate's position as the
  menu shows it (height, side, extension from the pitcher's plate). These are shown whatever
  `showReleaseFeedback`;
- a locked course is released and none can be locked (`MovingThePlateDisablesTheLock`,
  `GrabbingThePlateReleasesTheLock`), the crossing and its auto release are forgotten, the pose
  guide and the type tooltip are hidden, the type is not switched, and a release is a throw
  (`moving the release plate`).

**Setting it.** Holding the **trigger of the hand that holds the grip** (the grip's pickup Use) for
`plateConfirmSeconds` (1 s) sets the plate: the gauge (`Feedback/ReleasePlate/Gauge`, radius
`plateGaugeRadius`) fills clockwise from the top as the pitcher sees it, and letting the trigger
go before it is full starts over at zero. When it is full the plate stays where it is, the grip is
let go by the mound (`VRC_Pickup.Drop`) with a haptic pulse in that hand, the position is saved to
PlayerData and handed to every other mound of the scene at once
(`ManualPitchPlayerSettingsBehaviour.ShareCalibration` → `AdoptCalibration`: the same values, no
PlayerData write), so one plate position serves every mound. No sound is played.

**Letting go is cancelling.** Letting the grip go before the gauge is full puts the plate back
where it stood (`Not set: the release plate went back.`, `LettingTheGripGoPutsThePlateBack`). The
mound lets the grip go itself, with the same result, when the player leaves the mound or the
throwing hand changes.

**First-time hint.** Until the player has set the plate once (no stored release offset) the label
above the plate reads `Grab to move` in pitcher mode. It is a child of `Feedback/ReleasePlate`, so
it is hidden with the plate when `showReleaseFeedback` is off. The tutorial's mound (`guided`) does not
show it: the [tutorial](tutorial.md) points at the plate itself.

**Reset.** The menu's Pitch & throw page has one button, **Reset**
(`ManualPitchPanelBehaviour.ResetReleasePlate` → the mound's `ResetReleasePlate`): the plate goes
back to the default position at once, without a hold, on the mound the player pitches on (else
the nearest); the reset is saved and handed to every mound like a set plate, and a plate being
moved is let go (`ResetPutsThePlateBackOnTheDefaultPosition`).

**The other throwing hand.** The offset is the arm side's, so changing the glove's throwing hand
keeps the plate and mirrors it across the anchor's line (`TheOtherThrowingHandUsesThePlateMirrored`).
`vvbc.pitching.calib.hand` is still written (the hand the plate was set with) but no longer
decides whether the plate is used.

**Stored data.** The PlayerData keys are those of the former calibration, unchanged (version 1):
`vvbc.pitching.calib.version` (1), `vvbc.pitching.calib.hand`, `vvbc.pitching.calib.position` and
the release offset `vvbc.pitching.calib.releaseSet` / `releaseForward` / `releaseUp` /
`releaseSide` (metres from `ReleaseAnchor`). A reset stores `releaseSet = false`.

```text
r = the plate centre seen from a chest standing on MoundCenter      stored: vvbc.pitching.calib.position
    (right, up, forward in the pitching frame; the chest is the local avatar's chest height above
     its feet, 1.2 m without a chest bone: ManualPitchMath.SlotPosition)
```

`r` gives only the **arm slot**, and only with `poseFollowsArmSlot` (the axis the twist is judged
about, see [Pose quality](#pose-quality-band-about-the-ideal-arc); mirrored for the other hand
than the one the plate was set with, straight up until the plate was set or reset once). Nothing
else reads it.

Every stored value with a valid hand and a finite position is used again, so no player has to
set the plate again after this change (`ARightHandedPlateIsKeptAndRestored`,
`AnyFiniteStoredCalibrationIsRestored`): a calibration saved with a release offset keeps its
plate; one saved before the release offset existed (or reset) uses the default position; one
saved before `releaseSide` existed reads its side as 0 (limited to 0.1 m);
`vvbc.pitching.calib.rotation` of an early calibration is never read nor deleted. The plate is
neither set nor reset until the stored values have been read for the local player (`_RestoreNow`,
once; `SettingIsRefusedBeforeThePlayerDataIsRestored`). A mound reads them in `OnPlayerRestored`;
a mound that starts after that event (a [local practice lane](local-practice-lane.md)'s,
instantiated at the lane's Start) never receives it, so its Start reads them when its
`playerSettings` has already been restored (`ManualPitchPlayerSettingsBehaviour.restored`,
`_RestoreIfMissed`). Either order reads them exactly once.

The plate position lives on the mound and in PlayerData only. Staging, recalling, releasing or
resetting the ball never touches it (`BallResetsKeepTheCalibration`).

**Difference from the earlier specification (changed on purpose).** The plate was placed by a
calibration started from the menu (Start Calibration, then the empty throwing hand's trigger at
the release point, with `Feedback/IdealMarker` following the controller), a pitch needed a
calibration of the current hand (`no calibration`), and the other hand could not use it. Players
did not find the button or understand the steps, so the plate is now moved where it stands. The
trigger record, its marker (the `idealMarker` field stays, unused, so that the object references
of scene instances keep their places), the draft and its preview text, and the menu's Start / Stop
Calibration were removed.

## Pitch types (Phase 2)

All ten types of [Ball flight model: pitch types](ball-flight-model.md#pitch-types) are pitched
by hand, each with its **default build** (A, B, C = 0.5; `ManualPitchBehaviour.BuildFor`, kept
per type in the playlist's packed form so a later ability builder can replace a build without
touching the selection). With the perk system, only the types of the pitcher's repertoire can be
selected ([Pitch Repertoire](player-perks.md#pitch-repertoire-pitching-ids-2061--2071-2073);
implemented 2026-12-14).

| ID | Type | Default build | Speed x 4-Seam |
|---|---|---|---|
| 0 | 4-Seam | - | 1 |
| 1 | 2-Seam | A 0.5 | 0.97 |
| 2 | Sinker | A 0.5, B 0.5 | 0.95 |
| 3 | Cutter | A 0.5 | 0.945 |
| 4 | Slider | A, B, C 0.5 | 0.855 |
| 5 | Sweeper | A 0.5 | 0.84 |
| 6 | Curve | A 0.5, B 0.5 | 0.735 |
| 7 | Split | A 0.5 | 0.89 |
| 8 | Change | A 0.5, B 0.5 | 0.805 |
| 9 | Knuckle | A, B, C 0.5 | 0.65 |

### Selection and type tooltip

The **right stick up and down** (`InputLookVertical`, whichever the throwing hand) selects the
type: up the previous, down the next, wrapping between the 4-Seam and the Knuckle
(`invertPitchSelect` swaps them if a client reports the stick the other way; not yet checked on
real controllers). A deflection past `pitchSelectDeadZone` (0.5) switches once; the next switch
needs the stick back within `pitchSelectNeutral` (0.2). Only in pitcher mode (so on the mound, in
VR, glove worn) and not while the release plate is moved; the ball need not be held. The input is only read:
the mound never changes VRChat's locomotion, jump or camera settings. The selection is local,
starts at the 4-Seam, is kept across pitches and is never synced.

**No switch while a course is locked** (decided and implemented 2026-12-14). In `Solving`
and `LockedReady` the stick changes nothing: the type is the one the course was locked with
(the pitcher's own or a [catcher lead](catcher-lead.md)'s) until the lock ends (glove-hand
trigger, a release, the catcher's cancel). A deflection is still consumed (the next one needs the
stick back to neutral) and flashes the tooltip red (see below); nothing is solved. To pitch
another type the pitcher unlocks, switches and locks again. Difference from the earlier
specification (changed on purpose): a switch while locked solved the same target again for the
new type (see [Lock and solver](#lock-and-solver)).

**Repertoire** (implemented 2026-12-14, device check pending). With the perk system
the stick cycles only through the local player's repertoire, in its slot order, wrapping; with a
single type (the Pitch Repertoire Debuff) the stick changes nothing. The mound copies the
repertoire into its own array when it reads the perks (`ReadPerks` → `CopyRepertoire`, at pitcher
mode start and on `_OnPerksChanged`), so a switch reads only its own fields. When the selected
type leaves the repertoire, the selection goes to the 4-Seam (`KeepSelectionInRepertoire`, first
in `OnPerksChangedAt`, before the courses are solved again; a lock keeps its target); a release
whose type is already fixed is not changed.
This forced switch is the only way a locked course changes its type (the stick cannot, above),
and it keeps the lock (decided 2026-12-14): the course is solved again for the 4-Seam.
A lead whose type is not in the repertoire is refused (`LockToLeadAt` returns false; see
[catcher lead](catcher-lead.md)). Without the perk system all ten types stay selectable. The
tooltip adds the position in the repertoire after the code: `SL 2/4` (the code alone without the
perk system; `TypeTooltipText`, `SL <size=60%>2/4</size>`). The slot and the slot count are part
of the tooltip's look key, and `KeepSelectionInRepertoire` refreshes it when the type is kept, so a
changed slot count shows at once.

#### Type tooltip

Decided and implemented 2026-12-14; the prefab objects, textures and materials are built by
`VVBC/Manual Pitch/Build Type Tooltip And Aim Outlines` (`Editor/PitchTypeTooltipBuilder.cs`) (design images: course plane from the pitcher's and the
catcher's view). The selected type is shown where the pitcher aims, by a **type tooltip** on the
course plane just above the course cursor, and no longer above the release plate:
`Feedback/PitchTypeLabel` and its fields (`showPitchTypeLabel`, `pitchTypeLabel`,
`pitchTypeLabelFontSize`, `pitchTypeLabelOffset`) are removed. The release plate keeps only the
pose guide. Local only, never synced; other players see nothing.

- **Text**: the type code of the [batting result panel](batting-result-panel.md#pitch-type-estimation)
  (4SFB, 2SFB, SNK, CUT, SL, SWP, CB, SPL, CH, KN), plus the repertoire position with the perk
  system (`SL 2/4`, the position at 60 % of the code's size). The codes move to `PitchType.Code`
  (`Ball/PitchType.cs`, a `switch`, no new static array); `PitchTypeEstimator.Code` returns it, as
  the Ball folder cannot read the estimator's folder.
- **Object**: `Cursor/TypeTooltip`, a child of the cursor root, so it moves and turns with the
  cursor (`PlaceCursor`) at no extra per-frame cost, faces the pitcher like the reticle and is shown
  and hidden with it. Children: `Border` and `Fill` (Unity Quads, `VVBC/Unlit Transparent`):
  `Fill` uses `type_tooltip_fill.png` (the white rounded rectangle with its downward tail, eroded
  18 px) and `MT_TypeTooltipFill`; `Border` uses `type_tooltip_border.png`, only the ring of the
  same shape (its inner 8 px under the fill, so nothing of it shows through the translucent fill),
  and `MT_TypeTooltipBorder`. `Lock` (Quad, generated `tooltip_lock.png` padlock,
  `MT_TypeTooltipLock`), `Text` (TextMeshPro, LiberationSans SDF, bold, centred in the area right
  of the padlock: 0.17 m from the left edge to 0.04 m from the right, 0.41 m wide, auto-sized from
  the 0.13 m cap height down to 40 % so a code with its slot, such as `4SFB 6/6`, fits). The parts
  share the transparent queue, where Unity sorts by distance to each renderer's centre, so their
  `sortingOrder` is set: Border 0, Fill 1, Lock 2, Text 3. No colliders, Default layer; a ball
  passes through it. The textures and the prefab objects are generated
  (`Editor/PitchTypeTooltipBuilder.cs`).
- **Size** (set on the children in the prefab, like ThrowAim's markers; they scale with
  `cursorSize`, 1.0 in the prefab and every instance): panel 0.22 m high and one fixed width,
  0.62 m (decided 2026-12-14; Udon cannot measure TextMeshPro, so the panel is not sized at run
  time, and TextMeshPro's own auto-size fits the text); code cap height 0.13 m (about 0.4° from the mound, close to the result
  panel's 0.5°); tail 0.05 m, its tip 0.03 m above the reticle's top tick. To be tuned on devices.
- **States**, written by one small method (`ApplyTypeTooltip`) only when the type, the lock state,
  the repertoire or the denial changes, never per frame: colours with a `MaterialPropertyBlock`
  on `Fill`, `Border` and `Lock`, the text colour on the TextMeshPro.

| State | Fill | Border | Text | Lock |
|---|---|---|---|---|
| FREE (`Targeting`) | `tooltipFillColor` (0.055, 0.07, 0.10, 0.84) | (1, 1, 1, 0.75) | white | hidden |
| Locked (`Solving`, `LockedReady`) | `lockedCursorColor` (the cursor's) | (1, 0.95, 0.69, 1) | (0.10, 0.08, 0.03, 1) | shown |
| Denied (stick while locked) | `tooltipDeniedColor` (1, 0.3, 0.3, 1) | (1, 0.82, 0.82, 1) | white | shown |

Denied lasts `tooltipDeniedSeconds` (0.3 s) and returns to Locked by one delayed event; a denial
counter makes an earlier event stale, so a second deflection restarts it. `Solving` looks like
`LockedReady` (it lasts a few frames). `showTypeTooltip` (on) hides the tooltip. Its objects are
also found at `Start` by path, as the other feedback objects are (instances override the Udon
table; see [Prefab and scene setup](#prefab-and-scene-setup)).

Tests to change with it (`ManualPitchBehaviour.PitchTypes.Tests.cs`):
`TheLabelSitsAboveThePlateAndFollowsItsSize` becomes a tooltip test (code and repertoire text,
the three states and their colours, shown only with the cursor, hidden while the plate is moved and with
`showTypeTooltip` off); a new test that the stick changes neither the type nor the lock in
`Solving` and `LockedReady` and starts a denial; `ASwitchSolvesTheLockAgainAndTheAimFollowsTheQuality`
reaches the other type by unlock, switch and lock (the aim still follows the quality), and the
repertoire's forced 4-Seam keeps the lock and solves it again. `PitchType.Code` gets the code
test that `BattingResultPanelBehaviour.Rules.Tests.cs` has now.

The type of the last pitch is shown separately, in the panel's result (`PITCH  <type>`), `TYPE`
line and debug label.

### Type of a release

The release's type is fixed **at the hold's actual plate crossing** (`_crossType`), with the course
ready for it then; a switch after the crossing (before the auto release) changes nothing of that
release (`TheCrossingFixesTheTypeOfTheHold`). An **early** (predicted) release takes the type
selected at the release. Either way a release uses only a course solved for that same type
(`CourseFor`): a lock or default course of another type is never mixed in; without one the
release is a throw (`not locked`).

### Ideal flight of a type

`ManualPitchQuality.IdealProperties` uses `PitchPropertiesCalculator` for each type's
unit axis and pitch-local wake. The mound's 4-Seam rpm sets the base spin
(`min(fourSeamSpinRpm 2200, maxFourSeamSpinRpm 2800)`; 2200 is the Spin perk standard). The 4-Seam ideal and the
common failure flight both use the same wake as the batting pitcher. A Rotating wake (Knuckle) gets its initial phase when the course is solved, from the mound's
own seed (`PitchPropertiesCalculator.PhaseFromSeed`, as the batting pitcher), so the solver aims
with the phase the pitch is released with; a default course used by a Knuckle is solved again
after that release, for a new phase.

Both pitching modes use the calculator's fixed 4-Seam axis (right-hander
`(-0.8660254, 0.5, 0)`), which produces Magnus break 30 degrees toward the arm side.

**Left-handers** are the mirror image across the pitch-local y-z plane
(`PitchPropertiesCalculator.MirrorForLeftHand`): the spin, an axial vector, keeps x and negates
y and z; a wake direction or Rotating wake axis, an ordinary direction, negates x; a Rotating
phase becomes `pi - phase`, because the force turns the other way about the mirrored axis. Then
the whole force (Magnus and SSW, Knuckle included) is the mirror image at every moment
(`ALeftHandersFlightIsTheMirrorImageForEveryType`). The 4-Seam axis gives the left-hander's
`(-0.8660254, -0.5, 0)`, 11-5 o'clock.

### Pose quality (band about the ideal arc)

Only the **twist** of the throwing hand is judged: how far its palm is turned about the
**slot axis** `s`, in the **release plate's axes** (right, up, toward the plate: `PlateFrame()`,
the yaw of the plate's normal). The snap (bending the wrist, which tips the palm along the slot
axis) is free: down without a limit, on past straight down to the palm facing away from the
plate, and up to the snap limit; turning the hand sideways (about the palm normal), where the
fingers point and how far forward the hand is never count. Each type has an **ideal twist** in
degrees; Inspector arrays on the mound, indexed by `PitchType` id (their header lists the ids):
`poseEvaluation`, `idealTwistAngles`, `poseGoodAngles`, `poseBadAngles` (plain arrays; a missing
entry evaluates nothing or reads 0). Each mound also has `poseFollowsArmSlot` (off) and
`poseSnapLimit` (50 deg); a value not in an instance table takes the program default.

```text
s       = (0, 1, 0)                    straight up (default: poseFollowsArmSlot off), wherever
                                       the release plate stands
        = normalize(r.x, r.y, 0)       with poseFollowsArmSlot: the release plate r seen from
                                       behind the pitcher (right and up from the chest, the
                                       depth dropped; mirrored for the other hand than the one
                                       it was set with); (0, 1, 0) until the plate was set or
                                       reset once, or for a plate straight ahead of the chest
                                       (ManualPitchQuality.SlotAxis)
palm    = inverse(Qplate) * (Q * palmLocal)       Q: the throwing controller's tracking rotation
          palmLocal = rightPalmLocal (0, -1, 0), leftPalmLocal (0, 1, 0)
          (VRChat's hand tracking axes, the same for both hands and not mirrored: X the
          fingertips, Y the right, Z up on the thumb side with the hand held out forward;
          read them with showLivePalm)
zero    = (0, 0, 1)                    the palm facing the plate; always perpendicular to s
twist   = signed angle from zero to the palm made perpendicular to s, about s, in degrees
          pronation (the palm toward the arm side) positive, supination (toward the glove side)
          negative; a left-hander's is mirrored, so the same number is the same hand shape
u       = zero turned about s by the ideal twist           the ideal palm
n       = cross(s, u)                  the side the twist grows toward (pronation for a right-hander)
snap    = asin(palm . s)               the palm tipped toward s, -90..90
side    = asin(palm . n)               the palm's angle off the plane of the ideal arc
error   = side                         unless palm . u < 0 and palm . s > 0 (on the ideal palm's
                                       side, or snapped down, past -s too)
        = +-180 - side                 behind it and tipped up (turned away from u): never under 90
          signed, pronation positive (a left-hander's mirrored); |error| is judged
          (ManualPitchQuality.BandError)
t       = clamp01((|error| - good) / (bad - good));  pose = 1 - (3t^2 - 2t^3)    (1 when not evaluated)
pose    = 0 when snap > poseSnapLimit (up only; a downward snap has no limit)
```

**The ranges are bands of constant width.** The snap is free, so the ideal is not one palm
direction but the **arc of about 270 deg** in the plane of `u` and `s`: from `-u` (the palm facing
away from the plate, the wrist snapped down and through) through `-s` (straight down) and `u` up
to `+s` (`ManualPitchQuality.LowerArcDegrees` -180 to +90). The error is the palm's angle off that
arc's plane, so good and bad are bands of +-good and +-bad degrees along the arc, **the same width
at every snap** (`TheErrorIsTheSameWidthAtEverySnap`): a palm 60 deg of
twist off at snap 70 is 17 deg off. Seen from the ideal palm, the band is an upright strip, the
shape of a cylinder seen side on.

**The snap limit (upward only).** Every type's arc meets the others at `+-s`, so near the axis
a band covers every twist: with good 35 deg, past `cos(snap) < sin(good)` (about 55 deg) every palm
on the ideal palm's side would be good for every type. A palm tipped **up** beyond
`poseSnapLimit` (50 deg) is therefore BAD for every evaluated type
(`APalmTippedBeyondTheSnapLimitIsBad`); 90 turns the limit off. **Down there is no limit**
(`APalmSnappedDownPastStraightDownIsStillJudged`): a release with the wrist snapped down is meant
to be judged, so the arc goes on through `-s` to `-u`, and near `-s` every type's band covers the
palm (the types cannot be told apart there, accepted on purpose). A palm exactly along `-s` has no
twist but lies on every type's arc (error 0).

**The ideal does not follow the release by default.** With `poseFollowsArmSlot` off, `s` is
straight up, so the release plate's height and side never turn the ideal palm
(`TheIdealIgnoresTheArmSlotByDefault`), and the debug log names no arm slot or form.
On, `s` comes from where the plate stands: the same twist is the same hand shape at every arm slot
although the palm faces another way in the world (an overhand Slider's palm faces the glove
side, a sidearm Slider's faces up; both read -45, `TheIdealTurnsWithTheCalibratedArmSlot`).
Either way nothing measured at the release moves the ideal: not the fingers' lean, not the depth
of the release (`OnlyThePalmAboutTheSlotAxisIsJudged`).

Differences from earlier versions (changed on purpose): until 2026-12-07 the ideal was the half
circle from `-s` to `+s` (about 180 deg) and the snap limit applied both ways, so a release with
the wrist snapped down beyond 50 deg, or past straight down, was BAD; a palm along `-s` was not
measured. The band replaces the twist error
`|twist - ideal|` (the azimuth about `s`): that error was the same at every snap, so in angle the
good range was a lune closing at `+-s` and left almost no margin near snap +-90. The slot axis
followed the calibrated arm slot unconditionally until `poseFollowsArmSlot` (now off by default);
the ideal twists need tuning again for the new axis and band. The first Phase 2 version compared the
palm normal with a per-type ideal palm vector turned by the calibrated slot
(`idealPalmDirections`, `referenceSlotAngle`, removed), which judged the snap too. The next one
measured the twist about the **finger axis** at the judged moment with the zero "the palm closest
to the plate as the fingers allow" (`right/leftFingerLocal`, `ManualPitchQuality.ReferencePalm`,
`MinReferenceLength`, removed): the zero then moved with the fingers' lean, so the same palm read
-45 with the fingers up and -71 with them 20 deg above the plate direction, and the judgement
changed with where in its forward motion the hand crossed the plate.

A palm that cannot be measured (no tracking rotation) or a palm tipped up beyond the snap limit
(a palm along `+s` included) gives an evaluated type pose quality 0 (never rewarded). The rotation judged is the one recorded **at the plate
crossing** (an early release: the rotation at the release); the follow-through before an auto
release is never judged.

Provisional ideal twists (game balance, to be tuned; good 35 deg, bad 45 deg for every type: a
narrow band, so the quality falls steeply past about 40 deg and seldom stops in between, where the
aim is only approximate, see [Aim for the quality](#aim-for-the-quality); the
4-Seam is not evaluated):

| Type | Twist | Type | Twist |
|---|---|---|---|
| 4-Seam | 0 | Sweeper | -60 (supination) |
| 2-Seam | +20 (pronation) | Curve | -75 |
| Sinker | +35 | Split | 0 |
| Cutter | -20 | Change | +30 |
| Slider | -45 | Knuckle | 0 |

**Record Pose** (for tuning; `RecordIdealTwist`, no menu button since issue #46): after `recordPoseDelaySeconds` (3) to take the pose, the
throwing hand's twist (rounded to a degree) becomes the selected type's ideal for this session
(the guide follows at once), and the status and the log give `idealTwistAngles[<id>] = <value>`
to copy into the Inspector. Nothing is saved to PlayerData or synced; refused outside pitcher
mode, while the release plate is moved, with the palm along the slot axis or beyond the snap limit. The
recorded value is the twist (the azimuth about `s`), as `idealTwistAngles` is. The panel names twists
回内 +30° / 回外 -45°; the 3D labels, whose font has no Japanese, Pro +30° / Sup -45°.

### Timing and final quality

```text
timing ideal = Ideal or Auto (ReleasePlateMath.QualityTimingIdeal)    Early and Late are outside
quality      = min(pose, timing ideal ? 1 : qualityTimingCap)          qualityTimingCap 1 (off)
```

Binary, never graded by how early. It applies to every type, the 4-Seam included, when set below
1 (an early 4-Seam then loses spin toward the failure mode even with its pose not evaluated). The
default is 1 (off): a cap between 0 and 1 gives every early release that in-between quality, whose
aim is only approximate (an early Curve at 0.6 missed by about 43 cm). It shares only the
timing classification with the control score: the control score caps Auto too, the quality does
not, and the two caps are separate settings. `diagnosticIdealSpin` makes the quality 1.

### Common failure mode and blend

```text
failure = the type's own speed, the hand's 4-Seam axis, failureSpinRatio (0.7) x the 4-Seam rpm,
          the 4-Seam SSW
q = 1: the type's ideal;  q = 0: the failure;  between:
  rpm  = lerp(failure rpm, ideal rpm, q)            scalar, on its own
  axis = great-circle turn from the failure axis toward the ideal axis by q
  SSW  = coefficient lerp, direction great-circle turn (a type without SSW fades the 4-Seam's in)
```

The rpm and the axis are blended separately, so two far-apart axes never cancel the spin; the
great-circle turn never gives NaN, zero or a flip (opposite axes turn about a fixed
perpendicular). The speed never depends on the quality; the launch direction does, so that the
course stays as precise as the control score (below).

### Aim for the quality

Every course (a lock and the default course) is solved twice in the background: first for the
type's ideal flight (quality 1, `D1`), then from the same `P0` at the same target and speed for
the common failure flight (quality 0, `D0`). The release turns its aim between them by its
quality, `slerp(D0, D1, q)`, and only then applies the control offsets, so the control score alone
decides how far a pitch misses its course and the failure mode only changes the pitch itself
(speed, spin, movement). Exact at quality 0 and 1 (within the solver's tolerance, every type,
`EveryTypeIsAimedWithItsOwnFlightAndArrives`); in between only approximately, because the blended
spin axis passes through other breaks (estimated with the shared model, aim from the default
course at 126 km/h: up to about 40 cm for the Slider, 55 cm for the Sweeper and 58 cm for the Curve
at q 0.3-0.6, under 10 cm for the 2-Seam, Sinker, Split and Change). The narrow good-bad band keeps
in-between releases rare. Until the failure solve has finished (a few frames after the ideal one)
a release uses the ideal aim for every quality (a default course solved again for a moved centre
replaces the previous one only when both solves have ended); the panel's `AIM` says which aim was used
(`aimed for quality ...`). Difference from the first Phase 2 version (changed on purpose, after a
real-client test): nothing was aimed for the quality, and a failed breaking ball missed its course
by 0.4-2.6 m whatever the control score.

**Knuckle.** Its ideal wake is Rotating, the failure's Fixed. The blend keeps it Rotating, turns
its axis toward the failure's direction, narrows the cone to `q x cone` and blends the
coefficient (0.040 to 0.020). A Rotating wake with cone 0 pushes along its axis exactly as the
Fixed wake along it does, so the force changes continuously into the 4-Seam's (q = 0 returns the
Fixed form itself). No new wake mode, field or sync was needed; nothing is random in flight.

## Course

The target plane is the vertical plane through the plate's front edge (`plateDepth` from the
HomePlate origin), normal toward the pitcher. Each frame in `Targeting`, the head ray
(tracking position, rotation × forward; no eye tracking) meets the plane; the hit is clamped
to `horizontalMin..Max` (-1.70..1.70 m, both batter's boxes) and `verticalMin..Max`
(0..2.50 m above the plate origin), continuous, inside or outside the zone. Smoothing is
exponential with `cursorSmoothingSeconds` (0.08). Without a hit (looking away or parallel)
the last cursor stays shown but **a new lock is refused**.

The cursor is a separate instance of the ThrowAim reticle (`Runtime/Prefabs/ManualPitchMound.prefab`,
`Cursor/Reticle`: Unity Quad, `MT_ThrowAimReticle`), local only, `cursorOffset` (0.02 m)
in front of the plane, `cursorSize` (0.12 m), coloured with a MaterialPropertyBlock
(`cursorColor`, `lockedCursorColor`). ThrowAim's own markers are unchanged.

**Outline** (decided and implemented 2026-12-14). `reticle.png` gets a dark outline baked in,
so the cursor reads against the sky, the stands, the grass and the dirt: the white ring, ticks
and centre dot keep their shapes, with an outline of (0.03, 0.04, 0.06, 0.9) about 0.7 x the line
width outside every stroke. `VVBC/Unlit Transparent` multiplies the texture by `_Color`, so the
white body still takes `cursorColor` / `lockedCursorColor` and the outline stays dark in every
state; no code, material or colour changes. The texture is shared, so ThrowAim's markers, the
[catcher lead](catcher-lead.md#display-local)'s cursor and the debug `MT_ThrowAimPoint` get the
same outline ([fielding: aim markers](fielding-system.md#aim-markers)). The selected type is shown
by the [type tooltip](#type-tooltip) attached to the cursor.

## Triggers and panel clicks

Either trigger also clicks the panel, and VRChat does not promise where the click falls against
the trigger's own `InputUse` events (same frame before or after, or a later frame). Each hand has
its own press state (`_press*[Slot(hand)]`); the two hands never share a field, so pressing both,
in any order, never swaps which hand a press belongs to.

- **Glove hand** toggles the lock when its trigger **goes down** (as first specified). Every
  panel button calls `CancelTriggerPress` -> `CancelPressAt(frame)`, which matches the click to a
  press: a hand whose trigger changed in that very frame; otherwise the hand that changed most
  recently within `ClickWindowFrames` (2), and the click is also kept for a trigger change later
  in the same frame (a click sent before its press or release). The matched press is cancelled:
  a glove-hand toggle is **undone** (back to the state before the press) unless a lock has
  started or ended since (`_lockEpoch`, so an undo never brings back a lock a release ended).
  Two hands that changed in the same frame cannot be told apart and are both cancelled.
- **Throwing hand**: its trigger does nothing on the mound's own `InputUse`. With the ball in that
  hand it is the Ball's Pickup Use.
- While the release plate is moved neither hand locks (`NoTriggerLocksWhileThePlateIsMoved`): the
  trigger of the hand holding the plate's grip is that grip's Pickup Use, the hold that sets the
  plate ([Moving the release plate](#moving-the-release-plate)).

Found in the first real-client test: clicking Ball -> Glove with the glove-hand trigger toggled
the lock (and, with the trigger-recorded calibration of that time, a click recorded the resting
throwing hand as the release pose; that record no longer exists). The previous fix acted on every
press only after its release plus two frames. Not
verified on a client: which of the click orders above VRChat produces (when a click follows the
press, the toggle is visible for the frames until the click undoes it), and whether glove-hand
`InputUse` arrives while the throwing hand holds a pickup. `showDebug` also logs a plate that
was set.

## Lock and solver

On the main mound the defense's catcher may also lock a FREE mound on their course and type
([catcher lead](catcher-lead.md), `LockToLead`); that lock is the mound's own in every other way.

The glove-hand trigger (`InputUse` on the mound, filtered to the hand that is not
`throwHand`; ignored outside pitcher mode) toggles the lock when it goes down (see above). Locking in `Targeting` with a
valid ray (never while the release plate is moved) snapshots the smoothed cursor `T`, the fixed release point
`P0` of the throwing hand, the selected type with its build, its solver speed (`maxPitchSpeedKmh`
x `solverSpeedRatio` x the type's multiplier, 140 x 0.97 = 135.8 km/h for the 4-Seam; see
[Release speed](#release-speed)) and its ideal spin and wake (Knuckle: with its drawn phase), and starts
`BallAimSolverBehaviour.BeginSolveRelativeSpin` once with the Ball's drag and Magnus,
`Physics.gravity` and the fixed step. The mound advances it in `Update` (64 steps per frame).
A converged solve, or the best one within `solverAcceptMeters` (0.10 m), gives `LockedReady`
with direction `D0`; anything else returns to `Targeting`. Pressing the trigger again unlocks.
The solver is never run at the release. After the ideal solve the lock is ready and the same
target is solved for the failure flight (see [Aim for the quality](#aim-for-the-quality)); the
default course waits for it, and unlocking drops it.

**The type of a lock** (changed and implemented 2026-12-14) is the type selected when it was
locked, and the stick cannot change it while `Solving` or `LockedReady` (see
[Selection](#selection-and-type-tooltip)); a switch in `Targeting` marks the default course stale,
which is solved again for the new type. The one remaining switch of a locked type is the
repertoire's forced return to the 4-Seam, which solves the same target and `P0` again (`Solving`,
the lock kept). Each course keeps the type it was solved for, and a release uses only a course of
its own type (see [Type of a release](#type-of-a-release)), so no release mixes one type's solve
with another type's flight; a release while a course is solved again for another type is a throw
(`not locked`). Nothing is
solved per frame or at the release. Before: a stick switch while locked solved the lock again for
the new type.

### Default course (no course locked)

A release with no course ready, in `Targeting` or while a lock is still `Solving`, is aimed at
the **centre of the strike zone** (`StrikeZoneBehaviour.AimPoint(1, 1)`, the middle of the
batting pitcher's 3 x 3 courses, which follows the batter's zone). A ready lock always wins.

- The default course is solved **in the background**, before it is needed, with the same
  solver and the same snapshot a lock takes (the fixed `P0`, solver speed, ideal spin and wake),
  so nothing is solved at the release. It is accepted as a lock is
  (converged, or within `solverAcceptMeters`). A pitch on it leaves from that `P0`, as a
  locked pitch leaves from the lock's.
- The mound runs it only while no lock is being solved: in `Targeting` or `LockedReady` it
  checks every 0.25 s whether a solve is needed, and advances an open solve each frame. A solve
  starts when there is none yet, when the zone centre moved more than 1 cm (another batter),
  after the release plate is set, reset or restored, when pitcher mode starts or the throwing hand
  changes, and after a lock interrupted an unfinished default solve (the lock takes the
  solver). Settings changed in the Inspector during play are read at the next such solve.
- While a moved centre is solved again, and after a lock interrupted that solve, the course
  solved before stays in use until the new one is solved for both flights: a release then goes to
  the centre as it was before it moved (2026-12-24, issue #81; before, such a release was a throw,
  `not locked`, for the frames of the solve). Only the centre may differ. A changed type, release
  plate, throwing hand or perk, and a released Knuckle (its phase is used up), drop that course at
  once.
- Until the first default solve for the current type and inputs has ended, an unlocked release is
  still a throw (`not locked`). A refused default solve leaves none until the centre or the inputs
  change.
- The debug label marks such a release `target … (centre: no course locked)` and its solver
  line `centre solve`.
- Difference from the first specification (changed on purpose, after real-client tests): a
  release with no ready lock (including one while `Solving`) was always a throw, so a
  forgotten lock threw the ball to first or third base.

## Release

`BallBehaviour.TryReleaseBall` accepts one release per hand hold: `_handSession` is
incremented when the ball is taken into the hand, and Use up (after Use down), `OnDrop`, and
the `OnDrop` caused by the release's own `pickup.Drop()` share it. `InputUse` is no longer
implemented by the Ball; Pickup Use events come only from the holding hand, so the glove
hand's trigger can never release the ball. A VR player who turned **Release with the trigger**
off ([fielding player settings](fielding-system.md#player-settings)) pitches by letting the grip go
only; the trigger's own uses on the mound (course lock, the hold that sets the release plate) stay. The Ball's VRCPickup
keeps `AutoHold = No`.
Ball position and head direction are read before `ExitHold` drops the pickup; the mound
reads the throwing hand's tracking data in the same call (`ResolveRelease(ballPosition, input)`).

### Throwing-controller motion

Recognition, release speed, the trajectory and the form read the **throwing controller** only
(VRChat tracking data of the glove's `throwHand`), never the ball's Transform or rotation; the
ball's Transform is still used for holding, launching, flight, collision and sync. ThrowAim
reads the same controller for throws (see [Fielding: release](fielding-system.md#release)).

In pitcher mode the mound samples the controller position with its time every frame in
`PostLateUpdate` (after VRChat has updated the tracking for the frame), and once more at the
release with the tracking read there (`ResolveTrackedReleaseAt`). The ring holds 32 samples.
`FieldingMath.SampleMotion` never discards a sample for its speed; it ignores non-finite and
older samples, replaces the newest at the same time, and starts again after a gap longer than
`armSampleMaxGapSeconds` (0.1 s). The ring is cleared after every release, when pitcher mode
starts and when the throwing hand changes (`SwitchThrowingHand`).

**Arm speed and direction** (`FieldingMath.EstimateArmMotion`), from the newest four samples
(three segments, fewer when fewer exist), with the real sample times:

```text
v_i     = (p_i - p_{i-1}) / (t_i - t_{i-1})
v_arm   = sum(w_i |v_i|) / sum(w_i)            speed: the speed curve
d_arm   = normalize(sum(w_i v_i))              velocity: the early-release prediction
w       = 1, 2, 3 from the oldest segment to the newest (provisional)
```

Fewer than two samples is **not measured** (`segments == 0`, a throw with reason `arm not
measured`), which is different from a measured 0 m/s. A wrist turn moves the ball centre but
not the controller (`TheArmVelocityIsTheThrowingControllersOwn`).

### Release plate

The fixed release point is a **plate**, not a point (`ReleasePlateMath`):

```text
centre  = P0 of the throwing hand          the pitch always leaves from P0 itself
normal  = F, the horizontal direction from MoundCenter to the plate
right   = cross(up, F),  up = world up     a vertical plane, perpendicular to the plate direction
size    = releasePlateWidth x releasePlateHeight   0.50 x 0.50 m (Inspector)
```

It is placed when pitcher mode starts, the throwing hand changes or the plate's position is set,
reset or restored, and otherwise only moves while the pitcher holds its grip
([Moving the release plate](#moving-the-release-plate)). The plate has no collider (only its grip
has one, a trigger): drawing (`Feedback/ReleasePlate`: a centre reticle, `PitchReticle.png`, and
its outline while it is moved) and the test are separate.

**Crossing.** Each `PostLateUpdate` sample is checked against the previous one
(`TrackPlateAt`): the segment must go from the pitcher's side (strictly) to the batter's side
(the plane included) and meet the plane inside the rectangle (edges included), so a fast arm
that passes the plate between two frames is found and interpolated. A backward move, a segment
outside the rectangle, a sample after a gap longer than `armSampleMaxGapSeconds`, two samples of
different holds, and any sample while the throwing hand does not hold the mound's ball (or while
the plate is moved) never count. Only the **first** valid crossing of a hand hold (`BallBehaviour`'s
`_handSession`) is recorded, with its frame, the arm motion just sampled and the controller
rotation; the release reads those, so the follow-through after the plate never slows the pitch.
The release's own tracking read is checked too, so a crossing in the release frame counts.

**Auto release.** `autoReleaseFrames` (6) frames after the crossing frame the mound calls
`BallBehaviour.AutoReleaseHand(session)` once. It goes through the single release gate with
input `Auto`; a session other than the current hold, a hold already released, a ball no longer
in the hand or no registered mound do nothing. The auto release drops the pickup with the
Drop suppressed, and any later Use up or Drop of that hold finds the gate closed, so each hold
launches at most once. Every release, a hand change, grabbing the plate and the end of pitcher mode
clear the crossing and its reservation. **Same-frame rule:** release events (Use up, Drop) run
before `PostLateUpdate`, so a manual release in the frame the auto release is due reaches the
gate first and is a manual (Ideal) pitch; an auto release that fired first wins over any later
manual event. A manual release later than the auto frame (only when the auto release did not
fire) is **Late** (`AManualReleaseOnTheAutoFrameWinsAndCancelsTheAutoRelease`,
`TheAutoReleaseUsesTheSingleGateOfItsHold`).

### Recognition

All needed; otherwise the existing throw (including pickoffs) from the ball centre:

1. a course: the `LockedReady` lock, or else the solved
   [default course](#default-course-no-course-locked); the release plate not being moved (no
   plate has to be set first: a plate never moved stands on the default position);
2. a finite controller position, a valid controller rotation and a finite arm velocity;
3. a measured arm motion and arm speed `v_arm >= minArmSpeed` (1 m/s) (the crossing's motion
   for a crossed hold);
4. the plate: an **actual crossing** of this hold (a manual release from it up to the auto
   frame is **Ideal**, the auto release **Auto**, a later manual release **Late**), or, for a release before the plate, a **predicted crossing**
   (**Early**): from the hand at the release straight along its current velocity, the path
   meets the plate inside the rectangle within `maxPredictionDistance` (0.30 m, measured along
   the path, not the normal). A hand already past the plane, moving away, moving along the
   plate (|cos| < 0.01), farther than 0.30 m or meeting the plane outside is a throw
   (`plate: <reason>`). The prediction is decided at the release from the samples it has; it
   never waits for later tracking.

The arm's direction against the course is measured and shown but **never refuses a pitch**:
sidearm and underhand swings pitch like overhand ones. Difference from the earlier
specification (changed on purpose): a pitch needed the angle between `d_arm` and the course
`<= maxDirectionErrorDegrees` (60); that field and condition were removed, and no plate
crossing (with no prediction) was needed. The release position still never moves `P0`.

### Control

The plate crossing (actual or predicted) gives the control score (`ReleasePlateMath`):

```text
positionScore = 100 x (1 - clamp01(|offset| / halfDiagonal))     linear, provisional
timingCap     = 100 for Ideal; timingCap (60) for Early, Auto and Late   binary, never graded
score         = min(positionScore, timingCap)
sigma         = sigmaAtScore0 x (1 - score / 100)                 linear, provisional
sigmaAtScore0 = the pitcher's Control perk (0.90 m standard; 1.30 / 0.60 / 0.40 / 0.18 m for
                Debuff / I / II / III), controlSigmaMeters (0.90 m) without the perk system
z             = (u1 + u2 + u3 + u4 - 2) x sqrt(3)                 four uniforms: ~N(0, 1), |z| <= 2 sqrt(3)
distance      = sigma x |z|                                       68 % within sigma, 95 % within 2 sigma
angle         = 2 pi u0                                           uniform, independent of the offset
error (right, up) = distance x (cos angle, sin angle)             at the plate's front edge
direction     = ControlDirection(D0, error + armDirectionPenalty, distance to the plane)
```

The offset's sign never matters. The setting is the **1 sigma** of the error, not a limit: about
68 % of the draws fall within it, about 5 % beyond twice it, none beyond 3.46 times it, and small
errors stay the most likely, so a low score can still hit the target. Difference from the first
version (changed on purpose, after a real-client test): the setting was the largest error and the
distance `limit x |u1 + u2 + u3 + u4 - 2| / 2`, whose mean is about 23 % of the limit; typical
errors were 2-5 cm and could not be felt. The timing cap first applied to Early releases only; it
now applies to every release outside the ideal timing, the auto release (held too long)
included. There is no strength factor: control score -> the pitcher's sigma -> the random
error, so every release short of score 100 can miss, with or without a Control perk (the former
mound-wide "Control penalty" strength and "Error 1 sigma" sliders were removed with the player
perks). Only a sigma of 0 (score 100) skips the draw, and the pitch then leaves along `D0` (the
arm-direction penalty, default 0, is unchanged). The five uniforms
are drawn only on the pitcher's client, once per release; the error turns only the launch
direction (no new solve): `P0`, speed, spin, axis and SSW are untouched. The drawn error is an
aimed offset at the front-edge plane; the measured arrival (below) is shown separately. The
timing cap is the pitcher's own ([player settings](#player-settings)), read from the mound's
`timingScoreCap` (the copy the player settings keep up to date), and the sigma comes from the
pitcher's own perks, both read once at the release, so a change never reaches a pitch in flight. Another player's perks never reach a pitch: each client reads
only its local player's `PlayerPerkBehaviour`.

### Player settings

`ManualPitchPlayerSettingsBehaviour` (one per scene, in the menu's `Logic`; local, nothing synced)
holds the local player's settings, the same on every mound:

| Setting | Range, step | Default | PlayerData key |
|---|---|---|---|
| Timing cap (every release but Ideal) | 0-100, 5 | 60 | `vvbc.pitching.timingCap` (float) |
| PITCHER MODE ([rubber contact](#rubber-contact)): Mound / Plate | off / on | Mound (off) | `vvbc.pitching.rubberContact` (bool) |

An edit (the Pitcher section's WideSlider) snaps and clamps the value, saves it once the stored value
has been read (`OnPlayerRestored`; an edit before that applies until the stored value replaces it)
and tells its `changeListener`. The settings hand the value to every mound's `timingScoreCap` when
it changes, so a release reads only its own mound. A cached copy on each mound is used instead of a
call into the settings at the release (a cross-Behaviour call costs about ten times a field read);
the settings are the only writer. Plate size, auto-release frames and prediction distance stay
Inspector settings of the mound.

Difference from before (changed on purpose): the cap was a public, Manual-synced value per mound
(`ManualPitchControlSettingsBehaviour` on the mound panel); it is now each player's own and kept
between visits.

### Launch point and direction

```text
P   = P0                                  the mound's fixed release point of the throwing hand
D   = ControlDirection(D0, control error) D0 itself at strength 0
v   = D x Vraw;  spin and wake turned by D (PitchSpin.ToWorld)
```

`P0` is computed by `ManualPitchMath.FixedReleasePoint` from the mound's `MoundCenter`, its
`ReleaseAnchor`, the player's plate offset (`ReleaseOffsetAt`: the default position when the plate
was never moved), its plate and the release range (see [manual pitch sync](manual-pitch-sync.md#fixed-release-point)).

### Release range

P0, and so the release plate, is limited to a box, each axis on its own, edges included
(Inspector, metres):

| Axis | Fields | Default |
|---|---|---|
| Extension: toward the plate from `MoundCenter` (the pitcher's plate), along `F` | `releaseForwardMin` / `Max` | 0 / 2.3 (the minimum was 0.5 until 2026-12-07) |
| Height above `MoundCenter` (the mound surface) | `releaseHeightMin` / `Max` | 0.1 / 2.0 |
| Toward the throwing arm's side from `ReleaseAnchor` (pitcher's right for a right-hander, left for a left-hander) | `releaseSideMin` / `Max` | 0.1 / 0.6 |

A plate moved by hand stops at the box and is stored where it stopped; while it is held the box
is drawn (`Feedback/ReleaseRange`) and the plate's outline changes colour where the box stops it.
A stored offset outside the box (saved by the former calibration, or on a mound whose anchor or
range differs) is kept as stored; `P0` is placed at the nearest point inside it
(`ManualPitchMath.LimitReleaseOffset`), and the panel's `LAUNCH` line marks a limited `P0`. A swapped
minimum and maximum is read in order, a non-finite value as 0. The offset stays
stored relative to `ReleaseAnchor` (PlayerData unchanged); only the limits are measured from
`MoundCenter`. Difference from the first version of the range (changed on purpose, after a
real-client test): the extension was measured from `ReleaseAnchor`, 1.5 m in front of
`MoundCenter`, so every real release (about 0.5 m in front of `MoundCenter`, -1.0 m from the
anchor) was pushed to the 0.5 m minimum and the extension never followed the player's release.
The solver aims from it, the release leaves from it (`ManualPitchBehaviour.releasePosition`), and
the Ball launches, publishes and re-asserts it. The player's position, HMD, chest, controllers,
the plate crossing and the held ball never move it. A throw keeps launching from the ball centre.

### Release speed

The raw release speed (before any future pitcher ability) comes from the controller's arm speed,
only for a recognized pitch; a throw never reads it:

```text
Vraw    = Vmax x Clamp01(armSpeedCurve(|v_arm|)) x m             km/h
Vsolver = Vmax x Clamp01(solverSpeedRatio) x m                   km/h, at the lock, 0.97 by default
Vmax    = the 4-Seam limit the course was solved with (ManualPitchCourse.maxSpeedKmh):
          the pitcher's Ball Speed perk (120 km/h standard) with the player perk system,
          maxPitchSpeedKmh (120, the same standard) without it
m       = PitchPropertiesCalculator.SpeedMultiplier(build)        1 for the 4-Seam (table in Pitch types)
```

The release uses the limit its own course was solved with, never a later setting, so the solver
and the release cannot read different limits (changed with the player perks; before, the release
read `maxPitchSpeedKmh` again at the release). With the player perk system the spin of every type
comes from the pitcher's Spin profile and the control sigma at score 0 from the Control perk; a
perk change solves every course again. See [Player perks](player-perks.md#ball-speed-pitch-and-throw-limits-one-perk).

The multiplier is the calculator's speed at its default base divided by that base, so it is exact
for every base and the calculator's 90-160 km/h **base limit (an automatic-pitch rule) never
raises a slow manual pitch**: a 60 km/h arm gives a 60 km/h 4-Seam and a 39 km/h Knuckle. The
quality never changes the speed (a failed Slider keeps the Slider's speed).

`|v_arm|` is the same controller motion that recognition tested (the crossing's for a crossed
hold, the release's for an early one), so recognition and speed never read different samples. `minArmSpeed` stays the only speed condition of recognition: a slow pitch
is still a pitch, only slower. Pose and release position never change the speed.

`armSpeedCurve` (x arm speed in m/s, y normalized speed) is edited in the Inspector. Before it is
evaluated its wrap modes are set to `ClampForever`, so outside its keys it holds the end values;
the arm speed is read as 0 when negative or NaN and capped at 1000 m/s; the output is clamped to
0..1 (NaN is 0). A curve with no keys (null or empty) is not used: the pitch leaves at
`maxPitchSpeedKmh`, and the panel says so. An invalid maximum (negative, NaN, infinite) is 0.
T# cannot read `Keyframe` members and the T# test runner does not model `AnimationCurve`, so
`ResolveReleaseWithCurveOutputAt` takes the curve's output directly in tests, and the curve's
own evaluation is checked in the Editor.

Provisional curve (not final balance; `ManualPitchMound.prefab` and every scene instance),
tuned against controller speeds on a client (it replaced an earlier 8-key curve whose
breakpoints were chosen for the ball's speed). The last key's 1.03 is clamped to 1:

| Arm speed m/s | 0 | 13 | 20 | 45 |
|---|---|---|---|---|
| Normalized speed | 0.00 | 0.93 | 1.00 | 1.03 |

The solver aims with the single speed `Vsolver` fixed at the lock (setting changes during or
after the solve are not read), runs to its own end once (`maxIterations`, `tolerance`,
`stepsPerFrame` unchanged) and is never run again at the release. The release does **not**
correct the aim for `Vraw - Vsolver` and is not forced to `Vsolver`: a faster pitch arrives
higher, a slower one lower, and a deliberately slow pitch misses the course by much more
(tested: `SpeedDifferencesFromTheSolverAreNotCorrected`). This is the remaining planned
difference between the solver and the flight, apart from the launch point.

### Solver against flight

With `Vraw = Vsolver`, the type's ideal flight (quality 1, or `diagnosticIdealSpin`) and the
arm-direction penalty 0, the pitch's initial state is the
solver's own (`P0`, `D0`, speed, spin, wake), so the flight follows the solver's predicted
crossing within 1 mm whatever the controller position (0.6 m off), the wrist pose (45 deg, which
moves the ball centre) or the player's stance
(`WithGainsZeroTheFlightFollowsTheSolverWhateverTheRelease`, shared flight model, 0.02 s steps).
For a real-client check of the solver against the flight, edit the
curve so the usual arm speeds give `solverSpeedRatio`; the panel shows both speeds and the
difference, and the launch point applied against the solver's.

What can still separate the two on a client, apart from `Vraw - Vsolver`: the solver's own error
(accepted up to `solverAcceptMeters`), a release inside a physics step (the solver integrates
from a fixed-step boundary; the re-assertion catches up by the elapsed time only when it has to
restore the state), Rigidbody integration against the shared model, wind, and the frame-sampled
crossing measurement (`ArrivalStep` interpolates between frames).

`diagnosticIdealSpin` (off; diagnostics only) keeps the type's ideal spin, axis and SSW the solver
aimed with (quality 1), whatever the pose and timing, so that (1) the solver's own error, (2) the
speed difference and (3) the quality-made ball change can be separated. Every type is aimed and
flown the same way (`EveryTypeIsAimedWithItsOwnFlightAndArrives`), the ideal and the failure
flight, and the aim follows the quality (`ASwitchSolvesTheLockAgainAndTheAimFollowsTheQuality`). The shared upward 4-Seam SSW is aimed and flown the same way (`AnUpwardWakeIsAimedAndFlownTheSameWay`).
The drawn control error also separates the flight from the solver's crossing (below score 100),
by design.

## Release feedback

With `showReleaseFeedback` (on by default), local to the pitcher, nothing synced, no colliders,
nothing created per frame:

- `Feedback/ReleasePlate`: a centre `Reticle` (`MT_PitchReticle`, `PitchReticle.png`), hidden
  outside pitcher mode; the plate's extent is drawn only while the plate is moved (`Outline`,
  with the hold gauge and the label, see [Moving the release plate](#moving-the-release-plate)).
- `Feedback/CrossingMarker` (sphere, `crossingMarkerDiameter` 0.01 m): the actual crossing in
  `actualCrossingColor` (green) or the predicted one in `predictedCrossingColor` (orange).
- `Feedback/HandTrail` (LineRenderer, world space): the controller samples of the last
  `handTrailSeconds` (0.2 s, at most 32) before the release, from the existing ring.
- `Feedback/PredictionLine` (LineRenderer): for an early release, the extrapolated stretch from
  the hand to the predicted crossing.

They are set when the release is decided and kept after the pitch; the next hand hold, the
end of pitcher mode and grabbing the plate clear them. Scene instances find these children by name.

Each release takes a **result snapshot** that later lock, cursor, setting or ball changes never
rewrite. `ClearResult` forgets the previous release's outputs first. The Ball reports the point
and velocity it launches, pitch or throw (`RecordLaunch(position, velocity)`).

The panel's `Result` text (summary): `PITCH <type>` / `AUTO PITCH <type>` / `THROW` with the
crossing kind and timing or the reason, the control score (position, cap), the quality (pose or
not evaluated, ideal timing or the cap), release speed, and the **course
miss** where the pitch crossed the front-edge plane (`ArrivalStep`) against the snapshotted
target. The mound follows a pitched ball in its loop only until that crossing; a hold or catch,
a hit, a ground touch, another flight, a stopped flight, `arrivalTimeoutSeconds` (3 s) or leaving
the mound ends it as **not measured** with that reason. The `Detail` text (analysis): `TYPE`
(selected now; pitched type, its build and speed multiplier), `ARM`, `FORM` (arm-direction error,
shown only; pose evaluation on/off, ideal twist and signed error (回内 / 回外), snap (and the
limit when beyond it), good/bad angles, pose quality, slot axis and palm, timing, quality cap and
final quality), `PLATE`
(Actual / Predicted / None or the miss reason, crossing right/up and distance from the centre in
cm, frames from the crossing to the release with the auto frame, or the predicted path against
its maximum, position score, cap, final score), `CONTROL` (arm-direction penalty, strength, the
error limit at this score and after the strength, the drawn
distance, angle and right/up components, labelled as an aimed offset, and the launch direction),
`LAUNCH`, `SPEED` (the type's speed), `SPIN / SSW` (ideal and final rpm, axis and SSW, Rotating
cone and phase), and the aim (target, solver crossing, actual crossing and its error). Nothing of
the quality (palms, scores) is synced.

### Pose guide and feedback

**Pose guide** (`showPoseGuide`, on; local, nothing synced): at the **centre of the release
plate**, in its axes, the selected type's ideal release palm. The snap is not judged (up to the
limit upward), so every palm tipped from the ideal along the slot axis is ideal: the guide is the
arc of the ideal twist from `-u` (the palm facing away from the plate) through `-s` and the ideal
palm toward `+s`, about 270 deg, and each range is a band of constant width along it, drawn as its
two edges, open (not joined at the ends). Every arc is cut at its upper end where its palms reach
`poseSnapLimit`, so the guide shows only what is judged
(`GuidePalm`, `ManualPitchQuality.BandPalm`, `BandArcLimit`,
`TheGuideIsTheHalfCircleOfEachTwistAboutTheSlotAxis`, `ABandEdgeIsCutAtTheSnapLimit`).

```text
palm(arc, offset) = (u * cos(arc) + s * sin(arc)) * cos(offset) + n' * sin(offset)
                    n' = the pronation side (n, mirrored for a left-hander); offset 0 is the ideal arc
arc               = -180..+A,  A = asin(min(1, sin(poseSnapLimit) / cos(offset)))   37 points
point             = plate centre + Qplate * palm * poseArrowLength
```

- `Feedback/IdealPalm`: the ideal arc, `idealPalmColor` (grey `unevaluatedPalmColor`
  for a type not evaluated, which draws nothing else);
- `Feedback/GoodAngleRing` and `Feedback/GoodAngleEdge`: the supination and pronation edges of
  the good band (ideal -+ good, `goodArcColor`); `Feedback/BadAngleRing` and
  `Feedback/BadAngleEdge`: those of the bad band (`badArcColor`). An edge is drawn at most 90 deg
  from the ideal arc;
- `Feedback/SlotAxis`: the slot axis through the centre, +- the radius (`slotAxisColor`).

Shown in pitcher mode with the plate placed, not while it is moved (`PoseGuideShown`). It is drawn
only when what it shows changes: pitcher mode starting or ending, the plate placed (a hand change
or a set, reset or restored plate), a move of the plate starting or ending, the type selected, an ideal
recorded, a pitch or a new hold. Nothing is drawn per frame; once hidden, nothing is done.

**The last pitch's palm** (`showPoseFeedback`, on; needs `showReleaseFeedback`; kept until the
next hold like the trail) is laid over the same guide, at the plate centre whatever the point
where the twist was judged (the crossing, or the hand at an early release):
- `Feedback/ActualPalm`: the measured palm as measured (its snap kept, so its place against the
  bands reads directly), a thick line coloured by the pose quality (`goodPalmColor` at 1,
  `warnPalmColor` at 0.5, `badPalmColor` at 0; grey when not evaluated);
- `Feedback/PoseLabel` (TextMeshPro, 0.35 x the radius along `s`):
  `Ideal Sup -45° / Error Pro +17° Pose 80%` (the signed error, not a measured twist: the two
  would not subtract), `Ideal Sup -45° / Snap 62° > 50° Pose 0%` beyond the (upward) snap limit, or
  `palm not measured`.
It is shown only while its type is the selected one (another type's guide is not the one it was
judged against); selecting that type again brings it back until the next hold. With
`showPoseGuide` off, a pitch's palm brings its guide with it. A throw draws none. Lines and the
radius `poseArrowLength` (0.25 m), the measured line `poseArrowWidth` (0.008 m) wide, the ideal
arc half of it, the band edges and the axis 0.4 of it; label `poseLabelFontSize` (0.5).
Difference from the earlier version (changed on purpose): the protractor of the last pitch was
drawn about the finger axis at the crossing point; it moved to the plate guide with the twist
judgement.

**Diagnostics** (off; local, nothing synced, nothing per frame while off):
- `showLivePalm`: every frame in pitcher mode, from the throwing controller's tracking point, the
  selected type's ideal palm and the measured palm about the slot axis, live (`Feedback/LivePalm`, `LiveIdealPalm`, `LivePoseLabel` with the
  numbers) and `LiveAxisX/Y/Z` (the controller's own axes, red, green, blue, 0.4 x the line
  length), to take a pose before Record Pose or to read which controller axes are the palm and
  the fingers (`right/leftPalmLocal`). Off, it costs nothing per frame.
- `showTrackingPoint`: `Feedback/TrackingPoint`, a 3 cm sphere on the tracking point every frame
  (the point the samples, the plate check and the trail use).
- With `showDebug`, each release also logs the held ball's centre from the tracking point in the
  controller's axes (also on the panel's `LAUNCH` line) and every sample of the hold: time from
  the release, position, distance past the plate plane and plate offset, with the holds the
  samples and the release belong to.

**The tutorial** reads the last pitch through `debugPoseQuality`, `ResultPoseError()`, `ResultSnapLimited()` and
`ResultTiming()`, and the guide's angles through `IdealTwist`, `PoseGoodAngle` and `PoseEvaluated`, to tell the pitcher
what to put right ([tutorial](tutorial.md#変化球の説明とフィードバック)). It judges nothing itself.

## Recalling the ball

The lane has one shared Ball; there is no separate pitching ball and no automatic respawn.
`ManualPitchBehaviour.RecallBall` → `BallBehaviour.RecallToLocalGlove` puts that Ball into the
pitcher's glove, from where the throwing hand takes it as after any catch. The menu has no recall
button (issue #46); every mound has a **Recall Ball** switch in the world: `RecallSwitch`, a child of the
`ManualPitchMound` prefab (the `BatSpawnSwitch` look: a 10 cm `MT_InteractSwitch` cube on the
Interactive layer with a trigger collider, interact text `Recall Ball`, proximity 2), placed 0.5 m
behind the pitcher's plate (away from home) at 1 m above the mound. `MoundRecallSwitchBehaviour`
(local, Sync None) calls `RecallBall` on its own mound (assigned `mound`, else the
`ManualPitchBehaviour` above it), so a bullpen switch recalls that lane's Ball. Its rules are the
button's: refused outside pitcher mode on that mound, with the reason in the mound's status.

- Only in pitcher mode (on the mound, in VR, glove worn); otherwise the panel says so.
- In pitcher mode it is a forced reset: no ball state refuses it. A ball in the air (also one
  out of play that never touches a `groundLayers` collider, such as one that left the ground
  or rests on a fence), a ball held by anyone, and a local fielding action still waiting for
  ownership (the recall replaces it) are all taken into the glove. A ball in the pitcher's own
  hand leaves the VRCPickup first without being released.
- Difference from the first specification (changed on purpose, after real-client tests): the
  recall was refused while anyone held the ball, a local fielding action waited for ownership,
  or the ball was in a flight that had not touched the ground. A ball that left the field
  never touched the ground, so it stayed unrecallable until the next Stage.
- It is applied and published exactly like a glove catch (a Possession snapshot, GloveHeld by
  the recalling player), without catch sound or haptics, so ownership requests, contests,
  late joiners and candidates follow the [fielding system](fielding-system.md). A player who
  held the ball drops it when the recall reaches their client and cannot take it again until the
  recalled possession arrives (at most 1 s). No synced field was added.
- The recall also makes every client's view of the ball's owner follow the recalling player
  (`RecallOwner`, one network event to the other clients; issue #60): each drops its own
  unpublished action or hold and hands its view of the ball to that player, so a client that
  alone saw another owner receives the ball's snapshots again
  ([ball network](ball-network-prototype.md#diagnostics)). When the ball stands still or differs
  on someone's screen, recall it (or the umpire's Ball to P at TIME).
- Recalling a staged ball makes the batting pitcher wait (`IsHeld`), as any hold does; stop
  the batting pitcher while pitching by hand.

## Network: the HandPitch kind

A recognized pitch is published as snapshot kind **HandPitch (6)**. It is

- a **pitch** flight (`IsPitchKind`): `LaunchPitch` → strike observer, bat contact, batting
  feedback, pitch catch clip, `WakeProfile` in the snapshot (`_wake*`), no spin damping on
  receivers, and the release re-assertion uses the same wake;
- a **fielding action** (`IsFieldingKind`): it is recorded as the pending action, published
  as soon as this client owns the ball, never superseded by an incoming Stage, Pitch or Hit,
  and abandoned like a lost local throw (flight stopped, owner's state shown) when the
  contest is lost. It has state priority 2, like Throw and Possession.

Only a pitch kind carries a wake; Throw, Possession, Hit and Stage are sent and read as None,
and every later flight, hold, hit or Stage clears the wake (`ClearWake`). The HandPitch carries
its pitch ID; receivers time it to the pitcher's avatar with `SimulationTime` and play it once
per pitch ID; see [manual pitch sync](manual-pitch-sync.md).

## Batting pitcher

The automatic `BattingPitcherBehaviour` is unchanged. A HandPitch counts as a fielding event
newer than a scheduled release, so `LaunchPitchLocal` will not move it, and Stage is refused
while it is pending. **Constraint:** once a manual pitch is in flight, a running batting
pitcher can still stage the shared ball at its next cycle and end that flight. Use manual
pitching with the lane's batting pitcher **stopped**, or on a lane without one.

## Prefab and scene setup

`Runtime/Prefabs/ManualPitchMound.prefab`:

```text
ManualPitchMound (ManualPitchBehaviour, BoxCollider trigger 3 x 2.5 x 3 m; Default layer)
├── AimSolver (BallAimSolverBehaviour)
├── Cursor (inactive until used)
│   ├── Reticle (Quad, MT_ThrowAimReticle; outlined reticle.png)
│   └── TypeTooltip (planned: the type tooltip, see Pitch types)
│       ├── Border, Fill, Lock (Quads, MT_TypeTooltip)
│       └── Text (TextMeshPro, no collider)
├── Feedback (no colliders)
│   ├── IdealMarker (not used any more: kept hidden so scene instances' object references keep their places)
│   ├── ReleasePlate (Reticle: MT_PitchReticle quad)
│   │   ├── Outline, GaugeTrack, Gauge (LineRenderers in the plate's own space: drawn while the plate is moved)
│   │   └── Label (TextMeshPro above the plate: "Grab to move" / "Hold trigger to set" and the position)
│   ├── ReleaseRange (LineRenderer, world space: the release range while the plate is moved)
│   ├── CrossingMarker (0.01 m sphere)
│   ├── HandTrail (LineRenderer)
│   ├── PredictionLine (LineRenderer)
│   ├── PitchTypeLabel (TextMeshPro: the selected type above the plate; removed with the type tooltip)
│   ├── IdealPalm, GoodAngleRing, GoodAngleEdge, BadAngleRing, BadAngleEdge, SlotAxis (LineRenderers): pose guide at the plate
│   ├── ActualPalm (LineRenderer), PoseLabel (TextMeshPro): the last pitch's palm over the guide
│   ├── LivePalm, LiveIdealPalm, LiveAxisX/Y/Z (LineRenderers), LivePoseLabel (TextMeshPro): showLivePalm diagnostics
│   └── TrackingPoint (3 cm sphere, no collider: showTrackingPoint diagnostics)
├── MoundCenter (the pitcher's plate on the mound surface: extension and height origin)
├── ReleaseAnchor (local 0, 1.8, 1.5: origin of the player's plate offset and of the release range)
├── PlateGrip (Interactive layer, inactive until pitcher mode: VRCPickup AutoHold No, kinematic Rigidbody,
│   │          9 cm trigger SphereCollider, ReleasePlateGripBehaviour)
│   └── Visual (6 cm sphere, MT_InteractSwitch, UI layer like the mound's other aids, no collider)
└── RecallSwitch (MoundRecallSwitch prefab)
```

`PlateGrip` and the plate's `Outline`, `GaugeTrack`, `Gauge`, `Label` and `ReleaseRange` are made by
**VVBC > Manual Pitch > Build Release Plate Grip** (`ReleasePlateGripBuilder`); the mound finds them
by these paths at `Start` (they are not Inspector references), so the instances' own variable
tables need no change.

Place the root on the pitcher's plate area, its +Z toward the plate, with the trigger covering
where the pitcher stands and `MoundCenter` on the mound surface at the pitcher's plate (raise it
in the instance when the root stands below a raised mound), and assign `strikeZone` to the target HomePlate's
`StrikeZoneBehaviour` (its `ball` must be set). Moving `ReleaseAnchor` moves the release range
(the anchor's line is where the side is measured from; the height limits and the default
position's height are above `MoundCenter`). Several mounds may target different plates.

A [local practice lane](local-practice-lane.md) has its mound in its parts prefab
(`LocalPracticeLaneParts.prefab`, `ManualPitchMound` at lane-local (0, 0, 18.293) turned 180°,
targeting the parts' `HomePlate`, with `showDebug` on). Each client instantiates it at the lane's
Start, which sets the lane as `fieldMode`, the menu's pitcher settings and page, and adds the mound
to the menu's mound lists and `stickUsers`; no scene holds it. `Samples/Scenes/PracticeSpace.unity`
has one such lane, the Ballpark bullpens four, and `Bullpen.unity` has three placed mounds. On a shared lane, stop that lane's batting pitcher before pitching by hand (see
[Batting pitcher](#batting-pitcher)); a local lane holds its mound unless the player switches it
to Pitching. The instances override the mound's Udon variables, and a
prefab instance stores them as one table, so references added to the prefab later do not reach
it by themselves: `moundCenter`, `releaseAnchor`, the feedback objects (`Feedback/ReleasePlate`,
`CrossingMarker`, `HandTrail`, `PredictionLine`) are therefore also found at `Start`, and so will
the type tooltip's parts (`Cursor/TypeTooltip/...`). Removing `pitchTypeLabel` and adding the
tooltip's references changes the prefab's Udon object list, which can re-point the instances'
tables by index: after the change, check every mound instance's references in the Ballpark,
TestStadium, `Bullpen.unity` and `PracticeSpace.unity` against the prefab.
`playerSettings` is wired by the menu's Connect. Value fields not in an instance table take the program's defaults (the release range). `armSpeedCurve` has no program default and is set in the prefab's table **and** in every
instance's table.

The prefab's table overrides these program defaults (provisional tuning from client tests),
and every instance in `Bullpen.unity`, `PracticeSpace.unity` and the local stadium scene
(main mound and bullpens) carries the same values in its own table, since a changed prefab
table does not reach an instance that overrides it:

| Field | Program default | Prefab and instances |
|---|---:|---:|
| `releasePlateWidth` / `releasePlateHeight` | 0.5 / 0.5 m | 1.0 / 1.0 m |
| `releaseSideMax` | 0.6 m | 1.0 m |
| `maxPredictionDistance` | 0.30 m | 0.50 m |
| `cursorSize` | 0.12 m | 1.0 m |
| `poseGoodAngles` / `poseBadAngles` (every type) | 35° / 45° | 25° / 60° |
| `qualityTimingCap` | 1 (off) | 0.6 |
| `idealPalmColor` | (0.2, 0.85, 1, 1) | (0.2, 1, 0.4, 0.9) |
| `armSpeedCurve` | none | the curve above |

`MoundCenter`'s height stays per instance (it follows each mound's surface). The debug switches
(`showDebug`, `showTrackingPoint`, `showLivePalm`) are scene settings, not prefab values.

## Debug

`diagnosticIdealSpin` is described under [Release](#release). `showDebug` (off by default) writes, after every release, `PitcherMode`, `PitchState`,
release input (Trigger/Grip/Auto), recognition and reason, the plate (kind, timing, offset,
frames, predicted path), the score, sigma and drawn error, the control offset and
launch direction, controller speed and direction error (shown only), the launch point (the fixed `P0`, or the ball centre for a throw), curve output, maximum, solver and release speed, pose error and quality, spin rpm and axis, SSW, solver error and
predicted target to `debugLabel` for `debugSeconds` (6) and to the log. With it off nothing
is shown or logged.

## Validation limits

[Rubber contact](#rubber-contact), not verified on real clients: the ankle bone's height and the 0.10 m, 0.20 m,
0.15 s and 0.5 s values with real foot tracking, avatars of different sizes, and that the main field's rubber lies
where the bullpen's does relative to `MoundCenter`.

Phase 2, not verified on real clients: the direction `InputLookVertical` reports for the right
stick up and down on each controller (`invertPitchSelect`), and whether it arrives while the
throwing hand holds the pickup; the right stick's own VRChat actions (jump, snap turn) still run;
the palm normal in VRChat's hand tracking rotation on each headset
(`rightPalmLocal` (0, -1, 0), `leftPalmLocal` (0, 1, 0), from the non-mirrored axes measured in
https://note.com/hoatu86/n/n5497d08185f8; confirmed on a real client for the palm direction);
the band about the ideal arc (270 deg, the downward snap unlimited), the snap limit and the plate's pose guide (readability of the bands
from the pitcher's eye, the label's place); the provisional ideal twists, angles,
`qualityTimingCap` and `failureSpinRatio` (game balance); a
remote client's view of every type (Knuckle included). Type tooltip and outline (when
implemented): the tooltip's size, place above the cursor and readability from the mound (how much
of the zone it covers), the denial flash, and the reticle outline's width on Quest at a distance.

Not verified on real clients: whether `OnPickupUseDown`/`Up` fire with `AutoHold = No` on
every controller and with the VRChat Pickup behaviour of the current client, their order
against `OnDrop`, and the SDK throw velocity after a Drop (re-asserted on the next fixed
step); the plate's grip on real controllers (grabbing it with either hand beside the glove and
the Ball, its Use events with `AutoHold = No`, the grab distance, and that its trigger collider on
the Interactive layer disturbs neither the Ball nor the glove); the default plate position's feel;
controller rotation frames across headsets; whether glove-hand `InputUse`
arrives while the throwing hand holds a pickup; the feel of all default values; the cursor's
readability; the CPU cost of the lock-time solve on Quest; and the arm speeds real releases
produce (the provisional curve's breakpoints are guesses until measured, and they were set when
the arm speed was the ball's; the controller's speed at the same release differs). Launch point:
whether the SDK moves the body back toward the hand after `OnDrop` (the first fixed step restores
the release point when the body is more than 5 cm off its path, and the velocity when it is more
than 1 m/s off), how the ball's jump from the hand to the fixed release point looks (it can be
about a metre on the pitcher's own view), the controller
sampling in `Update` against the tracking the release reads, and that the panel's applied launch
point equals the solver's. Two-client checks: the remote view of a HandPitch (wake, strike zone,
bat contact, launched from the release point), a hit on a manual pitch, and a contest between a
manual pitch and another player's pickup.
