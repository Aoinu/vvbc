# Udon pitfall hardening

Status: 2026-12-10. The items that needed no decision are implemented (see "Implemented" below);
the rest await the decisions marked "Decision" and the device session. Each open item can be
approved, changed or dropped on its own.

## Implemented (2026-12-10)

| Item | What was done | Differs from the design below |
|---|---|---|
| A1 | Local times of the contact pipeline (bat pose and speed history, ball history, contact scan, batting feedback, pitch crossing, pitch report, arm samples) are `double` from `Time.timeAsDouble` / `Time.fixedTimeAsDouble`; durations are float casts of differences. Timers with a tolerance of 10 ms or more keep `Time.time` | - |
| A3.1 | `BehaviourSyncMode.None` declared on BallAimSolver, BallPhantom, PitchCrossing, PitchSettings | - |
| A3.2 | The seven `Submit*` commands are `_Submit*` | Renamed, not deleted: the simulation scenarios use StartMatch and ForceTime, which have no console edit. Deleting them together with the unused `Request*` commands is a separate decision |
| A3.3 | Six own-class methods are private | - |
| A3.4 | 40 local entry points and the four ball listener events start with an underscore | - |
| A3.5 | `ResendState` (BattingPitcher, AutomaticKnock) is `[NetworkCallable]`, 2 per second | `OwnerNeedsState` has no owner check: a client whose view of Ownership lags would ignore a real recovery request, and a forged one only costs one rate-limited answer |
| A3.8 | `toolchain.py check` fails on a public parameterless `void` method without underscore or `[NetworkCallable]` on a synced Behaviour | Reads sources, not program assets; methods that return a value are not checked |
| A5 layer 1 | `StrikeZoneBehaviour.minBatterEyeHeight` / `maxBatterEyeHeight` (1.2 / 1.9 m) | The values are still a decision |
| B-G11 | `BallBehaviour.SnapshotSane` rejects received snapshots; one warning per ball | No test before publishing (a dropped local publish would leave the publisher showing a state nobody else has) |
| B-G12 | Validity guard in `BallBehaviour.OnCollisionEnter` and `FeedbackImpactAudioBehaviour.OnCollisionEnter` | - |
| B-G13 | `_PlateTimeout` and `_ResetDisarm` re-arm for the remainder | - |
| B-G14 (2026-12-29) | The refusal below 5 ms is removed; catch-up runs with the client's own fixed step | No coarser simulation step (see the item) |
| B-M2 | PracticeGameState retries a failed send (1 s, 5 s after three); PlayEventLogSync marks the log dirty again | A failure streak instead of send keys (the synced fields are state, so the current values are what a retry sends) |
| B-M4 | `CommandAnswer`, `EditAnswered`, `RequestRejected` return unless the caller owns the object | - |
| B-P1 | `toolchain.py check` compares the mode stored in package prefabs, sample scenes and the tracked `Assets/VirtualVenueBaseballComponents` scenes and prefabs with the declared one (a NoVariableSync source fails only when stored None, which drops its network events: FairFoulMarkers in Ballpark, fixed 2026-12-20); `Tools/VVBC/Udon/Apply Declared Sync Modes To Package Prefabs` writes it (16 UdonBehaviours in 8 prefabs) | The check is in the toolchain (reads the YAML), the command in the Editor; a mode that a scene or variant overrides on a nested prefab is not read |

## Synced fields that never arrive (2026-12-30)

A Behaviour that syncs only fixed-size fields can go over a limit that VRChat does not report:
`OnPostSerialization` says `success`, `OnDeserialization` runs on the other clients, and every synced
field there keeps its initial value. Measured by others on SDK 3.10.7 (vrc-udon agent skill 4.4.1): 26
`float` arrive and 27 do not; 15 `double` arrive, 16 or 14 plus one `int` do not; 64 `bool` arrive and
65 do not. One synced array or string on the Behaviour avoids it, even an empty one. The exact
condition is unknown, and ClientSim does not reproduce it.

- `AutomaticKnockBehaviour` had 36 such fields and no array or string. In the device logs of
  2026-12-20 the Owner sent a shown knock (shot 43) with success, and six late joiners received a hidden
  one with shot 0 (#100). `_syncCarrier` was added; the device check is pending.
- `toolchain.py check` fails on a Behaviour with more than 26 units of fixed-size synced fields (4 bytes
  each: `double` 2, `Vector3` 3, `Quaternion` 4) and no synced array or string. The next largest without
  one is `BallBehaviour`, which arrives on devices.

## Why

The negative server time bug ([server-time.md](server-time.md)) came from a documented VRChat
behaviour that ClientSim does not reproduce. On 2026-12-10 the official docs, release notes,
Canny, and the Japanese and English creator communities were surveyed for other behaviours of that
kind, and the runtime, prefabs and scenes were read against them. This document designs the
responses. Findings were read from code; none has been reproduced on a device unless stated.

Shared properties of the items:

- They do not appear in ClientSim or in T# tests as they are today (fresh client clock, 50 Hz fixed
  step, one frame rate, every send succeeds, no suspended clients, no hostile clients).
- Each design therefore names how the condition is reproduced in a test, or says that only a
  device check can cover it.

Priorities: **A** can break a match on real instances; **B** is unfair, rare or bites package
consumers; **C** is hygiene.

## A1. Local clock precision (`Time.time`, `Time.fixedTime`)

### Problem

`Time.time` and `Time.fixedTime` are floats. Their resolution is 0.49 ms after 1.1 h of client
uptime, 0.98 ms after 2.3 h, 1.95 ms after 4.6 h, 3.9 ms after 9.1 h and 7.8 ms after 18 h. The
contact pipeline stores them as absolute float timestamps and divides position differences by
their differences:

- `BatMotionBehaviour.RecordContactPose(Time.time)` → `_contactTimes[]`, `dt = time - last`,
  bat linear, angular and sweet-spot velocity (`BatMotionBehaviour.Contact.cs`).
- `BallBehaviour.RecordMotion(Time.fixedTime, …)` → `_times[]`, Hermite sampling
  (`BallBehaviour.History.cs`), `_pendingTime`, `ApplyContactResult` (`Time.time - time`).
- `BatContactBehaviour` scans both histories on the same absolute timeline (`Mathf.Lerp(start,
  end, i / 4f)`, bisection `(a + b) * 0.5f`).
- Arm speed for pitches and throws: `ManualPitchBehaviour.SampleArmAt(Time.time, …)`,
  `ThrowAimBehaviour.SampleController(Time.time)` → `FieldingMath` three-segment `Δp/Δt`.
- `UmpirePitchReporterBehaviour` swing window, `PitchCrossingBehaviour` result times,
  `BattingFeedbackBehaviour` scan and trail times.

At 90 Hz one frame is 11.1 ms, so a per-sample speed carries up to about ±9% noise after 2.3 h and
±18% after 4.6 h; ball and bat are misaligned by up to one resolution step (7 cm at 70 m/s closing
speed after 2.3 h). Past about 18 h at 144 Hz consecutive samples get equal timestamps and
`dt <= 0` resets the bat history every frame. A fresh client (and every ClientSim run) shows none
of this. Premise to confirm on a device: `Time.time` counts from client start, not world join.

### Model

The same rule as server time, for the local clock:

- **A local time is a `double`** (`Time.timeAsDouble`, `Time.fixedTimeAsDouble`; both compile in
  T#, checked with `inspect` on 2026-12-10).
- **A duration is a `float`**, computed as `(float)(later - earlier)` from two doubles. All
  interpolation parameters, Hermite terms and velocities stay float.
- Timers that tolerate 10 ms or more (`_nextGloveSearch = Time.time + 2f`, cooldowns, display
  delays, retry ticks) keep `Time.time`. They are not part of this change.

### Changes

- `BatMotionBehaviour`: `_contactTimes`, `_measuredTimes`, `contactOldestTime`,
  `contactLatestTime`, `contactPreviousTime`, `measuredOldestTime` and the `time` parameters of
  `RecordContactPose`, `RecordMeasuredSpeed`, `NextContactSampleTime`, `TrySampleContactPose`,
  `ContactUpperGripFraction`, `ContactPowerCap` become double. Inside, `dt`, `u`, `span` are float
  casts of double differences.
- `BallBehaviour`: `_times`, `oldestMotionTime`, `latestMotionTime`, `_pendingTime`,
  `_releaseTime`, `_groundAtStartTime`, `_groundExpectedTime`, the `time` parameters of
  `RecordMotion`, sampling methods, `ApplyContactResult`, `ApplyPendingContact`; the motion
  observer calls (`AcceptSample`, `NotifyContact`, `NotifyGroundContact`).
- `BatContactBehaviour`, `BattingFeedbackBehaviour`: scan bounds, `_scannedUntil`,
  `_activationTime`, candidate times as double; `Mathf.Max/Min` on times → `System.Math.Max/Min`;
  `Mathf.Lerp(start, end, f)` → `start + (end - start) * f` in double.
- `PitchCrossingBehaviour` (`resultTime`, `plateTime`), `UmpirePitchReporterBehaviour`
  (`_waitLocalTime`, window bounds), `ManualPitchBehaviour` arm samples and plate tracking,
  `ThrowAimBehaviour` controller samples, `FieldingMath` sample times.
- No synced field changes: these times never leave the client. Server-time conversions
  (`now - (Time.time - time)`) use the double difference.

Cost: a double operation is one extern like a float one, so instruction counts should stay within
noise; measure with `inspect` `cost: true` and the Performance Budget for Bat Behaviours.

Alternative considered: keep floats and rebase to a shared epoch. Rejected: Behaviours cannot share
an epoch without a cross-Behaviour read on every sample, and `timeSinceLevelLoad` only moves the
problem to long stays in one world.

### Tests

- T# tests pass times explicitly, so each timing test gains a variant with every time offset by
  20,000 s and by 100,000 s; results must equal the zero-offset run within tolerance. With floats
  these variants fail (reproduction first).
- Device: log `Time.timeAsDouble` at world join to confirm the premise.

## A2. Match host (MatchManager and Roster owner) cannot be replaced

### Problem

Nobody calls `SetOwner` on the MatchManager, its children or the RosterManager
([match-state.md](match-state.md): "Nobody calls `SetOwner` on the MatchManager or its children";
moving it with the umpire is deferred there as "a separate task"). Every command goes to
`NetworkEventTarget.Owner`, and the engine, receiver and practice state act only on the Owner. The
Owner is whoever VRChat made master. VRChat documents that a suspended device (Quest or phone
asleep) runs no Udon and answers no network event, and that the timeout kick is not always applied;
a crashed client lingers before `OnPlayerLeft`; a Behaviour that hit an exception stays halted
while its client keeps ownership. In each case PLAY, Time, edits, roster changes, automatic rulings
and practice calls stop until that player leaves. CLAIM replaces the umpire, not the client that
executes the umpire's commands.

### Ownership units

| GameObject | Synced Behaviours |
|---|---|
| `MatchManager` (root) | MatchController, UmpireEngine, MatchTeamMetadata |
| `MatchManager/PracticeState` | PracticeGameState |
| `MatchManager/EventReceiver` | MatchEventReceiver |
| `MatchManager/EventLog` | PlayEventLogSync |
| `RosterManager` | RosterManager |

`MatchManager/UmpireAuthority` (the token) is already claimable and is not part of the host. The
children act only when they own both their object and the root (`IsAuthority()`), and rulings need
the roster lock, which only the Roster Owner grants, so a takeover moves all five.

### Design: the umpire can take over hosting

- **Who.** The local player while `authority.IsLocalUmpire()`. Gated in the console only: anyone
  can CLAIM first, so stronger enforcement adds nothing.
- **Action.** A two-step console button (same confirm pattern and timeout as CLAIM), labelled
  TAKE OVER HOST. It calls `ProductionMatchOperatorAuthorityBehaviour.TakeOverHost()`, a small
  public method that holds only its loop counter and calls `Networking.SetOwner(local, hostObjects[i])`
  over a new `public GameObject[] hostObjects` (root, then children, then roster). Each `SetOwner`
  runs `OnOwnershipTransferred` on the spot, so it must not sit in a large method
  ([tsharp-performance.md](tsharp-performance.md)).
- **After the transfer** the existing owner-change recoveries run unchanged: the controller, roster
  and team names collect snapshots and republish with the same revisions (about 1.5 s of
  `RejectedNotReady`), the engine restarts from the synced play, the receiver rescans every
  collector. A silent ex-owner does not block recovery once any state candidate exists.
- **No `OnOwnershipRequest`.** [umpire-authority.md](umpire-authority.md) already decides against
  it, and a suspended owner could not answer one.
- **Hints, not gates.** The console shows "HOST SUSPENDED" when
  `Networking.GetOwner(match.gameObject).isSuspended` (read on console refresh; `OnPlayerSuspendChanged`
  on the authority Behaviour logs `session.suspend` and notifies listeners), and "HOST NOT
  ANSWERING" after two consecutive edit timeouts (`_EditTimeout` already detects one). The button
  is available without them, because a host whose engine halted still answers edits.
- **Disabled** while the local player already owns the root or `match.IsRecovering()`.
- **Old owner waking up** gets `OnOwnershipTransferred` and takes the non-owner branch; its delayed
  events all re-check `IsOwner`. Nothing takes ownership back, so there is no ping-pong.
- **What is lost:** the engine's local tracking of the play in flight (it goes to umpire review, as
  on any owner change), the edit duplicate table, and one engine source slot of the play.
- **Synced layout:** unchanged. Bandwidth: one burst of recovery answers and one republish.

Rejected alternative: the token owner always owns the MatchManager group. Every CLAIM, including
simultaneous ones, would run five recoveries and reset the engine mid-play; the heaviest sender
(10.7 KB/s peak) would follow the umpire onto whatever device they use; and it reverses the
2026-12-09 decision that keeps the token on its own object.

Decision: button always available to the umpire, or only while a hint is shown; whether CONFIRM
CLAIM should also take the host when the host is suspended.

### Tests

- T#: button gating and label rule (pure, like `AuthorityLabel`); the console's unanswered counter.
  Owner-change recovery is already covered.
- Ballpark simulation: the master stops answering during a live play, the umpire takes over, the
  same play id resumes and rulings continue (needs a way to silence one NetSim client).
- Device only: `SetOwner` against a suspended owner (does it succeed, how fast), what a resumed
  client receives, a real Quest suspend and resume.

## A3. Local entry points callable over the network

### Problem

On an UdonBehaviour whose sync mode is not None, any client can run, through
`SendCustomNetworkEvent`, every exported entry whose name does not start with an underscore. No
`[NetworkCallable]` is needed and the method cannot tell who sent it unless it reads
`NetworkCalling.CallingPlayer`. A legacy event also runs on every non-None Behaviour of the same
GameObject (the MatchManager root carries four).

Inventory of the 24 programs that are synced or undeclared (program assets, 2026-12-10):

| Kind | Count |
|---|---|
| Public parameterless methods without underscore | 376 |
| of which pure getters (harmless: a call only rewrites a return slot) | 293 |
| of which Unity events exported as `_start`, `_fixedUpdate` | 4 |
| Callable action methods | 79 (13 high, 17 medium, 49 low or none) |
| of which really sent over the network today | 9 (7 `[NetworkCallable]`, 2 legacy `ResendState`) |
| Parameter methods exported as `Name__ParamTypes` | 330 |

High examples: `MatchController.SubmitInitializeMatch`, `SubmitStartMatch`, `SubmitStartLive`,
`SubmitTime`, `SubmitForceTime`, `SubmitRecoveryReset` and `UmpireEngine.SubmitClearReviews` (sent
to All, the umpire's own client sends the authorised request, and the Owner's `CallingPlayer` check
passes); `UmpireEngine.OnBallGroundContact` (a false ground contact enters adjudication);
`UmpireAuthorityToken.Claim` and `SubmitClaim` (every client claims); `PlayerPerk.ClearPerks`;
`Glove.ReleaseBall` and `BeginCalibration` (nobody can tag or catch).

**T# detail.** T# exports a public method with parameters as `Name__SystemInt32` and the like,
which does not start with an underscore (UdonSharp's `__0_Name` does). Tsukimi's testing reference
states that sending that name runs the method "with whatever its parameters held last, in VRChat
and here". So `SubmitEdit__…`, `SubmitRuling__…`, `Stage__UnityEngineVector3` and the rest of the
330 are reachable too. Not yet confirmed on a real client.

### Design

Rule: **on a synced Behaviour, an entry that changes state is exported only if it is meant to be
received from the network, and then it checks its caller.**

1. **Declare `BehaviourSyncMode.None`** on BallAimSolver, BallPhantom, PitchCrossing and
   PitchSettings (undeclared today; two of them are serialized Continuous in prefabs). They leave
   the callable set without a rename.
2. **Delete** the seven `Submit*` methods above: no runtime code calls them (the console uses
   `SubmitEdit`); only simulation tests and two docs do. The tests move to the path the console
   uses.
3. **Make private** the six methods called only from their own class (`Ball.ConfigureBody`,
   `EndFlight`, `OnLocalHitApplied`, `CatcherLead.NextLead`, `MatchEventReceiver.ScanAll`,
   `PlayEventLogSync.FoldSince`).
4. **Underscore prefix** for the remaining local entry points (about 57): delayed self-events (29
   `nameof` sites follow a rename), typed calls from other Behaviours, and the four ball listener
   names `OnBallPresentationChanged`, `OnBallPitchReleased`, `OnBallGroundContact`,
   `OnBallBattedFlightStarted` (four string literals in `BallBehaviour.Network.cs`, renamed
   together with every listener, None-mode ones included). T# already exports and calls
   underscore methods across Behaviours (244 exist). No UI event, Editor builder or animation
   event references any of them.
5. **Network entries keep their names and check the caller.** `ResendState` on BattingPitcher and
   AutomaticKnock becomes `[NetworkCallable]` with a low rate; the three `OwnerNeedsState` handlers
   return unless the caller owns the object (with B-M4 this covers every owner-to-client event).
6. **Getters stay.** Renaming 293 of them is about 1,900 edits for no gain.
7. **Parameter methods.** Step 0 is a device check with two clients: send
   `SendCustomNetworkEvent(All, "Stage__UnityEngineVector3")` from a test world and see whether it
   runs. If it does, the durable fix is in the compiler (export non-`[NetworkCallable]` parameter
   methods under a name the network refuses); in VVBC the sensitive ones among the 330 are then
   classified and get the underscore prefix as well.
8. **Regression guard.** The toolchain check lists, for every synced program asset, exports that
   do not start with an underscore and are neither a getter nor on a short allowlist of network
   entries, and fails on a new one.

Size: about 330 edits, 12 of them strings (4 listener literals, 8 simulation test strings), plus
the profiling wrapper declarations of 42 methods. No synced layout change; compatible with running
instances except that listener names must match within one build, which they do.

Decision: whether item 7's compiler-side fix is available (it decides how much of the 330 needs
handling in VVBC).

### Tests

The T# runner already refuses a network event to an underscore name without `[NetworkCallable]`,
so each high entry gets one test asserting the refusal. The export guard covers the rest.

## A4. Fixed step differs between clients

### Problem

VRChat runs physics at each client's display refresh rate (72 to 144 Hz) and staff have said this
will not become configurable. Under load the physics rate also falls below the refresh rate.
[ball-network-prototype.md](ball-network-prototype.md) (Limits) keeps free flights on "one
fixed-step grid on every client" so that PhysX resolves each ground bounce from the same state,
and states that the grid "holds only while clients run the same fixed time step". When the bounce
takes the other PhysX branch (solver friction versus frictionless CCD), grounders came to rest
about 9 m apart. Editor and ClientSim always run at 0.02 s, so no test has mixed steps.
In the air the step size shifted a pitch by 1 to 1.5 cm at the plate and a fly by up to 0.3 m at
the fence (semi-implicit Euler); since issue #125 every step flies the same course, and the first
contact of a batted ball follows its batter ([batted ball agreement](batted-ball-agreement.md)).

### Step 0 (no design change): measure

Add `Time.fixedDeltaTime` and platform to the existing join-time diagnostic line, and run the
grounder comparison of the 2026-12-07 diagnostics with two devices at different refresh rates.
If mixed rates do not reproduce the divergence, stop here and record it in the Limits section.

### Options if it reproduces

1. **Computed ground response (recommended).** On the first `groundLayers` contact of a free
   flight, the outgoing velocity and spin are computed from the pre-contact sample (already
   available in `OnCollisionEnter`: `_velocities[last]`, the contact normal) with fixed
   restitution and friction terms, and written to the body, instead of keeping whichever result
   PhysX produced. Every client then gets the same bounce whatever branch its PhysX took, with no
   extra network traffic and no visible correction. Cost: the bounce must be retuned to today's
   solver-branch feel (fielding balance), and later bounces and rolling stay with PhysX.
2. **Bounce snapshot.** The flight's publisher sends one more snapshot after its first bounce
   (state after the bounce, 91 B), and receivers apply it through the existing catch-up. PhysX
   behaviour and tuning stay as they are. Cost: receivers that took the other branch see the ball
   jump 100 to 300 ms after the bounce (about 1 m for a hard grounder), a fielder charging the ball
   sees that jump, and the publisher must still be responsive.
3. **Accept and document.** Keep the limit; fielders and the umpire engine already reconcile on
   the next possession.

Decision: whether to run step 0 before choosing, and which option to prepare.

## A5. Avatar scale

### Problem

No code restricts avatar scaling (`SetAvatarEyeHeightMinimumByMeters`,
`SetAvatarEyeHeightMaximumByMeters`, `SetManualAvatarScalingAllowed` are never called). Players can
choose 0.2 to 5 m themselves, and avatars outside that exist.

- `StrikeZoneBehaviour` sizes the zone from `GetAvatarEyeHeightAsMeters() + eyeToHeightOffset`
  with only a `> 0` guard, and re-applies it on `OnAvatarEyeHeightChanged` during an at-bat.
- Bat, pitch and throw speeds are world-space hand speeds, which scale with avatar height
  (throw threshold 2.5 m/s, pitch gate 1 m/s, bat cap 100 m/s).
- Base touch spheres, the tag sensor and the catch capsule have fixed world sizes on scaled limbs.

### Design

Two independent layers:

1. **Play height clamp (gameplay, always on).** `StrikeZoneBehaviour.SetEyeHeight` clamps the eye
   height to `[minBatterEyeHeight, maxBatterEyeHeight]` (new serialized fields, defaults 1.2 and
   1.9 m) before applying the ratios. A batter cannot shrink or grow the zone past a normal human
   range, whatever the world allows. No synced layout change (the zone bottom and top are already
   synced).
2. **World scale limit (WorldSettings, optional).** `WorldSettingsBehaviour` gains
   `limitAvatarEyeHeight` (bool), `avatarEyeHeightMin`, `avatarEyeHeightMax`. When on, the local
   player's limits are set in `OnPlayerJoined` (local) and again in `OnAvatarChanged` and
   `OnAvatarEyeHeightChanged` (the docs say an avatar change can bypass a limit set once). This
   bounds reach and hand-speed advantages for everyone at once.

Not in this pass: normalising hand speeds by eye height. Udon cannot read the player's real height,
so the factor would itself be a guess; with layer 2 on, the remaining advantage is bounded by the
allowed range.

Decision: defaults for the clamp; whether layer 2 defaults to on in the package prefab and with
which range (a tight range forces many popular small avatars to be rescaled); whether the limit
should apply only to players on the roster during a match.

Device check: what VRChat does to an avatar already outside the range when a limit is set.

## B. Match side

### B-M1. Contact source table filled by non-participants

`ContactEvents` keeps 32 sources per play. `MatchEventReceiverBehaviour.Decide` settles a
`RejectedNotParticipant` event, and `Settle` allocates a source slot, so each spectator who steps
on a base during a live play takes one. `BaseTouchDetectorBehaviour` and
`PlayerEventCollectorBehaviour.Record` have no roster gate; `MatchControllerBehaviour.AdjIsParticipant`
exists but has no caller. After 32 sources a roster runner's touches wait as `PendingFull`.

Design: gate at the collector. In `RecordWithArg`, when a play is live and
`!match.AdjIsParticipant(localId)`, do not record (count it in `_refusedNotParticipant`); events
waiting unassigned are withdrawn with a new reason instead of being assigned. The play's roster
snapshot is immutable and synced with the play, so collector and receiver agree. The highlight
(`SetTouchMask`) stays ungated. One cross-Behaviour call per base enter or exit, placed in the
small wrapper. Second line: the receiver returns `RejectedNotParticipant` before `Settle`, so a
modified client cannot fill the table either. Practice mode keeps the 32 limit (everyone
participates, a practice play is one pitch); document it. No synced layout change.

Tests: collector and receiver T# tests (source count unchanged by a non-participant); a spectator
walking over a base in `F5_S1_OfficialMatch`.

### B-M2. Sends that are never retried

`PracticeGameStateBehaviour` and `PlayEventLogSyncBehaviour` have `OnPostSerialization` only inside
`#if VVBC_PROFILING`. A failed practice send leaves remotes without the play id, and the pitch gets
no call.

Design: PracticeGameState copies the controller's keyed retry (`_sendKey`, `_confirmedKey`,
retry after 1 s, slower after three tries, only while `IsAuthority()`), inlined because T# cannot
share helper types across folders. PlayEventLogSync, on a failed send while authority, sets
`_dirty` and schedules its own `_Flush` (no new state). No synced layout change.

Tests: T# calls `OnPostSerialization` with a failed result, as the controller's retry test does.

### B-M3. Recovery snapshots accepted from anyone

`ProvideState` (controller, roster, team names) does not look at the sender; the highest valid
revision wins. Design: read `NetworkCalling.CallingPlayer`, accept one candidate per caller per
recovery, remember the caller of the best candidate and write one `match.recovery` log line at
`FinishRecovery` (source, revisions, candidate and invalid counts); the roster drops a candidate
that violates `RosterRules` instead of repairing it. A legitimate lone newer snapshot is still
accepted. Corroboration by two sources was considered and left out: it can discard the newest
revision when only one honest client received it.

### B-M4. Answer events can be forged

`CommandAnswer`, `EditAnswered` and `RequestRejected` check only `requester == LocalId()`. A forged
`EditAnswered` with a huge revision raises the console's `_answeredRevision`, and every later edit
from that console is `RejectedStale` until the umpire rejoins. Design: the three handlers return
unless `NetworkCalling.CallingPlayer` owns the object (`TagContactConfirmed` already does this).

### B-M5. Rejoining players

A rejoin gets a new playerId; roles, batting row, batter up, runners and pitch counts keep the old
one. Recovery today is manual: re-register on the roster panel, move the row, SetCursor for the
batter, SetRunner for a runner, and re-enter the pitch count press by press.

Design: document that path in [roster.md](roster.md) and [umpire-console.md](umpire-console.md).
Decision: whether a rejoined pitcher should keep the count; if yes, add a "set pitch count" value
edit (smaller than a full "replace player" operation). Automatic remapping by display name is
rejected (collisions, impersonation, silent change of authoritative state).

### B-M6. Late joiner whose `OnDeserialization` never fires

VRChat tracks reports that a late joiner's values are restored without the callback. The
controller, roster and team names set `_stateKnown` only in `OnDeserialization`, so such a client
would show "Syncing" forever. Design: a one-shot delayed event a few seconds after `Start` on a
non-owner that runs the existing `OnDeserialization` body when the synced revision is positive and
`_stateKnown` is false. It runs once and its recovery purpose is this report.

### B-M7. Start-time ownership shortcuts (device check first)

`Start` acts on `Networking.IsOwner`, and recovery finishes at once when `GetPlayerCount() <= 1`.
If a late joiner can see itself as owner with a count of 1 before the network settles, it would
fabricate a revision-1 state. Step 0: log `IsOwner`, `IsNetworkSettled` and the player count at
`Start` on a late-joining device. Only if it can happen: start recovery from `Start` only when
`Networking.IsNetworkSettled`, re-checking in a bounded delayed event.

### B-M8. Bandwidth pass line

The Ballpark bandwidth test fails a case when any sender's 1 s peak exceeds 11,264 B/s (NetSim
estimate × 1.1; per-send headers are not counted). VRChat staff have said the real budget is about
8 kbps with spikes to 12, that headers count, and that it changes without notice. Latest results:
max 10,691 B/s (`F5_S1_OfficialMatch`, the host), median about 8,150 B/s; non-host clients 1.3 to
2.4 KB/s. At 8,192 B/s, 9 of 18 scenarios fail.

Design: keep 11 KB/s as the fail line and report 8 KB/s as a warning line now. Getting under 8
needs synced layout changes (move the engine's review list and the team names off the root so
their sends stop resending the 2.8 KB controller state; shrink PracticeState and the receiver
table). Decision: whether to schedule that reduction, since it breaks compatibility with running
instances once.

### Not changed

Token generation regress: CLAIM is already gated on a received generation; the remaining case is
harmless. Catcher-lead and machine-reservation timeouts are covered on the Gameplay side.

## B. Gameplay side

No item in this section adds a synced field.

### B-G1. Picking the ball out of the air (rule decision)

Today's behaviour is the documented one: a free, presented ball is pickupable in flight or at rest
(`BallBehaviour.Fielding.cs`, [fielding-system.md](fielding-system.md)), the prefab pickup has
`proximity: 2` and `DisallowTheft: 0`, and the umpire treats a fielder's first possession as the
catch whatever the hold type ([automatic-umpire.md](automatic-umpire.md)). So a desktop or VR
player can grab a line drive passing within 2 m and it is a fly out, with far more reach than the
0.18 m glove capsule, and any player can grab a live ball.

Proposed rule: a free ball is pickupable only when it is not flying or has touched the ground
(`!flying || _flightGrounded`). `UpdatePickupable` gains that condition and `ApplyGroundBounce`
calls it once; nothing runs per frame. Flies are then caught with the glove only; grounders and
resting balls are picked up as today.

Decision: accept that rule, or keep bare-hand catches (then at least lower `proximity`); whether
non-fielders may pick up a live ball at all (role gating needs a roster read from the Ball and is
not proposed).

### B-G2. Flight not resynced after a hitch

After launch only `FixedUpdate` advances a ball. A client that drops time (a frame longer than
Unity's maximum delta, a pause, a headset taken off) shows the ball late for the rest of the flight
and publishes its catch at a place other clients saw the ball pass earlier.

Design: `StartFlight` records two anchors, real time and fixed time. In `FixedUpdate` while flying,
`drift = (realNow - realAnchor) - (fixedNow - fixedAnchor)`; when it exceeds 0.1 s, a small public
`ResyncFlight()` advances the ball by the drift (whole steps, capped by `maximumCatchupSeconds`)
through the existing `AdvanceToGround`, rewrites the body and the sample ring as
`ApplyPendingContact` does, and re-anchors. Version 1 covers Hit and Throw flights that are free,
not grounded and have no pending contact; pitches are left out (wake continuity, the crossing
prediction and the batter's scan would all be skipped over). Real time is
`Time.realtimeSinceStartupAsDouble`. Cost: one subtraction and compare per step per flying ball.

Decision: is a visible forward jump after a hitch acceptable (the alternative is the ball staying
late); should the skipped stretch also test fence layers.

Tests: the drift rule as a pure helper; a Ballpark case that withholds fixed steps on one client
(`FixedStepHook`) and compares positions.

### B-G3. Swing measurement history is sized in frames

The umpire's swing check reads the 32-pose contact ring, which spans 0.344 s at 90 Hz, 0.258 s at
120 Hz and 0.215 s at 144 Hz, against a window that reaches back about 0.32 s. A fast swing that
ended before the covered part is `SwingUnknown` and becomes a review; the bounced-pitch window
(about 1.25 s) is never covered by poses at any rate.

Design: leave the contact ring alone (the contact scan needs full-rate samples and
`ContactPowerCap` loops over it). Add a thinned swing ring to `BatMotionBehaviour.Contact.cs`,
written from `RecordContactPose`: a sample is stored when at least 0.02 s has passed since the
last one (axis, sweet-spot position, running peak speeds), capacity 96, which is at least 1.9 s
at any frame rate. A new `TryMeasureSwing(start, end)` fills public result fields; the pitch
reporter calls it once per pitch instead of `TrySampleContactPose` and `TryGetMeasuredPeaks`. The
128-sample speed ring stays for BattingFeedback. New public fields change BatMotion's Udon variable
table (check the Player template overrides); the Performance Budget gate applies.

Tests: feed poses at 72, 90, 120 and 144 Hz with explicit times and assert the window is covered.

### B-G4. Frame counts used as time

- `autoReleaseFrames = 6` (the grace after the plate crossing that separates Ideal from Late)
  becomes `autoReleaseSeconds = 0.0667` (its value at 90 Hz), measured from the stored crossing
  time. The config asset mapping and the Udon table change with the rename.
- Arm speed (`FieldingMath`, newest three frame segments weighted 3:2:1) becomes a time-weighted
  mean: each segment weighs `dt × max(0, 1 − age/τ)` with τ = 0.0389 s, which reproduces today's
  result at 90 Hz and gives the same answer for the same motion at 72 and 144 Hz.
- `ClickWindowFrames = 2` stays in frames: it matches a UI click to the trigger event of an
  adjacent frame, which is ordering, not duration.

Decision: 90 Hz as the tuning reference (Quest's default is 72 Hz, where today's window is 41.7 ms).

### B-G5. Glove without a valid hand bone

`GloveBehaviour.UpdateMount` moves `Mount` only from a valid hand bone
([fielding-system.md](fielding-system.md) documents "keeps its last value"). On a generic avatar
or while an avatar loads, the glove stays at its initial pose, the tag sensor never becomes ready
and the capsule axis is a fixed world direction.

Design: for the local owner, when the bone is invalid, place `Mount` from `GetTrackingData` of the
glove hand (same axes as the bone convention, so +X stays on the fingertips; the origin is the
controller, a few centimetres off the wrist) and treat it as valid. The tracking data is already
read each frame for the catch; read it once and pass it to both. For remote viewers, place the
glove and a hand-held ball at a fixed offset from the owner's position while the bone is invalid.

Decision: is a controller-placed glove acceptable for tags; should remotes see an approximate glove
or none.

### B-G6. Missed trigger exits

`_inMound` (ManualPitch), `_inside` (BatterBox, feeding the strike zone) and the fence jump zone
are set and cleared only by trigger Enter and Exit. VRChat does not send Exit on respawn, station
entry or leaving, and reports say teleports can miss it. A stuck batter box blocks the plate for
everyone. BaseZone already recovers (stay refill, distance release, respawn reset).

Design, the same for the three: `OnPlayerRespawn` (local) runs the exit path; while the flag is
set, a release test `Distance(collider.ClosestPoint(p), p) > 0.5 m` on the local position runs in
a loop that exists only while the flag is set (ManualPitch: inside its existing `PostLateUpdate`,
every 0.5 s; BatterBox and FenceJumpZone: a self-rescheduling 1 s delayed event).

Separately, `BaseZoneBehaviour.OnPlayerTriggerStay` fires on every client for every player in a
base box on every physics step. Replace it with a footprint test in `BaseTouchDetector.Evaluate`,
which already runs per frame near a base and only needs the test while its flag is false.
[player-event-collector.md](player-event-collector.md) changes with it.

### B-G7. Batter box claim

A player claims the box only at trigger entry and only if it is free then; a player who entered
while it was occupied cannot hit after it frees until they step out and in. There is no send
retry. Design: in the non-owner `OnDeserialization`, a player still inside who receives a free
occupant claims with the same three lines as entry; `OnPostSerialization` gets a bounded retry in
the HomePlateSet form; a requester refused by `OnOwnershipRequest` after writing its local claim
asks the owner to resend (`ResendState`, as BattingPitcher does).

Decision: automatic claim when the box frees, or keep step-out-and-in as the queue rule.

### B-G8. Edits made right after taking ownership

BattingPitcher, AutomaticKnock and HomePlateSet apply an edit as soon as the local `SetOwner`
returns. The project's own code expects the previous owner's data to still arrive afterwards
("Incoming data overwrote this Owner's unsent reservation fields"), and that data then replaces
the edit. Whether VRChat delivers it is a device check (log `OnDeserialization` while owner).

Design: an applied edit stays replayable for a short guard (2 × `ownerSettleSeconds`). If a
deserialization arrives while owner inside the guard, the edit is applied again over the received
state and sent; the queue is dropped on the first confirmed send after the guard or when ownership
is lost. HomePlateSet keeps the wanted state for the same guard. Ball-style private authoritative
copies were considered and are heavier (about 30 fields for BattingPitcher).

### B-G9. Machine whose new owner never received a state

`BattingPitcherBehaviour._OwnerSettled` polls every second without bound while the state is
unknown, and START does nothing; AutomaticKnock has the same loop. Design: bound the wait to about
3 s, then adopt the local scene values as the state exactly as the first owner does, and send.
BattingPitcher also sends once at start, as the knock does.

Decision: scene defaults on adoption are acceptable (a custom playlist held only by the departed
owner is lost).

### B-G10. Machine hidden for match mode by one client

`HomePlateSetBehaviour.EnforceFieldGate` hides the machine only on the lane owner, as a synced
write. Design: every client also derives it locally: `SetLaneStopped(… || IsFieldMatchMode())` and
`shown = IsMachineShown() && !IsFieldMatchMode()`, refreshed from `_OnFieldModeChanged`. The
owner's write stays as the durable state.

### B-G11. Received ball snapshots are not range-checked

`ReceiveSnapshot` writes received position, velocity and spin to the body unchecked. Design: after
the sequence bookkeeping and before storing a candidate, reject a snapshot unless
`position.sqrMagnitude + velocity.sqrMagnitude + spin.sqrMagnitude < 1e10` and the server time is
within ±1e10 (NaN and infinity fail the comparison; no sign test on the time). A rejected snapshot
is ignored with a rate-limited warning; the ball is not hidden. The same test before publishing.

### B-G12. Collision callbacks

`collision.gameObject.layer` is read after only `collision != null` in `BallBehaviour.Flight.cs`
(two sites), `BallBehaviour.Audio.cs` and `FeedbackImpactAudioBehaviour.cs`. Protected objects and
user Items give a null object, and the exception would halt the Ball on that client. Design: one
`Utilities.IsValid(collision.gameObject)` guard at the top of each callback.

### B-G13. Bounced-pitch report timeout

`UmpirePitchReporterBehaviour._PlateTimeout` returns when it fires more than 10 ms early and
schedules nothing, so that pitch is never reported. Design: re-arm for the remainder, as
`LaunchWaitingHandPitchAt` does. The umpire console's `_ResetDisarm` gets the same re-arm (an armed
reset must not outlive its window). The other early-return timers are stale filters and stay.

### B-G14. Catch-up refused at small fixed steps

`CatchUpSeconds` and `CanCatchUp` refused a `Time.fixedDeltaTime` below 0.005, so on such a client
every received hit and throw was staged (stopped and hidden) and machine pitches and knocks did not
launch. It happened on a device on 2026-12-29: a spectator on a 200 Hz display launched none of the
hits and throws it received (468 refusals in two hours, ages 0.03 to 0.45 s), and the broadcast's automatic
camera never followed a batted ball there. Hand pitches, whose catch-up has no such test, were fine.

Done: the refusal and `minimumCatchupStep` are removed; catch-up runs with the client's own step.
The earlier design (`simStep = step × Ceil(minimumCatchupStep / step)`) was dropped: a step just
below 5 ms would be simulated at 10 ms, and the catch-up would stop up to two physics steps before
the ground, where the bounce expected within 2.5 steps could be applied early. The iterations stay
bounded by the window: 600 at 200 Hz for a snapshot 3 s old, about 60 for one 0.3 s old.

Open: other predictions are bounded by a number of steps, so they reach less far on a fast display
(200 Hz: throw elevation 512 steps = 2.56 s, landing indicator 1000 steps = 5 s).

## B. Package and scenes

### B-P1. Serialized sync mode differs from the declared one

Package prefabs and sample scenes hold stale `_syncMethod` values: PlayerEventCollector and
AutomaticKnock are serialized Unknown (Continuous at runtime) though declared Manual,
RosterManager is serialized Continuous, FieldModeAdapter Continuous though declared None. Ballpark
overrides them correctly in the scene. The declared mode is written only when the Inspector draws
the object, after a program compile, or at SDK build of an open scene.

Design: an Editor check in `Packages/org.vvbc.core/Editor` that walks every package prefab and
sample scene, compares each UdonBehaviour's serialized mode with its program's declared mode, and
fails the toolchain check on a mismatch; a menu command applies the declared mode. Run the command
once and commit the prefabs.

### B-P2. Two programs set movement speeds

Ballpark's VRCWorld instance still carries the SDK sample Udon that sets walk 5.0, run 8.2 and
strafe 8.2 on join, while WorldSettings sets 2.0, 7.0 and 7.0; which one wins depends on execution
order, and Locomotion saves whatever was applied as its base. Design: the same Editor check warns
when a scene holds both WorldSettings and the stock VRCWorld settings program; Ballpark and the
sample scenes drop the stock program's values (or the component).

### B-P3. Consumer scene checks

The package validators do not cover what a consumer can get wrong silently: no collider on a
`groundLayers` layer under the field (ground contact, fair or foul and catch-up never see the
ground), the MirrorReflection–Pickup collision bit, the Walkthrough layer for dead-ball zones, the
player-object template, and inactive objects missing from the network ID list. Design: add these
to the existing scene validator as warnings, each with the reason.

## C. Hygiene

- **World updates.** Since client 2025.4.1 players cannot join an instance opened with an
  incompatible older world version, and changing the type, count or order of synced fields makes a
  version incompatible. Add this to the release checklist; nothing in this document changes a
  synced layout.
- **Locomotion gain.** The speed feedback is a fixed gain per `FixedUpdate` sample, so it converges
  faster at higher refresh rates. Scale it by `dt × 90`, clamped to 1.
- **Logs.** `LocomotionBehaviour.logEnabled` defaults to true (event lines only; the per-sample
  lines are already off). Decide the shipping default together with `VVBC_PROFILING`.
- **Glove catch audio** has no VRCSpatialAudioSource, unlike bat and ball; add one with the same
  settings.
- **Mobile players** have no way to summon the menu (VR stick flick or Tab only). Decision: whether
  phones are a target.
- **Display names.** The package TMP fonts have no fallback; CJK names depend on the client's
  fallback. Device check.

## Not proposed

- Anti-cheat for avatar collider flight, playspace reach or speed tools. VRChat gives worlds no
  reliable control, and the known Udon detectors report false positives. The umpire's manual
  corrections remain the remedy.
- Moving ball authority away from "last actor owns". The survey found no better established
  pattern for hits between a held object and a fast ball.

## Device checks (one session can cover most)

1. `Time.timeAsDouble` at world join (A1 premise).
2. `Time.fixedDeltaTime` per device, and grounders between two refresh rates (A4, B-G14).
3. A suspended Quest host: `isSuspended`, `SetOwner` against it, what it sees on resume (A2).
4. Late join: `IsOwner`, `IsNetworkSettled`, player count at `Start`; whether `OnDeserialization`
   fires (B-M6, B-M7).
5. `OnDeserialization` while owner right after `SetOwner` (B-G8).
6. An avatar outside the allowed height range when a limit is set (A5).
7. A generic avatar wearing the glove (B-G5).
8. Trigger Exit on respawn and on the roster teleports (B-G6).

9. A network event sent to a `Name__ParamTypes` entry (A3).

## Suggested order

1. Device session for the checks above (they decide A4, B-G8, B-G14, B-M7 and part of A3).
2. A1, A3 (items 1 to 6 and 8), A5 layer 1, B-G11, B-G12, B-G13, B-M2, B-M4, B-P1: no behaviour
   change for honest players, no decisions pending.
3. A2 and the items with a decision line, after the decisions.
