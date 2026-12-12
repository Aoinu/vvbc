# Practice umpire (main field)

While no official match is in progress, the main field keeps an umpire: pitches (manual and the
batting pitcher's) are called, fair / foul, fly outs, force and tag plays are ruled and called,
the count and the bases follow — for practice, without innings, score or the official record. It
reuses the [automatic umpire](automatic-umpire.md) whole (collectors, receiver, engine, calls)
on a practice play kept apart from the official [match state](match-state.md).

Source: `Packages/org.vvbc.core/Runtime/Match/` and `Runtime/Gameplay/Ball/` (pitch lineage).

| File | Responsibility |
|---|---|
| `PracticeGameStateBehaviour.cs` | Practice count (B / S / O), bases (empty / player / virtual), the practice play, one play per pitch, corrections |
| `MatchControllerBehaviour.Practice.cs` | The adjudication context (`Adj*` queries): practice or official by the field mode (`MatchRules.FieldMode`); shown count and bases |
| `PlayRules.cs` (`Practice` and `Knock` flags), `RunnerRules.cs` | The practice profile of a play, the knock play |
| `UmpireEngineBehaviour*.cs`, `MatchEventReceiverBehaviour.cs`, `TagContactDetectorBehaviour.cs`, `PlayerEventCollectorBehaviour.cs`, `UmpireCallBehaviour.cs`, `Runtime/UmpirePitchReporterBehaviour.cs` | Ask the controller's adjudication context instead of the official play |
| `CountDisplayBehaviour.cs`, `BaseRunnerDisplayBehaviour.cs`, `UmpireConsoleBehaviour.cs` | Show (and correct) the practice count and bases while practising |
| `Ball/Model/PitchLineage.cs`, `Ball/BallBehaviour.Network.cs`, `Ball/BallBehaviour.PitchSync.cs`, `Ball/BattingPitcherBehaviour.cs` | Batting-pitcher pitches carry a lineage |

## Mode

The field mode ([match state](match-state.md#field-mode)) decides it, never the phase alone:

| Field mode | Umpire |
|---|---|
| practice (phase not started or ended) | practice |
| match | official (`UmpireEngine` on the official play, live plays only; nothing while dead) |

The umpire switches the mode from the console; the field leaves practice only by that switch, so
the end of a match does not bring practice back by itself. `IsLive()` never switches it.
While the controller's state is unknown or an Owner recovers
(`IsMatchReady` false) there is neither: nothing is decided as practice. Entering match mode ends the
practice play without a commit; practice play ids start at `PracticeGameStateBehaviour.PlayIdBase`
(1 000 000), so an event, ruling or call of one mode never matches a play of the other (collectors,
receiver, engine and calls key everything by play id). The practice umpire is the main field only:
its state follows the MatchManager's ball (`MatchBallQueryAdapterBehaviour.ball`) and only the
HomePlate whose `UmpirePitchReporterBehaviour.practiceField` is on reports practice pitches. Bullpens,
batting lanes, LocalRigs and practice spaces get nothing.

## Knock shots

The [automatic knock](automatic-knock.md) launches the main Ball in practice mode. A knock shot is
told from a hit by the Ball's accepted Hit itself: no batter and no PitchLineage (every bat contact
has a batter; every pitch, and so every hit off one, has a lineage). Nothing new is synced.

When the main Ball's knock Hit is accepted, the practice play so far is committed as it stands (as
for a pitch) and a **knock play** begins at the launch time: `PlayRules.Practice` plus the knock
profile (`PlayRules.Knock` = 1). It has no batter, no runners and no count:

- **fly out**: a catch before the ball touches the ground (the same `JudgeCatch` order and
  tolerances as any fly out, fair or foul territory alike) is called **OUT**;
- **foul**: a foul by the usual fair / foul rules (landing, passing a base, leaving the field over
  foul ground, [out of play](automatic-umpire.md#out-of-play)) is called **FOUL** and ends the knock
  play (`DeadFoul`);
- **home run**: an exit the out-of-play rules make a home run (a home-run boundary or a foul pole in
  flight) is a home run: no call, the [home run presentation](umpire-console.md#calls-and-effects)
  (cheer, event log entry, `_OnHomeRun`) and the end of the knock play (`DeadHomeRun`);
- nothing else is ruled or called: no FAIR, no two-base award, no review (an outcome that would be
  a review is dropped silently), no forces or tags;
- its commit changes nothing: B / S / O and the bases stay as they were (a FOUL never adds a strike).

This also makes the knock a tool for checking a field's foul lines, foul poles and dead-ball zones.

The next knock Hit, a pitch, a dead ball or a correction commits it, as any practice play.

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
Batting-pitcher pitches are not counted as pitches of a pitcher. Since the field mode, the batting
pitcher runs in practice mode only, so the official umpire no longer receives machine pitches; the
acceptance is kept unchanged.

**No bat, no swing.** The batter's reporter reads the swing from Bat Motion; a batter who held no bat
in hand (`BatMotionBehaviour.IsLocallyHeld`) at the crossing nor at the report cannot have swung, so
that pitch is reported as no swing (`UmpirePitchReporterBehaviour.SwingWithBat`) and called by the
zone. A held bat whose motion cannot be measured is reported *swing unknown* and ruled as no swing
(the zone decides; [default rulings](automatic-umpire.md#default-rulings)); a pitch the bat made
contact with is always a swing.

## The practice play

The Owner of the MatchManager keeps it. When the main ball releases a pitch (`_OnBallPitchReleased`, and
`_OnBallPresentationChanged` for the batting pitcher's Pitch state accepted after the local launch)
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

1. `MatchManager.prefab` carries `PracticeGameStateBehaviour` on its `PracticeState` child (match,
   ballQuery; same Owner rule as the receiver, [sync groups](match-state.md#sync-groups-and-send-priority)) and the controller's
   `practice` (**VVBC > Match > Add Umpire Console Components To MatchManager** sets them).
2. Select the main field's HomePlate and run **VVBC > Match > Make Selected HomePlate The Practice
   Field**: its reporter's `practiceField` on (every other reporter off), the ball query adapter's
   `strikeZone` = that HomePlate (the practice batter), the scene controller instance's `practice`.
3. The machine, the reporter, the pitch crossing and the MatchManager's ball query must use one Ball
   (the main HomePlateSet's shared Ball); give every batting pitcher its own `lineageSlot`.
4. The machine pitches while its lane is shown and running (HomePlateSet: visibility, Start), in
   practice mode only, and never while the knock runs ([automatic knock](automatic-knock.md#main-field-knock-and-batting-pitcher)).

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

1. Practice mode: batting pitcher pitches to a batter in the box: BALL / STRIKE / FOUL called, B / S
   on the board; four balls BALL FOUR and the batter on first; three strikes STRIKE THREE, OUT, O unchanged.
2. A manual pitcher on the main mound: the same.
3. Runner A on first, B bats a grounder: force at second then first (OUT, OUT), bases empty, O 0; the
   batting pitcher's next pitch comes during or after the play and is called.
4. Safe at second / first, a fly out, a tag on a runner off the base, a runner back to the base.
5. A virtual runner on first (console): the runner on second is forced; nothing is called for the
   virtual runner; the batter takes first.
6. Switch to match mode: the machine or knock stops, no practice calls; start the match: the official
   umpire takes over, Time keeps it official with nothing called; end the match: still match mode
   until the umpire switches to practice.
9. Knock in practice mode: a caught fly is called OUT (count and bases unchanged); a grounder or a
   bounced fly is not called.
7. Two clients: calls heard once on each; the board the same; the MatchManager Owner leaves mid-play.
8. Bullpens and batting lanes: no calls.
