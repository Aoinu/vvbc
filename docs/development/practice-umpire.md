# Practice umpire (main field)

While no official match is in progress, the main field keeps an umpire: pitches (manual and the
batting pitcher's) are called, fair / foul, fly outs, force and tag plays are ruled and called,
the count and the bases follow — for practice, without innings, score or the official record. It
reuses the [automatic umpire](automatic-umpire.md) whole (collectors, receiver, engine, calls)
on a practice play kept apart from the official [match state](match-state.md).

Source: `Packages/org.vvbc.core/Runtime/Match/` and `Runtime/Ball/` (pitch lineage).

| File | Responsibility |
|---|---|
| `PracticeGameStateBehaviour.cs` | Practice count (B / S / O), bases (empty / player / virtual), the practice play, one play per pitch, corrections |
| `MatchControllerBehaviour.Practice.cs` | The adjudication context (`Adj*` queries): practice or official by `MatchRules.Phase`; shown count and bases |
| `PlayRules.cs` (`Practice` flag), `RunnerRules.cs` | The practice profile of a play |
| `UmpireEngineBehaviour*.cs`, `MatchEventReceiverBehaviour.cs`, `TagContactDetectorBehaviour.cs`, `PlayerEventCollectorBehaviour.cs`, `UmpireCallBehaviour.cs`, `Runtime/UmpirePitchReporterBehaviour.cs` | Ask the controller's adjudication context instead of the official play |
| `CountDisplayBehaviour.cs`, `BaseRunnerDisplayBehaviour.cs`, `UmpireConsoleBehaviour.cs` | Show (and correct) the practice count and bases while practising |
| `Ball/Model/PitchLineage.cs`, `Ball/BallBehaviour.Network.cs`, `Ball/BallBehaviour.PitchSync.cs`, `Ball/BattingPitcherBehaviour.cs` | Batting-pitcher pitches carry a lineage |

## Mode

| `MatchRules.Phase` | Umpire |
|---|---|
| not started | practice |
| in progress (Time and between innings included) | official (`UmpireEngine` on the official play, unchanged) |
| ended | practice |

`IsLive()` never switches it. While the controller's state is unknown or an Owner recovers
(`IsMatchReady` false) there is neither: nothing is decided as practice. Entering the match ends the
practice play without a commit; practice play ids start at `PracticeGameStateBehaviour.PlayIdBase`
(1 000 000), so an event, ruling or call of one mode never matches a play of the other (collectors,
receiver, engine and calls key everything by play id). The practice umpire is the main field only:
its state follows the MatchManager's ball (`MatchBallQueryAdapterBehaviour.ball`) and only the
HomePlate whose `UmpirePitchReporterBehaviour.practiceField` is on reports practice pitches. Bullpens,
batting lanes, LocalRigs and practice spaces get nothing.

## Pitch identity

`PitchLineage` (pitcher, number) identifies a pitch from the release through its hit, catches and
throws. A manual pitch: the player id and the hand session (unchanged). A batting-pitcher pitch now
has one too: pitcher = `PitchLineage.MachineBase` (1 000 000 000) + `lineageSlot` × 100 000 + the
schedule owner's player id (a new synced `_pitchOwner`), number = the synced schedule `_pitchId`. Every
client computes it from the synced schedule (`_appliedId`, the local generation, is never used); the
pitch's local launch sets it on the flight and the formal Pitch snapshot carries it in the existing
synced pitch fields, so the ball history records which pitch each state belongs to. The official
umpire takes the defense P's manual pitches (`KindHandPitch`) **and batting-pitcher pitches**
(`KindPitch` with a machine lineage, `ContactRules.IsMachinePitcher`): a machine on the main field can
pitch an official game; the receiver accepts a pitch result about the defense's P or a machine.
Batting-pitcher pitches are not counted as pitches of a pitcher.

**No bat, no swing.** The batter's reporter reads the swing from Bat Motion; a batter who held no bat
in hand (`BatMotionBehaviour.IsLocallyHeld`) at the crossing nor at the report cannot have swung, so
that pitch is reported as no swing (`UmpirePitchReporterBehaviour.SwingWithBat`) and called by the
zone. A held bat whose motion cannot be measured stays *swing unknown* (the umpire's), as before.

## The practice play

The Owner of the MatchManager keeps it. When the main ball releases a pitch (`OnBallPitchReleased`, and
`OnBallPresentationChanged` for the batting pitcher's Pitch state accepted after the local launch)
with a lineage not yet taken, the practice play so far is **committed as it stands** and a new one
begins at the release time, with the player in the batter's box (`StrikeZoneBehaviour.occupantPlayerId`
of the practice field) as batter. So an open play — a ball in flight, a throw on its way, a force or
tag still undecided — **never holds back the next pitch**; whatever was still undecided is dropped,
never guessed, and a late event or ruling of that play is refused by its play id
(`RejectedWrongPlay`), never applied to the next. Pitches without a batter in the box are not
adjudicated (a play needs a batter).

Practice profile (`PlayRules.Practice` = 1, official plays 0):

- a third strike is the batter's out at once (`PaStrikeout`, no catch to rule, no uncaught third strike);
- **outs are never counted** and nothing ends at three; a play never ends a half or the game; runs
  are not kept;
- a plate appearance that ends starts no next one (the next pitch's play takes the batter in the box);
- virtual runners only make forces: `RunnerRules.CanAdvance` ignores them, a real runner can stand on
  their base (the real one is the one on it), the engine never rules or reviews them (no call);
- anyone who is neither the batter nor a runner fields (`IsDefensiveFielder`, the receiver's tag check,
  the tag detector): practice never reads the roster.

Commit (next pitch, dead ball, correction): B / S as the rules left them (four balls, a strikeout, a
fair ball and a fly out end the plate appearance and reset them), **O untouched**, each base the real
runner the rules put there (a runner out, scored or still on the way to first is off), else the
virtual runner who stood there (virtual runners never advance; a real runner takes their base). B / S
also reset when another player steps into the box.

Synced on `PracticeGameStateBehaviour` (Manual, sent per ruling and commit): the count, the bases, the
batter, the started pitch, the practice play and its times, and the previous play's log (calls of
rulings that came just before a commit). A new Owner goes on from what it received.

## Calls

`UmpireCallBehaviour` reads the adjudication context: the same clips, queue, spacing, 2D source and
age limit. Practice plays make no PLAY / TIME calls. A practice strikeout is called **STRIKE THREE,
then OUT** (the official call folds the OUT into the strike three, unchanged). A fielding out is OUT
only; O never changes. Calls are made from applied rulings once per event id, as officially.

## Corrections and displays

The umpire console (existing authority, generation and revision checks) sends B / S / O and base
corrections; while practising the controller routes them to the practice state (any time: practice
has no Time): the live practice play is committed first, so a later ruling of it can never undo the
correction. Bases take empty, a player (who leaves any other base) or a virtual runner; several
virtual runners are allowed. The count lamps and base diamonds (`CountDisplay`, `BaseRunnerDisplay`,
the console) show the practice values while practising and the official ones during a match.

## Scene setup (main field)

1. `MatchManager.prefab` carries `PracticeGameStateBehaviour` (match, ballQuery) and the controller's
   `practice` (**VVBC > Match > Add Umpire Console Components To MatchManager** sets them).
2. Select the main field's HomePlate and run **VVBC > Match > Make Selected HomePlate The Practice
   Field**: its reporter's `practiceField` on (every other reporter off), the ball query adapter's
   `strikeZone` = that HomePlate (the practice batter), the scene controller instance's `practice`.
3. The machine, the reporter, the pitch crossing and the MatchManager's ball query must use one Ball
   (the main HomePlateSet's shared Ball); give every batting pitcher its own `lineageSlot`.
4. The machine pitches while its lane is shown and running (HomePlateSet: visibility, Start).

TestStadium (local sandbox scene) is set up this way.

## Validation

Tsukimi tests (default path): `PracticeGameStateBehaviour.Tests.cs` (13: mode by phase; B / S, foul
with two strikes, strike three as an out with O kept; four balls; fly out; the double play with O 0
and the next pitch; safe at second and first; tag out / safe; a virtual runner's force and its base
taken by a real runner; a virtual runner never moved; the next pitch while the play is open and the
earlier play's late ruling refused; a correction never undone by a late ruling; sync to a late joiner;
official plays keep their rules), `UmpireEngineBehaviour.Tests.cs` (+1: a practice play calls its own
machine pitch only), `UmpireCallBehaviour.Tests.cs` (+1: STRIKE THREE then OUT),
`BattingPitcherBehaviour.Tests.cs` (+1: machine lineage ids). The Match folder (445) passes with the
official tests unchanged. Removing the practice out rule turned the double-play test red.

ClientSim, TestStadium, one client (2026-11-29): the player in the main batter's box, the main
machine shown and started. Before the match: the machine's pitches carried lineage `1000000001` / 1, 2,
3 from release to the receiver's acceptance, each began its practice play (1000001...), the reporter
reported each, and the engine called STRIKE, STRIKE, STRIKE THREE then OUT; S went 1, 2, then B / S
back to 0-0 with O 0; no review. PLAY on the console (Away batter registered): the official umpire
took the machine's pitches (S 1, 2, strike three on the official play), practice idle; TIME committed the
MatchState (revision + 1, TIME called); End match: practice resumed and the next pitch was called
STRIKE on the practice count. Machine shared Ball, reporter, crossing and ball query were one Ball at
run time. Not run: a ball, a batted ball (no bat swing in ClientSim), the double play, several clients.

Not covered by `test`: the ball's real launches and history on several clients, the batter's box
occupancy, ClientSim / VRChat timing of the pitch notices, network events with several values, Owner
changes in the middle of a practice play.

### Real-device checklist

1. Before the match: batting pitcher pitches to a batter in the box: BALL / STRIKE / FOUL called, B / S
   on the board; four balls BALL FOUR and the batter on first; three strikes STRIKE THREE, OUT, O unchanged.
2. A manual pitcher on the main mound: the same.
3. Runner A on first, B bats a grounder: force at second then first (OUT, OUT), bases empty, O 0; the
   batting pitcher's next pitch comes during or after the play and is called.
4. Safe at second / first, a fly out, a tag on a runner off the base, a runner back to the base.
5. A virtual runner on first (console): the runner on second is forced; nothing is called for the
   virtual runner; the batter takes first.
6. Start the match: the official umpire takes over (no practice calls), Time keeps it official; end the
   match: practice again.
7. Two clients: calls heard once on each; the board the same; the MatchManager Owner leaves mid-play.
8. Bullpens and batting lanes: no calls.
