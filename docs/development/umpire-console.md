# Umpire console

One screen for the umpire (the Umpire page of the [VVBC Main Menu](menu.md)): the inning score with per-cell corrections,
H / E / BB, both batting orders with the pitchers' counts and the runners, PLAY / TIME, the ball
to the pitcher, the count lamps, the umpire authority, crowd effects and the event log of the
current play. It builds on the [match state](match-state.md), the [automatic umpire](automatic-umpire.md)
and the [roster](roster.md) and changes none of their ownership rules: **the console owns no match
data**; every press is a request the MatchManager Owner decides.

Source: `Packages/org.vvbc.core/Runtime/Match/`.

**VVBC Main Menu.** `UmpireConsoleBehaviour` draws the Umpire page of the
[Main Menu](menu.md#unified-menu), built from vrcui parts by `Editor/UnifiedMenuBuilder.cs` and
connected with **VVBC > Menu > Connect Unified Menu In Open Scene**. The world console prefab
(`UmpireConsole.prefab`) was deleted. The menu tells the console when its page is hidden
(`_OnPageHidden`: no drawing; requests, answers and timeouts go on) or shown (`_OnPageShown`:
drawn once). A scene has one console, so a press is sent once.

| File | Responsibility |
|---|---|
| `UmpireConsoleBehaviour.cs` | Display and requests only (no sync): drawing from events, the local request queue, the runner estimate, labels |
| `UmpireConsoleButtonBehaviour.cs` | One control: forwards its action and index (Button `_Press`, input field `_Submit`) |
| `MatchEditRules.cs` | Pure single-field corrections of a MatchState copy, the runner estimate, the lamp rule |
| `PitchCountRules.cs` | Pure pitch-count table (per pitcher id, once per PitchLineage number) |
| `MatchControllerBehaviour.Edit.cs` | Owner: decides console requests (umpire, generation, revision, dead, range, duplicate), the pitch counts, the ball to the pitcher |
| `MatchTeamMetadataBehaviour.cs` | Synced team names and [team colours](team-colors.md) (Manual, MatchManager root, recovery like the authority) |
| `PlayEventLogSyncBehaviour.cs` | Synced event log of the play (Manual, `MatchManager/EventLog`, deferred dirty sends) |
| `MatchPresentationBehaviour.cs` | Cheer / groan / applause (2D, one channel) and the fireworks interface |
| `Editor/UmpireConsoleBuilder.cs` | Creates the Program Assets and adds the components to `MatchManager.prefab` (root and its `EventLog` / `PracticeState` children) |

## Components

```text
VVBCMainMenu.prefab
├── Menu/Logic/UmpireConsole (UmpireConsoleBehaviour)
└── Menu/Visual/Screen/.../UmpirePage: Scoreboard / AwayOrder / Centre / HomeOrder / EventLog;
    every control: vrcui Button + UmpireConsoleButtonBehaviour (action, index)
MatchManager.prefab (added)
├── MatchTeamMetadataBehaviour (root)
├── EventLog (PlayEventLogSyncBehaviour; acts only while owning it and the root)
└── Presentation (MatchPresentationBehaviour, 2D AudioSource)
```

The page's layout is `UnifiedMenuBuilder`'s (see [menu](menu.md#unified-menu)).

Scene setup: **VVBC > Menu > Connect Unified Menu In Open Scene** links the console (match,
authority, roster, team names, event log, presentation). For the back screen, set
`InningScoreboardBehaviour.teamNames` and `BattingOrderBehaviour.teamNames` to the MatchManager's
`MatchTeamMetadataBehaviour`. Labels are ASCII (the bundled TMP font has no Japanese glyphs).

## Requests and their checks

Every press sends one request at once; there is no edit buffer.
`MatchControllerBehaviour.SubmitEdit(op, a, b, c, revision)` → `RequestEdit(op, a, b, c, generation,
revision, sequence)` on the Owner, which checks in this order: ready and Owner; the caller
(`NetworkCalling.CallingPlayer`) is the umpire; the **authority generation** the sender saw equals
the current one (`MatchOperatorAuthorityBehaviour.GetAuthorityGeneration`, the authority revision),
so a request a former umpire sent before a hand-over is refused; the op exists; the caller's
sequence was not decided yet (duplicate); the ball is dead (state edits); the **MatchState revision**
is the current one (stale); then the op's own ranges and `MatchRules.FindViolation`. An applied edit
is one correction (revision + 1, correction revision + 1, correction history with reason
`100 + op`, one send). The answer (`EditAnswered(requester, sequence, result, revision)`) carries the
revision it produced.

The console keeps a queue of 8 requests and sends one at a time, each on
`max(state revision, last answered revision)`, so fast presses (+ + +) are applied one after
another and never refused as stale because an answer overtook the state; while one is on its way
the status line shows `sending n…`; a refusal is named there and the confirmed value is drawn
again. A request without an answer is given up after `editTimeoutSeconds` (3 s) and the queue goes
on. Requests carry no physical position and nothing is applied locally before the Owner decides.

| Op | Effect (MatchEditRules) |
|---|---|
| AddRuns(team, inning, ±1) | the cell only; R is the sum; inning and half never change; + only in a half reached |
| SelectHalf(inning, half) | the same half: nothing; another: count, outs, bases and the plate appearance in progress cleared, cursors, runs, H / E / BB kept, never an end of the game |
| AddStat(H / E / BB, team, ±1) | never below 0 |
| SetCount(B / S / O, value) | B 0..3, S 0..2, O 0..2; a press on the highest lit lamp takes one back (`LampTarget`) |
| SetCursor(team, row) | offense: that row's batter is up at once, the count kept, a new PA id for another player, a batter on base becomes a virtual runner; defense: who leads off next; an empty row is refused |
| SetRunner(base, player / virtual / 0) | a player of the offense's order leaves any other base and replaces whoever was there; the batter up is refused |
| ClearPlayerBases(player) | off every base, no longer tied to it |
| PitchCount(team, ±1) | the team's **registered P only** (no P: refused, nobody else shown) |
| ClearAttention | attention 0 |
| ResetMatch, EndMatch | see [End of the match, and a new match](#end-of-the-match-and-a-new-match) |
| SetFieldMode(mode) | practice / match ([field mode](match-state.md#field-mode)): to practice only while the match is not in progress; the same mode: applied, no change |
| SetAiDuty(team, role, duty * 4 + mode) | an AI duty mode of one role ([AI fielders](ai-fielders.md#settings)): only the Field duty of C … RF (`IfEmpty` 0, `Off` 1, `Always` 2); the same mode: no change; match and practice alike |
| StartLive(ack) | PLAY: an unstarted match starts (match mode only), flagged attention is confirmed (cleared), then the normal live start |
| Time | the umpire's Time (`DecideForceTime`) |
| BallToPitcher(team) | see Ball to the pitcher |

The console has no field-mode button. The field mode is switched from the main menu's Match
settings page and the menu's overlays ([menu](menu.md#umpire)), which ask the console
(`RequestFieldMode(mode)`, queued as `SetFieldMode` with the same checks; `CanSetFieldMode(mode)`
says whether the umpire may ask now: disabled for everyone but the umpire, while live and, for
PRACTICE, while the match is in progress). The menu also uses the console's authority press for its
CLAIM button (`ClaimLabel`, `IsClaimPending`, `IsClaimArmed`, `ClaimTimeoutSeconds`) and shows the last
refusal (`LastRejectionText`). PLAY on an unstarted match is disabled in practice mode.

The AI field duties are edited from the same tab: its cells are console buttons with the action
`ActAiField` (index team * 10 + role), which queue `SetAiDuty` with the slot's next mode
(`NextAiFieldMode`: IfEmpty → Always → Off → IfEmpty) while the ball is dead (`CanSetAiField`).
Roster and order rows of the console show an AI actor as `AI <role>`.

The roster's order moves (▲ ▼) use `RosterManagerBehaviour.SubmitOrderMove` (the umpire is the
roster operator; the live lock refuses them while live). Moving rows and choosing the batter up are
separate controls.

### Inning beyond 12

The board shows 1..12; MatchState keeps 30 innings as before. Past 12 the status line says
`inning N: the board shows 1-12`; the cells keep showing 1..12. Runs kept in a later half after the
umpire moved the game back are valid (`MatchRules.FindViolation` no longer refuses runs in a half not
reached, only negative runs) and every scoreboard shows them (`InningScoreboardBehaviour.RunsCode`).

## MatchState / PlayState changes

| Field | Change |
|---|---|
| `MatchRules.Walks` (22, + team) | BB of the batting team (the two reserved slots), checked ≥ 0 |
| `MatchRules.MatchSerial` (84) | +1 at every reset, kept by `Reset` |
| `MatchRules.FieldMode` (85) | practice / match, kept by `Reset` and by corrections |
| `MatchRules.AiDuty` (86, + team * 4 + duty) | the AI duty modes, kept by `Reset` and by corrections; `Length` 94 |
| `MatchRules.VirtualRunner` (-1) | a base held by a runner who stands for no player; several allowed |
| `PlayRules.DWalks` (262, + team) | BB of the play (additive); `Length` 264 |
| Snapshot | + the pitch-count table (`PitchCountRules.Length` ints, validated as part 5) |

### H / E / BB

BB is counted by `PlayRules` when a plate appearance ends `PaWalk` (four balls or an intentional
walk; a hit by pitch is not a BB). The B of the inning scoreboard is walks and hit batters together;
until a hit by pitch exists it shows this BB
([totals](automatic-umpire.md#inning-scoreboard)).

**H is counted by `PlayRules`** (decided 2026-12-24, `CountHit`); errors are not considered:

| After a fair ball | H |
|---|---|
| The batter-runner is awarded first base or beyond (also on a misplay) | +1 when awarded |
| Out later, past first base | the hit stays |
| Out of the park, or out of play for two bases | +1, none more when they were ruled at a base before |
| A runner the batter-runner forced is put out on the same ball (force, or a tag before the force base) | 0: `PaFieldersChoice` |
| The batter-runner is out before first base, or the fly is caught | 0 |

A walk, a hit by pitch and an uncaught third strike are no hits. The force out is always known first:
the batter-runner's award of first base waits (`ResultStashed`) until the runner ahead has left it.
A runner put out without a force while the batter-runner takes first counts as a hit, although an
official scorer may call it a fielder's choice. `PlayRules.DLastPaResult` 7 (`PaFieldersChoice`) is the
only new value; the layout and the synced size are unchanged.

**E is not inferred**: the umpire enters it. The umpire corrects any of the three with the console's ±
(`RulingHit` / `RulingError` add to the live play and have no button).

## Virtual runners

`0` empty, `-1` virtual, `>0` a player. In the PlayState a virtual runner is an ordinary RunnerState
slot (its own runner id, base, start base, status) whose player is `-1`; two virtual runners are told
apart by runner id. They take part in occupancy, forces, walk / hit-by-pitch awards, advances, runs,
outs and the end of the half like anyone. Nothing physical is read for them: Time skips their
position (`TimeRules.Check`), the umpire engine does not rule them
(`UmpireEngineBehaviour.NextRunnerDecision`), contacts and tags never name them. They are ruled by
the umpire (TIME, then the console), with one exception (issue #16, decided 2026-12-11): they never
stand in the way of a runner behind them.

**Virtual runners on the way are pushed.** In a match, when a runner is ruled onto or past a base
(`JudgeForceSafe`, `JudgeForceAdvance`, `JudgeRunnerAdvance`, a run) while virtual runners still
stand on the way up to that base, they move up, forced or not (`PlayRules.PushVirtualRunners`): the
nearest one goes one base on, pushing the virtual runners directly ahead of it as a walk does, and
this repeats until the way is free. One moved home scores a run that is recorded. A triple behind
virtual runners on 2B and 3B scores both. Only a player's runner is still waited for
(`PlayRules.VirtualPushable`): with one on the way, or with no free base left before the next
player's runner ahead, the ruling is stashed as before and nobody moves; it is applied with the
push once that runner is ruled. Without this a short order stopped the engine: nobody runs for a
virtual runner, the ruling of the runner behind waited for ever, and no pitch was accepted
meanwhile. A virtual runner the umpire wants elsewhere is still corrected from the console.
Practice mode already ignores virtual runners' occupancy and is unchanged.

**One player, one place.** When the next batter is a runner (one player batting in every row, a
short order), `PlayRules.FreeBatterFromBases` turns that runner into a virtual runner — same runner
id, base, progress and force — and the batter bats (`StartNextPa`, and `Begin` for a committed
runner). When the plate appearance ended on a batted ball (the next batter is running on it), the
runner stays the player's, ruled by the engine from their own contacts, until the batter-runner is
ruled and they are no longer forced (`PlayRules.FreeSettledBatter`, after every ruling); meanwhile
the composition shows them as a virtual runner, so a play ending then commits a valid state. `CheckStart` therefore no longer refuses a start with `AttentionRunnerConflict`; the
earlier tests of that refusal were changed to the new rule.

### Setting runners

Only during TIME. The scoreboard's base: occupied → empty; empty → the estimate
(`MatchEditRules.EstimateRunner`): among the offense's batters who are not up, not on a base and not
out in the last play (`WasOutInLastPlay`), the one whose latest touch in the event log was that base,
the most recent first; otherwise a virtual runner. The umpire corrects a wrong guess with the
order rows' diamonds: a base of that player's row puts them there (overwriting, leaving their other
base), their own base again takes them off.

## Pitch counts

On the Owner the controller listens to the ball (`_OnBallPitchReleased`) and counts each manual pitch
(`KindHandPitch` of the ball history, PitchLineage pitcher and number) whose release server time is
in the live play (`CountPitch`): never during TIME, never twice (a number at or below the highest
counted for that pitcher is a copy), per actual pitcher id. Throws, pickoffs (`ThrowState`) and
batting-pitcher pitches (no lineage) are not counted. The table (16 pitchers) is synced with the
controller, part of the recovery snapshot, shown and corrected only for each team's registered P,
and cleared by a reset. A pitch released during a live play but reported after its commit is not
counted (the play is no longer live).

## Umpire authority

The umpire is the Owner of `UmpireAuthority` ([umpire authority](umpire-authority.md)); there is no
release. The console's single button: `CLAIM` (anyone else, at any time), `CONFIRM CLAIM` after the
first press (cancelled after `claimTimeoutSeconds`, 5 s), `CLAIMING…` until the Ownership arrives,
`TAKING OVER…` until the new generation is synced, then `UMPIRE (YOU)` (disabled). Nothing is enabled
before the claim is confirmed (`IsLocalUmpire`). Every client shows the change
(`UMPIRE: new ← old`) for a few seconds.

## Ball to the pitcher

VRChat has no API to put a pickup into another player's hand, so the ball goes into the **glove**
of the defense's registered P: the Owner checks the request and sends `BallToPitcher(pitcher,
revision)` to everyone; the P's client (only it, and only from the Owner, for a current state) calls
`MatchBallQueryBehaviour.RecallBallToLocalGlove` → `BallBehaviour.RecallToLocalGlove` (an ordinary
Possession, GloveHeld; ownership and conflicts as for a catch). The P takes it into the throwing hand
with the existing pickup, so the pitch and throw paths are unchanged. TIME only. **Needs real-device
checks** (glove equipped for the P, ownership transfer to the P, a ball held by someone else).
The recall makes every client's view of the ball's owner follow the P (`RecallOwner`, issue #60), so
this is also the way out when the ball stands still or differs on one player's screen
([ball network](ball-network-prototype.md#diagnostics)).

## Calls and effects

`UmpireCallBehaviour` is 2D by default (`twoDimensional`: `spatialBlend` 0 at Start) and a call never
starts before the previous clip has ended (`CallGap` = max(spacing, clip length / pitch)). Calls come
only from applied rulings, a new live play (PLAY) and a commit by Time (TIME), whoever asked for it;
corrections never produce calls. Effects (`MatchPresentationBehaviour`): the umpire's press is a
network event to everyone, played when its sender is the umpire; one 2D AudioSource, a new effect
stops the one playing; independent of the calls' source. Fireworks send `_OnFireworks` to
`fireworksReceivers` (empty = nothing).

**Home run.** There is no umpire call for a home run, not even FAIR: the `JudgeFairBall` an
out-of-play home run rules first (at the hit time, just before its award) is not called when a
home-run award follows it among the play's entries (`UmpireCallBehaviour.HomeRunAfter`; a FAIR
called earlier, when the ball passed a base, stays called). The calls read the match on the frame after a change (`_OnMatchChanged` schedules one `_FollowChanges`), so on the MatchManager Owner, where the engine applies the FAIR and the award one after the other, both are read together like the sync every other client receives. Every client, from the same applied rulings the
calls come from (once per event id, official and practice plays alike, the knock included), meets a
home-run award (`JudgeOutOfPlayAward` with arg 4) with the home run presentation: the crowd's
`HomeRun` reaction ([crowd audio](crowd-audio.md); `crowdHomeRunClips` / `crowdHomeRunVolume` of the
[common config](config-system.md); no clip = silent), and `_OnHomeRun` sent to `homeRunReceivers`
(empty = nothing; the world's own celebration; in the Ballpark also the
[back screen movie](back-screen-movies.md)). The event log records it (below). The umpire can also play the
home run effect by hand like the other effects.

## Event log

`PlayEventLogSyncBehaviour` on the `MatchManager/EventLog` child ([sync groups](match-state.md#sync-groups-and-send-priority)). The Owner adds, for the live play of the
adjudication context only (the official play in match mode, the practice or knock play in practice
mode, `AdjLive` / `AdjPlayId`): accepted base touch enter / exit and tag events of the receiver's
checked log (`LogResult` accepted, `LogPlay` = the play), a pitch result the receiver refused
because its sender is not the batter (`RejectedNotBatter`: `NOT BATTER`, by the sender, target
PITCH, in `warningColor`), the ball's accepted glove possessions
(catches) at or after the play's start, and a home-run award of the play (`HOMER`, target BALL, at
the exit time), each with its own server time. Entries are sorted by server time (oldest first), copies are
dropped, at most the console's row count. A change marks the log dirty; one send follows when
`sendIntervalSeconds` (≥ 3 s, default 3) has passed since the last and since the live start, and
`Networking.IsClogged` is false (rechecked every 0.25 s); nothing is sent without a change. When
the play ends (live to not live) with entries not yet sent, one send follows at once, without
waiting for the interval, so the finished play's log is complete on every client. Only the
entries in use are sent ([packed sync](match-state.md#packed-sync)).
A new live play: the previous play's unsent entries are set aside locally (`GetStashCount`, never
sent) and the log starts over for the new play; an event of another play is dropped; a reset (new
match serial) clears it. The console shows the log only when its play is the live play (or, during
TIME, the play committed last) and its serial is the match's. The match state's sync is untouched by
it. A new Owner continues from the log it received.

The console shows more than the synced log: each client merges, for the play shown and with no sync
of its own (`UmpireConsoleBehaviour.CollectRows`), these rows, sorted by server time (a row of the
same time keeps this order, so a touch comes before the ruling it made):

- `PLAY` at the live play's start (live only);
- the synced log's TOUCH / LEAVE / TAG / CATCH / HOMER;
- the play's applied rulings from the match's play log (`GetHistoryEntry`: index 0 while live, else
  the committed play; results applied, ends live or applied from pending): BALL, STRIKE, SWING,
  FOUL, TIP, HBP, WALK, K OUT, K DROP, FAIR, CAUGHT, NO CATCH, OUT, SAFE, ADV, RUN, DEAD, AWARD and
  the umpire's ADV / OUT / H / E, by the player ruled, target the base named. Base-touch rulings
  are the TOUCH rows already and are not repeated;
- once committed, `END` with the reason (TIME, THREE OUTS, FOUL, …) after everything else.

When there are more rows than fit, the newest that fit are shown.

**Redraw (issue #12).** A change heard from another Behaviour (match, authority, roster, team
names, event log) only marks the console dirty and queues one `_Redraw` for the next
frame (`RequestRedraw`), so several changes of one frame — a ruling changes the match and the log
at once — draw once. A press on the console still draws at once. The rows are read in
bulk, one call per source instead of one per field (`PlayEventLogSyncBehaviour.CopyEntries`,
`MatchControllerBehaviour.CopyHistoryEntries`), practice mode
is read once per draw, and the button groups are walked only when their shown state changes.

The status line carries two warnings, also derived on every client without sync of its own:
`ROSTER LOCK PENDING (rulings wait)` while the live play's roster lock is not held yet (the roster's
lock play id is not the live play's; [match state](match-state.md#start-of-live-play-umpire-dead-phase-in-progress-no-attention)),
and the main field's wrong batter (`BOX: <name> NOT THE BATTER (UP: <name>)` or `NOT REGISTERED`),
pushed by `MatchBatterBoxBehaviour` through `SetBatterWarning` ([batter box](batter-box-match.md)).
Neither refuses anything: PLAY always queues the live start while dead.

Columns: ServerTime (25 %, seconds, two decimals), Event (15 %, colour per kind: TOUCH, LEAVE, TAG,
CATCH, HOMER; rulings `rulingColor`, PLAY `playColor`, END `timeColor`), By
(30 %), Target (30 %: base, tagged runner, BALL). Names auto-size to the column. The
console's `engine` field is unused since the review rows were removed (issue #24; kept so placed
instances keep their object indices); the menu's Connect (`UnifiedMenuBuilder`) may still link it.

## End of the match, and a new match

One button beside the scoreboard, for the umpire during TIME. While the match is in progress it is **End game**,
otherwise (before the first PLAY, or after the end) **New game**. Either opens a window over the page that shows the
score and asks (`askWindow`); nothing is sent before the answer. The question goes away by itself when it cannot be
answered any more: PLAY, another umpire, the match ended or started meanwhile, or the page left.

`EndMatch` ends the match by hand with the score as it stands (`GameFlowRules.ResultNow`; even: a tie) and clears the
attention. It is the end the rules make themselves (`DecideEndMatch`, `GameFlowRules.EndGame`) and **not a
correction**: `CorrectionRevision` stays, so the crowd, the back screen and the broadcast present it like an
automatic end. An ended match is not resumed; the next one begins with New game.
Simulation: `BallparkTests.MatchEnd.cs` (`VVBC/Simulation/Run Match End Tests`).

`ResetMatch` (New game; also the panel's Initialize): inning, half, count,
outs, runs, H / E / BB, bases, cursors, attention and the pitch counts start over; the match serial
moves on (the old event log is not shown). Team names and colours, the roster, the batting order and the world
settings are kept. Play ids keep increasing (`LastCommittedPlayId` is kept), so a late ruling or pitch
of an earlier match is a late event of a committed play and never applied.

## Validation

Tsukimi tests (default path): `MatchControllerBehaviour.Edit.Tests.cs` (14: cell edits, half
selection and its kept / cleared fields, H / E / BB, lamps, batter up with the count kept and the
runner freed, runner overwrite and no double placement, the estimate, umpire / generation / stale /
duplicate / live / not-ready refusals, PLAY starting and confirming, the end by hand, reset, pitch counting once and
only while live, P-only correction, counts to late joiners and in the snapshot, the table rules),
`MatchControllerBehaviour.Rules.Tests.cs` (+3 and 2 changed: virtual runners in forces, walks, runs
and outs; Time skipping virtual runners; HBP no BB; one-batter loop; runs kept past the reached
half), `MatchControllerBehaviour.Tests.cs` (1 changed: a batter on base starts with a virtual runner),
`UmpireEngineBehaviour.Tests.cs` (+1: a virtual runner is never ruled),
`ProductionMatchOperatorAuthorityBehaviour.Tests.cs` (Ownership: initial, claim, generation),
`MatchTeamMetadataBehaviour.Tests.cs` (2), `PlayEventLogSyncBehaviour.Tests.cs` (5: order, other
plays, capacity, ≥ 3 s dirty sends and delivery, the send at the play's end, the packed log, the new play's stash), `MatchPresentationBehaviour.Tests.cs`
(1), `UmpireCallBehaviour.Tests.cs` (+1: no overlap), `UmpireConsoleBehaviour.Tests.cs` (3: one request
at a time on the answered revision, a full queue, labels). Reverting the generation check and the
engine's virtual-runner guard turned their tests red.

Not covered by `test`: network events with several values (`RequestEdit`, `EditAnswered`,
`BallToPitcher`, `RequestName`), `NetworkCalling.CallingPlayer`, the Owner and the umpire on different
clients, the ball's real recall and ownership, pickups, UI raycasts, input fields and the VR keyboard,
AudioSource playback, rendering and fonts.

### Real-device checklist

1. Console: grab the bar (VR and desktop), carry it, press buttons while holding it with the other
   hand / the desktop pointer; drop it and it stays; pointing at the screen never picks it up.
2. Readability at arm's length in VR: scores, names (long and Japanese names auto-size; CJK glyphs
   come from the client's fallback), the log rows.
3. Team name: type and confirm on desktop and with the VR keyboard; the back screen follows on
   every client; a non-umpire cannot edit.
4. Authority: CLAIM on two clients at once (one wins), CONFIRM CLAIM → CLAIMING… → UMPIRE (YOU), the umpire leaving hands it to someone;
   a request sent by the old umpire just before a claim is refused.
5. Fast presses (+ five times, lamps) with lag: every press applied once, the status shows sending.
6. PLAY / TIME: calls PLAY and TIME once each, also when a player's Time or the engine ends the play;
   corrections make no call; calls do not overlap; effects play 2D and cut each other, never a call.
7. Ball to P: from TIME, the ball goes into the P's glove (P on another client than the umpire and the
   Owner; ball held by a fielder; ball free), the P throws and pitches as usual.
8. Pitch counts: pitches counted on the pitcher's id while live, none during TIME, throws and
   pickoffs not; an Owner change keeps them.
9. One player alone: register in one row, PLAY, hit, run: the runner becomes virtual and the player
   bats again; walks push virtual runners; TIME, then correct runners from the console.
10. Event log: touches / tags / catches appear within about 3 s on every client, and all of them
    when the play ends; a new PLAY clears
    it; nothing of the old play appears after.
11. New game: everything listed resets, names and order stay; late joiners see the same. End game: the final
    score stays, every client hears and sees the end of the game (crowd, back screen, broadcast), PLAY is refused.
12. Field mode (menu Match settings): PRACTICE -> MATCH hides and stops the main batting pitcher or knock on every client; PLAY is refused
    in practice; MATCH -> PRACTICE is refused while the match is in progress; late joiners see the mode.
