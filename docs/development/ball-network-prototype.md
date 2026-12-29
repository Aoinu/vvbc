# Ball network prototype

The ball sends Stage, Pitch and Hit snapshots with Manual Udon sync. Each
snapshot carries the position, linear and angular velocity, server time and a
sequence number. Hit also carries batter Player ID and `Clamp01(finalBatPower *
contactQuality)`; Stage and Pitch clear those fields. All fields travel together
through pending ownership, publication, serialization and retry. Receivers advance the existing aerodynamic model to the local
receive time and then simulate the Rigidbody locally. No transform stream or
periodic correction is used.

The fielding system adds Throw and Possession snapshots, a possession state
with a hold kind and holder ID, and the publisher's player ID. Receivers accept a
snapshot only from the publisher they see as owner and keep each other
publisher's newest snapshot as a candidate until ownership settles. Ownership
notifications are settled against the current owner, not their arrival order,
and a snapshot equal to the accepted one is applied again only when the local
ball no longer shows it; see [fielding system](fielding-system.md). A manual pitch
from a fielder's hand is the HandPitch kind; see [manual pitching](manual-pitching.md).
Every snapshot also carries a pitch lineage (`_pitchPitcher`, `_pitchNumber`): the manual
pitch a HandPitch starts, and that a hit, catch or throw comes from. Every receiver plays a
HandPitch once per pitch ID, timed to the pitcher's avatar as it shows it; see
[manual pitch sync](manual-pitch-sync.md).

The synced kind, hold and wake mode are bytes. One synced int carries the batter
ID for Hit or the holder ID for Possession. One synced float carries hit strength
(0-1; a Bunt as `-1 - strength`, which selects the Bunt contact sound) for Hit or the wake coefficient for Pitch and HandPitch. The Ball decodes these
before comparing, accepting or keeping a snapshot as a candidate. All 16 synced
fields total 91 bytes by type size.

## Scene setup

1. Place `Runtime/Prefabs/Ball.prefab` and connect its BallBehaviour to the
   pitcher, strike observer and Bat Contact. Its own Rigidbody, collider,
   renderer, trail and sound sources are already bound. Supply a model and clips
   as described in [batting pitcher](batting-pitcher.md).
2. BallBehaviour declares Manual sync and holds the Stage, Pitch and Hit
   snapshots. Do not add `VRCObjectSync` or Udon position sync. The pitcher
   registers its own animation-ball presentation listener; the ball does not
   own the animated hand-held model.
3. The owner of the pitcher Animator GameObject runs the automatic cycle. It
   takes Ball ownership for Stage, then releases a pitch. Bat Contact saves a
   local hit and requests Ball ownership; the pitcher takes it back for Stage.
4. Keep Bat Contact bound to the local player's Bat. At flight start it asks
   available PlayerObject Bats to ignore the Ball collider locally. Spawn Bats
   before starting a pitch and verify collisions in the actual world without
   changing the SDK collision matrix or adding a layer.

## Contact effects

A confirmed local hit immediately plays on the hitter's Bat and vibrates the
hands captured at contact in VR. A newly accepted remote Hit resolves the ID
through `Networking.GetPlayerObjects`, requiring exactly one Bat owned by that
player and its wired impact Behaviour; otherwise sound is skipped. The Bat's
hidden `vvbcBatContactEffects` reference supplies this cross-program interface. Duplicate, older
and superseded snapshots are rejected by the existing sequence/state ordering.
The hitter never replays its own snapshot. The Ball applies its flight state
before attempting audio, so an unavailable Bat or sound cannot block the state.

The remote contact sound is placed at the Hit Snapshot's synchronized position
(the ball position at contact, before local catch-up), not at the current Ball
or interpolated Bat position. No extra sync field is used.

`maximumHitAudioAge` on BallBehaviour defaults to 0.75 seconds. This is a
starting compromise that permits ordinary network delay while avoiding a sound
long after the impact; it is not a measured latency guarantee. Tune it with real
clients. Older snapshots can still restore Ball flight within the independent
catch-up window, including for late joiners.

## Two-client check

Build the same world for two VRChat clients in one test instance. Confirm the
pitcher GameObject owner is client A. On both clients watch the physical ball,
trail, flight path and strike feedback. Have client B swing its own Bat at the
pitch, inspect the Ball owner in VRChat's network debug view, and confirm that
both clients observe the batted trajectory. Wait for the next automatic Stage
and pitch; verify both clients reset, client A regains Ball ownership, and no
duplicate hit or obsolete path appears. Repeat several cycles and inspect the
client logs for `BallNetwork` warnings. Assign the same permitted contact clip
to both clients' Bat prefab and use headphones or spatial speakers. With practice
feedback absent or disabled, have B hit several balls while A watches from
multiple positions: B should hear one immediate hit and A one hit near B's
visible Bat. Swap batter and observer, compare weak and strong hits, and listen
for drop audio overlapping contact. In VR, check left, right, two-hand and
locked grips, and confirm only the batter vibrates. In desktop mode confirm no
haptic error. Join after a hit has aged past the audio window and confirm the
old hit is silent while the Ball state still follows the catch-up rules.

## Batted-ball check (batter, infielder, outfielder)

Use at least four VRChat clients in one instance: A owns the pitcher (On Event,
default delay), B bats, C stands at an infield position, D in the outfield. Turn
`networkDiagnostics` on for the Ball in this build only, and collect each client's
`output_log`. ClientSim delivers instantly, so its timing says nothing about this.

1. B hits ground balls, line drives and fly balls (at least ten of each). On every
   client note whether the ball is seen leaving the bat, where it first bounces and
   where it stops. Every client must see every hit; first bounce points must match
   within a few metres, and so should later bounces and the rest point.
2. For each hit, compare the logs: on B `pending kind=3 … onLocalPitch=True`, then
   `publish kind=3`, `send` (with `requestedAgo`) and `sent success=True`; on A, C and
   D `receive kind=3` with its `age`, the `decision`, and `apply kind=3 …
   simulated=… groundStop=…`. A `pending kind=3 superseded` line on B, or a
   `decision ignore`/`stash` with no later `apply kind=3` on another client, is a
   lost hit.
3. Record the `age` distribution per client (outfielders included) and any
   `groundStop=True` with a large age; that is where the bounce now happens later
   than on B.
4. Watch whether a fly ball is staged (an `apply Stage` line) while it is still in
   the air on D. That is the pitcher's reset, not the Ball (see below).
5. Have C catch a grounder and throw to D; then let B take the ball. No client may
   show the old hit again (no `apply kind=3` after the catch).
6. Repeat with B on a high-latency connection (another region, or mobile) and with a
   late joiner arriving during a long fly ball.

On the pitcher's reset: On Event counts the first ground contact of the pitcher
Owner's local ball. If B's Hit reaches A after A's own copy of the pitch has already
bounced behind the plate, that bounce is taken as the contact and the next Stage
follows `resetSeconds` after it, which can end a long fly ball in mid-air for
everyone. Step 4 checks for this.

## Limits

Catch-up defaults to a maximum of three seconds, configurable on BallBehaviour. It runs
with the client's own fixed time step, however short: VRChat takes it from the display's
refresh rate, so it is 5 ms and less at 200 Hz and more. Catch-up models free
flight and stops before the path first meets a `groundLayers` surface. The flight
time after that contact is not reproduced, so a ball received after its first
bounce bounces later than on the publisher. Without this a ball advanced past its
first bounce was placed under the field and fell out of sight. A received Throw is
also stopped `throwReactionLeadSeconds` before the local ready glove when its path
passes within `throwReceiverReach` of it, so its receiver can react; that flight
then runs behind the real one and its catch is stamped at the flight's own time
([fielding](fielding-system.md#catches-during-network-catch-up)).

A free flight (Hit, Throw, automatic knock) runs on one fixed-step grid on every
client: the batter advances its flight from the contact by whole fixed steps (up to
half a step early or late), and a receiver catches up by the snapshot's age rounded
to whole steps and stops at the last step before the ground contact. The bounce is
then computed by script from that state, the one the publisher's bounce started from
([ground bounce](ball-flight-model.md#ground-bounce), issue #41), so its velocity and
spin do not depend on how PhysX resolved the contact: PhysX gives a bounce friction
(and spin) only when the step starts with the ball already within its contact offset
of the ground; a step that starts higher is resolved by continuous collision detection
without friction, and grounders that took different branches came to rest about 9 m
apart. Contacts slower than 1 m/s (rolling) are still the engine's. The ground
bounce (spin retention, rolling drag, ground notification) is applied when physics
reports the contact; a ball that already touched the same collider before the
catch-up reports none, so a bounce still missing two steps later is applied then.
A catch-up that starts touching the ground and moving into it applies the bounce at
once. Pitches keep their own timing and stop touching the ground. A snapshot applied
between FixedUpdate and the physics, as VRChat delivers it, flies its first step on the
flight model too ([first step](ball-flight-model.md#first-step-of-a-flight), issue #125).
Clients with different
fixed time steps fly the same course but meet a contact at another phase of the step; for a
batted ball the batter's first contact then decides ([batted ball agreement](batted-ball-agreement.md)).
A negative age (server clock estimates of two clients differ, or the
contact was stamped slightly ahead of the frame) starts at the snapshot. A Hit or
Throw older than the window is shown from the window and logs a warning: it is
never hidden, so it can still be seen and fielded, and the next state corrects
it. A Pitch older than the window stops the current flight and logs a warning, so a
stale pitch never crosses the zone again. A HandPitch is never stopped or invalidated
for its age: older than the window it is shown from the window (or its first ground
contact) with bat contact off; see [manual pitch sync](manual-pitch-sync.md).

A Hit that was struck on the pitch this client launched from the shared schedule
is not superseded when that pitch's own Pitch snapshot (same release time), or a
Stage before its release, is accepted after the contact: the hit answers that
pitch. Any newer Pitch or Stage, and any fielding state, still supersedes it. A
Stage, Pitch or Hit candidate whose sequence is lower than the accepted state is
not taken when its publisher becomes owner: such a request is history of the
accepted state (an old Hit never undoes the catch that followed it), unlike a
contested fielding action. A received motion state equal to the accepted one is
applied again when the local ball is not in flight (a Pitch, Hit, Throw or
HandPitch that was stopped).

### Diagnostics

`networkDiagnostics` on BallBehaviour (off by default) logs one line per event
with the prefix `BallNetwork[diag]`: the local player, the current owner, the
server time and the ball as this client shows it (`flying`, hold, `isKinematic`,
position, renderer). Events: a local action becoming pending (with the base state
and, for a Hit, the local pitch it was struck on), the pending action superseded,
publication, `OnPreSerialization` (seconds since `RequestSerialization`),
`OnPostSerialization` (success and byte count), reception (kind, sequence,
publisher, snapshot time, age, `DeserializationResult.sendTime` and `receiveTime`,
`isFromStorage`), the Accept/Stash/Ignore decision with its rule, a Hit of the
accepted pitch taken from a player who is not the owner, the local pitch catch
kept unpublished and its release or end (`hold own pitch catch`, `release own
pitch catch`, `cancel own pitch catch`), a request that waits (`take ownership
waits`), the accepted state published again against an ignored owner
(`reassert accepted`, [fielding](fielding-system.md#a-pitch-catch-against-a-hit-of-the-same-pitch)), and every
application (Stage, launch with the simulated time and whether it stopped at the
ground, or a stopped stale pitch), and the Hit event path (`hit event send`,
`hit event receive` with the event's age, `hit answer send`, `hit answer receive`,
`refuse late hit`, `hit expired`). With it off the only cost is one boolean test
per event; nothing runs per frame and nothing more is sent.

Ownership view (with `networkDiagnostics` on only). A client whose view of the
owner differs from the others' receives none of the owner's snapshots: VRChat
drops them before Udon sees them, so the snapshot rules cannot notice it.
`OnOwnershipTransferred` logs `ownership transferred` with the event's player,
`GetOwner`, `IsOwner` for the local player, the accepted state and whether a loss
is suspected. Every `OwnerWatchSeconds` (10 s, started at `Start` at a random
offset) each client logs `watch` (newest sequence seen, accepted state, seconds
since the last reception) and sends the owner it sees and that sequence to the
others (`DiagOwnerView`, one small network event per client and Ball with
diagnostics on). A receiver that sees another owner (`split`) logs `[VVBC-EVT]`
`ball.ownerView` as a warning. One that has seen less while nothing arrived for
3 s looks again 3 s later and logs `behind` only when the reported sequence still
has not arrived: a client reports the sequence it is about to send, and the
report can overtake its snapshot after the ball was idle (issue #59). One split
line right after a transfer can be the transfer still on its way; repeated lines
are a split. This only reports.

A split that stays is ended by hand, with a recall (issue #60; the umpire's
**Ball to P** at TIME, or the pitcher's **Recall Ball** switch): the recalling
player sends `RecallOwner` to the other clients (one network event, which does
not depend on the ball's owner), each of them drops its unpublished action and
its own hold of the ball and, when it sees another owner, hands its view of the
ball to that player (`Networking.SetOwner`), and logs `[VVBC-EVT]` `ball.recall`
(`by`, `ownerBefore`, `dropped`). The recalling player takes the ball again even
when it already saw itself as the owner, and sends its possession once more 1 s
later (`RecallResendSeconds`), since nothing tells such a client that the
ownership has really arrived. This runs with diagnostics off; a local-only ball
sends nothing. Nothing detects a split or recalls the ball automatically.

On a client that follows a recall nobody takes the ball until the recalling
player's possession (or the throw that followed it) is accepted, at most
`RecallWaitSeconds` (1 s): no glove or AI catch, no pickup, no throw of an AI
holder. The dropped ball starts inside the glove that held it, and catching it
again, or an AI throw 45 ms later, split the views once more (device logs
2026-12-20, [investigation](ball-owner-split.md)). A wait that runs out makes the
ball takeable again and notifies the presentation listeners, so the AI director
decides again.

A client requests the ball for itself only through `TakeOwnership`. In those logs
5 of 7 requests made less than 50 ms after another player's transfer was noticed
were lost, and none of the 12 made 50 to 500 ms after it. Within
`RetakeDelaySeconds` (0.15 s) of such a notice the request is made once when that
time has passed; the action stays pending and is shown at once as always. The
recall itself (`RetakeAfterRecall`), handing the ball to another player and the
ownership a VRCPickup takes by itself do not wait.

`[VVBC-EVT]` `ball.ownerStall` (warning, also with diagnostics off): the ball's
owner requested a send and `OnPreSerialization` has not come after
`OwnerStallSeconds` (1 s; normally at most 0.21 s, about 2 s or more in a split).
One check runs at a time, nothing is repaired from it, and a crowded instance can
cause it as well.

A flight snapshot older than the catch-up window is logged as a warning (`flight
snapshot older than the catch-up window`) only when its age is above
`maximumCatchupSeconds` (issue #58: it was compared with the age rounded to a
float, which warned for about every second fresh snapshot).

A Hit of a pitch does not depend on that view (issue #19): the batter also sends
it as one network event per Hit (`HitEvent`), the client that sees itself as the
owner answers when the views are split (`HitAnswer`, sent only then) and the
batter hands its view of the ball to that owner, or takes the ball back and sends
the Hit again when it does not see itself as the owner; a Hit that arrives later than
2 s after its contact (`HitAcceptSeconds`) is discarded with a warning (`a hit was
discarded`) and the batter follows the catch side. This runs with diagnostics off.
See [fielding](fielding-system.md#a-pitch-catch-against-a-hit-of-the-same-pitch).

Ownership transfer and
network delivery can fail or be delayed. A transfer still pending after one
second and serialization that fails repeatedly are logged. The sequence and
state priority reject duplicates and common reset/hit races; concurrent writers
and missing updates still require validation in real clients. Pitcher motion
and release timing are synchronized as described in [batting pitcher](batting-pitcher.md). Late
joiners are not guaranteed to reconstruct a flight already in progress.
