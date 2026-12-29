# Fair / Foul Markers

**Status: design agreed 2026-12-19 (with the user); implementation on `fix/swing-offer-rules`.**

Three small discs on the main field's ground show where a batted ball decided, or could decide,
fair or foul, so that players and the umpire can check the automatic umpire, and so that the
logs measure how far the clients' copies of one batted ball drift apart (issue #64, correction
snapshots, is decided after that measurement).

| Marker | Colour | Where | Whose view | How it reaches the others |
|---|---|---|---|---|
| Landing | blue | the batted ball's first ground contact, or its first touch of a fence, wall or net (whichever is first), below it | the batter's | the batter's network event |
| Crossing | yellow | the first point where the batted ball crosses the straight line through first and third base (in the air: below it) | the batter's | the batter's network event |
| Catch | orange | the first possession of the batted ball (fly or grounder, glove or bare hand, AI fielders included), below it | the fielder's | the ball's own Possession snapshot (nothing new is sent) |

It is a presentation and a diagnostic only: it never changes the ball, a ruling or any synced
state. The [Landing Indicator](landing-indicator.md) (a white predicted circle, a perk) is a
different feature and stays as it is.

## Scope

- The main field's Ball only: one `FairFoulMarkerBehaviour` (`Runtime/Gameplay/Ball/`) placed by
  the scene next to the main HomePlateSet. It is not part of `HomePlate.prefab`, so practice lanes
  have none.
- Every batted flight of that Ball: a normal hit, a bunt and an automatic knock (no knock-specific
  handling: the knock Owner publishes the knock's Hit, so it is the knock's "batter").
- Shown to everyone, always; no switch.

## The batted ball and its batter

A batted ball is identified by its accepted Hit snapshot: the newest `HistoryKindHit` entry of the
Ball's possession history (`CopyPossessionHistory`) whose PitchLineage is the one of the batted
flight this client flies, and that is not the previous batted ball's. Its publisher is the batter
and its server time (the synced Hit stamp, equal on every client) names it. The batter's own hit
is in its history once the hit is accepted (after the Ball ownership arrives); until then the
batted ball is unresolved here and its points wait.

A resent Hit of the same batted ball (an ownership republish) starts the flight again on a client
but keeps its markers: the identity is the same.

## Points

Every client watches its own copy of the batted ball (for the logs; only the batter's are shown):

- **Landing**: the first `_OnBallGroundContact` or `_OnBallObstacleContact` of the batted flight
  (`BattedFlight()`, the same flight sequence), at the ball's position then (`transform.position`,
  what the umpire engine reads in the same events). Later contacts are ignored.
- **Crossing**: every FixedUpdate while the batted ball is tracked, the step from the previous
  position to the current one is tested against the line through first and third base on the
  horizontal plane. The first step that goes from the home side to the far side gives the point,
  interpolated linearly, and its time likewise. Tracking stops at the crossing, at the first
  possession, at a new flight, after `trackMaxSeconds` (20 s) and once the ball has touched the
  ground and moved slower than `restSpeed` (0.05 m/s) for `restSeconds` (0.5 s): a ball short of
  the line (a bunt) has no crossing.
- **Catch**: the first `Possession` entry of the history after the batted ball's Hit with its
  lineage (a recall has none and is not taken for a pitched ball). Its time and position are the
  fielder's published ones.

The engine's own "passing a base" uses the perpendicular to each foul line at its base
(`FairFoulRules.PassFraction`), not this line; the two meet on the foul lines, where it matters
(agreed 2026-12-19).

## Display

- Each disc is the Ball's diameter (its collider radius, no scaling), lying on the home plate's
  horizontal plane (`groundReference`, + `groundOffset` 0.01 m), drawn with `MT_LandingMarker`
  through a `MaterialPropertyBlock` (colour, alphas, outline width).
- Landing and crossing show the batter's points: on the batter's client its own ones once the
  batted ball is resolved, on every other client the ones received.
- Catch shows on every client from its own history.
- **Landing hidden by a catch**: when the catch is known (either order of arrival), the landing is
  hidden if the catch's time is not later than the landing's time by more than
  `catchGroundToleranceSeconds` (0.08 s, keep it equal to the umpire engine's): the engine's rule
  for a catch before the ground (`GroundRelation`: a contact within the tolerance leaves the catch
  standing). It may show for a moment before the catch arrives.
- **Crossing after the catch**: a crossing at or after the catch's time is not shown.
- Everything clears at the next pitch release (`_OnBallPitchReleased`) and when another batted
  ball starts; a Stage (the ball back to the pitcher) keeps them.

The umpire engine decides from the batter's first contact too
([batted ball agreement](batted-ball-agreement.md)). The marker keeps its own event: it needs no
hurry, and `marker.local` against `marker.recv` still measures how the clients differ.

## Network

`FairFoulMarkerBehaviour` is `NoVariableSync` and has one network event,
`MarkerPoint(int kind, Vector3 position, double time, double hitTime)` (`[NetworkCallable]`, at
most 5 per second), sent by the batter to the others for each point it has (landing or fence,
crossing): at most two per batted ball. Nothing is synced: a player who joins later sees the
markers from the next batted ball.

- Sent when the network is not clogged (`Networking.IsClogged`: retried every
  `sendRetrySeconds`, 0.25 s); there is no hurry. Unsent points of a batted ball are dropped (and
  logged) when the markers clear.
- A receiver takes a point when the sender and `hitTime` name the batted ball it shows; a point for
  a batted ball it does not know yet (the event came before the Hit) waits, one per kind, and is
  matched again at every change of the Ball's accepted state; a point for an older batted ball is
  dropped (logged).

## Logs (always, `[VVBC-EVT]`, comp `marker`)

Common: `pitcher`, `pitch` (the lineage; 0 for a knock), `hitBy`, `hitT` (the batted ball, when
known).

| ev | When | Fields |
|---|---|---|
| `marker.physics` | at Start and when `Time.fixedDeltaTime` changes (checked at every batted flight) | `dt` (six decimals) |
| `marker.local` | this client's own landing, fence or crossing | `kind` (`landing` / `fence` / `crossing`), `x` `y` `z`, `t` (server time), `ft` (seconds since this client's flight started), `dt` |
| `marker.send` | the batter sends a point | `kind`, `x` `y` `z`, `t` |
| `marker.recv` | a point arrives | `by`, `kind`, `x` `y` `z`, `t`, `result` (`shown` / `waiting` / `stale`) |
| `marker.catch` | the first possession of the batted ball | `holder`, `publisher`, `x` `y` `z`, `t` |
| `marker.hide` | the landing is hidden by the catch, or the crossing is after it | `kind`, `gap` (catch time minus point time) |
| `marker.drop` | unsent points dropped at a clear | `kinds` |

The umpire engine adds `umpire.fairFoul` on the MatchManager Owner when it decides fair or foul
(and again when a fielder's touch replaces its decision): `decision` (`fair` / `foul`), `basis`
(`landing`, `bag`, `pass`, `settle`, `earlyFoul`, `fence`, `touch`, `timeout`), `x` `y` `z` (the
point that decided), `t`, `pitcher`, `pitch`. An exit of the field and a catch are in
`umpire.ruling` as before.

## Cost

Nothing runs while no batted ball is tracked (the Behaviour disables itself; the Ball's events
still reach it). While one is tracked: one position read and a few float operations per fixed step
on every client, until the crossing, the catch or the rest. Each Ball event is a short handler; a
history copy (16 entries) happens only at a change of the accepted state while the batted ball is
open.

## Verification

T# tests (`FairFoulMarkerBehaviour.Tests.cs`): the crossing (home side to far side, interpolation,
a ball that never reaches the line, the line through rotated bases), the catch-hides-landing rule
at the tolerance's edges, the crossing after the catch, the batted ball's identity (resolved,
resent, a knock after a knock), received points (shown, waiting, stale), the clear at a pitch, the
disc's size and place. ClientSim: the three discs on hits set up by hand, and the logs. Multiple
VRChat clients: the drift measurement (#64).
