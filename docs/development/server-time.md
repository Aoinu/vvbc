# Server time

Status: approved and implemented 2026-12-10 (device check pending). The reproduction tests are in
`MatchControllerBehaviour.Rules.Tests.cs` (`PlayAtNegativeServerTimeIsValid`,
`PlayAcrossZeroServerTimeIsValid`, `PlayAcrossServerTimeWrapIsValid`) and
`MatchControllerBehaviour.Tests.cs` (`LivePlayAtNegativeServerTimeIsLiveOnOtherClients`,
`LivePlayAcrossZeroServerTimeIsLiveOnOtherClients`, `LivePlayAcrossServerTimeWrapIsLiveOnOtherClients`).

## Problem

`Networking.GetServerTimeInSeconds()` is the shared int32 millisecond clock divided by 1000. On
real instances it is often negative (2026-12-10 device test: -2137381 s and -840014 s), and it wraps
from +2147483.647 s to -2147483.648 s (period P = 4294967.296 s, about 49.7 days). ClientSim
reports small positive times, so none of this was exercised before.

The match and umpire stack (`Match/`) treats server time as a positive, never-wrapping number:

- **Sign as presence.** `PlayRules.FindViolation` rejects `t[TimeStart] <= 0.0` (violation 13). Every
  non-Owner rejected every live play of the test, so remotes stayed in TIME with the batter box
  blocked while the Owner was live. The same pattern recurs elsewhere:
  - The practice knock start `launch <= _startedKnock` (0.0 means "no knock yet") refuses every
    knock while time is negative.
  - The umpire engine uses -1.0 for "none or unknown" (`_obsStart`, `FlyCatchTime`, retouch,
    arrival, `_forceLo`, `_bbSettleStart`, `_bbRestStart`), so negative real times read as
    unknown. This gives reviews and missed retouch and force logic.
  - The umpire console `TimeLabel` shows nothing for any time <= 0.
- **Raw ordering and subtraction.** About 190 sites order two server times with `<`, `>`, Max/Min or
  subtract them raw. They are correct while both values have the same wrap, and wrong for a play,
  event or hold that straddles the wrap (rulings refused as contradictions, events outside
  windows, huge ages).

`Gameplay/Ball` (ball sync, BattingPitcher, AutomaticKnock) already compares through
`Networking.CalculateServerDeltaTime` or a local `ServerDelta`. Only a few raw lines remain there:

- `BallBehaviour.Network.cs:1660`
- `BallBehaviour.PitchSync.cs:126` and `:136`
- `BallBehaviour.Flight.cs:304`
- `HomePlateSetBehaviour.cs:360`

## Model

- A server time is any value in [-2147483.648, 2147483.648). Zero and negative values are ordinary
  times. **A time value never says whether a time exists.**
- Two server times are ordered by their folded difference: `Delta(from, to)` is `to - from` folded
  into [-P/2, P/2). This is exact while the two are less than about 24.8 days apart, which every
  play, event, hold and history entry is.
- A time plus or minus a duration is folded back into the range (`Add`). Unfolded intermediate
  values are still compared correctly through `Delta`, but stored and synced values stay in range.
- Synced layouts and sizes do not change. Times stay raw server times on the wire; only how they are
  compared changes. The one exception is the practice knock start (below), which gains one synced
  flag.

## Helper: `Match/ServerTimeRules.cs`

A static class with pure arithmetic only. It does not call `Networking`, so the T# test runner can
run everything that uses it.

- `public const double Period = 4294967.296; HalfPeriod = 2147483.648;`
- `Delta(double from, double to)`: `d = to - from`, then fold by `Period` into [-HalfPeriod,
  HalfPeriod). Use `Math.Floor`, so that values already unfolded by several periods also fold.
- `Add(double time, double seconds)`: `time + seconds` folded into the range.
- `Before(a, b)` = `Delta(b, a) < 0`; `AtOrBefore`; `Later(a, b)` and `Earlier(a, b)` (the
  wrap-aware Max and Min).
- `Valid(double time)`: finite and within the range. This replaces `PlayRules.ValidTime`'s ±1e12
  check.

Who uses it:

- `Match/` and the Runtime-root adapters (they already see `Match/`) use this class.
- `Gameplay/Ball` keeps `Networking.CalculateServerDeltaTime` and its local `ServerDelta`. T#
  cannot share a helper type across module folders, and that code is already wrap-aware.
- **Hot loops in large Behaviours** (UmpireEngine partials, EventReceiver, PlayEventLogSync):
  - Inline the fold by hand (`d = b - a; if (d >= H) d -= P; else if (d < -H) d += P;`), as
    `tsharp-performance.md` asks.
  - Or compute each element's delta to one reference once and compare the deltas.

## Presence: flags, never time values

Every "is there a time" question is answered by state that already exists, or by a new flag:

| Site | Today | Change |
|---|---|---|
| `PlayRules.FindViolation` | `t[TimeStart] <= 0.0` | Drop it. A live play (`Live`, `PlayId`) always has a start. Windows become `Delta(start, t) >= -TimeSkew` for TimeLastPitch, TimeThirdOut (when `DHalfEnd`), recent runs (`RecentRuns`), pending (`PendingCount`) and occupied runner slots, which are already gated by their counts. |
| Accessors returning 0.0 when not live or out of range (`GetPlayStartServerTime`, `AdjHistoryEntryTime`, Receiver `GetLogTime` / `GetInboxTime`, `PlayEventLogSync.GetTime`, engine `GetReviewTime`, ...) | 0.0 | Keep the value. Every caller must check presence first (`IsLive`, count, index). The callers that do not (for example `UmpireCallBehaviour:386`) are fixed to check. |
| `PracticeGameState._startedKnock` (synced, 0.0 = none) | `launch <= _startedKnock` | New `[UdonSynced] bool _knockStarted`. Ordering via `Delta`. |
| Engine -1.0 sentinels (`_obsStart[kind]`, `_bbSettleStart`, `_bbRestStart`, `FlyCatchTime`, retouch, arrival, `_forceLo`, `TouchOverlap`) | `< 0.0` = none | Parallel bool fields (`_obsStartKnown[kind]`, `_bbSettleActive`, `_bbRestActive`, `_flyKnown`, `_forceKnown`). Where the time comes from an event index (retouch, arrival), use the index (`>= 0`) instead of the time. |
| ±1e12 / 1e9 "infinity" seeds for Min/Max searches | numeric seeds | A "found" flag or index on the first candidate. Bounds that mean "no upper limit" (`Unbounded`) get a flag. |
| Console `TimeLabel` and the END row | `<= 0` = blank, END forced to 0.0 | The label folds any valid time (Floor modulo 3600 already gives [0, 3600) for negatives). The caller passes presence (the END row keeps its own flag). |

## Ordering and durations (wrap)

Every site in categories b and c of the audit (2026-12-10) becomes `Delta`, `Before`, `Later` or
`Earlier`. Values computed as time ± duration use `Add`. By file:

- `PlayRules` (Apply ordering, third out, pending order, out-of-play award), `ScoringRules.RunCounts`,
  `PlayEvents.StampRuled`.
- `ContactRules.VerifyHold`, `MatchEditRules.EstimateRunner`.
- MatchController Edit (history scan and `CountPitch`) and Log (`sinceStart`), PracticeGameState (knock and pitch start).
- EventReceiver (time window, tag age), PlayerEventCollector (window, assignment, timeout),
  PlayEventLogSync (catch play id, insertion sort, oldest drop).
- UmpireCall (call age), UmpireConsole (row sort, END placement), TagContactFeedback (age).
- UmpireEngine Pitch / Runners / OutOfPlay (all comparisons, ages, `Later`, interpolation,
  `CorrectedTagTime`).
- UmpirePitchReporter (`now - age` → `Add`).
- The remaining raw lines in `Gameplay/Ball` listed above go through the existing
  `CalculateServerDeltaTime` / `ServerDelta`.

Scans that `break` at the first older entry, assuming the history is newest-first, keep that
assumption and compare with `Delta`.

## Tests

- **Reproduction tests:** the six tests above. Together they cover a negative
  start, a play that crosses zero, and one that crosses the wrap, both in the rules and on a
  receiving client.
- `ServerTimeRules`: `Delta` and `Add` at zero, near both ends, across the wrap, with values unfolded
  by one period; `Valid` bounds. These go in `MatchControllerBehaviour.Rules.Tests.cs` (no struct
  tests).
- PracticeGameState: the first knock and a following knock, at negative times and across the wrap.
- UmpireEngine: re-run a representative set of existing scenarios with every time shifted by a base
  (negative, straddling zero, straddling the wrap). The set is pitch result, catch and retouch,
  force out, tag, out-of-play award, and run versus third out. The shift is a test field added to
  every time the scenario passes, so each existing scenario body is reused. One case per base.
- UmpireConsole `TimeLabel`: negative and wrapped values.
- Ball: `PitchSync` reject/accept across the wrap; `HomePlateSet` hide ordering across the wrap.
- ClientSim (Run All / milestone tier, after approval): a ClientSimNet option that offsets the
  server time every client reads. The simulation doc already describes per-client server-time
  delays. Run the Ballpark flows once with a negative base, and once starting about 30 s before the
  wrap.

Not in scope: the 17 existing MatchController sync tests that are notRunnable because the Owner
path reads `GetServerTimeInSeconds`. They stay as they are. Making the Owner path take the time as
a parameter is a separate change.

## Order of work

1. `ServerTimeRules` and its tests.
2. Negative-time breakage (visible on half of all instances): FindViolation, knock start, engine
   sentinels, console label.
3. Wrap ordering in every remaining site.
4. T# inspect `cost: true` before and after for the changed programs (UmpireEngine, EventReceiver,
   PlayEventLogSync, MatchController, PracticeGameState), the reproduction tests and the affected
   per-program tests, `git diff --check`. ClientSim offset runs at the milestone.

Steps 2 and 3 can be one change set; they touch the same lines.
