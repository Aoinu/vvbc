# Automatic umpire and match display

The integrated umpire: from the manual pitch through the swing, the batted ball, fielding and base
running to the ruling, the umpire's call and the scoreboard. It builds on the
[match state](match-state.md) (rulings, PlayState, commits) and the
[player event collector](player-event-collector.md) (PlayerObject event streams, the receiver's
inbox), and keeps their rules: **a physical event is a fact, never a ruling**; only
`MatchControllerBehaviour.ApplyRuling` / `ReportDeadBall` change the play, through `PlayRules`.

While no official match is in progress the same pipeline adjudicates the main field's practice
plays ([practice umpire](practice-umpire.md)): every stage asks the controller's adjudication context
(`Adj*`), which is the official live play during a match and the practice play otherwise.
The official pitch call also takes a batting pitcher's pitch (machine lineage) like the P's manual
pitch, and a batter with no bat in hand is reported as no swing (see the practice umpire).

Source: `Packages/org.vvbc.core/Runtime/Match/` and two files in `Runtime/` (the only places that
see both `Ball/` / `Bat/` and `Match/`).

| File | Layer | Responsibility |
|---|---|---|
| `Runtime/UmpirePitchReporterBehaviour.cs` | Physical events | On the batter's client: the pitch's zone result, bounce, contact and the swing, sent as one `PitchResult` event |
| `Match/SwingRules.cs` | Physical events | Swing recognition on measured bat numbers (pure) |
| `Ball/PitchCrossingBehaviour.cs` | Physical events | (changed) tells a listener once per pitch when its outcome is known; after a bounce, once more when the ball passes the plate |
| `Ball/BallBehaviour.PossessionHistory.cs` | Physical events | (changed) the local history keeps kind, PitchLineage, batter and position of each accepted state, 16 entries |
| `Runtime/MatchBallQueryAdapterBehaviour.cs`, `Match/MatchBallQueryBehaviour.cs` | Physical events | (changed) history fields, the ball's local flight, ball presentation events for the engine |
| `Match/ContactRules.cs`, `PlayerEventCollectorBehaviour.cs`, `MatchEventReceiverBehaviour.cs`, `TagContactDetectorBehaviour.cs` | Event collection | (changed) `TypePitchResult`, the record's `RecArg`, the inbox's `InboxArg`, a tag's display delay |
| `Match/UmpireEngineBehaviour*.cs` | Adjudication | The engine on the MatchManager Owner: pitch calls, strikeouts, fair / foul, catches, forces, tags, advances, runs, the three-out dead ball, default rulings (notes) |
| `Match/FairFoulRules.cs`, `FairFoulFieldGeometryBehaviour.cs` | Adjudication | Fair / foul territory of one field, its dead-ball zones and foul poles |
| `Match/DeadBallZoneBehaviour.cs`, `OutOfPlayRules.cs`, `UmpireEngineBehaviour.OutOfPlay.cs` | Adjudication | Out of play: zones (trigger boxes), the swept exit of a batted ball, foul / home run / two bases ([Out of play](#out-of-play)) |
| `Match/PlayRules.cs`, `MatchControllerBehaviour*.cs` | State | (changed) the physical pitch handled (`PhysPitcher/Number/Stage`), `DeadThreeOuts`, engine queries, the commit flag for open adjudications |
| `Match/UmpireCallBehaviour.cs` | Presentation | Calls (audio + text) from applied rulings; hands each ruling to the [crowd](crowd-audio.md) and the [back screen movies](back-screen-movies.md) |
| `Match/UmpireCallEffectBehaviour.cs`, `UmpireCallEffect.prefab` | Presentation | OUT / SAFE over the player each call was about ([Call effects](#call-effects)) |
| `Match/InningScoreboardBehaviour.cs`, `CountDisplayBehaviour.cs`, `BaseRunnerDisplayBehaviour.cs` | Presentation | Scoreboard, B/S/O lamps, base diamonds |

## Identities

| Id | What | Where |
|---|---|---|
| Play ID | one live period (many pitches) | PlayState |
| Physical pitch ID | `PitchLineage` (pitcher player id, pitch number), fixed at the release | Ball HandPitch snapshot, kept by its hit, catches and throws |
| PitchSeq | pitch rulings applied in the play (PlayRules) | PlayState |
| Plate appearance ID, batter | the plate appearance in progress | MatchState / Delta |
| Event ID | (play, source, sequence) | collector records (facts), PlayEvents (rulings) |

The physical pitch ID and PitchSeq are different on purpose: one pitch can lead to several rulings
(a third strike and its catch, a foul and its dead ball) and a pitch nobody rules adds nothing.
The PlayState records the physical pitch the engine handled last and which stages of it are done
(`PhysStageCall`, `PhysStageStrikeout`, `PhysStageBattedBall`, `PhysStageDropped`; synced and
recovered with the play, checked by `FindViolation`). A second release notification, a resend of
the batter's result or a new Owner's engine therefore never calls the same pitch twice.

## Physical events

| Event | Source | Carried as |
|---|---|---|
| PitchReleased | the ball's HandPitch (pitcher's client publishes) | ball history entry `KindHandPitch` (a machine: `KindPitch`) with lineage and release time. A Hit accepted before its Pitch state arrived records the release this client launched the pitch from first (#115) |
| StrikeZoneCrossed / bounced / SwingStarted / SwingMissed | batter's client | `TypePitchResult` (flags, crossing time and point, pitcher, pitch number) |
| BatContactConfirmed | the ball's accepted Hit (batter's client publishes) | ball history entry `KindHit` with the batter and lineage |
| BallGroundContact | this client's flight of the ball (every client records it; the Owner decides) | `_OnBallGroundContact` → engine (pitch or batted ball of that lineage) |
| BallFirstTouchedByFielder / BallCaught | the ball's accepted possession | ball history entry `KindPossession` (holder, hold, lineage, position) |
| BaseTouchEnter / Exit, TagContactEnter | the player's own client | collector events (Phase 2A), tag with `RecArg` = display delay |

A local contact or catch prediction is never a fact: only the ball's accepted states count.

### Pitch result (batter's client)

The HomePlate's `UmpirePitchReporterBehaviour` observes the batter's bat from the local display of
the release. The Ball object, pitcher ID and pitch number identify one delivery. The practice umpire
accepts both machine and manual lineages. The official game checks for the defense pitcher's delivery.
The reporter combines the zone snapshot, first ground contact, plate crossing, visible catch and
accepted contact, then records a single `PitchResult` for the adjudicator.
A pitch launched part-way into its flight (a network catch-up of a late snapshot) can start past
the zone: its crossing, in the stretch the catch-up skipped, is then predicted from the release with
the flight model (`PitchCrossingBehaviour.PredictSkippedCrossing`, dated back from the launch) and
shown and told with the first sample; a stale pitch, cancelled at once, shows and tells nothing.
The batter's client always reports (2026-12-09); whether the sender is the batter is decided by
the receiver on the MatchManager Owner (`RejectedNotBatter`, logged as `events.reject` with the
batter up, and shown on the umpire console's event log as `NOT BATTER`). A client reports when it
is the batter of the live play it knows, or, on the main field (`practiceField`), when its player is
in the box (`StrikeZoneBehaviour.occupantPlayerId`): official or practice, the live play or its
batter may not have reached this client by the crossing (live starts before the roster lock, see
[match state](match-state.md#start-of-live-play-umpire-dead-phase-in-progress-no-attention)). The
event is recorded at once with the crossing time; a play not known yet is the collector's to place
(the play that started no later than the event). Only a live play with no batter up (the plate
appearance ended in it, e.g. ball four) is the previous pitch's play: the event then waits
(`recordRetrySeconds` 0.2) up to `playWaitSeconds` (3) for the next play and is recorded either
way. This wait is also capped at release plus 4.5 seconds on the server clock. The event retains
its physical timestamp. `pitch.report` carries the live flag and batter this client saw. See
[diagnostics](diagnostic-logging.md) for missing lineages, cancellations and collector refusals.

**A pitch in the dirt.** A ground contact before the plate's front edge makes the pitch bounced (the displayed
result, the phantom and the batting pitcher's zone display are unchanged), but it does not end the
pitch for the batter: with a listener attached, `PitchCrossingBehaviour` keeps watching the flight
after the bounce and tells the listener once more (`_OnPitchPlateReached`) when the ball crosses the
plate's front edge, the judgment plane (`plateReached`, `plateTime`, `platePoint`) or a bat contact ends it first
(`contactEnded`). The watch starts at the contact itself, with the velocity the bounce left the ball
with (`body.velocity` in the collision callback), so a ball that bounces just before the plate and
passes it within the next physics step still reaches the plate. The first bounce opens the opportunity even if the flight never reaches the
plate. A miss counts as a swinging strike. The existing uncaught-third-strike rules still apply.
A second listener (`observerListener`, the [broadcast's pitch panel](broadcast-camera.md#pitch-panel)) is told
the same `_OnPitchCrossingResult` after the umpire's; it never starts the watch and hears nothing of it.

**Local pose stream.** Occupying a box subscribes the reporter to the player's Bat Motion. Each
valid held pose is published once after the owner solve in PostLateUpdate. The first sample is
available immediately. This subscription survives a catch. Losing access, a changed grip or a new
contact-history revision breaks the current attempt. A reporter can also observe the known live
batter for the duration of a pitch. It releases that subscription once the pitch closes outside the
box. Leaving or entering the box while a pitch is judged changes nothing for that pitch (walking off on
ball four, running on an uncaught third strike): its plate, stroke and stream stay until it closes,
then follow the box as it is. No pose is sent to another client.

**This client's own crossing (every client).** On `_OnPitchCrossingResult` every client's reporter
also hands the outcome its own crossing saw (zone, bounced, no crossing; never a swing or a contact)
to its engine (`MatchControllerBehaviour.ObservePitchOutcome` → `UmpireEngineBehaviour.ObservePitchOutcome`,
the newest pitch of up to four pitchers, local). The pitch is replayed from the same pitch data on
every client, so the MatchManager Owner's copy stands in when the batter's result never arrives
([default rulings](#default-rulings)).

**Phantom colour (every client).** The ball phantom on the zone frame shows the batter's pitch
result, the same on every client. Until that result is known a client shows its own crossing
(yellow in the zone, green outside).

| Batter's result | Colour (`BallPhantomBehaviour`) |
|---|---|
| contact, in or out of the zone | blue (`contactColor`) |
| in the zone, swung at or not | yellow (`strikeColor`) |
| outside the zone (or bounced), swing | orange (`swingColor`) |
| outside the zone (or bounced), no swing or swing unknown | green (`ballColor`) |

The batter's client paints with the flags it records (`PitchCrossingBehaviour.ApplyResult`). Every
other client reads the same flags from the batter's collector, which already reaches it: on its own
`_OnPitchCrossingResult` the reporter looks for the `PitchResult` of the pitch (pitcher and number)
in the collector of the player in the lane's box (`StrikeZoneBehaviour.occupantPlayerId`). When it is not there yet, the reporter asks the event receiver to tell it
(`pitchResultListener`, `_OnBatterEventsArrived`) when that player's events arrive, until the result
is found or the lane's next pitch is released. Nothing is added to the synced data and nothing runs
per frame. A result that arrives before the phantom is shown is kept and applied when it is. The
phantom's position stays this client's own crossing. A result that never arrives leaves the local
colour.

A pitch hit before the zone has no crossing on the other clients: the batted flight replaces the
pitch there. When the Hit of the pitch a client still tracks is applied
(`BallBehaviour.LaunchAccepted`), its observer predicts the crossing from the pitch's last state
(`PitchCrossingBehaviour.NotifyContact`, as on the batter's client at the contact), so the phantom
is shown at the same point on every client and then takes the batter's colour. That predicted
crossing is for the phantom only: it does not stand in for the batter's pitch result
([default rulings](#default-rulings)).

| Flag | Meaning |
|---|---|
| `PitchFlagZoneStrike` | the zone snapshot contained the ball |
| `PitchFlagBounced` | the pitch touched the ground before the plate |
| `PitchFlagSwing` | a swing was recognized; always set with `PitchFlagContact` (a pitch the bat made contact with is a swing, whatever was measured) |
| `PitchFlagContact` | this client's bat contact took the pitch (local; confirmed only by the ball's Hit), also a late contact whose batted flight of this pitch is already flying when the report is made |
| `PitchFlagNoCrossing` | no crossing could be found |
| `PitchFlagSwingUnknown` | the bat could not be measured well enough to tell a swing (never with `PitchFlagSwing`) |

### Swing

The physical plate is a pentagon in the plate's frame, independent of the ABS zone. Its origin is
the rear tip, +Z goes toward the pitcher and +X in the detector points across the plate from the
batter. Width defaults to 0.4318 m. Depth comes from the plate. Clip the tip half of the active
contact interval against the five edges and the ground. More than 0.1 mm inside qualifies at any
height. Contact geometry and the zone remain unchanged.

`SwingStroke` tracks the following evidence in constant space. Yaw is atan2(axis.z, axis.x). From a
ready pose to the end of the attempt it is continuous: each observation adds the shortest turn from
the previous one, so a follow-through past the half turn keeps counting up (190°, not −170°).

| Evidence | Rule version 2 |
|---|---|
| A | Latest measured ready yaw in [−115°, −25°]. |
| M | Optional onset. Advance ≥12° and ≥5% bat length toward the pitcher within 120 ms of a ready pose. |
| S | First yaw in [−10°, 155°] within 220 ms of A. |
| P | While yaw and sweet spot both advance between A and D, at least one endpoint intersects the plate. Two observations ≤110 ms apart may also bridge it: a pose between them intersects the plate (the yaw turned in steps of at most 5°, with elevation and root moved linearly), or, for a strict zero crossing, both zero-yaw projections share a barrel interval 20 mm inside the edges and above the ground. |
| D | Yaw ≥45°, sweet spot ≥20% bat length farther forward than A and not behind the rear tip of the plate. |
| F | Sweet spot at least 0.2 m past the front edge of the plate and ≥20% bat length farther forward than A, within 220 ms of A, whatever the yaw. F also counts as S when S has not come yet. |
| Q | A later observation than D, at least 5° farther and ≥60°, within 300 ms of S. When D falls between two observations of the stroke (the earlier below 45°, a later one already ≥60°), that later observation is both D and Q. |

D or F is the swing at a pitch (D: rule version 2, 2026-12-19; F: 2027-01-02): what follows it does not
matter, and neither does P. The follow-through often leaves the measurable range, a hand leaving the
bat turns the two-hand axis back by 20° or more right after D, and a steep swing from far off the plate
never has its barrel over it (device logs 2026-12-18). P and Q remain for the swing sound only.

The place of the sweet spot at D tells a swing from a bat turned in the stance, which can pass 45° and
move 20% forward behind the batter. In the device logs of 2026-12-18, 12-25, 12-27 and 12-29 (1,315
pitches, 924 deep poses) three such turns were 0.52, 0.37 and 0.20 m behind the rear tip and never came
nearer; the other 921 deep poses were 0.22 m or more in front of it. The bound was 0.2 m behind it until
2026-12-29, which the third turn passed by 2 mm. A stroke that is not there yet goes on and reaches D
when it gets there. A turn in the stance large enough to come in front of the rear tip is still a swing.

F finds the low-to-high swing (#67): the bat is pulled up in front of the plate and its yaw stops before
45°, or the hands lead and the yaw never comes round. In the device logs of 2026-12-18 to 2027-01-01
(1,962 pitches) the checked swings of the replays came 0.42 to 0.46 m in front of the rear tip, 0.03 m past
the front edge at most, and the lost swings the umpire corrected 0.67 m or more. A swing stopped farther
out than F is a swing. Without the 220 ms limit a bat pushed slowly forward would count. F does not change
the phase, so the swing sound still needs D and Q.

A retreat of more than 10° from the peak before D cancels that attempt (a checked swing), and one
before Q cancels the sound, only when it lasts: the first observation more than 10° back is held, and
it cancels the attempt when a later observation 30 ms or more after it is still more than 10° back.
An observation within 10° of the peak, or past it, before then ends the hold and the attempt goes on.
A held observation carries the continuity on (the next turn is measured from it) and judges nothing
else: no A, S, P, D or Q. One frame turned back is the solved bat axis shaking, not a check: a full
swing at 90 fps turned back 17° for one frame halfway to D and went on to 97° (device logs
2026-12-20). At 20 fps the next observation decides, so a check is confirmed one frame later; the
judgment still waits only as long as the window allows. A gap over 220 ms,
a non-increasing sample time, a root jump over one bat length (in proportion more when the two poses
compared are more than 33 ms apart: at 20 to 25 fps a swing moves the root 0.9 to 1.1 m in one frame,
device logs 2027-01-01) or a turn over 155° between two observations breaks continuity. A turn over 155°
from a ready or started pose that ends with the sweet spot farther forward and at a yaw of at most 155°
is the forward turn and does not break it (a take-back past the half turn ends beyond that). The gap is as long as a ready pose may
precede S: a client at 20 fps that loses one frame sees 150-185 ms between two observations, which
turned the swing into an unknown (2026-12-19; an offer still needs an observation within 150 ms of the
plate crossing). The detector needs a fresh A after completion.
A single deep observation cannot prove follow-through; one that is already 15° past D, after an
observation short of it, does. Q has no minimum time after D: a fast swing leaves the measurable
range within two or three frames, and a client that drops a frame (device frames right after the
plate crossing came about twice as far apart, 2026-12-17) would otherwise lose the only observation
over the plate or the only one between D and an upright follow-through. A completed A/S/P/D/Q plays one local
[bat swing sound](batting-feedback.md) for the holder in the box, including between pitches.

A horizontal axis shorter than 0.4 is an upright bat, or one pointing steeply down. It is a measured
pose without a yaw, not a gap. Before D the first such observation is held, because a low-to-high swing
points steeply down or up for a frame or two (device logs 2026-12-25 and 12-27): the next yaw is compared
with the last one measured. When a later observation 30 ms or more after it is still that steep, or the
bat cannot be followed from the last yaw, the attempt ends (a check after S); after D the first one ends
it (inconclusive). Otherwise it means no swing, so a take from an upright stance is a plain no swing.

A grip change or a reset bat history only measures the bat length again. The attempt goes on while the
pose passes the continuity checks, so a hand leaving the bat during the follow-through does not lose the
swing.

Known limit (#67): a swing pulled up before its yaw reaches 45° and before F is still a check. The rise of
the bat alone does not tell it from a checked swing pulled up the same way (`ReplayB7_CheckedSwing`).

Use the batter's local clock. The window opens at the release this client saw: a swing far too
early is still a swing (a take-back turns away from the pitcher and is never a stroke). D has to
fall inside it; S may be earlier, by at most the 300 ms a stroke can take, also before the release
(the pitch appears about 0.2 s after the pitcher's release). Wait up to 500 ms after the crossing or 1 s after a bounce
without a crossing. The first visible catch within that wait gives 250 ms from the catch. Without
a catch the wait limit itself closes admission. A qualifying M by the deadline allows the same
attempt up to 200 ms from M to reach S. D has at most 200 ms past the deadline. The reporter
checks the preceding PostLateUpdate in the next Update and caps the observation at 4 s.

An offer is also a swing: at the last observation not after the plate crossing or the first one
after it (each within 150 ms of it), the barrel is inside the plate's width between the rear tip and
0.3 m in front of the front edge, at any height (`SwingRules.Offers`). This is a bunt attempt that
missed, a swing stopped over the plate, and also a take with the bat resting over the plate.

Accepted bat contact sets both Contact and Swing. Otherwise only a stroke that reached D inside this
window, or an offer, sets Swing and requests MISS. No bat held gives no swing. Insufficient evidence sets
`PitchFlagSwingUnknown`, so the umpire uses the zone and bounce. Peak speeds are diagnostic.

## Event collection

Unchanged path (Phase 2A): the collector ring (now 11 ints per record), the receiver's checks and
identity table, ACK / resend, duplicates, Owner change re-scan. Added:

- `TypePitchResult`: accepted only from the batter of the plate appearance in progress about the
  defense's P of the snapshot (`RejectedNotBatter`), with a pitch number and valid flags.
- `RecArg` / `InboxArg`: the pitch number of a pitch result; the runner's display delay (ms) of a tag.
- `GetPlayerTouchMask(player)`: a player's current contact bits, -1 without a collector (not known).
  The engine reads them every pass for the runners and both teams' players of the roster snapshot
  (all of them in one call, `CopyTouchMasks`; in practice also every other player with a collector);
  those of its first pass of the play are the play's contact snapshot.

The engine is the inbox consumer (`SetConsumer`). It keeps a local log of the play's accepted events
and hands an event back (`AcknowledgeContact`) only when nothing open needs it: a decided pitch
result or tag at once, events of players who are neither runners nor fielders at once, base
contacts after `eventRetentionSeconds` (4 s). When the inbox nears capacity the oldest unneeded
event goes first (counted, `GetEarlyAckCount`), so senders are never blocked; with a consumer a full
inbox still holds new events back unsettled (`PendingInboxFull`), nothing is dropped.

## Adjudication (`UmpireEngineBehaviour`)

On the MatchManager object (so it always has the controller's Owner; a child object would have its
own Owner). Only the Owner adjudicates; others display. A pass runs on `_OnMatchChanged`,
`_OnContactsChanged` and the ball's events, plus a timer only while something is open.

**One pass at a time.** Udon runs `SendCustomEvent` synchronously, so the pass's own sends notify the
engine while it is still sending: `ApplyRuling` / `MarkPhysicalPitch` / `ReportDeadBall` → `Publish`
→ `_OnMatchChanged`, and `AcknowledgeContact` → the receiver's `_OnContactsChanged`. A pass running
there re-decided from a half-sent state and cleared the outer pass's outputs (`_outCount`): after the
engine's own ball or strike it saw the call applied but the pitch not yet marked and raised "pitch
ruled by hand", and a foul could send its dead ball twice. `Run` now sets `_processing`; a
notification during a pass only sets `_rerunRequested` (never dropped, coalesced), and after the
pass has sent everything the next pass runs at once, at most `MaxPassesPerRun` (3) in a row, the
rest on the scheduled pass (`_passScheduled`), so no loop can run away. Nothing between setting and
clearing `_processing` returns early, and an Udon error stops the whole Behaviour, so the flag cannot
outlive a failed pass. `GetRerunCount` counts the notifications that ran as a pass afterwards.

Each pass:

1. copy the live PlayState, its times and base MatchState (`CopyPlayContext`, one call), the inbox
   (`CopyInbox`, one call), the contact bits (`CopyTouchMasks`, one call) and the ball history (copied in one
   call only when the Ball's history revision changed since the engine's copy, `HoldHistoryRevision` /
   `CopyHoldHistory`). What does not change during a play is read at its first pass only: the players of the
   roster snapshot, the field's zones and poles, and the field frame (until it is valid);
2. decide; each ruling is applied to the copy with `PlayRules.Apply` and the engine's event id
   (`EngineSourceId()`, sequence per play from 1, above the PlayState's watermark of that source), so
   later decisions of the pass see its effect (a force removed by an out);
3. send the outputs in the order they were decided (`ApplyRuling`, `MarkPhysicalPitch`,
   `ReportDeadBall`, notes, ACKs). A ruling the controller does not settle (not ready, roster
   lock lost) stops the rest: what the pass marked as decided in its event log is restored
   (`_evDecidedBefore`), the unsent outputs are decided again by a scheduled pass from the
   controller's state, and their sequences continue from the PlayState's watermark of the engine
   source, so the controller never sees a hole or a duplicate (`GetIncompleteDispatchCount`). A ruling
   that ends the live period, or a dead ball, ends the pass as complete.

**How often.** A pass runs on every notice and every contact, and every `trackIntervalSeconds` (0.05 s) while
fair or foul is open and, after a fair ball, until it leaves the field or comes to rest. Most of them have
nothing to decide, so what counts is the cost of such a pass (issue #66): it reads the match, the inbox and the
contacts with one call each, and what a play does not change only once. Skipping the tracking passes whose
sample changed nothing would save more, but a decision could then fall up to about 0.1 s later than now; it is
not done, and doing it needs a decision of its own.

Arrival order never orders anything: every decision uses server times, waits
`decisionDelaySeconds` (0.5 s) past the event's time for earlier events still on the way, and never
guesses. What was not observed did not happen, and what cannot be ordered is ruled by a fixed
default ([default rulings](#default-rulings)); the engine never stops a play to ask the umpire.

### Default rulings

The engine raises no review (2026-12-12). Every situation it cannot observe or order has one fixed
ruling, and a ruling that cannot be applied is dropped; play goes on and the umpire can still rule
or correct by hand. Each default or drop is a **note**: local to the deciding engine (never synced),
written once per play as `umpire.default` / `umpire.dropped` (`note`, `code`, `play`, `t`, the
pitch or the player) and kept for diagnostics and the simulation (the newest `MaxNotes` 16;
`GetNoteTotal`, `GetNoteCount`, `GetNoteField`). The simulation fails on any note.

| Note | Situation | Ruling |
|---|---|---|
| `NoPitchResult` | no pitch result within `pitchResultTimeoutSeconds` (5) | called from what this client's own crossing saw of the pitch (zone → called strike, else ball); nothing seen → ball. Never a swing: only the batter's client measures one |
| `ContactUnconfirmed` | result with a contact, no accepted Hit within `hitConfirmSeconds` (2) | swinging strike (a contact is always a swing; a contact the network did not take is never a batted ball) |
| `SwingUnknown` | the swing could not be measured | no swing: the zone decides |
| `NoCrossing` | no plate crossing found, no swing | ball |
| `PitchNotAccepted` | the state takes no pitch (not live, a batter-runner on the way, the half over) | dropped |
| `PitchOverlap` | the next pitch was released before this one was called | dropped (never called late) |
| `ThirdStrikeUnknown` | strike three, neither a catch nor a ground contact within `thirdStrikeWaitSeconds` (2) of the strike | not caught (`JudgeThirdStrikeUncaught`) |
| `CatchGroundOrder` | a catch of the batted ball and the ground contact within the tolerance | caught |
| `GroundUnknown` | a catch, the ground contact before it not known (the flight not seen from its start here) | caught |
| `HitMismatch` | the ball's hit names another batter than the one at the plate | the batted ball goes on as the plate appearance's |
| `FairFoulUnknown` | fair / foul undecided after `battedBallTimeoutSeconds` (15), or no field geometry | where the ball was last seen (fair ground: fair, else foul); no geometry: foul |
| `OutOfPlay` | the batted ball left the field: first seen inside a zone; the ground contact within the tolerance of the exit; a possession within the tolerance before to `decisionDelaySeconds` after the exit | left where first seen; the ground first (two bases, not a home run); the catch stands |
| `GroundUnknown` (exit) | the ground contact before the exit not known | none: a fly |
| `RunnerConflict` (award) | a runner ruled after the exit, or already past the award | left as they are; the others get their bases |
| `ForceContested` | a force play within `contestedMarginSeconds`, or the runner touching the base at the force before a recorded arrival | safe |
| `TouchUnknown` | a base contact of the runner or the fielder not known: at a force (safe when the runner's arrival is recorded, else out), at a tag (safe), at the catch (the runner was on the base), at an appeal (no out) | the runner's favour |
| `TagContested` | a base contact of the runner changing within the margin of a tag; an appeal tag within the margin of the retouch | safe (no ruling) |
| `RetouchContested` | the runner's contact with the base changing within the margin of the catch; a fielder stepping on the base within the margin of the retouch | the runner's favour (a legal start; the retouch stands) |
| `Passing` | a touch that would pass the runner ahead | the touch is ignored: no advance, no out (`umpire.passing`) |
| `RunnerConflict` | a tagged runner standing on a base that is neither theirs nor the next | safe (no ruling) |
| `RulingRefused` | the rules refuse the ruling | dropped |

A third strike still waiting for its catch when the next pitch is released is settled at once from
what is known (the catcher's catch before the ground: caught; else not caught), so it never
blocks the pitches after it.

### Pitch call

The newest `KindHandPitch` of the defense's P after the play start is the pitch. Its call (once,
`PhysStageCall`):

| Facts | Ruling |
|---|---|
| ball's Hit of this lineage by the batter | batted ball (below), no count ruling first |
| result: swing, no contact | `JudgeSwingingStrike` |
| result: zone strike, not bounced, no swing | `JudgeCalledStrike` |
| result: otherwise | `JudgeBall` (four balls walk by `PlayRules`) |
| result: contact (always a swing), no Hit within `hitConfirmSeconds` (2) | `JudgeSwingingStrike` (default `ContactUnconfirmed`) |
| result: swing unknown | no swing: the rows above (default `SwingUnknown`) |
| result: no crossing, no swing | `JudgeBall` (default `NoCrossing`) |
| no result within `pitchResultTimeoutSeconds` (5) | this client's own crossing: zone strike not bounced → `JudgeCalledStrike`, otherwise or nothing seen → `JudgeBall` (default `NoPitchResult`) |
| the state takes no pitch, or the next pitch is released first | dropped (`PitchNotAccepted`, `PitchOverlap`) |
| a pitch ruling at / after the release that the engine did not make | the umpire ruled it: the engine stands aside for the whole pitch |

Times: the crossing's server time. Hit by pitch is not detected automatically: VRChat players do not
collide with the ball (Pickup layer) and remote avatars' bones cannot rule out a swing or a zone
pass reliably, so it stays the umpire's (`JudgeHitByPitch` by hand).

### Third strike

After the call made strike three (`PendingStrikeout`) the **catcher's own client** says whether the
pitch was caught or had touched the ground (issue #68, 2026-12-22). A hand pitch is shown on each
client later by that client's view of the pitcher's avatar, while a pitcher who is the MatchManager
Owner sees it with no delay: this client's ground contact and the catcher's catch lie on two time
lines and are never ordered against each other. The Ball publishes with every Possession and Throw
whether the ball had touched the ground when its publisher took it
([catch code](fielding-system.md#the-catch-code)); the history keeps it as `HistoryCatch`. The first
row that holds decides:

| Facts | Ruling |
|---|---|
| the pitch was ruled a foul tip | `JudgeStrikeoutCaught`, whatever the pitch had touched before the bat (a foul tip is a catch) |
| the batter's result: bounced before the plate | `JudgeThirdStrikeUncaught` |
| the catcher's first hold of the pitch, not after the ground | `JudgeStrikeoutCaught`, whatever ground contact this client saw |
| … after the ground | `JudgeThirdStrikeUncaught` |
| no hold of the catcher yet | wait until `thirdStrikeWaitSeconds` (2) after the strike |
| … then, or the next pitch released: this client saw the pitch touch the ground | `JudgeThirdStrikeUncaught` |
| … then, or the next pitch released: nothing seen | `JudgeThirdStrikeUncaught` (default `ThirdStrikeUnknown`) |

`JudgeThirdStrikeUncaught` is `PlayRules`' matter: out with 1B occupied and fewer than two out, else
the batter-runner, forces apply — the uncaught-third-strike force play then runs like any force. With
no catcher in the roster nobody is waited for: this client's ground contact decides at once. When the
Possession of the catch never reached this client (the next state overwrote it), the catcher's own
Throw of the ball caught from the pitch stands for it, at the strike's time (not for an AI catcher,
whose host publishes the throw). A catch that arrives after the wait changes nothing; the umpire
corrects by hand.

Each ruling is logged as `umpire.thirdStrike` with what decided it (`basis`) and the times it had; a
catch arriving after the wait is logged with the basis `lateCatch` / `lateBounce`.

### Fair / foul

Field geometry (`FairFoulFieldGeometryBehaviour`, one per field): Home Plate, First Base, Third Base
transforms; the foul lines run from home through each base on the horizontal plane, so the field can
be rotated or moved. The engine tracks the batted ball as the Owner's client simulates it (ground
contacts from the ball, samples every `trackIntervalSeconds` 0.05 only until decided):

| Situation | Decision |
|---|---|
| the ball's hit names another batter than the one at the plate | goes on as the plate appearance's batted ball (default `HitMismatch`; a batting-order mistake is an appeal, ruled by hand) |
| caught, not seen touching the ground before (above) | `JudgeCatch` (fly out, fair or foul; a catch beats the foul dead ball) |
| caught, the ground contact before it not known | `JudgeCatch` (default `GroundUnknown`: a contact that was not observed did not happen) |
| … by the catcher within `foulTipMaxSeconds` (0.3) and `foulTipMaxDistance` (3 m) of home | `JudgeFoulTip`, unless the catcher's own client saw the ball touch the ground first (`HistoryCatch`, issue #69): then it was fielded after a bounce, and the touch decides fair / foul. Other catches do not use that code |
| catch and ground within tolerance | `JudgeCatch` (default `CatchGroundOrder`) |
| first landing past first / third base | by the landing point* |
| touches a fence, wall or net (anything but the ground) while open | by where it touched*: over foul ground foul there; over fair ground past first / third base fair; over fair ground before the bases nothing |
| before the bases: rolling foul with no way back to the line for `earlyFoulSeconds` (0.3) | foul* ([early foul](#fence-contact-and-early-foul)) |
| a first or third base bag touched | fair* |
| before the bases: passing a base (interpolated between samples) | by the point where it passes* |
| before the bases: settles (< `settleSpeed` 0.5 m/s for `settleSeconds` 0.6) | by where it settles* |
| first touched by a fielder after a bounce | by the touch (catch) position (also over a pass still waiting, when the touch was before the bases) |
| leaves the field (a dead-ball zone, a foul pole above the fence) | [Out of play](#out-of-play) |
| beyond `outOfPlayDistance` (a field without zones only) | [Out of play](#out-of-play) |
| undecided after `battedBallTimeoutSeconds` (15) | by where this client last saw the ball: its last sample, else its landing; fair over fair ground, otherwise (never seen included) foul (default `FairFoulUnknown`) |
| no geometry (home and the bases could not be read) | foul (default `FairFoulUnknown`); a set-up fault, logged once as `umpire.config` `NoFieldGeometry` |

Every decision, and a touch that replaces one, is logged as `umpire.fairFoul` with what decided it
and the point (2026-12-19, [diagnostic logging](diagnostic-logging.md)); the main field's
[fair / foul markers](fair-foul-markers.md) show the batter's view of the same points.

\* Decided from the Owner's own copy of the ball: ruled once `decisionDelaySeconds` (0.5) have
passed since, so a fielder's touch or catch that arrives meanwhile decides instead. The fielder's
copy runs behind the Owner's: a grounder fielded before the bases there can have passed them here,
and a fly caught there can land here first (the Ballpark match simulation, #8).

### The batter's contact and exit

Issue #125. What the Owner's copy of a batted ball first touched, and whether it left the field, is
replaced by what the batter's client saw as soon as that arrives (`_OnBallBattedFact`,
`TakeBattedFact`), before the ruling is made. The batter's engine samples its own ball for the exit and
rules nothing. See [batted ball agreement](batted-ball-agreement.md#the-umpire).

### Fence contact and early foul

Issue #41 (agreed 2026-12-12).

**Fence contact.** OBR: a batted ball that touches an object other than the ground over foul
territory is foul. The Ball tells its presentation listeners `_OnBallObstacleContact` when a
batted flight collides with a collider that is not on its `groundLayers` (at most 8 per flight);
the Owner's engine reads where its copy of the ball is (`ObstacleContact`). While fair / foul is
open: over foul ground the ball is foul at that time (before or past the bases; a fly off the
foul-side fence that drops over fair ground is foul); over fair ground past first or third base
(the outfield fence) it is fair; over fair ground before the bases nothing stands to be touched
and nothing is decided. A ball already decided, or one that left the field, is not changed. The
contact ends the flight as the ground does: a possession later than it by more than
`catchGroundToleranceSeconds` is no fly caught (off the wall the ball is in play, off a foul fence
it is a foul); within the tolerance the catch stands. A fielder's touch after the ground that is
earlier than the contact (the fielder's copy runs behind the Owner's) decides instead. Fences must
not be on a `groundLayers` layer, and every collider a batted ball can strike over foul ground
counts.

**Early foul.** Before the bases a slow ball (a bunt) used to stay open until it stopped. Each
tracking sample (`TrackEarlyFoul`) now asks whether the ball is rolling (its surface no higher
than `rollMaxHeight` 0.05 m above the field's ground height and its vertical speed within
`rollMaxVerticalSpeed` 0.5 m/s: not bouncing), at least `earlyFoulLineDistance` (0.5 m) on the
foul side of a foul line, and unable to come back to that line
(`FairFoulRules.CannotReachFair`): moving away from or along it, or with less roll left than the
way to it. The roll left is the speed toward the line divided by `rollingDecayPerSecond` (0.23:
0.29 x the Ball's `rollingAngularDrag` 0.8; keep the two together). Held for `earlyFoulSeconds`
(0.3; 0 = off) without a break, the ball is foul. Settling (`settleSpeed` for `settleSeconds`)
still decides as before. Behind home both lines count: out of reach of either is enough.

### Ground contact of a flight

Every client records, per flight kind (the pitch, its batted ball) and PitchLineage, when its own
ball started flying that flight (`_OnBallPitchReleased`, `_OnBallBattedFlightStarted`) and its first
ground contact there (`_OnBallGroundContact`); a new Owner keeps what its client saw. Not having seen
a contact proves no contact only when this client flew the flight from its start: the ball's network
catch-up (`maximumCatchupSeconds`, 3) stops at the first ground contact, so a flight received late is
either in step with the real one or shows its contact right after it started. A received hit or
throw whose catch-up ends at that contact applies it at once (`BallBehaviour.ApplyGroundAtStart`:
grounded, the bounce's spin loss and rolling drag, `_OnBallGroundContact`): a ball already lying or
rolling on the ground keeps its contact, so physics reports no new collision for it (a collision
reported in the next steps is the same contact, not counted again). A flight that starts touching
the ground and moving down into it (a late contact on a rolling ball) has that contact at its start:
the catch-up's sphere cast cannot see a surface it starts in. `GroundRelation` for a
catch at time c:

| Seen | Answer |
|---|---|
| started here within `flightCatchUpSeconds` (3) of the release / hit, no contact | not before c: a catch |
| a contact at g, c < g − tolerance | not before c: a catch (also a contact after the catch: this client's copy flew on until the possession arrived) |
| a contact at g, c > g + tolerance | before c: no catch |
| within the tolerance, the catch held higher above the contact's height than a rebound could have climbed since g − tolerance (`reboundSpeedLimit`, 20 m/s) | not before c: a catch |
| within the tolerance otherwise | too close: the catch stands (default `CatchGroundOrder`) |
| the flight never seen starting here, started later than the catch-up window, or a contact right (≤ 0.1 s) after a late start with c before it | unknown: the catch stands (default `GroundUnknown`) |
| another lineage's record | not this flight's (unknown unless this flight was seen) |

The tracker's own bookkeeping of a batted ball (fair / foul) is kept when the engine first notices a
new pitch after that pitch's ground contact already arrived; only the previous pitch's is dropped.

Fair territory includes the lines: a ball within its radius of a line is fair. Being once over
fair ground decides nothing by itself. Fair → `JudgeFairBall` at the hit time (the batter-runner,
forces start); uncaught foul → `JudgeFoul` (no strike at two strikes, except a bunt: strike three, a
strikeout, OBR 5.09(a)(4); the ball history's `HistoryBunt` marks a bunted Hit) and
`ReportDeadBall(DeadFoul)` (immediate commit as before). Runner rulings wait while fair / foul is open; a foul sends everyone
back (dead ball, nothing ruled for them).

### Out of play

**Zones.** `DeadBallZoneBehaviour` (Match/) is one box of out-of-play space with a `BoxCollider`
(Is Trigger) and a `zoneType`: `HomeRunBoundary` (outfield stands a fair fly may leave the park
over) or `GeneralOutOfPlay` (foul stands, dugouts, anything else); `zoneEnabled` switches it off.
Up to 48 per field (the engine reads no more), listed in the field's
`FairFoulFieldGeometryBehaviour.deadBallZones`; curved stands are several boxes. The type describes the space, never a ruling. Place a zone's playing-field
face just **behind** the fence's playing surface (a few centimetres is enough): the box is grown by
the ball radius, so a ball that only strikes the fence and comes back never enters it.
`Runtime/Prefabs/DeadBallZone.prefab` is the reusable zone (1 m box, general); size, position and
type are set per stadium.

**Exit.** The engine reads the zones (centre, axes, half extents) and the poles once per play and
keeps tracking the batted ball (`trackIntervalSeconds`) while fair / foul is open and, after a fair
ball, until it leaves the field, is fielded (no batted flight) or rests (`settleSpeed` for
`settleSeconds`); not after a foul. Each sample sweeps the path from the previous one through every
zone (`OutOfPlayRules.BoxEntry`, ball radius included) and every pole between `foulPoleFenceHeight`
and `foulPoleHeight` above its base (`PoleEntry`, before the first ground contact only), and keeps the
**first** entry point and its interpolated time: a ball crossing a zone between two samples is found
where it entered, overlapping or adjacent zones give the earliest entry whatever their order, and an
equal entry (within 1 mm) is the general zone, never an automatic home run. One exit per batted ball;
later samples, triggers or bounces change nothing. A zone's trigger only asks the Owner's engine for a
sample at once (`_OnDeadBallZoneEntered`, only for the match ball's Rigidbody, `BallBody`); the order
triggers arrive in never orders anything. Throws, pitches and held balls are never batted flights, so
they never make an exit. A ball first seen already inside a zone (a flight shown late, a new Owner,
zones loaded late) left the field where it was first seen, through that zone (inside overlapping
zones the general one), and is ruled as usual (default `OutOfPlay`).

**A touch at the pole.** A touch the Ball reports (`ObstacleContact`) before the first ground contact
within the pole's radius plus the ball radius plus 0.35 m (one physics step past the touch) of a pole
axis, between `foulPoleFenceHeight` and `foulPoleHeight`, is the pole exit there: the touch that turned
the ball away can fall between two samples, where the sweep misses it. Place each pole zone
(`DeadBallZones/FoulPole_*`) on the axis of the visible pole.

**Ruling** (`OutOfPlayRules.Outcome`), `decisionDelaySeconds` after the exit, with the ground contact
before it from what this client saw (`GroundRelation`: unknown is no contact, a fly, default
`GroundUnknown`; too close to the exit is the ground first, default `OutOfPlay`) and fair / foul as
known before the exit. Every exit is ruled: only a fair ball leaving in flight over a home-run
boundary or off a foul pole is a home run; every other fair ball leaving the field is two bases:

| Before the exit | Exit | Ruling |
|---|---|---|
| foul already (landing) | any | `JudgeFoul` + `DeadFoul` |
| not decided, no ground | over foul ground | `JudgeFoul` + `DeadFoul` (no strike at two strikes) |
| not decided, no ground | home-run boundary over fair ground, or a foul pole above the fence | home run |
| not decided, no ground | general zone over fair ground | two bases (not a home-run boundary) |
| not decided, ground | over foul ground (a grounder rolling out before the bases) | `JudgeFoul` + `DeadFoul` |
| not decided, ground | over fair ground (past a base or before the bases) | two bases |
| any but foul | a foul pole after the ground | two bases |
| fair (landing, passing a base, or ruled) | ground before | two bases (also into foul stands or a dugout: never foul) |
| fair | no ground | home-run boundary: home run; general: two bases |
| any | the legacy distance (a field without zones), a zone type not known | as a general zone |

A possession of the batted ball against the exit: before it (by more than
`catchGroundToleranceSeconds`) the ball was fielded and the exit is dropped (this client's flight went
on until the possession arrived; a fly caught at the fence stays a catch); within the tolerance
before it up to `decisionDelaySeconds` after it (a catch reaching over the fence, in the stands) the
order cannot be told and the catch stands the same way (default `OutOfPlay`; after a fair ball was
ruled the possession is a ball fielded in play and the exit is dropped); later, the ball was dead
first. Gloves have no physical collider, so a fielder touches the ball only by an accepted
possession: there is no unrecorded deflection to miss. No exit takes a runner away from the engine.
While an exit waits for its ruling no runner is ruled.

**Award** (`PlayRules.JudgeOutOfPlayAward`, arg 4 = home run, 2 = two bases). A home run or two bases
is first `JudgeFairBall` at the hit time (unless the engine ruled it already: then the batter-runner,
the plate appearance and its end are not made again), then one award at the exit time that, in one
`PlayRules.Apply`: awards every runner of the batted ball (the batter-runner included) `bases` from
the base they started it from (the bases at the pitch: batter to 2B / home, 1B to 3B / home, 2B and
3B home), lead runner first so every run counts in order; adds the offense's hit; supersedes pending
rulings; closes the batted ball (`BattedBall` 0, so it is never applied twice); and returns
`ResultEndsLive`, so the controller commits at once with `PlayRules.EndCause`: `DeadHomeRun` (new
cause 8) or `DeadOutOfPlay`. Touching the bases is not waited for. A runner ruled at a later time than
the exit, or already past the award, is left as they are (never moved back, a run never taken away;
the engine logs the default `RunnerConflict`); the others get their bases. A walk-off decides the game after all of the award's runs (`CountRun` per run); at the
commit a `DeadHomeRun` play is not flagged `AttentionGameEndReview` for a lead of more than one run
(every run of a ball out of the park counts). The hit of a home run or two-base award is counted by
the same rule as every other hit ([H / E / BB](umpire-console.md#h--e--bb)).

The ball is never stopped, frozen or moved by any of this: the dead ball is the game's, and its
flight, bounces, trail and sounds go on. A new pitch starts a new tracker; the previous ball's
samples never enter it.

**Owner change.** The award ends the live period in the same call, so no second Owner can apply it
again; before that, the new Owner keeps its own flight observations (start, ground), tracks a ball
still in batted flight from its next sample, and the fair ball it finds in the PlayState is not
ruled again. An exit it first sees inside a zone is ruled by that zone's kind (the general
boundary when zones overlap; [default rulings](#default-rulings)).

### Runners

Touching a base never awards it; per runner the engine takes the earliest of: an undecided tag,
the force play, the touch of the next base — strictly in server time across runners, applying each
before deciding the next.

**Contact timelines.** A player's contact with a base at a past time (`TouchAt`: touching, not
touching or **unknown**) comes from the player's own Enter / Exit events of the play and the play's
contact snapshot (the bits the engine read at its first pass of the play), never from the current
bits alone. Before the first event the state is what it implies (an exit: touching); a player with no
event at a base kept the snapshot's contact; after the last known point the current bits must agree
with it. The snapshot holds only the bits received by its time, so an event up to
`decisionDelaySeconds` before it (detected in the same frame, or still on its way) agrees with it
either way. Unknown: the events disagree with the snapshot, or the current bits with the last point (an
event still on the way, an inbox holding it back), no collector (-1), no snapshot, a time before the
play's stream (start − `PlayRules.TimeSkew`), or a log that lost events — a new Owner mid-play (then a
player's timeline counts only when the log has every sequence the receiver settled for them,
`GetWatermark`) or the log overflowing without a baseline. A base event that leaves the full log
(oldest handed-back first) leaves its player's state at its time as a **baseline**, from which the
later events continue; before a baseline the contact is unknown. The log stays 48 events.

**Force.** `ForcedAt(slot, time)` is `RunnerRules.IsForced` with outs made after `time` not yet
counted (a following runner's out removes the force only from then on). Whether a runner is forced is
asked at the time of each candidate, never now: forceable when the batted ball started, the force
made at its time only if no out behind removed it before (`ForcedAt(slot, forceTime)`), the arrival
a force safe only if still forced then. A force made at T2 therefore stays a force when the out
behind comes at T3. The force is made at the earliest time a fielder of the defense holds the ball
(an accepted possession, until the next state that is not the same possession, from the ball
history) while touching the force base (the fielder's timeline): standing on the base and then
catching, or holding and then stepping on, both count; leaving the base or losing the ball ends it.
A throw held back before its receiver is caught at the flight's own time, not when the receiver's
client showed it ([fielding](fielding-system.md#catches-during-network-catch-up)), so the hold starts
on the release's time line; the fielder's base contact stays the fielder's own time.
The fielders are those of `PlayRules.IsDefensiveFielder` (the play's roster roles; in practice anyone
but the batter and the runners, whose contacts the engine also reads: every collector's player is
loaded in practice). When the fielder's contact or the start of the hold (the oldest entry of a full history) is not
known, the force lies somewhere in [lo, hi] (hi unbounded without a known touch). Ruling:

| Facts | Ruling |
|---|---|
| runner's touch first (≤ lo), or the same time | awards the base (no second advance), ruled at the touch's time but only once the play at the base comes: the hold on it after the touch, `JudgeForceSafe` (SAFE is called then, and the base lights then); without such a play `JudgeForceAdvance` (the same award, no call), `forceSafeWaitSeconds` (5) after the touch while a defensive fielder holds the ball (`DefenseHoldsBall`: the newest possession history entry is a defensive fielder's, or a throw in flight from one: a throw is no loose ball, its catch on the base is a play), with the ball not held by the defense (still in play, loose) at once after the touch |
| force known at f, runner's touch ≥ f + `contestedMarginSeconds` (0.05), runner known off the base at f | `JudgeForceOut` at f |
| within the margin (either side of f) | safe: `JudgeForceSafe` at the runner's touch (default `ForceContested`) |
| force time not bounded (the fielder's contact not known), or the runner's touch inside [lo, hi] or within the margin after hi | safe at the runner's touch when one is recorded (`JudgeForceSafe`); with no arrival recorded `JudgeForceOut` at lo (default `TouchUnknown`) |
| the runner's contact with the base at f unknown, or the runner touching it at f before a recorded arrival | safe: `JudgeForceSafe` at f (defaults `TouchUnknown`, `ForceContested`) |

Home: the runner's touch of home, the catcher on home. A force whose events arrive after a later
ruling already removed it (the out behind ruled first) is refused by `PlayRules` as a contradiction:
the state is never rewound and the runner gets no advance from it. The ruling is dropped and logged
(`umpire.dropped`, note `RulingRefused`: the runner's player, the refused ruling's code, its time and
the reason `Contradiction`), and the engine rules nothing more for that runner in the play (a local
list of at most `MaxRefused` 8 players), so it is not decided and sent again. Nothing is flagged at
the commit; the umpire can still rule the runner by hand. A refused ruling seen on a device or in
the simulation is a defect to fix at its cause, not a state to handle.

<a id="tag-time"></a>

**Tag.** A tag accepted by the receiver (hold verified) is judged as the fielder saw it, but never
before the fielder had the ball (issue #55, agreed 2026-12-22):

    judged time = the later of (tag time − display delay) and (start of the fielder's hold)

- *Display delay*: how late the fielder's client showed the runner (`realtimeSinceStartup −
  SimulationTime(runner)`, sent with the tag, at most `maxTagCorrectionSeconds` 0.5).
- *Start of the hold*: the first possession of that fielder in the ball's history without anyone
  else in between; a change of hand or a republish continues it.
- The tag's own time is kept when the delay was not measured, when the hold is not in the history
  and for an AI fielder, whose tag already reads the runner ahead by the delay
  ([AI fielders](ai-fielders.md#tags)).

Between 2026-12-12 (issue #32) and this change a tag was judged at its own time. A fielder waiting on
the base then met the runner's avatar only after the runner's real touch, so such a tag was never an
out however early the ball was there (it needed about 2 m of lead at full speed). The plain correction
had been turned off because a runner could be out by a ball caught after their touch; the hold's start
rules that out. What stays: with the ball there first, the tag may reach the runner's screen after
their touch, and a runner who left the base less than the delay before the tag is safe.

A touch made while a player (no AI) of the defense held the ball is ruled `maxTagCorrectionSeconds`
later than others (1.0 s after the touch at most by this rule), so that a tag judged before it is in
first. A tag judged before the runner's last ruling came too late: the ruling stands (`late` in the log).

Each decided tag writes `umpire.tag` (the time judged at, the raw time, `delay_ms`, the runner's
nearest touch / leave with its signed gap to the judged time, the ruling; for a safe one also the bases
whose contact was not known, with the reason, and `afterThirdOut` for one after the third out), also kept as
`GetLastTagDelayMs`, `GetLastTagGap`, `GetLastTagRuling`, `GetTagDecisionCount` beside
`GetLastTagRawTime`, `GetLastTagCorrectedTime`, `GetLastTagCorrection`. A touch or leave closer
than `tagContestedMarginSeconds` (0.02; a force keeps 0.05) to the judged time is the runner's (safe).
At the judged time:

| Runner | Ruling |
|---|---|
| touching the awarded base, or the next base reached first | none (protected; the advance is ruled from the touch) |
| touching no base (every base known) | `JudgeTagOut` |
| a base contact at that time unknown (not protected otherwise) | none: safe (default `TouchUnknown`; never read as off the base) |
| a base contact change within `tagContestedMarginSeconds` | none: safe (default `TagContested`) |
| forced and on the start base (lost its right to it) | `JudgeTagOut` |
| on another base it does not hold | none: safe (default `RunnerConflict`) |
| batter-runner before first, standing on home plate | `JudgeTagOut` (the plate protects nothing: the batter-runner's contact with it is not read) |
| batter-runner off first within `overrunWindowSeconds` (4) of leaving it, having left it within that of reaching it (an overrun, not a lead-off from the bag), not toward second | none (safe, OBR 5.09(b)(4) exception); otherwise `JudgeTagOut`. Never reviewed: a doubtful one is corrected by hand from the event log |
| after a caught fly | see [Retouch after a caught fly](#retouch-after-a-caught-fly) |
| already out | nothing |

**Advance and runs.** The touch of the next base (`JudgeRunnerAdvance`), of home from third
(`JudgeRunScored`); a base still held by a runner ahead waits in `PlayRules`' pending list (virtual runners
on the way are pushed instead, forced or not, [umpire console](umpire-console.md#virtual-runners)); a touch
that would pass a runner ahead is ignored (no advance, never an automatic out, never sent as a
contradiction; default `Passing`, with one `umpire.passing` line: the runner, the base they hold,
the base touched, the runner ahead and their base, the time), so the umpire can rule the out by
hand. Every accepted base touch and leave is in the log with its own time (`events.accept`,
`BaseTouchEnter` / `BaseTouchExit`, `source`, `base`, `t`), so the order the bases were touched in
can be read back. A touch beyond the next base reached first advances the
runner to that base (home scores) at its time: the bases skipped count as passed. A missed base is
an appeal play (OBR 5.09(c)(2)); without one the advance stands, so the engine never looks for it
and the umpire rules an appeal out by hand from the touch history (TOUCH / LEAVE in the console's
event log). A forced runner who skips the force base is awarded it in passing (`JudgeForceAdvance`,
or the force out when the base was held first) and goes on from the same touch. Home counts as a
base ahead only from second or third: the batter-runner's contact with home plate before first means
nothing (no run), nor does the plate touched by a batter walked to first (awarded first while still
standing at it), nor a touch of the plate from first that missed both second and third. After a caught fly runner
advances follow [Retouch after a caught fly](#retouch-after-a-caught-fly).

#### Retouch after a caught fly

OBR 5.09(b)(5), 5.09(c)(1), automated. It applies to every runner who was on a base at the pitch
(`StartBase` 1-3; not the batter, who is out) once a fly or liner, fair or foul, is ruled
`JudgeCatch`. The catch takes the force away (`BattedBall` 0), so from then on only tags and
appeals put a runner out.

- **Retouch time `Tc`:** the catch's time, the one `JudgeCatch` is ruled at: the first accepted
  possession of the batted ball. Gloves have no collider, so a fielder's first touch of the ball is
  that possession.
- **Retouched:** the runner touched the start base at `Tc` (`TouchAt(start, Tc)` touching), or
  touched it again after `Tc` (an Enter after `Tc`). Only the start base is checked: bases passed on
  the way out need not be touched again in reverse order (a base missed on the way back is not
  looked for).
  - A change of the runner's contact with the start base within `contestedMarginSeconds` (0.05) of
    `Tc`: the runner's favour, on the base at `Tc` (a legal start, no retouch needed; default
    `RetouchContested`).
  - The start base's contact at `Tc` unknown (Contact timelines): on the base at `Tc` (default
    `TouchUnknown`).
- **A retouched runner** is ruled as any runner from the retouch on: the touch of the next base
  advances (home scores), a tag off a base is out. Base touches from
  before the retouch never count (a runner who left early and came back advances again from the
  start base).
- **A runner who left early** (off the start base at `Tc`, not back since) is *liable*: the touches
  of later bases are held, not ruled, and a run is not counted. It ends in one of:
  - **Retouch** (the start base touched after `Tc`): retouched from then on, as above.
  - **Appeal out** (automatic, OUT call and effect on the runner): before the retouch, a defensive
    fielder holding the ball touches the start base (the fielder's timeline and the possession
    history, as a force is made), or the runner is tagged anywhere (no base protects a liable
    runner). Ruled at the appeal's time. The runner's favour: an appeal within
    `contestedMarginSeconds` of the retouch, or with the fielder's or the runner's base contact
    not known, is no out (a tag is decided without a ruling, a hold on the base is passed over;
    defaults `TagContested`, `RetouchContested`, `TouchUnknown`).
  - **No appeal**: at the next pitch's release or the end of the live period (Time, a dead ball, the
    commit), whichever comes first, the held touches are ruled in their order and at their times
    (`JudgeRunnerAdvance` / `JudgeRunScored`): the advance stands, as an unappealed early start does
    under OBR. Before the commit the controller asks the engine to settle them, so the commit never
    sees a held runner.
- **Runs:** an appeal out is not a force: as for any other out, runs scored before it count, also
  when it is the third out (a time play); the appealed runner's own run never counted (held).
- **Codes:** `PlayRules.JudgeAppealOut` (arg = the base; out kind `ScoringRules.OutOther`, so runs
  before it count). Practice plays follow the same rules.
- **Implementation:** `UmpireEngineBehaviour.Runners` (`NextRunnerDecision`, `DecideAppeal`). A
  runner is subject while their last ruling is older than the catch and they hold base 1-3 (the
  base at the catch; `StartBase` is only set by a fair ball). A held runner keeps nothing open (no
  `AttentionUnresolvedRuling`); `MatchControllerBehaviour.EndLive` calls
  `UmpireEngineBehaviour._SettleHeldRunners` first, and the third out's `DeadThreeOuts` waits one
  pass for the same settlement. After the settlement only the retouch is still looked for (no more
  appeals).

**Third out.** `ScoringRules` decides which runs count (force / batter-runner before first: none;
otherwise runs at or before the third out's time, also when their ruling arrives later). When the
half is over and nothing is open for `thirdOutDeadBallSeconds` (2) the engine reports
`DeadThreeOuts`: the existing commit changes sides and the roster-driven glove equipment follows.

Nothing a runner does after the third out is ruled (2026-12-24, issue #70): `PlayRules.AfterThirdOut`
tells the engine what the rules would refuse as `RejectedNotAccepting` (a time later than the third
out, or another out at that very time), and `DecideRunners` leaves it out before anything is sent. An
event (a tag, a touch) is decided without a ruling; a hold on a force base belongs to no event, so the
runner is only passed over in that pass. Before, such a force was ruled and refused twelve times in
every pass until the commit (72 `NotAccepting` rulings in one play of the match of 2026-12-20), and each
one took a ruling number, a revision of the play and two log lines. What is earlier than the third out
is still ruled when it arrives later: a run or an advance is taken, and an out contradicts the third one
(dropped, `NoteRulingRefused`).

<a id="review-items-manual-rulings-and-corrections"></a>

### Manual rulings and corrections

The review mechanism is gone (2026-12-12, issue #24): the engine has no review list, no synced
field of its own, no deferral of runners to the umpire, no review rows on the console and no review
beep. What used to be a review is a [default ruling](#default-rulings) or a dropped ruling, both
only logged. A commit is flagged `AttentionUnresolvedRuling` only while a decision of the play is
still open (waiting for late events), never for a note.

The umpire's manual rulings and corrections work as before; the engine checks the state before
every ruling (a runner already out or advanced is not ruled again) and stands aside for a pitch
ruled by hand (a diagnostic line `pitch byHand`), so automatic and manual rulings never apply twice.

Removed with it: the synced `_reviewPlayId`, `_reviews`, `_reviewTimes`, `_reviewCount`,
`_reviewTotal`, `_deferred` and `_revision` (the engine keeps `BehaviourSyncMode.Manual` with no
synced field, so nothing of it is serialized), `Review` / `Defer`, `_SubmitClearReviews` /
`RequestClearReviews`, the engine's change listeners, `UmpireReviewNames`, the console's `REVIEW`
rows and `reviewColor`, and the presentation's beep. Three object references stay as unused fields
so that the variable tables of placed instances keep their object indices:
`UmpireEngineBehaviour.changeListeners`, `MatchPresentationBehaviour.umpireEngine` and
`UmpireConsoleBehaviour.engine`. The config entries `umpireReviewClip` / `umpireReviewVolume` are
no longer read.

### Owner change

The new Owner's engine starts from the synced PlayState (applied rulings, handled pitch stages,
pending rulings), the receiver's synced inbox and its own ball history (states it received). Notes
and the refused-runner list are local and start empty. It never repeats a pitch call; runner rulings are idempotent because the state
is checked first. Holds older than its history are unverifiable (a force then waits or times out
to the umpire); local tracking of a batted ball in flight restarts from the next samples. What its
own client saw of the flights (start, first ground contact) is kept, so a catch after the change is
still ruled. Its event log of the live play is marked incomplete (`_logResetPlayId`): a player's
contact timeline is used only when the inbox still shows every sequence the receiver settled for
them, otherwise contacts are unknown and the umpire decides. Its first pass takes a new contact
snapshot at that time; its rulings continue from the PlayState's watermark of the engine source.

## Umpire calls (`UmpireCallBehaviour`)

Every client turns the applied rulings of the synced PlayState log into calls (nothing else is
synced). Each call comes from that ruling's own log entry: its code, result and **outcome**
(`PlayEvents.LogOutcome`, fixed by `PlayRules.Apply` when the ruling was applied: a third strike open
after it, the plate appearance result it ended). Before, every entry was read with the current
strikeout flag, plate appearance result and balls, so rulings received together (a late joiner's
first deltas, a burst after a hitch) took the state of the last one: four balls arriving at once were
called "ball four" four times, and a third strike followed by its caught strikeout was "strike". Only the
entries that came since the last look are gone through
([what a listener reads](match-state.md#what-a-listener-reads)), oldest first, so they are called in the
order they happened: Play ball (the first live play of a match: a match serial this client has not
seen started), Play (any other new live play), Ball / Ball four, Strike / Strike three, Foul, Fair, Out (catch,
force, tag, strikeout, umpire's out), Safe (force / tag safe), Hit by pitch, Walk, Time (a commit by
Time). OUT and SAFE are called for plays only: a tag (on or off a base), or a fielder holding the
ball on a base the runner is or was forced to. A runner nobody tried to put out (defensive
indifference, a fielder's choice elsewhere, a clean hit) is still ruled safe, without a call
(`JudgeForceAdvance`, `JudgeRunnerAdvance`, `JudgeRunScored`): it is self-evident, and a SAFE for
every runner of every play is noise (decided 2026-12-08). Once per event id (last 48); a ruling older than `maxCallAgeSeconds` (3) when it arrives (its
age counts from when it was ruled: `PlayEvents.StampRuled` stamps the log entries a ruling adds with
the ruling's server time, so a foul or fair decided seconds after the contact is still called), and
everything before a client's first look (late joiners), is not called. Calls play in order,
`callSpacingSeconds` (0.7) apart, 4 queued at most (outs / safes / strike three first). A tag
contact's effect is not a call. Clips and per-call volumes come from the [common config](config-system.md); one 3D
AudioSource (`callPosition` moves it); `callText` shows the call. Without clips everything still
works (text only).

### Call effects

Every OUT and SAFE is also shown over the player it was about, so everyone sees whom it was for.
**Whom:** each log entry carries `PlayEvents.LogPlayer` (stride 9), fixed by `PlayRules.Apply` before
the ruling changes the play (`RulingPlayer`): the runner's playerId, or the batter's for runner id 0
(pitches, the batter's catch, the batter's out); a stashed ruling applied later takes its runner's; an award (home run, two bases) takes the batter who
hit the ball (`LastHitter`), because the FAIR before it already ended the plate appearance.
Reading the batter later would name the next batter, since a strikeout starts the next plate
appearance in the same ruling. 0 (none, a virtual runner) shows nothing, as does an id that is no
player in the instance.

**Which:** `UmpireCallBehaviour.EffectFor`: OUT for every OUT call (catch, force, tag, the caught third
strike, the umpire's out) and for strike three when the strikeout itself ended the plate appearance;
SAFE for force / tag safe. Practice plays included (as far as they are ruled automatically). The
effect starts as soon as the ruling is read, under the same once-per-event and `maxCallAgeSeconds`
rules as the calls, but not through their queue (never held back or dropped by it).

**Barrier switch.** A player who turned the **OUT / SAFE barrier** off ([fielding player
settings](fielding-system.md#player-settings)) sees only the text: `Show` plays the slot's text
system and not the barrier, shards, sparks or motes. The switch is read at each `Show` from the
active object named `VVBCFieldingSettings` (`barrierShown`; none found = shown), since `Match/`
cannot see the settings' folder. The call voice is not affected.

**Look** (`UmpireCallEffectBehaviour`, `MatchManager/UmpireCallEffect`, local only, no sync):

| Part | Where | What |
|---|---|---|
| Text | 2.3 m above the feet, billboard | `OUT` / `SAFE` (`Textures/UmpireCallOut/Safe.png`: grey luminance, mapped to the colour by `VVBC/Call Text`: dark → deep tint, mid → tint, bright → white). Pops from 0 to 1.3× and back to 1× in the first 0.15 s, hops up and settles, holds, fades (2 s) |
| SAFE barrier | centre 1 m above the feet, radius 1.5 m (into the ground) | green icosphere (`VVBC/Barrier`: translucent, both faces, emissive rim and triangle edges): swells in, pulses, fades (1.4 s); green motes rise from its surface |
| OUT barrier | same | red icosphere shown for 0.2 s, then 60 triangle shards thrown outward, tumbling and falling (world space, up to 1.6 s), with red sparks |

All of it is Particle Systems (`Tools > VVBC > Umpire > Build Call Effect Prefab` writes the meshes,
materials and prefab and nests it in `MatchManager.prefab`; **Place Call Effect In Open Scene** wires a
scene's `UmpireCall` that keeps its own Udon variables). Four slots: a player still shown keeps
their slot (a SAFE then an OUT replaces it), else a free one, else the oldest. While a slot is in
use one delayed-frame loop (`_Follow`) moves it to its player's feet; it stops when no slot is in
use, and a slot whose player left ends at once. Colours, heights, sizes and times come from the
[common config](config-system.md) (`umpireEffect*`), applied once at the first effect through a
MaterialPropertyBlock (`_Color`, `_Emission`), the anchors' position / scale and the systems'
lifetime / start delay multipliers.

### Audio material (development project)

`Assets/VVBCPrivate/Development/Sounds/UmpireCalls` (private submodule, not in the package):

| File | Call | Length / format |
|---|---|---|
| `Sports Human Voice Male Young Man Baseball Umpire Ball 04.wav` | Ball (also Ball four) | 0.71 s |
| `… Strike 02.wav` | Strike (also Strike three) | 1.41 s |
| `… Foul Ball 02.wav` | Foul | 1.11 s |
| `… You're Out 01.wav` | Out | 1.38 s |
| `… Safe 03.wav` | Safe | 1.34 s |
| `… Time 02.wav` | Time | 0.78 s |
| `UmpirePlayCall.ogg` | Play | 0.29 s (Ogg, 44.1 kHz stereo, 3D) |

The WAV files are 48 kHz stereo, imported 3D with normalize (one variation per call). Assigned in
`Match.unity` on the `MatchManager/UmpireCall` instance (scene overrides); the package prefab has
none, so in a consumer project these references are simply empty.

No Fair, Strike three, Walk or Hit by pitch recording exists; those calls are text only (or
fall back as listed). Import: 3D, normalize, default load type, `Preload Audio Data` on
([crowd audio](crowd-audio.md#import-settings-2026-12-29)). The files carry no license
information; they are referenced only from the development sample scene and are **not** packaged.

## Scoreboard and displays

All read the controller's query API (effective state while live, committed while dead) on
`_OnMatchChanged`, redrawing only when what they show changed; late joiners rebuild from the synced
state; corrections redraw. No Render Texture or camera is needed (world-space Canvas).

- `InningScoreboard.prefab`: the back-screen inning score (below).
- `CountDisplay.prefab`: B 3, S 2, O 2 lamps; an open third strike or the third out before the
  dead ball lights the whole row.
- `BaseRunnerDisplay.prefab`: 1B / 2B / 3B diamonds lit by awarded runners only.
- `PitchSpeedDisplay.prefab` (not a match display: `Gameplay/Ball/PitchSpeedDisplayBehaviour`,
  local, Sync None): the speed of the main field's last hand pitch, `148 km/h` (release speed,
  rounded to a whole km/h), shown 1 s after the pitch is launched on this client and kept until the
  next one replaces it (empty before the first). It registers on its `ball` (the main
  HomePlateSet's shared Ball) as a presentation listener and takes `_OnBallPitchReleased` only for a
  pitch whose pitcher is a player (`releasedPitchPitcher` between 1 and `PitchLineage.MachineBase`):
  batting pitcher and knock flights never show. The Ballpark places one on each screen, at the right
  end of the strip with the stadium's name under the inning scoreboard.
- `BattingOrder.prefab`: one team's order and its pitcher ([below](#batting-order)).
- H is counted by `PlayRules` ([H / E / BB](umpire-console.md#h--e--bb)); E is never inferred, the
  umpire enters it (console ±, or a correction). The displays show the MatchState.

### The Ballpark's screens

Decided 2026-12-25. BackScreenCanvas (centre field) is a band: the away order on the left wing, the
home order on the right wing, and between them the inning scoreboard, the count as three rows
B / S / O with the runners below it at its right end, and a strip with the stadium's name and the
pitch speed under it. BacknetScreenCanvas (behind home plate) has the same middle part.

The look is flat: surfaces of one colour each and space, no outline around an element and no grid
lines. The surfaces are not drawn by the displays: in centre field they are the picture
`TX_Scoreboard` of the stadium, behind home plate plain Images under `BacknetScreenCanvas/Surfaces`.
The displays keep their objects and get their look from their Inspector values in the scene:
background, row and line colours are transparent, the current inning and the lit rows are filled
cells. The names on both screens come from one source, the synced team names.

### Inning scoreboard

`InningScoreboard.prefab` (`Match/InningScoreboardBehaviour.cs`) is a display only: no match data
of its own, no sync, no rules. Its root is a RectTransform **without a Canvas**; it is placed and
scaled inside a parent world-space Canvas (a future `BackScreenCanvas.prefab`; the sample
`Match.unity` has a minimal `BackScreenCanvas` object for it). Set `match` on the scene instance.

**Source and events.** On `_OnMatchChanged` (registered with `AddChangeListener`, and once at
`Start`) it reads `IsMatchReady`, `CopyEffectiveState` (the committed MatchState, with the live
play's Delta while live: runs, hits and errors entered during a live play show at once) and
`GetInningsToShow`. Never per frame, never from a PlayState field. While the controller is not
ready (no state yet, an Owner recovering) and before the match starts, no score is shown: blank
cells and totals, header 1..9, no offense or current-inning highlight. A late joiner, a recovered
Owner and a manual correction are drawn from the state at that event like any other.

**Totals.** R, H, E and B. B counts the walks **and** hit batters a team received (decided
2026-12-25); no hit batter is called yet, so it is `MatchRules.Walks` alone for now. Whoever adds the
hit by pitch adds its count to this column (`Draw`), not to the BB of the console.

**Cells.** Away is the upper row, Home the lower (RosterRules); top = Away bats. A half-inning is
shown when `MatchRules.InningReached` (the current half included: its runs so far, 0 included);
one not reached is blank, so a played scoreless inning (0) and one not reached (blank) differ.
`X` is the Home half that was not needed: the game ended (`PhaseEnded`) in the **top** half with
`ResultHomeWin` and Home ahead, which is how `GameFlowRules.EndHalf` ends a game whose Home team
leads after the top of the last inning. A Home win after batting (walk-off) shows its runs; an
umpire's end in the top with Away ahead or tied leaves the bottom blank. R is the sum of the
inning runs (`MatchRules.TeamRuns`), H / E / B the MatchState values. Scores are 0..99 by design.

**Columns.** 12 inning columns are prepared in the prefab; `ColumnsFor(GetInningsToShow)` (9..12)
are active and share the inning area equally (`1062 / n`: 118, 106.2, 96.55, 88.5). Only the
column containers, the lines between them and the current-inning marks move when the count
changes. Past 12 innings the board keeps 12 columns and shows the last 12 (header numbers follow,
R still counts every inning); `GetOverflowInning` names the inning and one warning
(`[VVBC Scoreboard] inning N needs more than 12 columns …`) is logged when it starts. MatchState
keeps 30 innings regardless; nothing in the engine changes.

**Layout** (design units, top-left origin; all Inspector values): board 1904 × 320; margins 24 / 16;
team 24 + 360; innings 384 + 1062; separator 1446 + 18; R / H / E / B 1464 + 4 × 104; header 16 + 64,
Away 80 + 112, Home 192 + 112. Lines: header / rows, Away / Home, team / innings and innings /
totals at 3, between innings (and between the totals) at 1, all one `lineColor` on untextured
`Image`s. Offense bar 6 × 88 at the left of the team column; current-inning underline 4. Names are
centred in the team column, or start at its left with `namesLeft` (the offense bar then stands at the
board's edge: `OffenseBarX`). The Ballpark uses its own values (1936 × 320, no side margin, team 400,
innings 1080, names at the left, bar 16 × 112).

**Typography.** Barlow Semi Condensed Bold, one static TMP SDF Font Asset (ASCII 32..126, 90 pt
sampling, padding 9, 1024² Alpha8 atlas, not readable) and its one shared material for every text;
colours are vertex colours, never extra materials. Kerning off, no auto-size, no wrapping, no
ellipsis. Scores, totals and `X` are 66 everywhere: the widest two-digit score of this font is
"44" (1.0878 em, proportional digits), 71.8 units at 66, inside the 72.5 units of a 12-column cell
less 2 × 8 padding; 67 would not fit. Inning headers 47, totals headers 46. Team names: both
use one size, the largest (≤ 64, step 1, ≥ 24) at which the wider name fits 360 − 2 × 24 units,
measured with `glyphAdvances` (the font's advances per unit size, measured in the Editor; Udon
cannot measure TMP text). Numbers and headers are vertically centred on their glyphs
(`Midline`), names on the line (`Center`).

**Colours** (Inspector): background `#0A131B`, text `#F4F8FA`, headers `#AFC1CD`, R values
`#FFD36E`, offense name and bar `#FFD36E`, current inning text `#6DD9F5`, background `#254E60`,
underline `#54C8E7`, lines `#364F5E`. The offense changes only the name colour and the bar, never a
row background; the current inning only its header (text, background, underline), never a cell.

**Cost.** Each cell keeps the value it shows (`int`, blank and `X` included); a text, colour,
active state or RectTransform is written only when it changes. One cross-Behaviour copy per event.
No Update, no LayoutGroup, no GraphicRaycaster, every `raycastTarget` off, no runtime objects.
`ApplyLayout` (every rectangle, size and colour from the Inspector values) runs once at `Start`.

**Editor** (`Editor/InningScoreboardInspector.cs`, in the VVBC T# Inspector below the variables):
*Apply Layout* applies the Font Asset and `ApplyLayout`, and runs by itself when a variable is
edited; *Measure Font* stores `glyphAdvances` from the Font Asset; a report shows the two-digit
fit, the largest fitting score size, the shared name size and characters missing from the font.
*Preview* draws a sample state (phase, regulation, inning, half, result, runs per inning, H / E / B;
presets Regulation, 12 Innings, X Ending) with the runtime's own `Draw`, run as C# on a hidden
temporary instance; its settings live in the Editor session only and never touch a match.
*Clear Preview* reverts the preview's overrides on a prefab instance and draws the not-ready board.

**Tests** (`InningScoreboardBehaviour.Tests.cs`): areas add up to 1904 × 320; only the inning
columns change width (9..12) and the totals stay; the B column shows each team's own walks; names at
the left and the offense bar at the edge; two digits fit the narrowest column and 66 is the
largest that does; both names share the size the wider drawn name fits (width, not length);
texts for scores, blank and X; not ready and not started show nothing; top / bottom of the first
(offense, current column, 0 vs blank); a live play's forced run, hit and error through
`PlayRules.Compose`; unchanged cells are not written again; extra innings 10..12 through
`GameFlowRules.EndHalf`; past 12 (12 columns, last 12, diagnostic); X only when Home did not need
to bat (walk-off, Away win, umpire's end); late join, recovery (not ready then ready) and a
correction back to nine innings. Breaking the X rule, the not-reached rule or the unchanged-cell
check turned them red. ClientSim (`Match.unity`, one client): not started (blank), Start match (top
1, Away highlighted, zeros), a correction to the bottom half (Home highlighted, runs and H), a
correction to the 11th (11 columns of 96.55, highlight moved), End match (no highlight); the
background colour never changed. Not covered: several clients, a real Owner change.

### Batting order

`BattingOrder.prefab` (`Match/BattingOrderBehaviour.cs`) shows one team: the title, the nine order
rows (number, name, position) and below them the pitcher's row. Display only, no sync. It reads the
roster (`_OnRosterChanged`) and the match (`AddDeferredChangeListener`); place one instance per team
and set `team`, `match`, `roster` and `teamNames`.

- **Title**: the board's own `teamName`, then the synced team name (`teamNames`,
  `MatchTeamMetadataBehaviour`), then AWAY / HOME (`DisplayTeamName`).
- **Lit batter row**: `ActiveBatter`, see [batter box](batter-box-match.md).
- **Pitcher's row** (decided 2026-12-25): always there, with and without a DH, so that the P can be
  read while a DH bats. Label P, the name and the pitches thrown in this match
  (`GetPitchCount`; blank without a P or a match). Without a DH the P is also in one of the nine
  rows. It is lit while the team is in the field (`PitcherInField`), so at every moment one team's
  batter and the other team's pitcher are lit.
- Colours: the lit row's surface or bar (`batterColor`, `pitcherColor`) and its texts
  (`batterTextColor`, `pitcherTextColor`) are separate values, so that a scene can fill the row and
  darken the texts on it.

## Inspector and prefabs

- `MatchManager.prefab`: `UmpireEngineBehaviour` on the root (match, receiver, ball query, field),
  `UmpireCall` child (UmpireCallBehaviour, 3D AudioSource; clips come from the common config).
- `HomePlate.prefab`: `UmpirePitchReporter` child (crossing and strike zone set in the prefab; the
  ball defaults to the one the crossing observes; **match must be set on the scene instance**, a
  prefab cannot reference the scene's MatchManager). The sample `Match.unity` has no pitching lane,
  so it holds no HomePlate; a world with one sets it there.
- Sample `Match.unity`: a `FieldGeometry` object (FairFoulFieldGeometryBehaviour with the bases),
  the engine's field reference, the three display prefabs, and
  the `VVBCConfigRoot` (package default config).

## Network load

| What | When | Size |
|---|---|---|
| Batter's pitch result | one collector event per manual pitch (resent until settled) | the collector ring: records grew 10 → 11 ints (+64 B) |
| Receiver inbox | per batch / ACK, as before | +24 ints (InboxArg) |
| Engine | nothing (no synced field since the review list was removed, issue #24) | — |
| PlayState | per ruling, as before | 3 ints formerly reserved (PhysPitcher/Number/Stage); +12 ints for the log outcome (`LogStride` 8, 262 ints) |
| Play history | per commit, as before | +48 ints (408) |
| Calls, displays | nothing | — |

Nothing is sent per frame. The engine's work is counted (`GetPassCount`, `GetRulingCount`,
`GetRulingRefusedCount`, `GetNoteTotal`, `GetAckCount`, `GetEarlyAckCount`,
`GetLogOverflowCount`, `GetRerunCount`, `GetIncompleteDispatchCount`). Real
sizes must be read on VRChat clients.

CPU: a pass whose sends notify (any ruling, mark or ACK) is followed by one more pass, coalesced (at
most three in a row); a pass that sends nothing is not repeated. The flight records are a few field
writes per release, batted flight and bounce on every client. The touch timeline scans the 48-event
log per query as before; masks are read for up to 32 players per pass (both teams' roster snapshot
and the runners, was the runners and the defense). A bounced pitch keeps one plane test per physics
step on the batter's client until it passes the plate, is hit or the pitch ends (at most
`bouncePlateTimeoutSeconds`). No new synced data apart from the log outcome.

## Not implemented (umpire's)

Hit by pitch detection, local ground rules beyond the zones (a ball lodged in the fence, a fair fly
over a general boundary: two bases by default), appeal plays other than retouch after a caught fly, infield fly, interference / obstruction,
balks, batting out of order, runner passing (detected, not ruled), first-base overrun intent,
batting-pitcher pitches in a game (no lineage; not counted), rewinding a ruling that a late older
event contradicts (the umpire corrects it).

## Validation

Tsukimi tests (default path):

- `UmpireEngineBehaviour.OutOfPlay.Tests.cs` (16): the swept box and pole geometry (thin box crossed in
  one step, rotated box, pole below the fence top), the outcome table, fouls into the left / right
  foul stands (two strikes: no strike), home runs (bases empty: 1 run, 1 hit, bases clear; grand
  slam: 4), the pole above / below the fence, two bases after a bounce over the fence (1B, 2B: 1 run,
  2B and 3B) and a fair ball into the dugout after `JudgeFairBall` (one batter-runner, one plate
  appearance, one hit), a fair ball into the foul stands (not foul), a grounder into the dugout before
  the base (foul), defaults (fair fly over a general zone, catch over the fence, flight not seen),
  catch before the exit, overlapping zones in either order and at the same point, one exit ruled
  once, throws and an older pitch's flight, a new Owner (award once; first seen inside: that zone's kind), a
  walk-off home run (every run, no game-end review) and awards that cannot place a runner.
- `UmpireEngineBehaviour.TagTime.Tests.cs` (9): the ball caught before / after the runner's touch, the
  tag's margin, a change of hand and another fielder's hold, tags that keep their own time (no delay, no
  hold, AI), a run waiting for the tag of the player holding the ball, a tag after the ruling, the
  reason of an unknown contact, the server-time wrap and a negative time.
- `UmpireEngineBehaviour.Tests.cs` (31): calls from the batter's result (inside / outside, swing /
  no swing, bounced), a pitch never called twice (resend, new Owner), walk, caught strikeout,
  uncaught third strike and the batter-runner safe at first, unknown / unordered third strikes,
  missing / unconfirmed results, a pitch ruled by hand, infield fair / foul by settling and passing
  first, landing past the bases (line included), first touch, catches before / after the ground and
  too close to order, foul tip for strike three, foul with two strikes, undecidable batted balls,
  force at first (on the base then the catch; runner first; tie; contested), double play, force at
  home, bases-loaded force safe with the run, a force removed by an out behind, steal / tags on and
  off the base, out-of-order arrival, contested tag, a runner already
  out, advances and runs, a skipped base advancing (also the force base in passing), the batter-runner's
  plate (touched again: nothing; tagged on it: out), the plate touched by a batter walked to first
  or from first past second and third (no run), an overrun of first (safe or out), force third out with a run before it, tag third out after a
  run, the three-out dead ball, a refused ruling dropped and logged, runners waiting for
  fair / foul. Reverting three of the rules (force timing, tag correction, catch / ground order)
  turned their tests red.
- `MatchEventReceiverBehaviour.Tests.cs` (+1: pitch results from the batter only),
  `MatchControllerBehaviour.Rules.Tests.cs` (+1: physical pitch marks, validation, the three-out dead
  ball), `SwingRules.Tests.cs` (3), `UmpireCallBehaviour.Tests.cs` (2),
  `InningScoreboardBehaviour.Tests.cs` (14, see [Inning scoreboard](#inning-scoreboard)), `CountDisplayBehaviour.Tests.cs` (1),
  `BaseRunnerDisplayBehaviour.Tests.cs` (1), `BallBehaviour.PossessionHistory.Tests.cs` (+1).
- Regression: the Match folder (317 with the new tests) and the Ball folder (1565) pass.

Found and fixed while integrating: Behaviours sharing the MatchManager object registered
`GetComponent(typeof(UdonBehaviour))` — the first UdonBehaviour of the object, the controller — as
their listener, so neither the receiver's `_OnMatchChanged` (its re-scan after a new play / Owner
change) nor the engine's ran. Both now register `(UdonBehaviour)(Component)this`.

ClientSim, one client, `Match.unity` (2026-11-28): registered as Away 2B / first batter, started
the match and live play: the engine ran its passes on the Owner and is the receiver's consumer, the
receiver re-scanned on the new play; development rulings Ball and Strike were called (Play, Ball,
Strike, text on every call), the count lamps showed B1 S1, the scoreboard showed inning 1 with Away
highlighted as offense; an intentional walk was called (Ball four) and lit 1B; the umpire's Time was
called and committed with the runner on 1B and no attention. The scene was unchanged after play.
Manual pitches, batted balls, catches, tags and several clients were **not** run in ClientSim (no
pitching lane in the sample scene; ClientSim remote players run no client).

Not covered by `test`: the reporter (root program; `GetPlayerObjects`, Bat Motion on a real client),
`Networking.SimulationTime`, the ball's real collisions and flights, AudioSource / UI rendering,
network events, Owner changes between clients.

### Review fixes (2026-11-28)

Six review findings were checked against the code and all held; each now has a regression test
(the engine rules were each reverted and their tests turned red; the others are marked):

| Finding | Test file | Reverting the fix turns red |
|---|---|---|
| P0 re-entry of a pass from its own sends | `UmpireEngineBehaviour.Dispatch.Tests.cs` (6, through `Run` / `Dispatch` with a stand-in controller and receiver that notify synchronously) | the engine's own call reviewed as "pitch ruled by hand", reviews in a double play, a foul's dead ball sent twice |
| P1 an unseen ground contact read as none | `UmpireEngineBehaviour.Facts.Tests.cs` | a fly out and a caught strikeout without the flight seen |
| P1 bounced pitches ended the swing check | `PitchCrossingBehaviour.Tests.cs` (+3), engine bounce calls | not reverted (the watch and its notice are asserted directly) |
| P1 past contacts from the current bits | `UmpireEngineBehaviour.Facts.Tests.cs` | a tag out on a runner whose Enter was still on the way; a force out on a fielder whose contact was unknown |
| P1 forces read at the time of the pass | `UmpireEngineBehaviour.Facts.Tests.cs` | a runner advanced past a force made before the out behind |
| P2 calls from the current state | `UmpireCallBehaviour.Tests.cs` (+3: four balls, three strikes and the out, a foul, received together) | not reverted (the old signature is gone; the cases state what the old reading called) |
| P2 a swing by speed alone | `SwingRules.Tests.cs` (4), engine swing-unknown case | not reverted |

Also fixed while there: a refused runner ruling could be sent again up to 12 times in one pass (the
runner is now deferred); the tracker dropped a new pitch's batted-ball data when the engine noticed
the pitch after its ground contact. Test runs (default path, 2026-11-28): Match folder 370 (all,
Roster, collector, receiver, displays and calls included), the PitchCrossing program's run of the
Ball folder 937, Bat 76; Unity C# compile clean (warnings unchanged). Not run in ClientSim or on
devices: everything in the checklist below, the new items included.

### Real-device / ClientSim checklist (not yet run)

1. Pitcher (defense P), catcher, batter, fielders, umpire on separate clients; start live.
2. Ten manual pitches: balls and called strikes follow the zone; the count and the calls match on
   every client; a check swing is no swing; a full swing at a pitch outside is a strike.
3. Four balls walk; strikeout looking and swinging (caught); a dropped third strike with first empty
   lets the batter run (force at first, or safe).
4. Ground ball fair to short, thrown to first: out / safe by who is first; foul grounder down the line.
5. Fly ball caught (out), foul fly caught (out, live), ball caught on the bounce (no out).
6. Runner on first, ground ball: force at second, double play; runner stealing tagged / safe.
7. Runner scores before / after a third out (force and tag).
8. Three outs: the dead ball comes by itself, sides change, gloves switch.
9. MatchManager Owner leaves mid-play: no pitch is called twice; the new Owner rules on from the synced state.
10. No `umpire.dropped` line in a normal game; a correction on the Umpire page; the scoreboard follows.
11. Late joiner: scoreboard, count, bases right; no past calls played.
12. Sizes and counts: collector, receiver, engine sends; nothing per frame.
13. Rulings neither doubled nor stalled: a walk, a double play and a foul each give their rulings and
    calls once; `GetRerunCount` grows, `GetIncompleteDispatchCount` stays 0 unless the roster lock is
    lost mid-play (then the rulings follow when it is back).
14. A pitch in the dirt: no swing → ball; a full swing after the bounce at the plate → swinging strike;
    a check swing → ball; a bounced pitch hit → batted ball; a pitch dying before the plate → ball.
15. A batted ball caught on one bounce (no out) and a low liner caught clean (out), on an Owner that
    is a fielder and on one far from the play; a short hop to the pitcher (a `GroundUnknown` note
    expected only when the Owner's flight started late).
16. Delayed contacts: a runner standing on first then stealing; a fielder stepping on the bag just
    before the catch; with network lag added, an Enter arriving late must never give an out (safe by default).
17. Force removed: runner on first, the batter-runner out at first before the throw to second
    (tag needed) and after the force at second (double play).
18. Several calls at once: a late joiner and a client recovering from a hitch hear nothing old; a
    client that receives four balls together hears BALL ×3 and BALL FOUR in order.
19. Owner change mid-play: no ruling twice, a fly in the air still caught, contacts of the previous
    Owner's handled events ruled for the runner (safe), never as an out.
