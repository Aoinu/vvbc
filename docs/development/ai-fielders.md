# AI fielders

**Status: approved 2026-12-11, implementation in progress** (branch `feature/ai-fielders`). The
decisions of 2026-12-08 and the amendments of 2026-12-11 ([Amendments](#amendments-2026-12-11)) are
folded in. Where an amendment differs from an older paragraph, the amendment holds.

AI fielders take defensive positions that no player takes (or that a player hands over), so a
match or a practice can be played with few players. They catch flies and grounders, cover bases,
choose a throw target from the count, the runners and the other fielders, and (phase 2) chase
runners to tag them. They make no errors.

Fielding is the first use of a general **AI actor** framework. AI pitchers, batters and runners
are not part of this design, but a game run entirely by AI actors (one player or none) is a stated
future goal, so identities, settings, the snapshot, the synced plans and the facts are laid out
for every role and duty from the start ([Toward full AI play](#toward-full-ai-play)). Only fielding
is implemented; nothing else is built ahead as a placeholder.

## Decisions (2026-12-08)

| Topic | Decision |
|---|---|
| Positions | C, 1B, 2B, 3B, SS, LF, CF, RF. **P is always a player** (the official game counts manual pitches only). The DH never fields. |
| Offense | Out of scope: no AI batter or runner. Empty batting rows are skipped as today (`GameFlowRules`). |
| Modes | Match mode and practice mode. |
| Setting per position | Per team and position: `Always` (an AI fields even when a player is registered there: a beginner can leave the fielding to the AI and only bat), `IfEmpty`, `Off`. Only a player with umpire authority changes it, in match and practice mode alike. |
| Empty | No player registered at that role of the team in the roster (in practice: the Home team). |
| Who fields a ball | Each AI decides by itself, from the predicted ball and every fielder's position (players included), whether it goes for the ball or covers / backs up. |
| Throw targets | An AI is never offered as a player throw target (ThrowAim player mode). Throws to bases reach it as usual. |
| Ability | AI-specific settings, initially equal to a player without perks (fielder Locomotion profile, the reaction time of the [fielding balance report](fielding-balance.md#fielders)). |
| Errors | None: a reachable ball is always caught, a throw is always accurate. |
| Throw speed | 140 km/h at most, slower for shorter throws, 80 km/h at least: 80 km/h at 10 m or less, 140 km/h at 40 m or more, linear between. |
| Catcher | Catches manual pitches and batting-pitcher pitches. After every caught pitch it returns the ball (see [Catcher](#catcher)). A pitch it cannot catch (a wild pitch) is left to a player or to the batting pitcher's reset; it never chases it. It never holds up the next pitch. |
| End of a practice play | Throw to the pitcher when a player is on the mound; otherwise release the ball and wait, so the batting pitcher or the knock can reset it. |
| Tags | Not in P1. P2 (2026-12-11): see [Phase 2](#phase-2-tags-relays-back-ups-2026-12-11). |
| Host change | The new host continues from the synced state. A short stall is accepted; a long stop or any manual intervention (a review caused by the hand-over) is not. |
| Sync | Declarative: only decisions (who moves where from when, what is thrown where) are synced. Every client reproduces the motion from them. Nothing is sent per frame. |
| Avatar | The core prefab has no model at all. A scene places an avatar (Animator) directly below each AI body (prefab variant). Animations are not designed now; only the hooks to drive an Animator exist. |
| Ground | An AI must never sink into the ground, in particular on the mound. |
| Phases | P1: fly and grounder catches, throw target choice (forces first, lead runner), base cover. P2: tags and rundowns, relays (cut-offs), back-ups. P3: situational positioning (shifts). |
| Future | AI pitcher, batter and runner, and a game with one player or none, are planned later; the framework below is generic over actors (A–F, 2026-12-08). |

## What the existing systems assume

Every match subsystem identifies a fielder by a VRChat `playerId` and a PlayerObject. An AI has
neither. The design keeps those subsystems and gives each AI actor a stable non-player identity:

| Subsystem | Assumption today | Change |
|---|---|---|
| Ball possession (`_batterOrHolderId`, [fielding](fielding-system.md#ball-possession)) | holder = playerId; presentation at the holder's `Glove/BallSocket`; a holder who left drops the ball (`_CheckHolderPresent`) | holder may be an **AI actor id**; presentation at the AI's socket; an AI holder never "leaves" |
| Catching | only the local player's glove, on the owner's client | the host tests AI reach envelopes in the Ball's existing fixed step |
| Roster snapshot / `PlayRules.IsDefensiveFielder` | the play's role slots hold playerIds | the role slots hold the **effective actor** (a playerId or an AI actor id), see [Effective lineup](#effective-lineup) |
| Glove equipment ([roster glove equipment](roster-glove-equipment.md)) | a defense player at a fielding role wears the glove | follows from the effective lineup: a player replaced by an AI holds no role slot of the play, so the glove comes off |
| Event participation (`RejectedNotParticipant`) | the source is in the play's role slots | unchanged: only the **defense's** role slots are replaced, and the engine is the only event source that is checked against them (a replaced player bats and runs through their order row and runner slot as before) |
| Base contact facts ([event collector](player-event-collector.md#base-contact)) | the player's own client detects and sends events | an AI actor's contact timeline is **derived from its synced plan** (deterministic), no event needed |
| Tag facts | `TagContactDetector` on the fielder's client, sent by the PlayerObject collector | the host detects AI tags and publishes them in the director's fact stream (P2, [Facts](#facts-for-the-umpire-engine)) |

### AI actor ids

One id per role slot, shared by every duty that slot may later have (fielding, batting, running,
pitching):

`AiActorId(slot) = AiActorBase + slot`, `slot = team × 10 + role` (0 … 19, P and DH included),
`AiActorBase = 3 000 000`.

**Positive, in a reserved range**, because the existing code reads every non-positive id as
"nobody": `PitchLineage.IsPitch` (`pitcher > 0`), `RunnerRules` (`runnerId <= 0` invalid), the
MatchState runner check (an id below `VirtualRunner` −1 is invalid), the roster's batting keys
(−1 = the P/DH shared row) and the possession and history checks (`holder > 0`). The range does not
collide with:

| Range | Meaning |
|---|---|
| 1 … 999 999 | VRChat playerIds (the bound `PlayEvents` already assumes) |
| 1 000 000 + playerId | manual ruling sources (`SourceManualBase`) |
| 2 000 000 + playerId | engine ruling sources (`SourceEngineBase`) |
| **3 000 000 … 3 000 019** | **AI actors** |
| 1 000 000 000 + … | batting-pitcher (machine) lineage pitchers (`PitchLineage.MachineBase`) |

Since a positive id no longer means "a player", the distinction is made in one predicate per
module, `IsPlayerId(id)` (1 … 999 999) and `IsAiActorId(id)`. T# cannot share a helper across
module folders, so the constants are repeated in `Ball/Ai/` and `Match/` (as the profiling block
is) and a root-adapter check compares them at Start. Every path that turns an id into a VRChat
player must test `IsPlayerId` first and treat an AI actor as present: `VRCPlayerApi.GetPlayerById`,
the PlayerObject and glove lookups, display names (an AI shows its role name, for example
`AI SS`), the holder-left check, the receiver's collector owner check, `TimeRules` and the
roster's absent sweep (AI actors are never stored in the roster, so the sweep never sees them).

## Module layout

T# compiles a program with its own folder and the folders below it; siblings are invisible. The AI
must see Ball (flight, possession, throw), Match (roster, runners, outs, play) and the field.
Names are generic (actor, director), not fielding-specific, so later duties extend the same
components.

| Code | Folder | Responsibility |
|---|---|---|
| `AiDirectorBehaviour` | `Gameplay/Ball/Ai/` | Host decisions, the synced plan table (and the fact stream from P2), owner hand-over |
| `AiActorBehaviour` | same | One AI body: reproduces its plan, grounds itself, presents a held ball, drives the Animator hooks. No sync |
| `AiPlanRules` | same (plain static) | Plan layout, motion from a plan, ground contact with bases from a plan |
| `AiFieldingRules` | same (plain static) | Interception search, cover table, throw choice, throw speed. Pure and unit-tested |
| `AiGameSourceBehaviour` | same (abstract) | Everything the director needs from Match and from Ball math |
| `AiAdapterBehaviour` | `Runtime/` (root) | Implements the source: match queries, actor kinematics of players, ball path prediction (`BallFlightModel`), launch solve (`FieldingMath.SolveLaunchElevation`), ball commands. Stateless |
| AI duty settings, effective lineup | `Match/` (`MatchRules`, `PlayRules`) | The per-slot duty modes in the MatchState and their resolution into the play snapshot |

The Ball sees `Ball/Ai/` (a subfolder), so it calls the director directly for AI holder
presentation and the catch test. The running motion closed form is the same as
`Locomotion/RunningMath` (a sibling folder, not visible); it is repeated in `AiPlanRules` with the
same tests, as profiling helpers are repeated today.

### Scene

```text
MatchManager (existing Manual-sync object)
└── AiDirector (child object)          AiDirectorBehaviour, Manual sync, its own sync group

AiActors (scene root, no sync)
├── Stations/C, 1B, 2B, 3B, SS, LF, CF, RF     standard positions (world author moves them)
├── Bases/Home, 1B, 2B, 3B                     bag points on the ground (references, not new zones)
├── Away/P, C, 1B, 2B, 3B, SS, LF, CF, RF, DH  AiActorBehaviour each (prefab, inactive when unused)
│   └── <avatar placed by the scene>           any child with an Animator (prefab variant)
└── Home/P … DH                                the same for Home
```

One body per role slot (20), so a team's look (uniform) is a prefab variant per team and a body
keeps its identity across duties later. In P1 only the defense's C … RF bodies that the play's
effective lineup names are active.

The director sits on its own child of the MatchManager ([sync groups](match-state.md#sync-groups-and-send-priority)):
a plan send never carries the MatchState with it. Like the other children it acts as the host only
while this client owns both its own object and the MatchManager root, so the host is the client
that runs the umpire engine: AI facts never wait for the network there, and the hand-over follows
the root's. With no player in the game the host is still any client in the instance. **Tools > VVBC > AI
> Place In Open Scene** puts the stations at the [fielding balance
positions](fielding-balance.md#positions) relative to the main field's home plate and wires the
references.

## Settings

MatchState gains 8 ints (`MatchRules.AiDuty`, `AiActorRules`): one word per team and **duty**
(`AiDuty + team * 4 + duty`), 2 bits per role (bits `2 * role`):

| Duty | Word | P1 |
|---|---|---|
| Field | 0 | `IfEmpty` 0, `Off` 1, `Always` 2 for C … RF; P and DH have no Field mode (always 0, read as `Off`) |
| Bat | 1 | reserved, 0 |
| Run | 2 | reserved, 0 |
| Pitch | 3 | reserved, 0 |

`IfEmpty` is the stored 0, so a state that was never edited, or was reset or recovered empty,
fields its empty positions without any initialization. The layout is fixed now so later duties do
not change the MatchState layout again. It is match configuration: synced and recovered with the
MatchState (whose field mode it does not depend on), kept by `Reset` and by whole-state
corrections like the field mode, and changed only while dead through a console edit
(`MatchEditRules.OpSetAiDuty`: team, role, `duty * 4 + mode`) with the console's checks: the
requester has umpire authority (`ProductionMatchOperatorAuthorityBehaviour`), in match and
practice mode alike; one correction per change. `FindViolation` refuses anything in a reserved
duty, a Field mode for P or DH and mode 3. The Main Menu's umpire pages show the 2 × 8 Field
table.

AI ability settings (VVBC config, `AiFielding` section): maximum speed, acceleration, initial speed
(fielder profile values; since 2026-12-12 maximum speed 7.2 m/s), reaction time 0.45 s (0.217 s until 2026-12-12), reach envelope (radius 1 m up to 1.5 m, a
hemisphere to 2.5 m, as the balance report), transfer time (catch to release, 0.8 s), throw speed
80–140 km/h by distance (below), tag reach (P2).

### Effective lineup

At each live start (`MatchControllerBehaviour.BeginLive`, `AiActorRules.ResolveFielders`) the
play's **effective lineup** goes into the BaseSnapshot instead of the roster as it is:

- **role slots of the defense, C … RF**: the registered player, or the slot's AI actor id when its
  Field mode is `Always`, or `IfEmpty` with nobody registered;
- **every other role slot** (the P, the DH, the whole offense) and the **order rows**: the roster
  as today (a player replaced by an AI in the field still bats).

Everything that reads the snapshot then works unchanged by id: `IsDefensiveFielder` (an AI actor
in a defensive role slot is a fielder; a replaced player is in no role slot and is not), the tag
detector's arming, the catcher adapter (an AI catcher is no player target, nobody is left out),
the glove equipment (the replaced player's glove comes off while live; while dead the same
resolution is made from the current roster and modes: a player at an `Always` role is treated as
not registered, `GetAiFieldMode`). The snapshot is fixed for the play, so every client and every later Owner agree on who
fields.

Practice has no live start of the same kind; its play begins at each release
(`PracticeGameStateBehaviour.StartForPitch` / `StartForKnock`). The practice defense is Home
(`AdjDefenseTeam`) and the lineup is resolved the same way at the practice play's start
(`MatchControllerBehaviour.FillAiFielders`): a role is empty when nobody is registered at it on the
Home team in the roster. A practice play has no roster snapshot otherwise, so only the AI actor
ids are written into Home's role slots (players are not); while the roster is unknown nothing is
written. Practice's rule that anyone who is neither the batter nor a runner fields stays; the Home
team's AI actors of the lineup are added to it.

## Synced state (director, Manual)

Sent only when a decision changes. A **plan table of 8 rows** (16 until 2026-12-11), each owned by
one actor: the eight fielders C to RF of the defense. The whole table is one send (about 320 B
with 8 rows, 650 B with 16), and a play with a tag had the host over the 11 KB/s budget, so rows
nobody uses are not carried; a later duty (a pitcher, a batter, runners) adds its rows then:

| Field | Meaning |
|---|---|
| `actor` | AI actor id of the row (0 = free row) |
| `kind` | the action, from an open list: P1 uses Idle at station, Move, Field (intercept a flight), Cover base, Hold, Throw, Return; P2 adds Back-up, Relay, Chase; later duties take new values (run a base, bat, pitch) without changing the layout |
| `arg` | target base, flight lineage / sequence it intercepts, runner id (P2), or throw target |
| `from`, `to` (XZ) | segment start and end |
| `startTime` (server) | segment start |
| `startSpeed` | speed along the segment at its start (keeps a re-plan continuous) |
| `actionTime` (server) | scheduled catch / release time, used for presentation and by a new host |

Header: play id, plan revision, the flight the plan refers to (lineage, ball sequence). About
600 bytes. A plan is a value, not a command: applying the same plan twice changes nothing, and a
late joiner sees every AI where it is at once.

## Motion (every client)

`AiActorBehaviour` computes its horizontal position from its plan row alone:
`RunningMath`-style acceleration from `startSpeed` toward `to`, stop at arrival, facing the motion
or the ball. A re-plan starts a new segment at the current computed position and speed. No
physics, no collider, no NavMesh agent.

**Ground.** The height is a downward `Physics.Raycast` from 3 m above the field reference at the
AI's XZ, against the field's ground colliders (the same surfaces the ball bounces on, mound
included), only when the XZ moved more than 1 cm. A miss keeps the last height. The avatar root
sits on the hit point, so an AI can never stand inside the mound.

**Why no NavMesh.** A NavMeshAgent is a local simulation stepped on each client (speed,
avoidance, repath), so two clients would not reproduce the same motion from the same decision,
which defeats the declarative sync. The field is open: the only obstacles are fences and stands,
and the director clamps every destination inside the playing area (outside the dead-ball zones of
`FairFoulFieldGeometryBehaviour`). Straight segments plus the ground raycast cover the mound.
`NavMesh.CalculatePath` could later make routing deterministic if obstacles appear; it is not needed
now.

**Cost.** A body whose plan is finished and that holds no ball disables its update. Moving bodies
cost one plan evaluation per frame and a raycast only when they moved.

## Actor kinematics

Every decision reads other actors through one query, `ActorKinematics(id, time)` → position and
velocity: a player's current position and velocity extrapolated to `time` (the adapter; the
player's Locomotion profile bounds what they can reach), an AI actor's from its plan row, exactly.
Intercepts, covers and the throw choice use only this query, so they need no change when AI runners
(exact) replace player runners (extrapolated).

## Decisions (host only)

The director runs on events: a pitch release, `_OnBallBattedFlightStarted`, `_OnBallGroundContact`, a
possession change, a flight leaving the predicted path (a deflection), a runner state change, the
play's start and end. Between them a timer runs only while an AI is fielding or a runner is
moving (every 0.2 s, to check the prediction and the runners). Every decision stamps the server
time and the AI's reaction time. No decision waits for the umpire.

### Fielding a batted ball

1. **Prediction.** The adapter predicts the ball path from the Ball's current state with
   `BallFlightModel` (as the landing indicator does) and, for a ball on the ground, bounces and
   rolling drag on the field plane, into fixed samples (0.05 s, up to 12 s). It is predicted again
   at each ground contact and deflection, never per frame.
2. **Intercepts.** For every fielder of the defense, players included (actor kinematics, the
   fielder profile), the earliest sample where the fielder, after its reaction, can be inside the
   reach envelope (air) or on the path before the ball (ground). A grounder is taken at the
   earliest reachable point that the fielder can still approach while the ball comes toward it; a
   fly at the earliest reachable point of the descent.
3. **Who goes.** The fielder with the earliest intercept is the primary; of several who meet the
   ball at the same sample (a fly more than one can get under in time), the one nearest to that
   point. An AI that is the primary
   goes for the ball (Field); otherwise it covers (below). A fly is left to a player only with time
   to spare, and until a later check shows them too late; then an AI goes
   ([Flies](#flies-where-to-wait-and-when-to-leave-one-to-a-player-2026-12-27)). Two AIs never go
   for the same ball.
4. **Catch.** On the host, the Ball's existing fixed step tests each AI in Field or Cover state
   against its envelope at its computed position (broad phase on the midpoint, then the swept
   segment, as the glove test). A catch queues a Possession snapshot with the AI actor id as holder
   (the Ball takes ownership as for any fielding action).

### A ball just out of reach (2026-12-11)

An infielder (1B, 2B, 3B, SS) who is not the primary goes for a batted ball all the same when it
passes just out of its reach:

- The ball stays within reach height from where it is to the point of its path nearest to the
  fielder (a grounder or a low liner; never a ball over its head), that point is still ahead of
  the ball, and the fielder would be short of it by no more than `attemptRange` (3 m) when the
  ball gets there. A fielder who can get there is a candidate for the ball itself, not this.
- At most one infielder on each side of the ball (the one who is short by less), decided once per
  batted ball for each fielder.
- It runs to that nearest point after its reaction time (kind Field, as the primary does) and
  catches the ball if it does come within its reach (the catch gate holds every AI fielder).
- The attempt is over when the ball has passed that point. Meanwhile the fielder is busy: its base
  goes to the second choice of the cover table. From the first attempt to the end of the play
  (nobody holds or chases the ball) a fielder who covers a base keeps it, so the fielder coming
  back from an attempt takes only a base that is open, and otherwise returns to its station. A
  base whose two choices both went for the ball is open until one of them is back.

### Covers (P1)

A fixed table by where the ball is fielded (infield left / middle / right, outfield) and the runner
situation, from standard baseball coverage: the base each position covers. An AI covers its entry
unless a player of its team already stands within 3 m of that base or is closer to reaching it.
Back-ups and cut-offs are P2.

### Throw choice

After a catch, during the transfer time:

1. Candidates: every base where an out can be made now: a force base of a forced runner, and
   (P2) a tag play on a runner off a base.
2. For each: the ball's arrival (transfer + throw flight at the distance's speed, solved with the
   production launch solver toward the base's receiving point) against the runner's arrival (actor
   kinematics, runner profile maximum). The base needs a receiver who gets there before the ball (a
   player standing or running to it, an AI covering it), or the fielder itself when stepping on the
   base is quicker (it runs there instead of throwing).
3. Preference: the lead runner's out when its margin is at least the safety margin; otherwise the
   surest out (largest margin); with two outs, the surest out.
4. No out possible: throw to the base ahead of the lead runner (stops advances), else to the
   pitcher.

The throw is a normal Throw snapshot published by the host at the release time from the AI's
throwing hand point. Speed: `80 + (140 − 80) × clamp01((d − dMin) / (dMax − dMin))` km/h with the
throw distance `d` (`dMin` 10 m, `dMax` 40 m). Spin and the flight model are those of a player's
throw. No random error.

### Receiving a throw

A throw (a loose flight that starts in the air at 3 m/s or more) is taken by its receiver only, so
no base is left open for it:

- The receiver is the AI whose destination (its base, its station, the point it runs to) lies
  nearest to the throw's line ahead of the ball, within 2.5 m; never the AI that just threw it. A
  throw aimed at a player, or at nobody, has no receiver.
- While the throw is in the air every fielder keeps the base it covers (the covers are not decided
  again as the ball crosses the field), an open base still gets its fielder, and only the receiver
  may catch it: an AI the throw passes on its way does not.
- The receiver stays where it is going when the throw comes within its reach there (on the bag
  for a force). Otherwise it steps to the nearest point of the throw's path.
- A throw that reaches the ground is the receiver's ball: it goes after it and the others cover
  the bases again, the receiver's included. A throw without a receiver is left alone in the air
  and fetched from the ground like any loose ball (a player who gets there no later is left it).

### Catcher

The AI catcher stands behind the plate. It catches every pitch that passes within its envelope:
manual pitches and batting-pitcher pitches (pitch catches keep the existing "pitch catch against a
hit" rules). It never chases a pitch it could not catch (a wild pitch, a pitch past the envelope):
that ball is left to a player or to the batting pitcher's reset. A batted ball is fielded as by any
fielder.

After every caught pitch, once no runner moves (immediately with nobody on base), it returns the
ball with the [return rule](#returning-the-ball). The batting pitcher's and the knock's reset never
take a held ball ([batting pitcher](batting-pitcher.md#reset-rules),
[knock](automatic-knock.md#reset-rule)), so the catcher must not hold it: the release comes within
`returnDelaySeconds` (0.5 s) of the catch, well inside the shortest reset delay (2 s for a knock
catch, 3 s for the batting pitcher).

### Returning the ball

One rule for the catcher after a pitch and for any AI at the end of a play (the ball dead, or no
runner moving for 2 s while an AI holds the ball):

- **A player is on the mound** (match mode: always, the P is a player; practice: a player within
  `moundRadius`, 3 m, of the P station as the host sees them): throw to that player (their
  position + 1.5 m, the player-target aim point of ThrowAim) at the distance's speed.
- **Nobody on the mound** (practice only): release the ball in place, a drop at the AI's hand point
  (a Throw flight with no speed, as a player's drop below the minimum arm speed). The ball is then
  free, so the batting pitcher or the knock resets it under its own rules; the AI only waits.

Then every AI returns to its station.

## Facts for the umpire engine

- **Possession:** the ball's accepted states, as for players. The history keeps the AI actor id.
- **Base contact:** the engine computes any AI actor's contact with a base at any time from the
  synced plan (position at time t against the base box grown by a foot radius 0.1 m), through one
  provider beside the players' contact timelines; it is not fielder-specific, so AI runners use it
  unchanged. The director shares the engine's Owner, so the engine always has the plans it decides
  with; a plan is never changed backwards in time (a re-plan starts at its own time), so a past
  contact never changes. This is exact, so it never raises "Base contact unknown".
- **Other facts (fact stream; not built: P2 hands a tag straight to the receiver, see [Phase 2](#phase-2-tags-relays-back-ups-2026-12-11)):** a fact an AI produces that is not derivable from a plan
  (a tag in P2; later a pitch result of an AI batter) is published in the director's synced **fact
  stream**, records in the PlayerEventCollector layout (`ContactRules` record, server time,
  position; the source per record is the AI actor id, so one stream carries every AI actor). The
  receiver reads it as one more collector: its owner must be the MatchManager Owner and every
  source an AI actor id, and the existing checks (participation, fielder, target, hold, time)
  apply. P1 produces no such fact, so the stream is added with P2 tags.

## Host change

The director is synced state; a new MatchManager Owner continues from it:

- plans keep running on every client (they are time-based), so nobody sees the hand-over;
- a scheduled catch or release whose time has passed is executed at once (the short stall);
- a ball held by an AI (accepted possession, the previous host as publisher) is taken over by the
  new host through the Ball's existing adoption, then thrown as planned;
- the next event or the 0.2 s timer re-plans from the current state.

Nothing waits for the umpire. The engine's own hand-over rules are unchanged; AI base contacts are
derived from plans, so a new Owner's engine knows them even mid-play.

## Animator hooks

`AiActorBehaviour` finds the first `Animator` below it at Start (none: nothing is driven) and
writes, only when they change and only for names that are not empty in its Inspector:

| Parameter | Type | Value |
|---|---|---|
| `speedParameter` | float | horizontal speed (m/s) |
| `actionParameter` | int | current plan kind |
| `hasBallParameter` | bool | the AI holds the ball |
| `catchTrigger` | trigger | set at a catch |
| `catchHeightParameter` | float | height of the ball above the feet where it was caught (m), written before the catch trigger |
| `throwTrigger` | trigger | set at the release of a throw |

`OnAiAction(kind, startTime, actionTime)` is a single method that a future presentation extends
(triggers, timing to `actionTime`); later duties (swing, pitch, slide) arrive through the same
method as new kinds. The ball socket is the Animator's humanoid hand bone (`GetBoneTransform`,
glove hand for a catch, throwing hand for a throw) when there is one, else the body's own
`BallSocket` child at chest height. Animations never move the body: `applyRootMotion` is turned
off, and the timing of catches and throws comes from the plan, never from an animation.

A caught ball is shown at `gloveSocket` (empty: the humanoid left hand bone) and, `handOverSeconds`
(0.25 s) into a Throw plan, at `ballSocket` (the throwing hand). Both are only where the ball is
drawn: catches, throw origins and times come from the plan.

### Gloves by role

`AiActorBehaviour.roleGloves` / `roleGlovePockets` (by role P..RF) set a glove model and its pocket
for each role, `defaultGlove` / `defaultGlovePocket` the rest. Only the current role's model is
active and its pocket is the `gloveSocket`; the choice runs when the role changes, never per frame.
The bodies register with `Logic/VVBCGloveDisplay`, and OTHERS' GLOVES hides them
([glove variants](glove-variants.md) 5).

### Avatar and animations (Ballpark, 2026-12-14)

The Ballpark uses `AiActor Puddle.prefab`, a variant of the core prefab with the right-handed
PUDDLE Titans avatar (PUDDLE in the uniform of the fictional team TITANS) at scale 1.4 and a glove
on the left hand. The model is licensed separately and stays outside the repository
(`VVBCPrivate/Anagura_Works/PUDDLE/Titans`). Both controllers and all eleven humanoid clips live in
`Assets/VirtualVenueBaseballComponents/Animations/AiFielder`. The controllers can be built
without the model or any external motions.

| State | Motion | Entered |
|---|---|---|
| Move (default) | 1D blend by `Speed` between Idle (0 m/s), Jog (3 m/s), Run (5.46 m/s) and Sprint (7.2 m/s) | Default |
| Ready | `AiFielder Ready` (loop) | Field, Cover, Backup or Relay while standing still |
| Catch | 1D blend by `CatchHeight` between Catch Low (0.25 m), Catch Mid (0.95 m) and Catch High (1.7 m) | `Catch` trigger from any state |
| Throw | `AiFielder Throw` (hand-over at frame 15 and release at frame 42 at 60 fps) | `ThrowStart` trigger from any state |

The catchers use `AiFielder Catcher.overrideController`. Idle and Ready become `Catcher Squat`,
and the low and middle catches become `Catcher Catch`.

Edit the tracked `.anim` files directly and keep their `.meta` files. Under `Tools > VVBC > AI`,
`Build Fielder Animation Clips` now validates all eleven clips without writing them.
`Build Fielder Animator Controller` checks the same inputs, then binds them to the existing
states and rebuilds the catcher overrides in Edit Mode. It creates the state machine if the
controller is absent. Restore missing tracked assets and their metadata from Git to retain
the GUIDs referenced by the prefab and scene.

With the local avatar installed, `AiFielderAnimationBuilder.Report` samples the authored keys
and `RenderSheet` renders a contact sheet. `Build Puddle Fielder Prefab` and
`Use Puddle Fielders In Open Scene` configure the avatar and scene bodies.

Each scene body overrides the avatar's two materials: the uniform (Home white, Away black) and the
number, which is the fielding position (P 1 to RF 9, DH 0). `Use Puddle Fielders In Open Scene`
sets them again. The colours are fixed and do not follow the [team colours](team-colors.md).

Known limits: the catch clip starts at the catch (the plan does not tell a body when the ball will
arrive, so the reach is the Ready position before it); a catch on the run plays with the feet
planted; the throw's stride is centred on the body's place.

## Performance

| Work | When |
|---|---|
| Director decisions | events; 0.2 s timer only while an AI fields or a runner moves; host only |
| Ball path prediction | at a batted flight start, each ground contact, each deflection |
| Intercept search | at those events: 9 fielders × up to 240 samples |
| AI catch test | Ball fixed step, host only, only for AIs in Field or Cover state |
| Body update | every frame only while its plan moves or it holds the ball |
| Ground raycast | when a body moved more than 1 cm |
| Network | per decision change; nothing per frame |

Measured with `inspect` `cost: true` (2026-12-11, without `VVBC_PROFILING`): `BallBehaviour`
121,705 → 129,511 instructions and 25,308 → 27,038 static externs (the AI holder, the host's
catch gate and the release); `AiDirectorBehaviour` 39,616 / 8,893; `AiActorBehaviour` 3,709 / 780.
In the Ball's fixed step a client that is not the director's host pays one position read and one
field read of the director per step of a free flying ball. `[CostLimit]` tests for the intercept
search and the prediction are not written yet.

Flies (2026-12-27, issue #113; compiled programs after optimization): `AiDirectorBehaviour`
74,438 → 76,413 instructions and 16,367 → 16,717 static externs; `AiAdapterBehaviour` 80,621 →
80,678 and 19,216 → 19,227; `BallBehaviour` unchanged. Run in the T# test runner (its estimate, not
a measured CPU time), the first decision about a fly costs 20,434 → 21,301 externs (2.19 → 2.28 ms)
when an AI goes and 19,418 → 21,071 (2.08 → 2.25 ms) when a player is left it; the predicted path
costs about 3 % more. New: while a fly is left to a player, the host decides again every 0.5 s,
13,026 externs (1.38 ms) and a new predicted path each time; nothing is added per frame.

## Validation

As built (2026-12-11); the planned list below is kept for reference.

| Planned item | Where it is checked |
|---|---|
| Motion from a plan, re-plan continuity, base contact | `AiDirectorBehaviour.Tests.cs` (`AnActorRunsItsSegment...`, `AFielderOnTheRunTurnsFromWhereItIsWithTheSpeedItHas`, the two base contact tests) |
| Ground clamp | The body's ray needs the scene: simulation F7 checks every actor against the ground under it |
| Intercepts (flies, grounders, liners) | `AGrounderIsFielded...`, `AFlySeveralFieldersCanGetUnderIsTakenByTheNearest`, `ALinerAtAFielderIsItsBallAndOneOverItsHeadIsNot` |
| Who goes with players present | `APlayerWhoGetsThereNoLaterTakesTheBallUntilItHasLainStill` |
| Cover table | `AGrounderToTheRightSide...`, `APlayersBaseIsLeftToThemAndABaseWithoutItsFielderIsTakenOver` |
| A ball just out of reach | `AGrounderThroughTheHoleDrawsTheInfielderOnEachSideAndAnOutfielderTakesIt`, `ABallTooFarAwayOrOverTheInfieldDrawsNobody`, `TheBaseOfAnInfielderWhoWentForTheBallKeepsWhoeverTookIt`; simulation F7 step 4 |
| Throw choice, throw speed | `TheHolderThrowsToFirst...`, `TheLeadForcedRunner...`, `ARunnerOffTheirBaseIsThrownAheadOfAndOneOnItIsNot`, `ThrowsAreSlowWhenShortAndFastWhenLong` |
| Receiving a throw | `AThrowToACoveredBaseIsTakenOnTheBagAndNobodyElseMoves`, `AnOffLineThrowMovesOnlyItsReceiver`, `AThrowAtNobodyIsLeftAloneInTheAirAndFetchedFromTheGround` |
| Plan sync, late joiner | `OnlyTheHostDecidesAndEveryClientReceivesThePlan` |
| Host change mid-fielding, held ball after a host change | `ANewHostGoesOnWithTheFielderAlreadyOnTheRun`, `ABallHeldAtAHostChangeIsThrownAfterAFreshTransferTime` (ownership moved with `SetOwner`: the test runner cannot make the owner of a Behaviour with `OnOwnershipTransferred` leave) |
| Match | `MatchControllerBehaviour.AiActors.Tests.cs`, `UmpireEngineBehaviour.AiActors.Tests.cs`, practice Home in `PracticeGameStateBehaviour.Tests.cs` |
| Catcher | The catch plane and reach in `BallBehaviour.Ai.Tests.cs`; no chase and no catch table for a pitch in `APitchIsOfferedToNoFielder...`; the catch of machine pitches, the release before the next pitch and the schedule kept in simulation F7 |
| Return throw, practice end of play | `TheBallGoesBackToAPitcherOnTheMoundAndWaitsForOneWhoIsAway`, `WithNoPlayLeftTheBallIsDroppedForTheMachineOrKeptForThePitcher` |
| ClientSim | `F7_S1/S2_AiFielders_CatchPitchesAndFieldKnocks` (category AiFielders): the plan on every client, actors at their stations on the ground, machine pitches caught by the AI catcher, knocked grounders fielded, a hard grounder through the hole fielded by an outfielder with the infielders going for it, a hit with a batter-runner fielded and thrown to the AI first baseman for the force out, the catch and throw animations played on the master (with the avatar present), the same holders in the same order on every client, only the host decides and catches, no review |

P2 (2026-12-11): the Director tests `ARunnerComesWithinReachOnceForEachContact`,
`TheHolderThrowsAheadOfARunnerOnTheMoveAndRunsAtOneCloseBy`,
`AHolderOnTheBagWaitsForTheRunnerComingToIt`,
`ARunnerOffTheBaseWhenAFlyIsCaughtIsPlayedAtTheBaseTheyLeft`,
`ABallDeepInTheOutfieldComesBackThroughTheRelayManWithABackUpBehindIt`,
`TheRelayLinesUpForThirdOrHomeByTheLeadRunnerAndAShortThrowNeedsNone`; the receiver's
`AnAiFieldersTagIsCheckedAndSettledAsAPlayers`; the engine's `ATagByAnAiFielderIsRuledAsAPlayers`;
and the match of players and AI fielders in simulation F8
(`F8_S1_AiMatch_PlayersAndAiFieldersPlayTogether`, category AiMatch,
[simulation](clientsim-simulation.md)).

An AI catcher's catch gate needs actor bodies, which only a scene has (F7). A throw between two
AI fielders in a live play is F7 step 5: the master hits a machine pitch on the ground to short
and stays in the box, the fielder throws to the AI first baseman on the bag and the practice
umpire calls the force out. Other throw targets (lead runner, return throw) are covered by the
Director tests only.

### Planned (2026-12-08)

- `AiPlanRules.Tests.cs`: motion from a plan and re-plan continuity, ground clamp, base contact
  from a plan.
- `AiFieldingRules.Tests.cs`: intercepts (flies, grounders, liners at a fielder), who goes with
  players present, the cover table, throw choice (forces, lead runner, two outs, no out), throw
  speed by distance.
- Director tests with `Mimic`: plan sync, late joiner, host leaving mid-fielding (no review, short
  stall), a held ball after a host change.
- Match tests: the AI actor id range against every other id range, the effective lineup (`IfEmpty`,
  `Always`, `Off`, practice Home), `IsDefensiveFielder` with AI actors and replaced players, the
  offense's roles left alone, the duty settings' `FindViolation` and console edit
  (umpire only, dead only, match and practice), force outs by an AI.
- Catcher: a batting-pitcher pitch caught and released before the reset delay (the next pitch
  starts on time), a wild pitch left alone, the return throw to the P after every caught pitch.
- Practice end of play: a throw to a player on the mound, a drop in place with nobody there and the
  knock / batting pitcher resetting it.
- ClientSim ([simulation](clientsim-simulation.md)): flows with AI fielders on the Ballpark.

## Phase 2: tags, relays, back-ups (2026-12-11)

Asked for on 2026-12-11 ("implement P2: tag plays and the rest"); the rules below were chosen at
implementation and are open to tuning. Situational positioning (P3) and the config `AiFielding`
section are still not built.

### Tags

- **Who can be tagged.** A runner who is a player and is not forced (a forced runner is put out
  at the base). A virtual runner has no body and is never tagged (the engine never rules one by a
  tag either).
- **Runners sent on by a walk are no play.** The engine would rule a tag on a walked batter who
  has not reached first as an out (it does not protect an awarded base; open, see the report of
  2026-12-11), so the adapter leaves such runners out of the director's view until the next pitch:
  a runner on a base (1 to 3) whose last state change is the last pitch ruling while no batted
  ball is going on. With nobody else on, the catcher simply returns the ball.
- **Detection (host only).** While an AI holds the ball in a play with at least one player
  runner, the director checks every frame (`_TagTick`, running only then) each player runner
  against the holder's feet: within `tagReach` (0.9 m, flat) and 2 m of height it is a tag. One
  tag per contact: the next one needs the runner to have been farther than `tagReach` + 0.1 m.
  A runner standing on a base is tagged too; the engine protects them as it does from a player's
  tag.
  The AI goes on after a runner it tagged until the engine's ruling (about 0.5 s): one who got out
  of reach in between can be tagged a second time, with a second effect (kept so on 2026-12-30).
- **The fact.** The host hands the tag to the event receiver on the spot
  (`MatchEventReceiverBehaviour.SubmitAiTag`): a `TagContactEnter` record whose source is the AI
  actor id, with the hold the ball confirms for that actor, the runner's display delay as a
  player's tag has it, and the next sequence of that source. From there it is an ordinary
  event: the same checks (the source fields for the defense, the target is an active runner, the
  hold is in the ball's history at the tag time), the same synced table, inbox and log, the same
  confirmed tag effect on every client, and the engine rules it as any tag. Nothing new is
  synced: the receiver's Owner is the director's host, so the "fact stream" of the first design
  is not needed (a tag the old host saw and had not handed over when it left is lost; the runner
  still in reach is tagged again by the new host).
- **Chasing (kind Chase).** The holder runs at a player runner who is off their base by more than
  `receiverRadius`, toward the point where it catches them up at full speed (0.3 to 2 s ahead: a
  point that stays put while the runner keeps their course, so the row is not sent again),
  looked at again every `replanSeconds`. A new point that lies ahead on the line the body
  already runs along (within 0.75 m of it), while more than 1.2 replans of running are left to
  the old point, is not sent (2026-12-12: a straight chase sent the table every 0.3 s).
- **Tag time and the AI's tag (issue #32, agreed 2026-12-12).** The engine judges an AI's tag at the
  time it was made; the correction by the runner's display delay is for players' tags only (issue
  #55, 2026-12-22, [automatic umpire](automatic-umpire.md#tag-time)), since the AI's tag already
  reads the runner ahead by it (rule 1). The delay is still handed
  over with the tag and logged (`umpire.tag`). Two rules on the AI's side belong to the same
  agreement (in the director, `TagDue`):
  1. *Position.* The AI tags when the runner's estimated real position (shown position + shown
     velocity x display delay, `AiPlanRules.Ahead`) is within `tagReach` (0.9 m, unchanged) of
     the holder's feet. The delay is the host's `Time.realtimeSinceStartup` less
     `Networking.SimulationTime` of the runner; outside 0 to 2 s it counts as not known and the
     shown position is used, and no more than 0.5 s is read ahead. The tag's position handed to
     the engine is taken from the estimated position.
  2. *Wait.* The AI does not tag until it has held the ball for `tagWaitSeconds` (0.3 s); a
     runner in reach at that moment is tagged then.
- **A late tag is still a tag.** A runner who reached the base before the ball and stands within
  reach of the holder is tagged; the engine calls them safe, as for a player's late tag.

### What the holder does with a runner off a base

After the forces (unchanged), for the lead player runner who is off their base and not forced.
The runner's **heading base** is the next base when they move toward it (1 m/s or more), the
base behind when they move back, and the nearer of the two when they stand.

1. The runner is within `chaseDistance` (4 m), or the holder gets to the heading base before
   the runner: the holder goes at the runner (Chase). When it already stands on that base and
   the runner is coming, it waits on the bag (Hold) and tags there.
2. Otherwise, when somebody receives at the heading base (an AI covering it, or a player of the
   defense within `receiverRadius` of it) and the throw gets there no later than 0.4 s after the
   runner: throw to the heading base. Its receiver is then the holder and these rules apply to
   it, which makes a rundown: each holder runs the runner toward the other base and throws when
   the runner is past it. A throw too late for the runner is not made there (until 2026-12-14 a
   runner moving forward was thrown at whatever the time).
3. Otherwise, for a runner moving forward toward a base other than home (agreed 2026-12-14): a
   throw to the base after the heading base when somebody receives there, unless the holder
   stands within `receiverRadius` of it. In time for the runner or not, it stops them at the
   heading base; so their time to that base (heading base time + 27.43 m at their speed) is not
   needed. Only the lead runner off a base is looked at: a trailing runner going on meanwhile is
   not played (accepted).
4. Otherwise the P1 rule stays: a throw to the base ahead of the runner when somebody receives
   there, unless the holder itself stands within `receiverRadius` of that base. With nobody to
   throw to, the holder goes at the runner, which runs them back; once they are on a base no
   play is left and the ball goes to the pitcher.

### Retouch after a caught fly

When a batted ball is caught before it touches the ground (by anyone), every player runner who
is more than 1 m off their base at that moment has to retouch. Until such a runner is back within
1 m of the base, that base is a play like a force base: the holder throws there (or carries the
ball there) when the ball beats the runner back, with the same margins and preferences. A runner
who left after the catch is not one of them. The engine rules the appeal as before (a hold on the
base, or a tag).

### Relays (kind Relay)

Amended on 2026-12-12 (when the relay man goes out, where he stands, when the outfielder throws
to him): see [Device test fixes](#device-test-fixes-2026-12-12).

- **When.** A ball played (met by the chase, or held) more than `relayDistance` (45 m) from the
  base a throw is expected at: second with no runner beyond the batter-runner, third with the
  lead runner on first, home with a runner on second or third.
- **Who and where.** The middle infielder who does not cover second (the shortstop for a ball on
  the left side, the second baseman on the right) when it is an AI and no base needs it (the
  relay is planned after the covers): it goes to the middle of the line from the ball to that
  base and faces the ball.
- **A player holds the ball.** A player of the defense who holds the ball is played around like
  an AI holder: while a runner moves the bases stay covered, and the relay man lines up. (A
  player cannot aim a throw at an AI between the bases, only at a base an AI covers: see the
  Decisions table, throw targets.)
- **The throw.** A holder whose throw (to a base or back to the pitcher) is longer than
  `relayDistance` throws to the relay man instead, when that shortens the way to the target by
  10 m or more and the relay man is on its point before the ball. The relay man is then the
  holder and decides for itself (it may throw to another base than the first holder meant).

### Back-ups (kind Backup)

- **The ball.** For a ball played more than `backupFrom` (50 m) from home, the free AI outfielder
  nearest to it goes `backupDistance` (6 m) behind the point where the ball is played, on the
  line from home.
- **A throw to a base.** When an AI holder throws to first, second or third, the free AI fielder
  nearest to the point `backupDistance` behind the base on the throw's line goes there (never
  the catcher, who keeps home).
- Relay and back-up fielders keep their points while a throw is in the air (as the covers do).
  A throw its receiver does not catch is theirs to fetch like any loose ball, once it is on the
  ground.
- **Whose throw it is.** An AI's own throw belongs to the AI going to the point it was thrown at
  (the fielder on the base, the relay man); a throw at a player (the pitcher, a player on a
  base) belongs to no AI, and no AI takes it out of the air on its way; with a player and an AI
  on the same bag (the player as near to the target as the AI, within 0.5 m) it is the player's:
  both catching it made a contested catch that the clients saw in different orders (F8 #9,
  2026-12-11). A player's throw belongs
  to the AI nearest to its line, but not to one it is still rising past when it comes down at
  another (a throw from short to first over the fielder on second).

### Limits

- The relay man and the back-ups start when an AI goes for the ball or somebody holds it; while a
  player alone goes for a ball nobody of the AI moves behind them, except behind a fly
  ([Flies](#flies-where-to-wait-and-when-to-leave-one-to-a-player-2026-12-27)).
- A tag an old host saw and had not handed over when it left is lost (see Tags).
- No cut-off of a throw on its way to another base: the relay man only takes throws made to it.
- Thresholds (`tagReach`, `chaseDistance`, `relayDistance`, `backupFrom`, `backupDistance`) are
  serialized fields of the director, first values.

### End of a play

Unchanged ([Returning the ball](#returning-the-ball)), with two additions:

- From the outfield the ball comes back to the pitcher through the relay man. (Amended on
  2026-12-12: an outfielder throws in at once and the return waits from the moment the pitcher
  can take it; see [Device test fixes](#device-test-fixes-2026-12-12).)
- **The return waits for the play to be over (asked for on 2026-12-11).** In a match the ball
  goes back `playReturnSeconds` (2 s) after the moment a holder first had no play left since the
  last pitch or batted ball, whoever holds it then (the relay man does not wait again). A taken
  pitch is one of these: the catcher's return comes 2 s after the catch, because a pitcher who
  has just released is still in the follow-through and cannot take a throw. Practice is unchanged
  (`returnSeconds`).
- A release and the plan around the thrown ball are one table change (the release itself commits
  nothing; the next decision, one frame later, does).

## Toward full AI play

Not designed or built now; recorded so P1 does not block it.

| Future item | What P1 already provides | Still to design |
|---|---|---|
| AI pitcher | actor id usable as a `PitchLineage` pitcher and in pitch counts; Pitch duty bits | the host publishing a HandPitch for an AI; the official game's rule that only the defense P's manual pitches count |
| AI batter | actor id; Bat duty bits; order rows of the effective lineup; fact stream for a pitch result | swing decision and contact on the host (Hit published by the host, no Bat object); which rows an AI batter takes (the roster's rules assume players) |
| AI runner | Run duty bits; plan rows; base contact from plans; actor kinematics | running decisions (advance, tag-up, hold) |
| A game with one player or none | host = MatchManager Owner (any client, spectators included); no AI decision waits for the umpire | an automatic operator for match start, live start (PLAY), Time and commits; resolving or avoiding review items without a human umpire |
| Up to 20 animated bodies | one body per role slot | rendering and Animator cost on Quest (culling, LOD) |

## Amendments (2026-12-11)

Made after reading the changes merged since the draft (sync groups, server time, the contact-zone
catch rule, the T# performance rules) and the answers of 2026-12-11.

| Topic | Amendment |
|---|---|
| Director object | `MatchManager/AiDirector`, a child with its own sync group; host = owner of that object and of the root. Decisions of one frame are one send. The plan table is packed (XZ floats, one packed int per row) to about 650 B per send; the director is part of the Ballpark bandwidth check (11 KB/s per sending client). |
| Server time | Plan times are raw server times compared only through the folded difference ([server time](server-time.md)); no time value says whether a time exists (`actionTime` has a flag in the row's packed int). `Ball/Ai/` repeats the two helper functions (`Match/ServerTimeRules` is not visible there). |
| Catcher's pitch catch | A pitch may not be caught inside the plate's contact zone (far face 0.70 m behind the plate origin). The AI catcher therefore catches a pitch where it crosses a fixed **catch plane** `catcherCatchDepth` (1.2 m) behind the plate origin, when the crossing point is within its reach of the catcher's station. Batted balls and throws keep the body envelope. Hit against catch of the same pitch is decided by the existing rule (position along the pitch axis; a hit voids the catch). |
| Catcher lead | An AI catcher never leads: the lead asks for the defense's C as a player, and an AI actor id is no player. The pitcher aims as without a catcher. |
| Data flow (performance) | No getter calls between Behaviours on hot paths ([T# performance](tsharp-performance.md)). The adapter writes the match view (outs, runners, lineup, live, mode) into the director's public fields when the match changes and then calls one small entry; the Ball reads the director's public catch table (count, centres, radii of the AIs that may catch now) in its fixed-step gate; the engine reads the director's public plan arrays. |
| Visible body | The core `AiActor.prefab` has no renderer. The Ballpark uses the prefab variant `AiActor Puddle.prefab` with an animated avatar ([Avatar and animations](#avatar-and-animations-ballpark-2026-12-11)); `AiActor Capsule.prefab` remains as a body without licensed assets. Both are kept under `Assets/VirtualVenueBaseballComponents/` (scene-side, not in the package). |
| Settings UI | P1 first builds the duty settings and the umpire-only edit path with the default `IfEmpty`; the Main Menu table comes last. |
| Practice lineup | The practice play state is its own Behaviour (`PracticeGameStateBehaviour`); it takes the Home AI fielders from the controller (`FillAiFielders`) at each practice play's start. |
| Duty storage | 8 ints (team × duty, 2 bits per role) instead of 20 per-slot ints; Field `IfEmpty` is the stored 0 (see [Settings](#settings)). |
| Participation | Not changed: only the defense's fielding roles are replaced, so no offense player loses a role slot. |

### As built (2026-12-11)

Where the implementation settled a detail the sections above leave open, or differs from them.
The older paragraphs describe the intent; this table is what the code does.

| Topic | As built |
|---|---|
| Files | `Ball/Ai/AiPlanRules.cs` (ids, the packed row, the running model, throw speed, reach), `AiActorBehaviour.cs` (body), `AiDirectorBehaviour.cs` (table and apply), `.Host.cs` (decisions), `.Contacts.cs` (base contacts), `.Log.cs` (`ai.chase`), `AiGameSourceBehaviour.cs` (the abstract source); `Ball/BallBehaviour.Ai.cs` (AI holder, catch gate, release), `Ball/BallPathPrediction.cs`; root `AiAdapterBehaviour.cs`; `Match/AiActorRules.cs`. |
| Plan row | One packed int (`slot + 1`, kind, arg, action flag), six floats (from XZ, to XZ, start speed, action delay) and the start time. No header besides the revision. Rows 0..7 are the defense's C .. RF; the other eight are spare. |
| Kinds | Station, Move, Field, Cover, Hold, Throw, Carry (run to a base with the ball), and from P2 Backup, Relay, Chase. Hold is also the wait before giving the ball back and the wait on the bag for a runner. |
| Decisions read positions | From the plan table (`RowFeet`), the same closed form the bodies run; the bodies write their feet into one shared array only for the Ball's catch gate. |
| Timer | `replanSeconds` 0.3 s while a ball is on the ground, a throw waits for its release or a ball is carried; a fly an AI goes for is planned once until it lands, one left to a player is checked every `yieldCheckSeconds` 0.5 s. |
| Grounders | `BallPathPrediction.Fill`: the flight model in the air, then the Ball's own ground bounce ([ground bounce](ball-flight-model.md#ground-bounce): the Ball's `groundRestitution` 0.3 / `groundFriction` 0.35, grip included; the adapter's own two fields are no longer read) and an exponential roll (0.23 /s) on the level of home plate. An estimate, corrected by the re-plans. |
| Who goes | The AI with the earliest intercept (every second path sample; at the same sample the nearest to it; the current chaser is kept unless another is 0.3 s earlier). A player of the defense who reaches the path earlier is left the ball (a fly: only with `yieldSeconds` 0.7 s to spare), unless the ball has been slow on the ground for more than 3 s. |
| Covers | 1B: the first baseman, else the second baseman when the first baseman fields. 2B: the second baseman when the ball is played on the left side, else the shortstop. 3B: the third baseman, else the shortstop. Home: the catcher. An AI leaves a base to a player who is the first choice for it. The side is that of the point where the chase meets the ball (a batted ball is still at the plate at the first decision), or of the ball when nobody chases it. |
| A ball just out of reach | See [A ball just out of reach](#a-ball-just-out-of-reach-2026-12-11): `attemptRange` 3 m (0 = never), a serialized field of the director; the nearest point is searched on every second path sample. |
| Throws | See [Receiving a throw](#receiving-a-throw): `ThrowMinSpeed` 3 m/s, `ThrowReceiveRadius` 2.5 m, noted once per flight. |
| Players' positions | Read once per decision (`ReadPlayers`: the defense's players by role, the runners) into fields; the decision itself reads no player, so it is a function of the view, the ball, the plan table and those fields. |
| Late joiner | Receives the plan table as it is and shows every actor where its plan puts it. Base contacts of plans it never saw are not rebuilt: it is right from the next play on (accepted 2026-12-11). |
| Host change | The new host has the table but none of the old host's private state: the fielder on the run goes on from where its plan has it (no jump), covers keep their plans, and a held ball is thrown after a fresh transfer time counted from the takeover (the short stall). |
| Throw choice | With two outs the surest force; else the lead forced runner when its margin is positive; else the surest when better than -0.4 s; then the lead runner off a base (below: their heading base when in time, else the base after it for a runner coming forward); then the return rule. A base the holder reaches before a throw would is carried to. Runner arrival (agreed 2026-12-14): at top speed from the start, `runnerSpeed` 8.0 m/s times the runner's Max Speed perk factor (the adapter's `viewRunnerSpeedFactor`; 1 for a virtual runner), from where the runner is (a virtual runner: from its base at the hit). Acceleration perks and the runner's velocity are not used: the estimate errs on the runner's side. |
| Return rule | A player P within `moundRadius` of the P station gets a throw. Otherwise: practice, or nobody registered as P, drops the ball in place after `returnSeconds`; a match with a P who is away from the mound holds the ball until the P is back. |
| AI catch | Host only, in the Ball's fixed step: each AI of the catch table against `AiPlanRules.InReach` (radius 1 m, shoulder 1.5 m) at its feet; a pitch only by the catcher at the catch plane. No catch sound (no glove). The thrower cannot catch its own throw for 1 s. |
| Base contact | A circle of `baseTouchRadius` 0.3 m around the bag point instead of the base box. The director keeps contact intervals (64 entries) from the plans each client applied; the adapter hands the arrays to the engine once (`aiContact*`). The engine reads no contact that begins after its own time, and the host tells it (`_OnContactsChanged`) when a carried ball's contact began. A client that joined mid-play knows only the contacts of the plans it saw. |
| Body | Its own object stays active and its children are switched (an UdonBehaviour that was never active takes no call). |
| Ability values | Serialized fields of the director (defaults from the fielding balance report). The VVBC config `AiFielding` section is not built yet. |
| Settings UI | The 2 × 8 table is on the Main Menu's Match settings page (where the umpire is claimed and the field mode is switched), each cell a console button (`UmpireConsoleBehaviour.ActAiField`) that steps AUTO (`IfEmpty`) → always → off. |
| Console names | An AI actor is shown as `AI <role>` in the umpire console's log. |

### Implementation stages

1. Match: AI actor ids, duty settings and their console edit, the effective lineup. (Done 2026-12-11: `AiActorRules`, `MatchControllerBehaviour.AiActors.Tests.cs`.)
2. Ball: AI holder (possession, presentation, holder-left), host catch gate, AI throw and drop commands. (Done 2026-12-11: `BallBehaviour.Ai.Tests.cs`.)
3. `Ball/Ai/`: plan rules, the body (motion, ground, socket, Animator hooks), prefab. (Done 2026-12-11.)
4. Director decisions: fielding, covers, throw choice, catcher, returning the ball. (Done 2026-12-11: `AiDirectorBehaviour.Tests.cs`.)
5. Engine: base contact from plans, force outs by AI actors. (Done 2026-12-11: `UmpireEngineBehaviour.AiActors.Tests.cs`.)
6. Scene placement (Ballpark), the settings table in the Main Menu, simulation flows, bandwidth. (Scene, table and flow F7 done 2026-12-11.)
7. Throws taken by their receiver only, covers kept while a throw is in the air. (Done 2026-12-11.)
8. P2: tags and rundowns, retouch plays, relays, back-ups, covers around a player who holds the ball. (Done 2026-12-11: `AiDirectorBehaviour.Tests.cs`, `MatchEventReceiverBehaviour.Tests.cs`, `UmpireEngineBehaviour.AiActors.Tests.cs`, simulation F8.)

## Device test fixes (2026-12-12)

Issues #26 to #38 (parent #25), agreed on 2026-12-12. Where this section differs from the text
above, this section holds. All new values are settings of `AiDirectorBehaviour` /
`AiActorBehaviour` with these defaults.

"Outfield" means more than `infieldRadius` (29 m) from the pitcher's station, measured flat.

### Ability (#31)

| Setting | Before | Now |
|---|---|---|
| `reactionSeconds` | 0.217 s | 0.45 s (outfielders: `outfieldReactionSeconds`, see [below](#the-first-step-and-the-reset-in-practice-2026-12-22)) |
| `maximumSpeed` | 8 m/s | 7.2 m/s (90% of a player) |
| `initialSpeed`, `acceleration`, turn rule | 3 m/s, 6.24 m/s² | unchanged |

From rest a fielder covers about 2.1 m, 7.6 m and 14.0 m in 1 s, 2 s and 3 s after the hit.

### Catcher (#27, #28, #33)

- **Station.** The feet are `catcherStationDepth` (2.44 m) behind the centre of the plate on the
  line from second base through it; the `C` station object is not read unless the setting is 0.
  The pitch catch plane is `catcherCatchDepth` 1.9 m behind the plate (was 1.2 m): pitches
  within about 0.84 m of the plate's centre line are in reach (catch radius 1 m).
- **Cover of home on a hit.** Only when a runner is on second or third, and not before
  `catcherCoverSeconds` (1.5 s) after the hit. Otherwise the catcher stays at its station.
- **A batted ball.** The catcher goes for one it reaches first like any fielder, but starts
  `catcherReactionSeconds` (0.6 s) after the hit instead of `reactionSeconds`.
  A hit that starts within an AI fielder's reach and heads out of it is not caught before it has
  left that reach once or touched the ground (#69,
  [fielding](fielding-system.md#a-hit-that-starts-inside-a-glove)); a foul tip into it is.
- **A runner off a base while the catcher holds the ball.** The catcher runs at a runner only
  within `chaseDistance` (4 m) of the plate. A runner coming home is waited for on the plate.
  A runner heading for another base is thrown behind when somebody receives there and the
  throw is in time (the unchanged rule: throw time no more than the runner's time + 0.4 s);
  otherwise the catcher has no play and the ball goes back to the pitcher.

### Holding runners (#34)

Waiting for the pitch (the ball is dead, or a player pitcher holds it within `moundRadius` of
the pitcher's station) and after a pitch without contact (from the catch of a pitch until the
next pitch or batted ball), the AI fielder of each base a runner holds stands on the bag as
`Cover`: first base the first baseman, third base the third baseman, second base the second
baseman, or the shortstop when the batter stands on the first base side of the plate
(left-handed; a batter not within 3 m of the plate counts as right-handed). During the pitch
itself (ball state Pitch) they go back to their stations. Nothing else is covered in these
phases, no relay man or back-up goes out, and no stand-in covers for a player in that role.
The runners are known only while the play is live. Cost: two more plan sends per pitch with
runners on (one table send is about 320 bytes), far below the 11 KB/s budget.

### Throwing the ball in and back (#26, #29, #35, #36)

- **No play left, holder in the outfield (match).** The ball comes in after `transferSeconds`:
  to the base ahead of the lead runner (second with nobody on; the base after the lead
  runner's otherwise) when somebody receives there or a relay man is out. It never waits in
  the outfield for the pitcher. With neither, the old rule applies (pitcher, or hold).
- **Relay man.** Goes out for every ball played in the outfield more than `relayDistance`
  (30 m, was 45 m) from the expected base, to the middle of the line from the ball to that
  base, no farther than `relayMaxLeg` (40 m) from the ball. Roles and target base unchanged.
- **Outfielder's target.** Straight to the base only when an out is in time there, the base is
  within `relayDistance`, and the ball was not caught `relayDeep` (3 m) or more deeper than
  the outfielder's station (distance from home). In every other case the throw goes to the
  relay man (plan row `Throw`, arg `16 + role`). The throw waits until the relay man is on his
  point before the ball, `relayWaitSeconds` (2 s, the transfer time included) after the catch
  at most; after that it goes straight to the base. Practice keeps the old relay rule for the
  return to the pitcher (direct throw longer than 45 m).
- **Return to the pitcher.** In a match the throw leaves `playReturnSeconds` (2 s) after the
  moment the ball can first go back: no play left, the holder not in the outfield (or nobody
  to throw in to), and the pitcher on the mound. The wait starts again when the pitcher
  leaves the mound. A taken pitch is the same case (2 s after the catch with the pitcher on
  the mound). A holder waiting for the pitcher writes `Hold` with arg 32.
- **Height.** The return throw aims `returnThrowHeight` (1.6 m) above the pitcher's feet
  (was `throwHeight` − 0.3 m = 1.2 m).

### Fences (#30)

When the host writes a row, it casts a ray from the row's start to its target, `fenceProbeHeight`
(1 m) above the ground, against `fenceLayers`. On a hit the target becomes the point
`fenceMargin` (0.5 m) short of the fence (`AiPlanRules.FenceStop`); a target inside the fence
is not changed, so a ball lying against the fence is still reached (catch radius 1 m). The
rule applies to every kind of row. The host keeps the uncut target to compare the next
decision with, so a cut row is not sent again every tick. `fenceLayers` 0 (the default)
switches the check off: the scene must set it to the layers of the fences, walls and backstop.
The ball's path prediction does not model the bounce.

### Overhead icons

Each body may carry a child `Icon` (TextMeshPro + `VRCBillboard`, about 2.4 m above the
feet), wired to `AiActorBehaviour.iconText`; `Tools > VVBC > AI > Place In Open Scene` adds
and wires it. The icon follows the body's plan row, so it needs no sync of its own:

| Row | Icon |
|---|---|
| `Hold` (a play), `Carry`, `Chase` | ball (`iconBallLabel`) |
| `Throw` to a base or a relay man | arrow and the target: `1` `2` `3` `H`, or the role (`SS`) |
| `Throw` to the pitcher before its release, `Hold` with arg 32 | wait (`iconWaitLabel`) |
| anything else, and after the release | hidden |

Only clients whose player fields see them (`viewLocalDefends` from the adapter: the defense's
team in a match; in practice everybody but the batter and the runners), and only with
`showIcons` on. The labels are text until an icon atlas exists (`AiPlanRules.IconTargetCell`
already numbers the cells); the size does not scale with distance yet.

### Throwing motion (#38)

The Animator's `Throw` state is entered by the trigger `throwStartTrigger` (`ThrowStart`), not
by the `Action` parameter. The body sets it once per throw, `throwWindupSeconds` (0.7 s, the
clip's release time) before the plan's release time, or at once when less is left. A plan
rewritten with the same release time (±0.05 s) does not start it again. The ball stays in the
hand socket until the release. A throw that waits (relay, return to the pitcher) therefore
plays the motion once, at its end.

## The first step and the reset in practice (2026-12-22)

Agreed on 2026-12-22. Where this section differs from the text above, this section holds.

### The first step to a batted ball

| Fielder | Reaction time | Setting |
|---|---|---|
| Infielders | 0.45 s | `reactionSeconds` |
| Catcher | 0.6 s | `catcherReactionSeconds` |
| Outfielders (LF, CF, RF) | 0.65 s | `outfieldReactionSeconds` |

- It holds for every batted ball a fielder goes for (`Field`: flies, grounders, hits, an
  infielder's attempt at a ball that passes), in matches and in practice. Covers, relay men and
  back-ups start at once.
- **A body that waits stands still**: no running animation and no turn toward the run before the
  row's start time. It faces where it would after its arrival (home).
- **A fielder on the run waits as well.** Its row is left as it is, so it goes on with that run,
  and the host decides again when the reaction time is over: it then turns for the ball from
  where it is, with the speed it has in the new direction. Before, only a standing fielder waited.
- Who goes for the ball, and where it is met, count each fielder's own reaction time and the
  place it is at when that time is over.
- A ball that comes within the catch range during the reaction time is still caught.
- The outfielders' value makes them slightly weaker than professional ones: from rest they
  cover about 13.7 m, 20.5 m and 27.6 m (catch reach included) under flies of 3 s, 4 s and
  5 s. Top speed, acceleration and initial speed are the same for every fielder.

### The reset of the ball in practice

When a batting pitcher or the automatic knock takes the ball for its next one (the ball state
becomes None), every AI fielder is at its place at once: its station, or the bag of the runner it
holds on. The host writes rows that start where they end, in one table send; no new synced
field. In a match, and with a player pitching (the ball is never staged), nobody jumps.

## Flies: where to wait, and when to leave one to a player (2026-12-27)

Issue #113: outfielders let flies they could catch pass over their heads, or left them to a player
who could not get there. Where this section differs from the text above, this section holds. It is
about batted balls before they first touch the ground; grounders and balls that have landed are
left to players as before.

### Where the fielder waits

- **The prediction flies the ball's own course.** `BallPathPrediction.Fill` computes in steps of
  half a sample; `BallFlightModel.Step` gives the Ball's course with them too
  ([batted ball agreement](batted-ball-agreement.md#part-1-one-course-for-every-fixed-step)). Before,
  the longer steps put a high fly 0.4 to 0.6 m too low where it comes down (#113).
- **It waits where the ball has come down to `catchShoulder` (1.5 m)**, not where it first comes
  within the catch range (2.5 m). Whether a fielder can meet the ball is still decided at 2.5 m, so
  no ball is given up. One that cannot reach the lower point in time goes as far on as it can.
- **A liner is met where it comes into reach, as before.** A ball counts as a fly here when it
  drops from the reach's top to the shoulder within 0.2 s (`AiPlanRules.DropSamples`).

### A fly left to a player

- A fly an AI can catch is left to a player only when the player gets under it at least
  `yieldSeconds` (0.7 s) before it comes down, by the AI's own running model, or is within reach of
  its path without running (a liner straight at them). Otherwise the AI goes, and keeps that fly
  until it lands.
- A fly no AI can catch in the air is left to a player who can, whatever they have to spare.
- **It is checked again every `yieldCheckSeconds` (0.5 s)** from where the player is by then. Once
  they would be too late (less than 0 s to spare, not 0.7: a player waiting under the ball always
  has less than that left at the end) the nearest AI goes for it, and it is not given back.
- Meanwhile the nearest free AI outfielder stands `backupDistance` (6 m) behind the point where the
  ball comes down, as behind an AI. For a fly left to a player this also holds within `backupFrom`
  of home, as long as the ball comes down beyond `infieldRadius` from the mound.
- Limit: a player who stands still close to the point (within about 6 m) is too late only in the
  last second; the AI behind them may then not get there before the ball lands.

Both times are first values, serialized fields of the director. Who goes for each batted ball is
logged as `ai.chase` ([diagnostic log](diagnostic-logging.md)).
