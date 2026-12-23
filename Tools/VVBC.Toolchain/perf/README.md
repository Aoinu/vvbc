# VVBC Performance Budget tests

Detect large Udon cost regressions in the Bat Motion, Bat Contact and Batting Feedback code
(for example a `CandidateDistance()` that suddenly costs tens of times more) before they are merged.
The production T# code is executed by the Tsukimi test runner on fixed scenarios; **Udon steps and
extern calls** are compared with the reviewed budgets in [`budgets.json`](budgets.json).
A scenario over budget fails the run with a non-zero exit code.

## What is measured, and what it is not

| Metric | Meaning |
|---|---|
| `steps` | Udon VM instructions executed by the test runner (default Udon path) |
| `externs` | Udon extern calls (every Unity API call and every float/vector operator is one) |

These are **deterministic counts, not CPU time**. They track the *amount of Udon work* well, which is
what regresses when an algorithm changes, but they do not give milliseconds: an extern is not a
fixed cost (`Physics` or `AnimationCurve.Evaluate` cost more than a float add), and VRChat's Udon VM,
GC, and device speed are not modelled. CPU time and FPS are deliberately not used for pass/fail
(environment dependent). Treat a failure as "the code does materially more Udon work", then confirm the
impact with ClientSim / real clients.

**Not covered by this test** (it can say nothing about them): Unity rendering and shader cost,
PhysX / Rigidbody / collision cost, network latency and bandwidth, Audio / haptics playback, Udon
event dispatch overhead outside the measured entry points, real `VRC_Pickup` / `VRCPlayerApi` /
hand-tracking behaviour, GC and memory, and device-specific performance (Quest).

## Run

```powershell
pwsh -File Tools/VVBC.Toolchain/Run-PerformanceTests.ps1                 # all scenarios (~40 s)
pwsh -File Tools/VVBC.Toolchain/Run-PerformanceTests.ps1 -Scenario feedback_c4_90fps,contact_hit_90fps
pwsh -File Tools/VVBC.Toolchain/Run-PerformanceTests.ps1 -Propose        # also print measured values
pwsh -File Tools/VVBC.Toolchain/Run-PerformanceTests.ps1 -Check          # static checks only, measures nothing
python Tools/VVBC.Toolchain/perf/run.py                                  # same, without PowerShell
```

Requirements: Python 3.11+, .NET 8+ (`dotnet`) and the installed `com.tsukimicode.udon-tools` 0.11.0
package. **No Unity Editor is needed**; the runner uses the package's MCP server (`Server~/TsukimiCode.Mcp.dll`).
`-CompilerRoot`/`VVBC_COMPILER_ROOT` points to another project that provides the package (e.g. measuring a second checkout such as a worktree: `--root <worktree> --compiler-root <main project>`).

Exit codes: `0` all active scenarios within budget; `1` budget exceeded; `2` error (scenario not run or
not measurable, tool failure, invalid budget file, stale stub rule); `3` environment mismatch (different
Tsukimi version than the budgets were recorded with; this is **not** a regression). `NOT_COVERED`
scenarios are listed in the output and never counted as passing. The report is written to
`Tools/VVBC.Toolchain/.state/perf/report.json` and `report.md` (ignored by git).

## When a scenario fails

The output names the scenario, component and function, the measured and allowed steps/externs, how far
over the limit each is, and the command to rerun it. Then:

1. Rerun that scenario (the numbers are deterministic; a rerun that passes means the working tree changed).
2. `git diff` the production function named in the failure (`Component.function`). Scenario ids tell
   the situation: `feedback_c2_*` ball inside the zone but outside the bat region, `feedback_c4_*` a swing
   crossing the ball, `*_backlog200ms` a 0.2 s pause processed in one call, `*_warm` the second frame with
   caches filled.
3. Fix the cost, or - if the extra work is intended - update the budget in a reviewed change (below).
4. `ERROR` is never a performance verdict: read the printed reason (`notRunnable`, assertion about the
   scenario state, stale stub rule, missing Tsukimi package).

## `budgets.json`

```jsonc
{
  "schema": 1,
  "environment": { "tsukimiVersion": "0.11.0", "measurementMethod": "...", "recordedAgainstProductionCommit": "<sha>" },
  "scenarios": [{
    "id": "feedback_c4_90fps",                  // C#-identifier-like, unique
    "component": "BattingFeedbackBehaviour", "function": "Scan",
    "description": "...",
    "driver": "feedback-scan",                  // feedback-scan | contact-pose | motion-pose | match-notify | engine-batted
    "params": { "...": "driver specific fixed inputs" },
    "expect": { "entered": true },              // state the scenario must reach, else ERROR
    "measure": { "base": "m0", "run": "m1" },   // cost = run test - base test (setup cancels)
    "baseline": { "steps": 0, "externs": 0 },   // measured at baselineCommit
    "limits":   { "steps": 0, "externs": 0 },   // fail above this (baseline +30%)
    "absoluteLimits": { "steps": 0, "externs": 0 }, // hard ceiling; limits may never exceed it
    "baselineCommit": "<production commit>", "rationale": "why these numbers"
  }]
}
```

`status: "unsupported"` plus a `reason` records a scenario that cannot be measured; it shows as
`NOT_COVERED`. A failing measurement of an active scenario is an error, never a pass.

### Scenarios

| Driver (component.function) | Scenarios |
|---|---|
| `feedback-scan` (`BattingFeedbackBehaviour.Scan`) | C1 outside the zone; C2 in zone, outside bat region; C3 in zone, inside region; C4 normal swing with closest-point search; C5 fast swing - each at 90/60/30/15 fps for one frame, with a 0.2 s and a 0.5 s backlog, and C1-C5 `_warm` (second consecutive 90 fps frame, cached outline) |
| `contact-pose` (`BatContactBehaviour.OnBatContactPose` -> `ScanInterval`, `Evaluate`, `AcceptCandidate`) | out of zone (the far phase: the harness zone is 500 m away), zone entry without crossing, plane crossing rejected by bat width / by timing yaw, accepted hit (static and swinging bat, 90/30 fps), 0.2 s backlog variants; with a timing window set (`window` parameter): zone entry outside the window, every point tested and rejected, early and late line contact |
| `motion-pose` (`BatMotionBehaviour.PostLateUpdate`, `Configure`, `StopMotion`, `RecordContactPose`) | first pickup, second pickup, one hand -> two hands, -> Lock Grip, drop; steady-state frames for one hand (idle, normal, fast swing), two hands, Lock Grip, and 30 fps |
| `match-notify` (`MatchControllerBehaviour.NotifyChanged`, `_NotifyDeferred`; with `rulings`: `PracticeGameStateBehaviour.ApplyRuling` -> `Publish` -> `_PracticeChanged`) | one change and three changes in one frame (the same-frame listeners), the next frame (the next-frame listener and the first spread listeners), the frames after it until every spread display has drawn the change, and the whole deferred round after three changes; for practice: the notice of a new practice play, then the same frames for a ruling of that play, where the listeners read the practice state through the controller; with `live` and `collectors`: a play going live on the host with the engine and ten players' collectors, the frames in which the receiver reads those collectors, one contact event and an engine pass with nothing new; with `live` alone: another client receiving the start of a play |
| `engine-batted` (`UmpireEngineBehaviour.Decide`) | the pass that decides a batted ball in play with a runner on first (fair ball, force at second, out at first), and a later pass of the same play with nothing new; both also with two outs before (`outsBefore`), where the force at second is the third out and the play at first comes after it |

Pickup events cannot be raised by the runner. The Motion scenarios call the state-transition functions
the Bat controller calls on a pickup (`Configure`, `StopMotion`, `ReleaseVelocity`); a real
`VRC_Pickup` round trip is **not** measured. Idle, normal and fast Motion frames cost the same because
`PostLateUpdate` has no speed-dependent branch (this is a measured fact, not a copy error).

### Match change notification, practice rulings and the umpire engine

These scenarios guard the work a batted ball adds outside Bat and Ball (issue #66): how much runs in the
frame of a match change, and that the display listeners are drawn once per round however many changes one
frame makes (`match_notify_burst_deferred_round` costs one round, not three).

- The listeners' `Start` does not run in the runner, so the harness registers them itself, in the groups
  production uses. `ListenerGroupTests` (`tests/test_perf.py`) compares those groups with the registration
  each listener's production source makes; a display moved back into the frame of the change fails there.
- Registered: `UmpireEngineBehaviour`, `MatchEventReceiverBehaviour`, `PlayEventLogSyncBehaviour`,
  `PracticeGameStateBehaviour`, `FieldModeAdapterBehaviour`, `TagContactDetectorBehaviour` and, in the `live`
  scenarios with collectors, `PlayerEventCollectorBehaviour` (same frame),
  `MatchBatterBoxBehaviour` (next frame), `CountDisplayBehaviour`, `BaseRunnerDisplayBehaviour`,
  `BattingOrderBehaviour`, `InningScoreboardBehaviour`, `BroadcastAdapterBehaviour`,
  `RosterGloveEquipmentBehaviour` (spread).
- **Not covered**: `AiAdapterBehaviour`, `CrowdBehaviour`, `UmpireCallBehaviour`, `FieldModeMenuBehaviour` and
  `UmpireConsoleBehaviour` (their handlers make a delayed send, which the runner cannot run inside a Behaviour
  other than the one under test). Their cost in the frame of a change is not seen by these scenarios.
- The `live` scenarios are the whole frame, not one handler: the play begins (`BeginLive`, or `StartForPitch`
  and its publish), every same-frame listener hears it, and the engine runs its passes (`LoadContext`, the
  decisions, the scheduling). The server clock of a pass, of a read and of a collector's own check is a fixed
  value (`PerfUnity.ServerNow`), and the frames of the receiver's scan for a new play are run by the harness.
  The runner places one collector, so it stands for all ten players: reading it costs the same, and one event
  reaches the engine.
- The practice ruling scenarios leave the engine out of the listeners (with a live practice play its handler
  runs a whole pass): `practice_play_start_host_frame`, `practice_contact_event` and
  `practice_engine_idle_pass` have it.
- The notice of a new practice play and a ruling of a play the listeners already know are separate
  scenarios. Until issue #71 the event receiver read every collector in the frame of that notice; it does so
  in later frames now (`practice_new_play_scan_round`, all of those frames together).
- The listeners have not run `Start`, so a handler that needs its own scene references returns early or
  draws less than in the world. The numbers are for comparison across commits, as everywhere in this suite.
- The engine scenarios set the play, the ball history and the base events as explicit facts (as
  `UmpireEngineBehaviour.Tests.cs`) and call the production `Decide`. `LoadContext` (the controller, the
  receiver's inbox, the ball history copy, the server clock) and `Dispatch` (the rulings sent to the
  controller) are **not** in them; `LoadContext` is measured by the `*_engine_idle_pass` scenarios, and what a
  ruling costs at the controller is the `match_notify_*` change frame.

## How the production code is executed (no stale copies)

`harness.py` reads the **current** `Packages/org.vvbc.core/Runtime/**/*.cs` (non-test) on every run, applies a
fixed list of reviewed call-site rewrites in memory, and passes the result to the compiler as inline sources.
Nothing is copied into the repository, so a production change is always what gets measured.

The runner cannot construct `GameObject`/`Rigidbody`/`SphereCollider`/`AnimationCurve` and does not model a few
APIs, so these production call sites are rewritten (`RULES` in `harness.py`, stand-ins in `harness/PerfUnity.cs`
and the `harness/*.Perf.cs` seams):

| Stubbed API | Replaced by | Effect on the measurement |
|---|---|---|
| `Rigidbody body` pose (`body.transform.position/rotation/TransformPoint/lossyScale`) | harness fields; scale = 1 | a few externs fewer per call |
| `SphereCollider ballCollider` radius / scale | `perfBallRadius`, `perfBallScale` fields | ~1 extern less per Scan / Accept |
| contact zone `Transform.InverseTransformPoint` | vector subtraction (identity zone) | plain math instead of one extern |
| `AnimationCurve.Evaluate/Equals/wrap modes/Clone` (radius and power curves) | piecewise-linear math (`PerfUnity.RadiusCurve`, `PowerCurve`) | **cost of the curve itself is not measured**; call counts are |
| `Quaternion.Slerp/Dot/AngleAxis/ToAngleAxis`, `Time.time/fixedTime/fixedDeltaTime`, `Physics.gravity` | plain-math stand-ins / constants | stand-ins use more steps, fewer externs than the real call |
| pickup proxy / grip `Transform`s | harness fields | |
| `BallBehaviour.ApplyContactResult` (Ball hand-off, network queue, physics apply; the bunt flag included) | `PerfUnity.HandOff` returns true | **excluded** from the Contact "hit" cost |
| `motion.IgnoreBallCollision` (once per pitch), `GetComponentInParent<BatBehaviour>` | removed / null | excluded |
| `Rigidbody.velocity/angularVelocity` on drop, hand-tracking reads in `RecordContactPose` (`_owner` is null) | removed / skipped | excluded |
| Hand-bone reads of the owner's grip-pose capture (`TryCaptureGripPose` gets no local player) | capture fails at once and is not retried until the next periodic check | excluded; it runs once after a grip change, never every frame |
| `WorldSettingsBehaviour.OnPlayerJoined` (`VRCPlayerApi.Set*Speed`, `SetJumpImpulse`, `SetVoiceDistance*`), raised by `Mimic.Join()` | returns at once | excluded; it runs once per join, never inside a measured call |
| `LocomotionBehaviour.OnPlayerJoined` (delayed `ActivateLocalPlayer` send inside another Behaviour), raised by `Mimic.Join()` | returns at once | excluded; it runs once per join, never inside a measured call |
| `PlayEvents.StampRuled(..., Networking.GetServerTimeInSeconds())` in the practice state's `ApplyRuling` | the ruling's own event time | one double store either way |
| `RequestSerialization()` in the practice state's `Publish` (a synchronisation request inside a Behaviour other than the one under test) | removed | **excluded** from the practice ruling cost |

So absolute numbers are for the harness, not for VRChat; **comparisons across commits are meaningful**
because the same stubs apply to both. A regression inside a stand-in-replaced call (e.g. making a curve
evaluate more expensive) is not seen; a regression in how often it is called is.

Every rule has an exact reviewed match count (a total, or per file for rules that also appear in files no scenario
executes; those declare why extra matches there are tolerated). Extra matches in a measured file or a vanished
stubbed call both fail the run. If a production edit touches a stubbed
call site, the run fails with `Stub rule "..." matched N time(s), expected M` (also with
`-Check`). Review the rule and `harness/PerfUnity.cs`, then update `RULES` in the same change.
Production changes outside those call sites need no harness change.

## Validity of the baseline (checked at `2c6511a`)

- Setup is subtracted: the base test (`m0`) records the identical Motion/Ball history, only the run test adds the
  production call, so cost = that call alone. `*_warm` = (scan after a second frame) - (the same without the
  scan), so cold-cache initialization (outline build, geometry preparation) and steady-state cost are separate.
  For `feedback_c4_90fps`: cold 1.41 M steps, warm 0.90 M, so initialization is about 0.5 M of the cold frame.
- Stub influence is small: replacing every stand-in (Slerp, curves, TransformPoint, ...) by a constant changed
  `feedback_c4_90fps` by -2.5 % steps (1.414 M -> 1.379 M) and `contact_hit_90fps` by -2.8 %. The cost is the
  production code itself.
- Same harness, same scenarios, `58b5c0a` (before the Scan optimization) versus `2c6511a`: `feedback_c1_90fps`
  223 k -> 93 k steps, `c2` 1.82 M -> 0.60 M, `c3` 451 k -> 221 k, `c4` 5.51 M -> 1.41 M, `c4_warm` 3.54 M -> 0.90 M,
  `c5` 4.12 M -> 1.10 M (-58 % to -75 %). Contact and Motion scenarios are identical at both commits (those
  files did not change). Older commits need extra comparison-only stub rules; they are not supported by
  `RULES`, which target the current sources.
- Open lead (not a regression): after the cache is built, `CandidateDistance` for a point outside the bat region
  costs about 34 k steps / 7.9 k externs per call, roughly three times the cost of its 16 segment tests measured in
  isolation (about 10 k / 2 k); the first call costs about 130 k steps. The cause (T# code generation for the
  loop, or genuine work) is not identified.

## Tsukimi 0.10.2 re-record (2026-11-26)

All 56 baselines were re-recorded with Tsukimi 0.10.2 at `3c46a6e` (limits +30 %, ceilings +50 %, as
before). The only harness change is the `Locomotion join` stub: with the Locomotion module in the sources,
`Mimic.Join()` in every Contact scenario stopped as `notRunnable` (a delayed send inside another Behaviour),
so the ten Contact scenarios were not measured at all until it was added.

Every comparison below ran on 0.10.2 with the same runner and scenarios:

| Comparison | Steps change | Meaning |
|---|---|---|
| `cd1cee0` (the commit that added this harness, run with its own harness and budgets) vs. its 0.10.1 baselines | Feedback -15 % to -35 %, Contact -19 % to -30 %, Motion -47 % to -88 % | the compiler version alone (same sources and harness); externs fall by a similar share |
| `cd1cee0` -> `50e2163` (SDK 3.10.6 / Tsukimi 0.10.2 update) | Feedback +1 % to +5 %, Contact +2 % to +8 %, Motion 0 % | production changes in between (#4, Locomotion #5, roster #6) |
| `50e2163` -> `fbd257e` (Locomotion push speed, bunt / homing) | Contact `reject_width` +4.5 % (+1.0 % backlog), hit -0.2 %, Motion +0.4 % to +1.8 %, Feedback 0 % | the bunt / homing contact path |
| `fbd257e` -> `3c46a6e` (Pitch Fade) | 0 in all 56 scenarios (steps and externs identical) | the fade adds no work to the measured functions |

The `cd1cee0` budgets name `2c6511a` as their production commit and were re-recorded during that pull
request, so the version-only row is exactly as reliable as those recorded baselines; 0.10.1 itself is no
longer installed to measure `cd1cee0` again.

## Re-record after the batting load work (2026-12-22)

The limits recorded on 2026-11-26 no longer guarded the far phase: `feedback_c1_*` cost 807 externs against
limits of 3,245 to 57,035, `contact_out_of_zone_*` 514 against 3,634 and 51,239, so the far phase could have
been lost without a failure. All 56 baselines were set to the measurement at `1e4c9e1`; every limit and
ceiling is the lower of its old value and the measurement +30 % / +50 %, so **no limit was raised**.
Scenarios that cost more than on 2026-11-26 (Contact hit +19 % externs, Motion frames +13 %: the
production changes since then, each inside its old limit; the causes were not broken down) keep the old limit and so have less than
30 % headroom (`contact_hit_90fps`: 24,340 of 26,666). The match notification, practice ruling and umpire
engine scenarios were added in the same change.

## Tsukimi 0.11.0 re-record (2026-12-23)

All 72 baselines were re-recorded with Tsukimi 0.11.0 at `05f6aa0`. Every limit and ceiling is the lower of
its old value and the measurement +30 % / +50 %, so **no limit was raised**. The same sources were measured
with 0.10.2 before, so the difference is the compiler and its test runner alone:

| Scenarios | Steps | Externs |
|---|---|---|
| Feedback (35) | +0.8 % to +2.0 % | +0.8 % to +2.2 % |
| Contact (14) | +0.8 % to +1.2 % | +0.9 % to +1.3 % |
| Motion (11) | 0 % to +0.8 % | 0 % to +0.8 % |
| Umpire engine (2) | +0.1 % to +0.7 % | +0.2 % to +1.1 % |
| Match / practice notice, frame of the change and next frame (7) | +1.2 % to +6.5 % | +1.1 % to +6.4 % |
| Match / practice notice, rounds with the spread listeners (3) | +15.3 % to +20.2 % | +18.7 % to +26.4 % |

- 0.11.0 saves and restores more around a call that can come back into the caller. In a small probe, one
  `SendCustomEvent` to another Behaviour went from about 127 to 266 steps and from 29 to 63 externs. The
  notices consist of such calls; their individual share of the increase was not broken down.
- Little headroom is left in `match_notify_spread_round` (14,488 of 14,904 externs, 2.9 %),
  `practice_ruling_spread_round` (6.9 %) and `match_notify_burst_deferred_round` (9.5 %).
- `inspect` with `cost: true` now lists the saves of each call in `facts.cost.frameSaves`.
- Harness: the 0.11.0 runner refuses `SendCustomEventDelayedSeconds` inside a Behaviour other than the one
  under test (0.10.2 accepted it), which left the five practice scenarios `notRunnable`. Four stub rules
  drop those sends in the receiver, the log sync and the tag detector.
- The runner needs the Udon API database (`Library/Tsukimi`, written by Unity). Without it the reply of the
  0.11.0 server carries an extra warning text and the run ends with `Non-JSON reply from tool test`.

## Match and practice notices (2026-12-24, issues #66 and #71)

The listeners read public fields and one-call copies instead of a query per value, and the event receiver reads
the players for a new play in later frames
([match state](../../../docs/development/match-state.md#what-a-listener-reads)). All numbers are from Tsukimi
0.11.0. Before is `333fcbce`: the recorded baseline of a scenario that existed, and for a new one the old
sources measured with the harness of this change.

| Scenario | Before (steps / externs) | After (steps / externs) | Externs |
|---|---|---|---|
| `match_notify_change_frame` | 12,671 / 2,779 | 6,238 / 1,350 | -51 % |
| `match_notify_burst_change_frame` | 37,885 / 8,317 | 18,586 / 4,030 | -52 % |
| `match_notify_next_frame` | 21,395 / 5,077 | 7,844 / 1,795 | -65 % |
| `match_notify_spread_round` | 73,207 / 14,488 | 63,665 / 12,818 | -12 % |
| `match_notify_burst_deferred_round` | 94,602 / 19,565 | 71,509 / 14,613 | -25 % |
| `practice_play_start_change_frame` | 100,879 / 21,889 | 12,385 / 2,545 | -88 % |
| `practice_ruling_change_frame` | 26,067 / 5,405 | 10,685 / 2,053 | -62 % |
| `practice_ruling_burst_change_frame` | 76,564 / 15,884 | 31,520 / 6,066 | -62 % |
| `practice_ruling_next_frame` | 20,301 / 4,824 | 6,755 / 1,547 | -68 % |
| `practice_ruling_spread_round` | 59,263 / 12,954 | 44,450 / 10,004 | -23 % |
| `match_live_start_change_frame` | 362,277 / 75,383 | 41,391 / 6,863 | -91 % |
| `practice_play_start_host_frame` | 320,483 / 70,016 | 27,695 / 5,426 | -92 % |
| `match_live_contact_event` | 330,528 / 70,996 | 39,534 / 8,326 | -88 % |
| `practice_contact_event` | 288,895 / 64,142 | 40,348 / 8,529 | -87 % |
| `match_live_engine_idle_pass` | 112,972 / 23,841 | 10,209 / 2,177 | -91 % |
| `practice_engine_idle_pass` | 78,874 / 17,515 | 10,487 / 2,231 | -87 % |
| `match_received_live_start_frame` | 29,536 / 4,396 | 25,011 / 3,591 | -18 % |
| `practice_received_play_frame` | 16,462 / 3,008 | 13,933 / 2,436 | -19 % |
| `practice_new_play_scan_round` | (part of `practice_play_start_host_frame`) | 61,967 / 13,204 | new |

Nine scenarios are new (the `live` and `collectors` parameters). The ten that existed got new baselines; every
limit and ceiling is the lower of its old value and the measurement +30 % / +50 %, so no limit was raised.

## Adding or changing a scenario

1. Add the scenario to `budgets.json` with provisional `baseline`/`limits` (any positive numbers).
2. `Run-PerformanceTests.ps1 -Scenario <id> -Propose` prints the measured cost. The `expect` assertions
   prove the scenario reached the intended state (zone entered, contact accepted, ...).
3. Set `baseline` to the measurement, `limits` to baseline +30%, `absoluteLimits` to a ceiling (we use
   baseline +50%), fill `baselineCommit` and `rationale`. A new driver kind is a function in `drivers.py`
   plus a seam/driver file in `harness/`.
4. Run the whole suite and `python -m unittest discover -s Tools/VVBC.Toolchain/tests`.

## Updating budgets (reviewed, never automatic)

No tool edits `budgets.json`; `--propose` only prints. A budget change must state, in the pull request:
the reason, old and new baseline, the increase in percent, the changed feature, and the performance
impact. Prefer lowering the baseline after an optimization (recommended). Never raise a limit just to make
a failing run pass without that explanation. `limits` may not exceed `absoluteLimits`; changing the
ceiling needs an explicit justification. Re-record **all** baselines in one reviewed change when the Tsukimi
version changes (exit code 3 until then).

## Local only

This gate runs locally; no CI workflow runs it (the proprietary Tsukimi compiler cannot be installed on
hosted runners). Run it before merging runtime changes to the Bat/Ball/Feedback Behaviours. Its Python unit
tests (`tests/test_perf.py`) run with the other toolchain tests, and `-Check` validates budgets, generated
scenario tests and stub rules without the compiler (it measures nothing).
