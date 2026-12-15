# HomePlateSet (shared batting lane)

`Runtime/Prefabs/HomePlateSet.prefab` is one complete **shared** batting lane: drop it into a scene
and it works with no Inspector wiring. Copies are independent lanes. Everyone in the instance sees
and uses the same machine, Ball, playlist and settings. It is the main field's lane, and a lane for
a group that practises together.

A lane that each player has to themselves is a different prefab,
[`LocalPracticeLane`](local-practice-lane.md). HomePlateSet has no Local Mode and no mode
switching (both were removed on 2026-12-15).

## Placement

```text
HomePlateSet            HomePlateSetBehaviour (Manual sync: lane state Hidden / Stopped / Running)
├── PermanentObjects    always running
│   ├── BatSpawnSwitch L / R
│   ├── PitchSettingsPanel   (World Space canvas; its page edits this lane; inactive on the main field)
│   └── MachineVisibilitySwitch   HIDDEN / STOPPED / RUNNING (not on the main field)
├── SharedRig           the networked pitcher, ball and judgment
│   ├── HomePlate       HomePlateVisual (StrikeZone, Contact, Crossing, Phantom, BatterBoxes, PitchFade, LandingIndicator)
│   ├── Ball
│   └── BattingPitcherMachine
└── Visual              decorative only (Mound); hide it when the field model has its own
```

- The root is the **rear tip of home plate**: +Z toward the mound, +Y up, +X to the plate's
  right. Use scale 1 and yaw-only rotation (including parents). Position and yaw can be anything;
  the pitcher, release point, aim and judgment are all relative to the prefab.
- Decorative meshes can be turned off without affecting anything functional: `Visual` (mound) and
  `SharedRig/HomePlate/Visual` (plate, batter and catcher boxes). The pitching machine model is
  also the pitcher's animated body; keep it.
- Exactly **one `VVBCPlayerObjectTemplate`** per world (it provides each player's Bat and Glove).
  It is not part of HomePlateSet.
- Physics layers are unchanged. Keep game and practice areas physically apart; there is no layer
  separation between a lane's balls and another lane's balls.

### Examples

| Use | Prefab | Notes |
|---|---|---|
| Game field | HomePlateSet | One at the field's home plate; hide `Visual` and `HomePlate/Visual` if the stadium model has them. |
| Batting practice for one group | HomePlateSet | Shared pitcher, playlist and settings for everyone in the lane. |
| Bullpen / practice cage | [LocalPracticeLane](local-practice-lane.md) | Several copies side by side; every player has each lane to themselves. |

## Main field

The game field's HomePlateSet (Shared only) also has:

- `fieldMode` (`FieldModeSourceBehaviour`, the MatchManager's adapter): the machine is shown and
  pitches in the field's **practice mode** only ([match state](match-state.md#field-mode)). START
  (lane state On) and showing the machine are refused unless `IsPracticeMode()`. When the field is
  in match mode the lane's Owner sets the lane state to Hidden itself (the pitcher Stopped): on the
  field-mode notification, and again whenever it receives the lane state or becomes Owner, so a lost
  notification or a late join cannot leave it shown. The menu covers its BP tab in match mode.
- `knock` (`AutomaticKnockSetBehaviour`): the machine and the [automatic knock](automatic-knock.md#main-field-knock-and-batting-pitcher)
  are never shown together. The machine counts as shown while the lane state is not Hidden; the
  lane syncs `_shownSince` (server time of the change out of Hidden) with the lane state. Showing
  one side from the menu hides the other; when the lane's Owner sees the knock shown too and its
  own `_shownSince` is later, it sets Hidden (the knock yields on a tie).
- `settingsPage`: the menu's Practice / BP tab (`PitchSettingsPage` nested in the menu), which
  replaces the lane's world settings canvas and SHOW / HIDE switch. Connect clears the lane's
  `settingsCanvas`, collider and `visibilitySwitch` and deactivates the old canvas and switch. The
  machine starts Hidden (display OFF).

Both are empty on bullpens and practice lanes: they always count as practice and have no knock.

## Hiding the machine

Hidden (`MachineVisibilitySwitch`, or the knock on the main field) is `BattingPitcherBehaviour._Halt()`
on every client: an unsent preparation, the motion and contact recording end at once and the pitch
being played is marked handled so its leftover delayed events do nothing, but the Ball is left as
it is (a hit ball keeps flying). The model is hidden locally (`SetVisualHidden`). `_Resume()` never
replays a schedule and opens the cycle gate from the current time. The lane controller, UI and bat
switches keep running.

## Validation

**Tools > VVBC > HomePlate > Validate Package Prefabs** checks the HomePlateSet and
LocalPracticeLane source assets; **Validate Open Scenes** checks every HomePlateSet, LocalLane,
HomePlate and pitcher in the open scenes. A lane fails if any behaviour inside it references an
object of another lane. `Runtime/Samples/Scenes/LaneIsolation.unity` holds three shared lanes
(A, B, C; C at 30 degrees) for multi-lane testing.

## Known limits

- The ThrowAim helper is world-wide by design (one per world, found by name) and is not a lane object.
- The verification record of the removed Local Mode and LocalRig (2026-12) is in git history; the
  local lane's own record is in [local-practice-lane.md](local-practice-lane.md#verification).
