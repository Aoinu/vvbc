# Match state foundation (MatchState / PlayState)

Match progress, the interface for the automatic umpire and scoring. Phase 1 implements the
state, its sync and recovery, the live/dead cycle with immediate commits, the roster lock, the
umpire authority, Time, manual corrections, the batting order and the base rules a ruling needs,
with rulings entered by hand for development. Physical judgement (base contact, tags, forces,
catches, batted balls, automatic pitch calls) and the PlayerObject event sync come later and plug
into the interface below.

Source: `Packages/org.vvbc.core/Runtime/Match/` (the roster moved to `Match/Roster/`, see
[roster](roster.md)) and `Runtime/MatchBallQueryAdapterBehaviour.cs`.

| File | Responsibility |
|---|---|
| `MatchRules.cs` | MatchState layout, phases, results, attention bits, invariants (`FindViolation`) |
| `PlayRules.cs` | PlayState layout (BaseSnapshot, Delta, runtime), ruling codes and results, `Begin`, `Apply`, `Compose`, `Commit`, dead-ball causes |
| `PlayEvents.cs` | Event identity and duplicate suppression (per-source watermark), display log of a play |
| `RunnerRules.cs` | RunnerState slots, force, occupancy, passing, walk / hit-by-pitch awards |
| `ScoringRules.cs` | Runs against the third out (kind and server time) |
| `GameFlowRules.cs` | Batting order with empty rows skipped, half-innings, end of the game, walk-off |
| `TimeRules.cs` | The conditions of a player's Time |
| `MatchControllerBehaviour.cs` | Synced MatchState + PlayState, queries, change event, commands, dead-ball decisions, manual correction |
| `MatchControllerBehaviour.Live.cs` | PlayState component: live start and roster lock handshake, rulings, Time, dead balls, commit |
| `MatchControllerBehaviour.Sync.cs` | Send retries, receiving (validated), Owner recovery (validated candidates, failed-recovery stop) |
| `MatchControllerBehaviour.History.cs` | History of the live and the last committed play, event contract for the engine and the EventCollector |
| `MatchBallQueryBehaviour.cs` / `Runtime/MatchBallQueryAdapterBehaviour.cs` | Confirmed ball possession for the controller (adapter across folders) |
| `Roster/ProductionMatchOperatorAuthorityBehaviour.cs` | The umpire (production `MatchOperatorAuthorityBehaviour`) |

## Components and sync

`MatchManager.prefab` holds `MatchControllerBehaviour` and `ProductionMatchOperatorAuthorityBehaviour`
on one GameObject (Manual sync, one Owner) and the `BallQuery` child with the adapter.

**The PlayState is a logical component inside `MatchControllerBehaviour`, not a second synced
Behaviour.** The design allows the sync split to differ from the logical split; one Behaviour sends
MatchState and PlayState in one serialization, so a client always receives a pair that belongs
together and never combines data of two Behaviours by arrival order. (Tsukimi tests can also only
serialize the Behaviour under test.) The PlayState logic is pure (`PlayRules`, `RunnerRules`,
`ScoringRules`) and only `MatchControllerBehaviour.Live.cs` calls it.

Synced on `MatchControllerBehaviour`:

| Field | Content |
|---|---|
| `_match int[94]` | MatchState (`MatchRules` layout) |
| `_play int[264]`, `_playTimes double[27]` | PlayState (`PlayRules` layout, event table and current log included) and its server times |
| `_issuedPlayId` | Highest play id handed out (play ids are never reused) |
| `_corrections int[16]`, `_correctionTimes double[4]`, `_correctionNext` | The last four manual corrections |
| `_history int[114]`, `_historyTimes double[12]`, `_historyNext`, `_historyCount` | Display history of the last committed play |
| `_pitchCounts int[48]` | Pitches per pitcher of this match ([umpire console](umpire-console.md#pitch-counts)) |

Size is fixed (about 2.6 KB); a send happens on each accepted change (a ruling, a commit, a
correction), never per frame. Nothing grows with the length of a live period: pitches fold into the
count, duplicates are suppressed by a per-source watermark (see Events), the log keeps 12 entries
per play and the history one committed play.

### Sync groups and send priority

VRChat serializes every synced Behaviour of a GameObject together, so a Behaviour that sends often
makes every other Behaviour of its object send too. The 2026-12-08 device test sent the whole
MatchManager object (10.2 KB) two to four times per practice pitch, about 17 KB/s against VRChat's
outbound limit of about 11 KB/s ([bandwidth check](clientsim-simulation.md#通信量全-ballpark-ケース共通)).
Since 2026-12-09 the Behaviours that send for different reasons sit on their own child objects, and
the live start, which every client waits for, is the smallest send and never shares its moment with
a send that can wait:

| Object | Behaviours | Size (x1.1), sent whole until 2026-12-12 | Size (x1.1), [packed](#packed-sync), a usual play | Priority |
|---|---|---|---|---|
| `MatchManager` (root) | MatchController, UmpireEngine, MatchTeamMetadata, operator authority | about 3.1 KB | about 0.8 KB (the controller's part 2.8 KB to 0.5 KB) | **immediate**: live start, rulings, commits, corrections |
| `MatchManager/PracticeState` | PracticeGameState | about 2.4 KB | about 0.5 KB (its tables 2.1 KB to 0.3 KB) | **immediate**: practice play start (a pitch), rulings, commits |
| `MatchManager/EventReceiver` | MatchEventReceiver | about 2.5 KB (2.3 KB by the estimate) | about 0.4 KB | **deferred**: at most one send per `sendIntervalSeconds` (1 s) |
| `MatchManager/EventLog` | PlayEventLogSync | about 1.2 KB (1.1 KB by the estimate) | about 0.2 KB | **deferred**: at most one send per `sendIntervalSeconds` (3 s), and once when the play ends |
| `MatchManager/TodayRecord` | [TodayRecord](player-profile.md#todays-record) (since 2026-12-30) | — | about 0.6 KB late in a game (calculated) | **deferred**: once per plate appearance after its play, at least 3 s after the play's start, and once when a match begins |

- **Same Owner.** Nobody calls `SetOwner` on the MatchManager or its children: VRChat gives all of
  them to the master and moves them together when the master leaves. Each object's Ownership moves
  on its own, so for a moment a child can have another Owner than the root. A child acts as the
  Owner only while this client owns **both its own object and the root**
  (`Networking.IsOwner(gameObject) && Networking.IsOwner(match.gameObject)`); its recovery runs on
  its own `OnOwnershipTransferred` and again on the controller's `_OnMatchChanged` once the root is
  owned too.
- **Pairing.** MatchState and PlayState stay in the controller and arrive in one serialization. The
  children hold structures that were already separate from the controller's state (the
  practice state, the receiver's tables, the console's event log); none of them is combined with
  the controller's state by arrival order.
- **Deferred sends.** A deferred Behaviour marks itself dirty and sends once the interval since its
  last send has passed. A change that comes from a new live play (the receiver releasing the
  previous play's inbox, the event log starting over) waits at least `sendIntervalSeconds` after
  the live start, so the controller's live start goes out alone. While `Networking.IsClogged` a due
  deferred send waits (checked again every 0.25 s); immediate sends never wait.
- **Congestion log.** Every Owner send checks `Networking.IsClogged` and writes `net.clogged`
  ([diagnostic logging](diagnostic-logging.md#310-ネットワーク混雑net送信するクライアントだけ)): an immediate send made while
  clogged, a deferred send held back (once per clogged stretch) and the send that ends the wait,
  with how long it waited.
- **Not covered here:** PLAY travels from the umpire's client to the MatchManager Owner as a network
  event, one more hop when the umpire is not the master. Moving the MatchManager's Ownership with
  the umpire would remove it but touches the authority design ([umpire authority](umpire-authority.md));
  it is a separate task. The live start's delay is checked on devices (Validation).

### Packed sync

Since 2026-12-12 (issue #40) the tables of MatchController, PracticeGameState, MatchEventReceiver,
PlayEventLogSync and PlayerEventCollector are no longer synced variables themselves. Every send
still carries the whole state (a late joiner and a new Owner get everything from one send), but
without its zeros and unused slots:

- **In memory nothing changes.** The Owner packs the tables into the synced `_wire...` arrays in
  `OnPreSerialization`; a receiver unpacks them into the same tables at the top of
  `OnDeserialization`, before any other check. The synced scalars (revisions, counts, play ids)
  stay as they were.
- **Ints**: only the non-zero elements, each as a position (`ushort`) and a value. Values that fit
  16 bits go to `_wireAt` / `_wireShort`, the others (play ids, packed records) to `_wireWideAt` /
  `_wireWide`. A position counts through the Behaviour's int tables in the order they are packed.
  Tables with a count (the receiver's log and inbox, the event log) are packed only up to it.
- **Server times**: only the non-zero ones. `_wireTimeBase` is the first non-zero time packed (the
  play's start while a play is live). A time closer than 1000 s to the base whose offset, added
  back, is a valid server time is sent as a `float` offset (`_wireTimeAt` / `_wireTime`); any
  other time, including one on the other side of the server-time wrap, is sent as it is
  (`_wireFarAt` / `_wireFar`). A float offset below 1000 s is exact to 0.03 ms (float spacing
  0.06 ms at 1000 s), inside the 0.1 ms agreed for issue #40: event times come from frames
  (11 ms apart at 90 Hz), so an order of two events is not changed by it. No modular arithmetic is
  used, so a negative or wrapping server time ([server time](server-time.md)) needs no special
  case. The Owner keeps its own exact doubles; a received offset packs again to the same value.
- **Positions** (`Vector3`, receiver and collector): only the non-zero ones, unrounded.
- **No bit packing.** Arrays of `ushort`, `short`, `int`, `float`, `double` and `Vector3` only.
- **Validation.** The arrays have variable lengths, so a receiver checks them: paired lists of the
  same length, at most the tables' capacity, positions ascending and inside the tables. Lists that
  do not fit make the whole received state invalid (the Behaviour's existing invalid-state path:
  nothing of it is shown), never a partly filled table.
- **Cost** (tests with `[CostLimit]`, Udon time by the test runner's estimate): a usual state packs
  in 0.1 to 0.4 ms on the Owner (the controller 0.38 ms) and unpacks in 0.06 to 0.12 ms on a
  receiver; a full receiver table unpacks in 0.45 ms. The limit is 0.5 ms per receive.
- T# cannot share a helper type across module folders, so each of the five Behaviours carries the
  same block of pack / unpack methods; keep the copies alike.

Estimated bytes of one send (before the 1.1 factor, the Behaviour alone, pinned by the tests named
`...IsSentWithoutItsZeros` / `ThePacked...`): MatchController 2580 to 464 (a play with two rulings,
one committed play in the history), PracticeGameState 1949 to 259, MatchEventReceiver 2090 to 356
(three accepted events of two sources), PlayEventLogSync 986 to 154 (six entries),
PlayerEventCollector 1046 to 190 (three events). A table that is full of non-zero values costs
2 B per element more than before; the tables of a play never are. The AI director's plan table
(about 300 B) is still sent whole.

Late in a match the controller's tables are dense (full ruling logs of the play and of the
committed play, every role and batter taken): 1476 B per send by the test
`ABusyMatchStateIsSentWithoutItsZerosAndComesBack`, about 1.4 KB in the 2026-12-12 Ballpark
match runs (the receiver and the event log about 0.5 KB each). The first 10 s window of
1,024 B/s was not met by the match cases with this size (the check allows 2,048 B/s since
2026-12-13); sending runs of consecutive elements
(a start, a count and the values without positions) is the next lossless step and is not
implemented.

The umpire authority syncs `_umpireId` and `_revision` itself. The roster syncs its tables plus the
lock (`_lockPlayId`, `_lockHighPlayId`, `_lockGeneration`).

### MatchState (`MatchRules`)

Field mode ([below](#field-mode)); phase (not started / in progress / ended) and result; inning (1..30), half (top = Away bats); outs
0..2; balls 0..3; strikes 0..2 (3 only while `AttentionUnresolvedRuling` is set); hits, errors and walks (BB)
per team; per-team order cursor (row 0..8 of the batter up or next up); plate appearance id and the
batter of the plate appearance in progress (0 = none); runners on 1B/2B/3B (player ids, `VirtualRunner` -1 for a runner standing for no player, the legal
committed placement); `MatchSerial` (+1 per match reset); `LastCommittedPlayId`, `Revision`, `CorrectionRevision`, `Attention`; inning
runs `[team * 30 + inning - 1]`. Offense/defense are derived from the half, totals from the inning
runs. A game past 30 innings stops advancing with `AttentionInningCapacity`; no inning is ever
overwritten. A scoreboard shows `GetInningsToShow()` (the regulation, more when the game went on),
independent of the data.

`FindViolation` (also the answer to a rejected correction) checks: lengths and revisions, phase vs
result, inning/half, outs, count, runs (never negative; runs in a half not reached are allowed since
the umpire console can move the game back), hits/errors/walks,
cursors, the plate appearance, runners (one player on one base) and that the batter is not a runner.

Attention bits: unresolved ruling at commit, runner conflict, no batter, inning capacity, game-end
review, invalid ruling, recovery reset, batter changed, event capacity. Any bit stored in the MatchState refuses the next live start
until the umpire clears it with a correction. Runner conflicts and a missing batter are checked
again at every live start instead of being stored.

### Field mode

The main field is either in **practice mode** or in **match mode**, an explicit MatchState field
(`MatchRules.FieldMode`: `FieldPractice` 0, `FieldMatch` 1) instead of a value derived from the
phase. It is part of the MatchState so the controller keeps one authoritative state and a client
always receives the mode together with the phase it belongs to.

| Field mode | Phase allowed | Umpire | Batting pitcher / knock |
|---|---|---|---|
| practice | not started, ended | [practice umpire](practice-umpire.md) | usable |
| match | not started, in progress, ended | official umpire on live plays only; nothing automatic while dead (Time, between plays, before the start, after the end) | hidden and stopped; showing and START refused |

- **Switching**: the umpire only, from the Main Menu's Match settings page or a mode overlay
  ([menu](menu.md#practice)), through the console edit
  `SetFieldMode(mode)` ([umpire console](umpire-console.md#requests-and-their-checks)), with the
  console's checks (umpire, authority generation, dead, revision) and applied as one correction
  (revision + 1, one send). To practice only while the phase is not in progress; a request for the
  mode already in place is answered applied without a change. Starting the match (`_SubmitStartMatch`,
  the console's PLAY on an unstarted match) is accepted only in match mode.
- **Invariant** (`FindViolation`): `FieldMode` is 0 or 1, and practice never has the phase in progress.
- **Kept across**: a manual correction keeps the Owner's `FieldMode` (the console cannot edit it),
  Initialize / `ResetMatch` / `_SubmitRecoveryReset` keep it, a new match state with nothing to
  recover starts in practice. Ownership changes recover it with the rest of the MatchState.
- **Consumers** read it, they never store it: the practice umpire (`PracticeGameStateBehaviour.IsActive`),
  the adjudication context (`Adj*`), the umpire console (the switch's checks), the main menu (the
  Match settings page, the overlays and the page it opens on), the game
  control panel (display only), and through the root adapter `FieldModeAdapterBehaviour` (Ball/ cannot see Match/) the
  main HomePlateSet and the automatic knock (`FieldModeSourceBehaviour.IsPracticeMode()` /
  `IsMatchMode()`, `_OnFieldModeChanged` to registered listeners when the mode changes). Until the
  controller is ready (`IsMatchReady`) both answer false: START of the machine and the knock is
  refused until a state is known, and only a known match mode hides and stops them.

### PlayState (`PlayRules`)

- **BaseSnapshot** (never changed after `Begin`): play id, start server time, base MatchState
  revision, roster revision and lock generation, regulation innings, the 20 role slots and the 18
  order rows resolved to the actual batter (P/DH shared row resolved by the roster). Its MatchState
  part is the committed MatchState at that revision: MatchState cannot change while live (commits
  end the live period and corrections are dead-only), so each client keeps a local copy
  (`_baseMatch`) instead of syncing it twice.
- **Delta**: additive runs (offense, current inning), outs, hits and errors per team; overwrite
  fields with a Set flag (`DCountSet` + balls/strikes, `DPaSet` + PA id/batter, `DCursorSet` +
  cursor), so a set 0 differs from "unchanged"; plate appearances ended and the last result;
  half-inning end; game end (walk-off); attention.
- **Runtime**: the physical pitch the umpire engine handled last and its handled stages
  (`PhysPitcher`, `PhysPitchNumber`, `PhysStage`; [automatic umpire](automatic-umpire.md#identities)),
  pitch sequence (Pitch ID = play id + sequence, separate from the PA id), runner id
  sequence, batted-ball flag (forces apply), third-out kind and time, open third strike, runs since
  the last pitch with their times, the time of the last pitch ruling and of each runner's last
  ruling, pending rulings (a base still held by a runner ahead), the event table (PlayEvents
  sources) and the display log. The three are separate structures.
- **RunnerState**: four slots (three on base + batter-runner): runner id (never reused in a play),
  player, source PA (0 = carried from the committed state), start base of the current batted ball,
  awarded base (0 = home / batter-runner, 4 = scored), last reported contact and its sequence,
  status (active / out / scored).

`EffectiveState = Compose(BaseMatchState, PlayState)`: base + additive fields, overwritten fields
where set, runners from the RunnerState, sticky attention. `MatchControllerBehaviour` caches it per
(match revision, play id, play revision); the cache is never authoritative.

A received PlayState counts as live only when `Live == 1` and it passes
`PlayRules.FindViolation(play, times, match)` against the MatchState that came with it (which
includes its base revision being that MatchState's revision and its play id being above
`LastCommittedPlayId`). A committed play is never shown again; an invalid one is counted
(`GetInvalidReceivedCount`) and not shown.

## Events

Every ruling is an event; `PlayEvents` holds the identity table, `PlayRules` the order rules.

### Event id

`(play id, source id, sequence)`, separate from runner ids. The play id is the PlayState itself: a
ruling for another play is refused before the table is read (`RejectedWrongPlay`, or counted as late
when that play is committed). Source ids:

| Source | Id | Sequence |
|---|---|---|
| A player's own events (PlayerObject / EventCollector, later) | `playerId` | per play, from 1 |
| The umpire's manual rulings (panel) | `PlayEvents.SourceManualBase + playerId` (`ManualSourceId`) | per play, from 1 (the panel restarts it for every play) |
| An automatic umpire engine on the Owner | `PlayEvents.SourceEngineBase + Owner playerId` (`EngineSourceId()`) | per play, from 1 |

The engine id contains the Owner, so after an Owner change the new engine never reuses the old
engine's numbers, and manual and automatic rulings never collide.

### Duplicates

Per source the PlayState keeps a watermark W (every sequence <= W is settled) and a bit mask for
W+1 .. W+30 (`PlayEvents.Window`). Settled means applied, accepted into the pending list,
superseded, rejected after a state check, or declared missing. A sequence above W that is not in the
mask has not arrived: it is a hole, not "processed", so a late copy is still taken. Consecutive
settled sequences move W up, so the table never grows (12 sources, `PlayEvents.MaxSources`, 36
ints). A sequence more than 30 above W, or a 13th source, is refused with `RejectedFull` and
`AttentionEventCapacity` (never dropped silently; the sender keeps it). The table is part of the
PlayState, so it is synced and recovered with it: a ruling applied before an Owner change stays a
duplicate afterwards.

`DeclareEventMissing(playId, source, seq, serverTime)` closes a hole the sender knows will never be
filled, so "the earlier event has not arrived" (a hole) is told apart from "there is no earlier
event" (declared). `GetEventWatermark(source)` and `IsEventSettled(source, seq)` let the sender see
what is settled and resend only the rest; it needs no table of its own.

### Order

Arrival order is never taken as the order of events:

- **Pitch rulings** (ball, strikes, foul, hit by pitch, walk, strikeouts, fair ball, the batter's
  catch) form one line in time. One earlier than the last applied pitch ruling cannot be placed (the
  count depends on the order): `RejectedContradiction`, the umpire decides.
- **Runner rulings** are ordered per runner by the server time of the runner's last ruling. An
  earlier ruling that what is already ruled implies (an advance to a base the runner has since
  passed, an advance before an out, a ruling before a score, a second out) is `ResultSuperseded` and
  changes nothing: `t11 -> 3B` then `t10 -> 2B` ends as in order. One that contradicts it (an earlier
  out of a runner ruled to have advanced later, a run before an out, any ruling after an out or a
  score) is `RejectedContradiction`.
- **Dependencies between runners**: a ruling for a base a runner ahead still holds waits in the
  pending list (4 entries, `ResultStashed`) and is applied by server time once the base is free; it
  is logged again when it reaches the Delta (`ResultAppliedFromPending`). Independent rulings are
  applied at once; nothing waits for other players' events in general.
- **The third out** closes the half by time: see Third out and runs.
- **Base contact** (`BaseTouch`) keeps the newest report by its sequence; it never awards a base.

A ruling that cannot be placed is never forced into an order: it waits (pending) or goes to the
umpire (contradiction). Time and dead balls never wait: whatever is open is committed as it is and
flagged (`AttentionUnresolvedRuling`); later rulings for that play are only counted.

### Pending, settled and applied

Pending rulings are settled (a resend is a duplicate) but not in the Delta yet. They are applied by
`RetryPending`, cleared by the umpire (`RulingClearPending`), or committed open with the flag. The
display log records both steps. The event table, the pending list and the log are three separate
arrays: a full log never frees an event id or drops a waiting ruling.

### Play history

The current play keeps its last 12 rulings (`PlayEvents.MaxLog`) with a total count. At the commit
its header (play id, end reason, attention, log total and index, pitches) and log move into
`_history` (the last committed play, replaced at the next commit; every reader uses only the live
play and the last committed one: the calls, the event log and the console. Four plays until
2026-12-09). `GetHistoryPlayCount`, `GetHistoryPlayField(index,
field)`, `GetHistoryEntryCount(index)`, `GetHistoryEntry(index, entry, field)` and
`GetHistoryEntryTime(index, entry)` read it: index 0 is the live play while live, then committed
plays newest first; entry 0 is the newest; entry fields are `PlayEvents.LogCode / LogSource / LogSeq
/ LogRunner / LogArg / LogResult / LogPitch / LogOutcome` and the server time. The result is the reason (applied,
pending, superseded, not accepted, contradiction); the attention of each play says what needs the
umpire. The outcome is what the ruling did when it was applied (`PlayEvents.Outcome`: a third strike
open after it, the plate appearance result it ended), fixed in the entry so that a reader of a later
state (the umpire calls, rulings received together) never reapplies the state of another time to it. The history travels with the state to late joiners and is part of the recovery snapshot.

### PlayState validation

`PlayRules.FindViolation(play, times, match)` (0 = valid; an all-empty play is valid) checks:
lengths; metadata (live flag, play id, revisions, lock generation, regulation); the pairing with
the MatchState; outs and the half-end and third-out kind together; count and open strikeout;
additive delta never negative; plate appearance and cursor; runtime fields and attention range;
every runner slot (status, ids within the issued range, player, bases, start base, contact, scored
only at home); runners against each other (unique ids, one active runner per player and per base,
the batter not an active runner); pending entries (code, runner, base, settled event id, empty
beyond the count); the event table and log indices (`PlayEvents.FindViolation`); server times
(folded server times, zero and negative included, and not more than `PlayRules.TimeSkew` = 10 s
before the start measured wrap-aware ([server time](server-time.md)), which leaves room for
SimulationTime corrections); the roster snapshot. It is used for every received state and every
recovery candidate.

## Live / dead cycle

### Start of live play (umpire, dead, phase in progress, no attention)

Live starts at once, from the roster as it is; the lock follows (2026-12-09: one sync instead of
three hops between PLAY and live).

1. The Owner hands out play id `max(issued, roster lock high, last committed) + 1` (published, so
   a new Owner never reuses it).
2. It reads the roster snapshot (roles and resolved batters) from the current registration.
3. `PlayRules.Begin`: committed runners become runners of the play; a plate appearance in
   progress continues only with its own batter in its own order row, otherwise the next batter's
   starts. A next batter who is a runner leaves that runner on base as a virtual runner
   ([umpire console](umpire-console.md#virtual-runners)); this replaced the former
   `RejectedRunnerConflict` refusal. A changed batter of the plate appearance in progress (another player registered in the
   row, the order moved, the P/DH shared row now bats someone else) refuses the start with
   `RejectedBatterChanged`; the batter who left refuses it with `RejectedNoBatter`. Nothing is removed, replaced or handed over (the count is
   never given to another player); the umpire corrects the state (for example sets the new
   batter, or ends the plate appearance). Position changes that keep the same batter in the same
   row change nothing. A refused start still uses up its play id.
4. Live is published (`match.live`).
5. It sends `RequestLiveLock(playId)` to the Roster Owner, who checks that the caller owns the
   MatchManager object and that the play id is above every play id locked before, stops taking
   changes and publishes the lock with a new roster revision and lock generation.
6. On `_OnRosterChanged` the Owner sees its play id locked (`match.lock confirmed`).

Until the lock holds, rulings wait (`RosterLockHolds`; the engine sends a refused ruling again)
and every client shows the play as waiting (the strike zone's STANDBY, the console's ROSTER LOCK
PENDING). A roster change accepted between the start and the lock counts from the next play: the
play runs on its snapshot. A lock not held within `lockTimeoutSeconds` (3 s) is asked for again,
every `lockTimeoutSeconds`, with a warning (`match.lock retry`, `GetPendingLockRequests`); the
play is never ended for it (no Time). Time, a dead ball or a commit releases the lock as before.

### Rulings

`ApplyRuling(playId, source, sequence, serverTime, code, runnerId, arg, umpire)` on the Owner is the
only entry. It refuses rulings while not ready or while the roster no longer holds this play's
lock (`RosterLockHolds`, e.g. after a roster recovery; the controller asks for the lock again), for another play (a committed play's ruling is
counted as a late event in the diagnostics and never applied), before the play started (server
time), duplicates, and anything the state contradicts. How events are identified and ordered is
in Events below. Codes:

| Code | Effect |
|---|---|
| Ball / CalledStrike / SwingingStrike / FoulTip / Foul | Count; four balls award the batter; a third strike opens the strikeout (no pitch until it is ruled); a foul adds a strike below two |
| HitByPitch | Accepted, then the live period ends with the dead-ball cause: batter to 1B, forced runners up, then commit |
| Walk | Intentional walk (same award, live continues) |
| StrikeoutCaught / ThirdStrikeUncaught | Batter out, or (1B empty or two out) batter-runner |
| FairBall | Batter-runner, forces start, plate appearance ends; the batter's award of first base is a hit unless a forced runner was put out ([H / E / BB](umpire-console.md#h--e--bb)) |
| Catch | Runner 0: the batter's fly (fair or foul) caught; or the batter-runner |
| ForceOut / ForceSafe (arg base) | Only for a forced runner to their force base |
| TagOut / TagSafe / RunnerAdvance / RunScored | Out, or award a base the rules allow |
| BaseTouch (arg base * 2 + touching) | Contact state only, never an award |
| DeadBall (arg cause) | Ends the live period |
| RulingAwardBase / RulingOut / RulingHit / RulingError / RulingClearPending | Umpire only |

Results: settled ones are `ResultApplied`, `ResultEndsLive`, `ResultStashed` (waits for a runner
ahead), `ResultSuperseded` (earlier than what is already ruled and implied by it),
`RejectedNotAccepting` (the state does not take it, e.g. a pitch after the third out) and
`RejectedContradiction` (contradicts the play: `AttentionInvalidRuling`). A settled event is
recorded, logged and increments the play revision, so it is sent; a copy of it is `ResultDuplicate`.
Request errors (`RejectedInvalid` for a bad argument, `RejectedUnknownRunner`, `RejectedDenied`, not
live, another play, before the play, not ready) change nothing at all, not even the revision.
`RejectedFull` (no room in the event window, the source table or the pending list) changes nothing
but `AttentionEventCapacity` and is never a silent drop. Two runners never hold one base: a ruling for
an occupied base waits in the pending list and is retried by server time when the base is free;
passing a runner and force rulings on runners who are not forced are contradictions.

Blocking attention (`AttentionInvalidRuling`, `AttentionEventCapacity`, runner conflict, no batter)
stops new pitches and plate appearances. Runner rulings, Time, the umpire's Time, dead balls and the
commit still work, and so do the ball, pickups and everything physical. The umpire clears it in play
with `RulingClearPending`, or after Time with a correction.

Walks and hit-by-pitch move only forced runners; a bases-loaded award forces a run in. Being near a
base, or touching it, never awards it.

### Third out and runs

The third out sets the half-end in the Delta: no new pitch, no commit until Time or a dead ball,
which then changes sides. The cursor moves only when a plate appearance ends, so a batter whose
plate appearance was cut by a third out on a runner leads off the next inning (with a new count).
Runs against the third out (`ScoringRules`): none on a force out or the batter-runner out before 1B,
otherwise those scored at or before the third out's server time, including a run whose ruling
arrives after the third out. Rulings of the same live period that arrive after the third out are
taken by their server time: runner rulings from before it still count (a run), later ones are
`RejectedNotAccepting`; an out from before the third out would itself have been the third and change
which runs count, so it is a contradiction for the umpire; a pitch from before it cannot be placed
either. Whatever is still open at the third out (a pending ruling, an open third strike) is flagged
`AttentionUnresolvedRuling` at the commit, even though the half-inning end then clears bases and
count, and it stays in that play's history; the next live start waits for the umpire.

### End of the game

At the end of a half (`GameFlowRules.EndHalf`): Home leading after the top of the last regulation
inning or later ends it; after the bottom a lead ends it; tied at `maxInnings` ends as a tie when
`allowTie`, otherwise `AttentionGameEndReview` and play goes on until the umpire ends it
(`SubmitEndMatch`, or End game on the [umpire console](umpire-console.md#end-of-the-match-and-a-new-match), which may
end any match in progress). Walk-off: the home team taking the lead in the bottom of the last regulation
inning or later stops pitches and ends the game at the commit; a lead of more than one run on the
final play is flagged for review (only the runs needed count unless it was a home run, which is not
known here). Regulation 9, extra-inning limit 12, ties allowed: Inspector settings of the controller.
Called (cold) games are not implemented.

### Time

Anyone may press Time (`_SubmitTime`); it is a request. The Owner accepts it only when the confirmed
holder of the ball (`BallBehaviour.HasConfirmedHold`, glove or hand) is a fielder of the defense in
the play's snapshot (P..RF, not the DH, not the offense, not a spectator) and every active runner
(the batter-runner included) is within `timeRunnerBaseDistance` (3.0 m, XZ plane) of 1B, 2B or 3B
(`basePoints`). No runners satisfies the position condition. An unconfirmed hold, an unknown runner
position or a runner who left refuse it; the umpire's Time (`_SubmitForceTime`) skips both conditions
and is the recovery path. Both need a live play; a repeated request for the same play commits once.

`BallBehaviour.IsHeld()` is not used: it includes a local catch or pickup still waiting for
ownership. `HasConfirmedHold` / `ConfirmedHoldMode` / `ConfirmedHolderId` / `ConfirmedHoldSequence` /
`ConfirmedHoldServerTime` read only the accepted possession published by the current ball owner.
They are new read-only queries; the ball's sync, catch and throw are unchanged.

### Commit (`EndLive`)

One Owner event: (1) the end is decided, (2) `Live = 0` so no ruling is taken, (3) the cause's rules
are applied (hit by pitch), (4-5) `PlayRules.Commit` combines base and Delta into the next MatchState
and it replaces the old one, (6) `LastCommittedPlayId`, (7) revision + 1, (8) one send, (9) the roster
unlock request, (10) dead. It never waits for rulings on the way; whatever is still open (a third
strike, a pending ruling, a batter-runner not awarded 1B) is committed as it is with
`AttentionUnresolvedRuling`. Rulings arriving later are counted (`GetLateEventCount`) and logged,
never applied. New dead-ball causes are added as `PlayRules.Dead*` with their rules in
`ApplyDeadBallCause`; a foul tip or a caught foul fly is not a dead ball.

### Manual correction (umpire, dead)

The panel loads the committed state into a local buffer, edits fields (inning, half, outs, count,
inning runs, hits, errors, cursors, batter, runners, phase, result, attention) and applies it with
one `SubmitCorrection(proposed, reason)`. The Owner keeps its own revision fields, rejects a stale
proposal (`RejectedStale`) or one that breaks an invariant (`RejectedInvalid * 100 - violation`),
applies it with revision + 1 and correction revision + 1, and records operator, revisions, reason
and server time (last four, synced; the full before/after of the latest on the Owner,
`CopyLastCorrection`). The next live play starts from it.

## Roster lock

See [roster](roster.md#live-lock). The roster refuses every change while locked (also forced releases
and reorders by the umpire), requests carry the lock generation their sender saw so a request sent
before a lock never applies afterwards, an unlock opens only the play id holding the lock, a lock
request for a play id not above every earlier one is stale, and players who leave are removed only
after the unlock. The Owner of the controller keeps the lock in line on every `_OnRosterChanged`
(releases a lock without a live play, asks again for a live play's lost lock).

## Umpire authority

`ProductionMatchOperatorAuthorityBehaviour` (production `MatchOperatorAuthorityBehaviour`, also
the roster's `operatorAuthority`) answers from the VRChat Ownership of the MatchManager's child
`UmpireAuthority` (`UmpireAuthorityTokenBehaviour`): **the umpire is that object's Owner, so someone
in the instance always holds it** ([umpire authority](umpire-authority.md)). The first umpire is the
Instance Master; **any player can claim it for themselves at any time, live play included**
(`_SubmitClaim` = `Networking.SetOwner(LocalPlayer)`; the Umpire page's two-step **CLAIM**); when the
umpire leaves, VRChat gives it to someone who stays. There is no hand-over to another player and no
release. The token's synced generation goes up on each new Owner (`GetAuthorityGeneration`); commands
carry the generation their sender saw and are refused when it differs. Owning the MatchManager or the
roster grants nothing. `RosterTestOperatorAuthorityBehaviour` stays development-only.

## Owner change, late join, send failures

Recovery (instance start and every Ownership change): not ready (requests and rulings refused);
the Owner's own state plus `ProvideState(snapshot, times)` from everyone else. The snapshot is the
whole set: MatchState, PlayState (event table, pending and log included), issued play id and
history. Each candidate is checked in this order: shape, `MatchRules.FindViolation`,
`PlayRules.FindViolation` (with the pairing), history indices. An invalid candidate is dropped as a
whole (`GetInconsistentSnapshotCount`, `GetLastSnapshotViolation` = 100 x part + code); nothing is
taken from it and fields of different candidates are never combined. The newest valid set wins
(MatchState revision, then play revision); it is published again as it was and **a live play
resumes automatically**, with its event table, so earlier rulings stay duplicates; the roster lock is
brought in line. With no state anywhere it starts a new match only when every other player said it
has none. If states were offered but none was valid it does **not** start over: it stays not ready
(`IsRecoveryFailed`), keeps asking, and takes a valid state that arrives later; the umpire can start
a new match flagged `AttentionRecovery` (`_SubmitRecoveryReset`, the panel's Initialize). A change the
previous Owner never sent is lost.

Late joiners get the last serialization. Until a MatchState of revision ≥ 1 arrives
`IsMatchReady()` is false and the panel shows `Syncing`. A failed send is retried with the current
state (`serializationRetrySeconds`, five times slower after `maximumSerializationRetries`) while
owned. Recovering or unsynced states refuse new live starts and rulings; physics is untouched.

## Query, command and notification API

`MatchControllerBehaviour`:

- Readiness: `IsMatchReady`, `IsStateKnown`, `IsRecovering`, `IsLive`, `RosterLockHolds`, `GetPendingLockRequests`,
  `GetLastStartRejection`, `GetSerializationFailureStreak`, `GetLateEventCount`.
- Revisions: `GetMatchRevision`, `GetLastCommittedPlayId`, `GetCorrectionRevision`, `GetPlayId`,
  `GetPlayRevision`, `GetPlayBaseRevision`, `GetPitchSequence`.
- Effective state: `CopyEffectiveState(int[])`, `CopyMatchState(int[])` (committed), `GetPhase`,
  `GetFieldMode`, `IsPracticeMode`, `GetResult`, `GetInning`, `GetHalf`, `GetOffenseTeam`, `GetDefenseTeam`, `GetOuts`, `GetBalls`,
  `GetStrikes`, `GetRuns(team)`, `GetInningRuns(team, inning)`, `GetHits`, `GetErrors`, `GetCursor`,
  `GetPlateAppearanceId`, `GetBatterId`, `GetRunnerOnBase(1..3)`, `GetAttention`, `GetInningsToShow`.
- Play: `IsAcceptingPitch`, `IsHalfEndPending`, `IsStrikeoutPending`, `GetPendingRulingCount`,
  `GetRunnerId/Player/Base/Status/SourcePa/Touch(slot)`, `GetRunnerIdOnBase(base)`,
  `GetSnapshotRoleSlot(playerId)`, `GetLogEntry(index, field)` (live play log), `GetCorrectionEntry(index, field)`.
- History: `GetHistoryPlayCount`, `GetHistoryPlayField`, `GetHistoryEntryCount`, `GetHistoryEntry`,
  `GetHistoryEntryTime`.
- Contact context: `GetSnapshotRolePlayer(roleSlot)`, `GetPlayStartServerTime()`.
- Context as fields (read only): `adjReady`, `adjPractice`, `adjLive`, `adjPlayId`, `adjPlayStart`,
  `adjLastPlayId`, `adjMatchSerial`, `adjLogTotal`, `adjLogNewest`, `adjLastLogTotal`, `adjLastLogNewest`, and in
  one call each `ReadPlayContext(roles, runners)` (what a contact is checked against),
  `CopyPlayContext(play, times, start)` (what an engine pass starts from) and
  `AdjCopyHistoryEntries(index, fields, times)` (the rulings of one play, newest first). See
  [what a listener reads](#what-a-listener-reads).
- Events: `EngineSourceId()`, `ManualSourceId(playerId)`, `GetEventWatermark(source)`,
  `IsEventSettled(source, seq)`, `DeclareEventMissing(playId, source, seq, serverTime)`.
- Recovery: `IsRecoveryFailed`, `GetLastSnapshotViolation`, `GetInvalidReceivedCount`, `_SubmitRecoveryReset`.
- Commands: `_SubmitInitializeMatch`, `_SubmitStartMatch`, `SubmitEndMatch(result)`,
  `_SubmitStartLive`, `_SubmitTime`, `_SubmitForceTime`, `SubmitCorrection(int[], reason)`,
  `SubmitRuling(code, runnerId, arg)`; answers arrive as `GetLastCommand` / `GetLastCommandResult`.
- Umpire engine (on the Owner): `ApplyRuling(...)`, `ReportDeadBall(playId, cause, serverTime)`.
- Notification: `_OnMatchChanged` to `changeListeners` and `AddChangeListener` (every commit,
  ruling, correction, received state and answer). `AddChangeListener` keeps every Behaviour
  that registers, with no limit on their number, whatever order their `Start` runs in (a
  screen that registers last on a device still hears every change).

### Change listeners

A change is announced in two ways, so that the frame of a ruling or of a received state does
not also carry every display refresh (issue #66: about twenty listeners ran in that frame, and
on the Owner once more for every ruling of the umpire engine).

- **Same frame** (`changeListeners`, `AddChangeListener`): Behaviours whose own state other
  code reads in that frame, or that must act on the change before the next event. These are
  the umpire engine, the event receiver, the player event collector, the event log sync, the
  practice game state, the field mode adapter and the umpire console (it takes the answer to
  its edit there; its redraw is already a frame later). Crowd, umpire call, field mode menu
  and tag contact detector also register here: their handlers only queue their own follow-up
  (the crowd and the umpire call in the next frame, the menu's redraw five frames later, behind
  the spread displays; a press on the menu still draws at once).
- **Deferred** (`AddDeferredChangeListener(listener, spread)`): Behaviours that only show the
  state. They receive the same `_OnMatchChanged`, once for all the changes made before it,
  and read the state as it is then.
  - Not spread: all of them in the next frame. The match batter box (wrong-batter warning,
    bat block).
  - Spread: two per frame from the frame after that, in registration order. Count display,
    base runner display, batting order, inning scoreboard, broadcast adapter and roster glove
    equipment.
  - A change made while a round is in progress starts the round over, so every deferred
    listener hears the latest change.

The AI adapter stays in the same-frame group but only marks the director's view as pending
(`viewPending`) and rebuilds it once in the next frame; the director decides nothing while the
view is pending and decides again when it is rebuilt.

A listener that calls `_OnMatchChanged` on itself in `Start` still draws at once; only the
controller's notifications are deferred.

#### What a listener reads

A query of another Behaviour costs about ten times a public field, and inside a larger method it also
saves the caller's locals ([T# performance](tsharp-performance.md)). The same-frame listeners asked the
same few questions at every notice, every contact and every engine pass, so the controller answers them
in public fields (2026-12-24, issue #66): is it ready, is practice active, is a play live, its id and
start, the last committed play, the match serial, and how many rulings the live and the last committed play
have with the key of the newest (`PlayEvents.EventKey`). Each field always equals the query named beside it in
`MatchControllerBehaviour.Practice.cs`. Only `RefreshContext` writes them: at the start of every notice, and
where the state changes without one (a state cleared by a refused reception, the end of a recovery on a
client that is not the Owner). The practice state keeps the same for its own play (`playLive`, `livePlayId`,
`livePlayStart`, `lastPlayId`, written by `RefreshPlay` at the start of its notice); the controller takes them
over, and no one else reads them. Everyone but the owner of a field only reads it.

The listeners of the next frame read the same fields, and tables in one call instead of one query per value:

- **Umpire call**: compares the number and the newest ruling of the live and the last committed play with what
  its last look saw. Nothing new (most notices) ends the look there, without reading a log. Otherwise it reads
  that play's entries in one call and goes through those that came since; when the ruling it remembers as the
  newest does not follow them (another Owner's log), it goes through all of them, and the list of events
  already called still keeps each ruling to one call.
- **AI adapter**: the play and its roster snapshot (`CopyPlayContext`), or between plays and in practice the
  registered players (`RosterManagerBehaviour.CopyRolePlayers`) and the AI duties of the side
  (`GetAiFieldWord`), each in one call.
- **Match batter box**: the displayed match state in one call (`CopyEffectiveState`).
- A play that goes live copies the roster into its snapshot in two calls (`CopyRolePlayers`, `CopyBatters`).

The spread displays keep using the queries: two of them run per frame at most.

Cost before (`333fcbce`) and after, counted by the T# test runner (0.11.0); for the umpire call with six rulings in
the live play's log and six in the one before it. The milliseconds are an estimate from those counts (77 ns per
extern, 5.4 ns per other step), not a measurement on a client:

| Frame | Before (steps / externs) | After (steps / externs) | ms (estimate) |
|---|---|---|---|
| A match play goes live, Owner | 362,277 / 75,383 | 41,720 / 6,907 | 7.35 → 0.72 |
| A practice play starts, Owner | 320,483 / 70,016 | 27,832 / 5,446 | 6.74 → 0.54 |
| One contact event, match, Owner | 330,528 / 70,996 | 39,743 / 8,360 | 6.87 → 0.81 |
| One contact event, practice, Owner | 288,895 / 64,142 | 40,557 / 8,563 | 6.15 → 0.83 |
| An engine pass with nothing new, match | 112,972 / 23,841 | 10,304 / 2,193 | 2.32 → 0.21 |
| An engine pass with nothing new, practice | 78,874 / 17,515 | 10,582 / 2,247 | 1.68 → 0.22 |
| A match play goes live, another client | 29,536 / 4,396 | 25,011 / 3,591 | 0.47 → 0.39 |
| A practice play starts, another client | 16,462 / 3,008 | 13,933 / 2,436 | 0.30 → 0.25 |
| The receiver's scan for a new play: ten players, five later frames together | (in the frame of the start) | 60,568 / 12,925 | 1.25 |
| Next frame: umpire call, nothing new, match | 76,014 / 15,544 | 263 / 26 | 1.52 → 0.00 |
| Next frame: umpire call, nothing new, practice | 176,745 / 38,107 | 263 / 26 | 3.68 → 0.00 |
| Next frame: umpire call, one new ruling, match | 95,631 / 19,405 | 8,186 / 1,336 | 1.91 → 0.14 |
| Next frame: umpire call, one new ruling, practice | 217,530 / 46,679 | 8,893 / 1,461 | 4.52 → 0.15 |
| Next frame: AI adapter, live match play | 97,140 / 22,120 | 56,400 / 12,612 | 2.11 → 1.21 |
| Next frame: AI adapter, between plays | 100,177 / 24,042 | 51,766 / 12,367 | 2.26 → 1.17 |
| Next frame: AI adapter, live practice play | 124,537 / 28,116 | 58,188 / 13,063 | 2.69 → 1.25 |
| Next frame: match batter box, live match play | 30,826 / 7,124 | 16,475 / 3,708 | 0.68 → 0.35 |
| Next frame: match batter box, practice | 22,029 / 5,258 | 9,576 / 2,247 | 0.50 → 0.21 |

The next frame after a change therefore costs about 1.7 ms in a match and 1.6 ms in practice where it was 4.7 and
7.7 ms (umpire call with a new ruling, AI adapter during a play, batter box). On top come, as before, the crowd's
look (a handful of queries), the first two spread displays and, only where its page is shown, the redraw of the
umpire console; these were not measured with it.

#### The frame a play goes live

The event receiver used to read the ring of every registered player in that frame, up to twenty rings of
sixteen events, on top of the start itself and the rules' listeners. It now does so in later frames, two
players per frame from the sixth frame after the start
([a new play](player-event-collector.md#a-new-play), issue #71). No decision waits for it.

## Connecting the later phases

Implemented by the [automatic umpire](automatic-umpire.md): `UmpireEngineBehaviour` (on the
MatchManager object) rules through `ApplyRuling` / `ReportDeadBall` (a new cause
`DeadThreeOuts` ends the live period after a settled third out), marks handled physical pitches
with `MarkPhysicalPitch`, reads the play with `CopyPlayContext` /
`GetLastPlateAppearanceResult`, and attaches itself with `AttachUmpireEngine`: a commit while the
engine has open adjudications (decisions still waiting for events) is flagged `AttentionUnresolvedRuling`.

- **UmpireEngine** runs on the controller's Owner and calls `ApplyRuling(playId, EngineSourceId(),
  seq, serverTime, ...)` / `ReportDeadBall`, numbering its rulings from 1 per play; it never touches
  MatchState and needs no duplicate or order bookkeeping of its own (the result says applied,
  pending, superseded, duplicate or why not). Roles come from the play snapshot
  (`GetSnapshotRoleSlot`), runners from the RunnerState.
- **EventCollector / PlayerObject events** (contract): each event is (play id from the server time
  of the event, playerId as source, sequence from 1 per play, server time, code, runner id, arg).
  Send them in any order; resend everything above `GetEventWatermark(source)` that is not
  `IsEventSettled` until it is; declare a sequence that will never come with `DeclareEventMissing`;
  keep an event whose result is `RejectedFull` and send it again after the umpire clears the
  capacity flag. Results that are request errors (`RejectedInvalid`, `RejectedUnknownRunner`,
  `RejectedNotReady`) are not settled and can be sent again; settled ones are final.
- **Raw contact events (Phase 2A, [player event collector](player-event-collector.md))**: base
  touch / release and tag contact are PlayerObject events collected by `MatchEventReceiverBehaviour`
  on the Owner, with their own identity table and capacity (32 sources), separate from `PlayEvents`.
  They are facts, never rulings: they are not passed to `ApplyRuling` / `PlayRules.Apply`, and they
  change no MatchState, PlayState, RunnerState, out or run. Queries added for them:
  `GetSnapshotRolePlayer(roleSlot)`, `GetPlayStartServerTime()`. Accepted events wait in the
  receiver's inbox (`GetInbox*`, `AcknowledgeContact`, `SetConsumer`) for the engine, apart from the
  display log; a tag is accepted only when the ball's local possession history verifies its hold.
- **Glove equipment** ([roster glove equipment](roster-glove-equipment.md)): during a match each
  client equips its own glove from `GetDefenseTeam()` and the roster (live: the play snapshot; dead:
  the RosterManager). The controller and the roster have no glove logic; they are only read.
- **Base contact, tags, forces** (later design): the UmpireEngine turns the accepted contact events
  into `BaseTouch`, TagOut / TagSafe and force rulings; a ruling then awards. Tag timing correction and force timing produce TagOut/Safe
  and ForceOut/Safe with the corrected server time; simultaneous force arrival is safe.
- **Scoreboard / event log UI** read the query API above and refresh on `_OnMatchChanged`.

## Validation

Tsukimi tests (default path): `MatchControllerBehaviour.Events.Tests.cs` (18: one application per
event, duplicates after 120 rulings, sources and out-of-order sequences, request errors leave the
PlayState untouched, pending resends, window and source table full, closing holes, 3B before 2B,
advance and out reversed, run before out, interleaved runners in either order, a missing earlier
event at the commit, an earlier pitch, force third out with a late run, an earlier out after the
third, valid and broken PlayStates (pairing, ids, players, bases, status, outs, count, runs, pending,
log, watermark, times, corrected times), contradictions, the batter of a plate appearance in
progress (same, substitute, moved, left, P/DH), open rulings across the third out),
`MatchControllerBehaviour.History.Tests.cs` (9 with `Mimic`: duplicates across an Owner change, only
invalid candidates, umpire reset, contradiction sync and the umpire's Time, batter change at the
start, open rulings blocking the next start, history of the last committed play plus the live one, a full log
with pending and duplicates, history to late joiners and a new Owner),
`MatchControllerBehaviour.Rules.Tests.cs` (58: MatchState, Delta and
composition, many pitches and plate appearances in one play, duplicates and early rulings, empty
rows, P/DH, 9 → 1, cursor only on plate appearance end, batter-runner conflict, leading off and
nearness, walk and hit-by-pitch forces, force/occupancy/passing, runner ids, strikeouts, third out vs
runs, half-innings and game end, walk-off, inning capacity, Time conditions, hits),
`MatchControllerBehaviour.Tests.cs` (23 with `Mimic`: live start and snapshot, refused starts, play
ids, accumulation, Time once, commit without waiting, late rulings, hit by pitch, change of sides,
player Time, corrections, match commands, delivery, committed play not shown again, late join,
nothing before a state, inconsistent pairs, recovery choice and resume, safe stop, Owner leaving
while live, send retry), `ProductionMatchOperatorAuthorityBehaviour.Tests.cs`,
the roster lock tests in `RosterManagerBehaviour.Tests.cs` and the confirmed-possession tests in
`BallBehaviour.Fielding.Tests.cs`. The [context fields](#what-a-listener-reads) and the one-call copies are
compared with the query each stands for after every kind of change (`TheContextFields...` in
`MatchControllerBehaviour.Tests.cs`, `ThePlayFieldsSayWhatTheQueriesSay` in `PracticeGameStateBehaviour.Tests.cs`),
and the listeners that read them have tests of what they make of it (`UmpireCallBehaviour`, `AiAdapterBehaviour`,
`MatchBatterBoxBehaviour`, `MatchEventReceiverBehaviour`, `PlayEventLogSyncBehaviour`).

Not covered by `test` (ClientSim and several VRChat clients): `NetworkCalling.CallingPlayer`,
network events with several values or arrays, the Roster Owner and the MatchManager Owner on
different clients (lock round trip and timeout), `GetServerTimeInSeconds`, `GetPlayerById` /
positions for Time, `GetPlayers` / `isMaster`, real send failures, Ownership moving during the lock
handshake, recovery with several answering clients, UI rendering, and the ball's confirmed
possession on remote clients.

### Real-device checklist

1. Two clients: the Instance Master is the umpire; hand it over; the old umpire's buttons go dead.
   Then the old umpire presses Claim umpire and gets it back (also during a live play); two players
   claiming at once: one of them is the umpire on every client.
2. Umpire leaves: the current Master becomes umpire; a Master change with the umpire present changes nothing.
3. Live start with the roster on another client: roster buttons lock on both panels; Time unlocks them.
4. During live play: registration, release, transfer, order moves, forced release all refused; a
   player leaving stays registered until Time, then is removed.
5. Player Time: refused while the ball is free, held by the batter's team, a DH or a spectator, or
   while a runner is 3 m away; accepted with a fielder's glove or hand hold and runners near bases.
6. Umpire Time with no conditions; pressing Time twice commits once.
7. Development rulings: balls/strikes, walk with forces, hit by pitch with a forced run, outs,
   advances and runs, three outs then Time changes sides; the scoreboard follows.
8. MatchManager Owner leaves during live play: the next Owner resumes the same play id.
9. Late joiner during live and dead play sees the same state; nothing before it arrives.
10. Manual correction applies once; an invalid one names the rule.
11. Development rulings sent twice (double press, lag) apply once; rulings from two umpire hand-overs
    in one play do not collide; the panel's per-play numbering restarts after Time.
12. Owner change in the middle of a play with pending rulings: the new Owner resumes, earlier rulings
    are duplicates, the pending ones are still waiting.
13. History: the panel / a log UI shows the live play and the last committed play on every client,
    also after a late join and an Owner change.
14. Sync size: about 3.1 KB per MatchManager send (the `[VVBC-PROF] type=NET` lines); no `net.clogged`
    during a practice session or a match with eight players.
15. Live start delay: from PLAY on the umpire's client to every client leaving STANDBY, with the umpire
    as the master and as another player; a master leaving moves the MatchManager and its three
    children to the same new Owner (the `session.owner` lines).
