# Batter box during a match

The main field's batter box in match mode (decided 2026-12-09). It shows who is in the box, warns
when that is the wrong player, shows on the strike zone whether the ball is live, and keeps bats
from the main field to the offense. Nothing here refuses PLAY, a pitch or a ruling: the umpire
decides, and the receiver of the batter's pitch result still checks the sender
([automatic umpire](automatic-umpire.md#pitch-result-batters-client)).

## Scope

- Only the main field (the HomePlate whose `UmpirePitchReporter` has `practiceField`), only in match
  mode, only while the match is in progress (`MatchRules.PhaseInProgress`) and not in practice
  (`BatterBoxRules.MatchOn`). Before and after the game, in practice mode and in practice nothing is
  shown and nothing is blocked.
- Bullpens, local practice lanes and practice HomePlates are not affected.

## Components

| File | Role |
|---|---|
| `Runtime/MatchBatterBoxBehaviour.cs` | One per scene, under the main HomePlate (`MatchBatterBox`). Every client; no sync. Lives in `Runtime/` because it reads Ball/, Bat/ and Match/. |
| `Runtime/Match/BatterBoxRules.cs` (+ `.Tests.cs`) | The rules as static functions, tested on their own. |
| `StrikeZoneBehaviour.occupantListener` | Told `_OnBoxOccupantChanged` when the synced occupant changes on this client. |
| `BatSpawnSwitchBehaviour.SetBlocked` | Disables the switch's interaction on this client. |
| `BatBehaviour._StowNow` | Stows the own bat now, or at its release while held. |
| `UmpireConsoleBehaviour.SetBatterWarning` | The warning on the console's status line. |
| `Editor/MatchBatterBoxBuilder.cs` | `VVBC/Match/Place Batter Box Displays In Open Scene`: places and wires the objects (again: rebuilds them). |

`MatchBatterBoxBehaviour` runs on `_OnMatchChanged`, `_OnRosterChanged` and `_OnBoxOccupantChanged`
only; it reads the state into fields first (the match state in one call, `CopyEffectiveState`) and
applies only what changed (texts, `SetActive`, the switches, the console).

## Rules (`BatterBoxRules`)

- **Expected batter**: the shown batter of the plate appearance in progress (`GetShownBatterId`),
  else the player at the offense's order cursor (`MatchRules.Cursor`, `GetPlayerAtOrder`). The shown batter
  is the plate appearance's batter, except while that player is still running the batted ball that
  ended the last plate appearance as themself (a short order: the order moves on at the fair ball,
  `PlayRules.FreeSettledBatter` frees them later): until then it is the batter who hit that ball
  (`PlayRules.ShownBatter`; issue #16, decided 2026-12-11). The box, the wrong-batter warning and
  the order board (`BattingOrderBehaviour`) show it; the plate appearance, the order cursor and
  everything synced are unchanged. Without it the display called a forced runner back to the box
  before they had reached their base.
- **Order board highlight** (`BattingOrderBehaviour.ActiveBatter`, decided 2026-12-14): each team's
  board always highlights one batter, live or not and in every phase: the offense's shown batter
  while a plate appearance is in progress, otherwise the player in that team's order cursor row
  (the batter up next; for the defense, its next half-inning's leadoff). An empty cursor row
  highlights nothing, which tells the umpire to close up the order by hand. The pitcher's row below
  the order is lit while the team is in the field ([batting order](automatic-umpire.md#batting-order)).
- **Wrong batter**: someone is in the box (`occupantPlayerId`) who is not registered on either team,
  or who is not the expected batter. An empty box, or no batter to expect, is never wrong. While the
  roster is not known the occupant counts as registered (no warning on a guess).
- **Zone**: dead → a red cross and `TIME`; live while the roster lock is not held yet (the roster's
  lock play id is not the live play's; rulings wait) → a yellow `STANDBY`; live with the lock →
  nothing.
- **Bats**: blocked for the local player when a match is on and the player is not on the offense
  (the defense and unregistered players). On the change to blocked the main field's spawn switches
  are disabled and the own bat (a PlayerObject, shared with the bullpen switches) is stowed once;
  bullpen switches keep working, and a bat carried in from there is accepted. Unblocked, the
  switches come back. Nothing changes while the match state is not known.

## Displays

All on the UI layer (5), under `MatchBatterBox` in plate space (+Z toward the pitcher):

- `OccupantName` (white) and `Warning` (red: `NOT THE BATTER  (UP: <name>)` or `NOT REGISTERED`) lie
  on the ground in front of the plate, read from the catcher's side.
- `WrongGround`: a red translucent quad over both boxes while the batter is wrong.
- `TimeMark` (red cross and `TIME`) and `StandbyMark` (yellow `STANDBY`) stand at the strike zone,
  facing the pitcher.
- The umpire console's status line: `BOX: <name> NOT THE BATTER (UP: <name>)`.

Materials: `Runtime/Materials/MT_BatterBoxWrong.mat`, `MT_BatterBoxTime.mat` (Sprites/Default).

## Logging

`batterbox.occupant` and `batterbox.block` ([diagnostic logging](diagnostic-logging.md)).

## Validation

- `BatterBoxRules.Tests.cs` (4 cases).
- Real device: the texts' size and placement; that the UI layer is visible to players and left out
  of the VRChat camera as expected; the switches' block for defense and unregistered players; a
  held main bat stowing at its release; a bullpen bat accepted in the box; STANDBY only between PLAY
  and the lock.
