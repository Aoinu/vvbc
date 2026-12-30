# Batted ball agreement between clients

Issue #125, design agreed 2026-12-29 (it takes up the correction snapshot of #64). A batted ball is
simulated by every client itself. The batter's client is the reference: the others fly the same
course before the first contact (part 1), and where a contact still comes out differently they
follow the batter's (part 2). The timing may differ by the network delay; the course, the contact
and the ruling may not.

Before this, a ball at the very top of the outfield fence hit it on the batter's client
(50.096, 4.110, -100.773) and landed behind it on another: a home run for one, a ball in play for
the other.

## Part 1: one course for every fixed step

VRChat runs the physics at the display's refresh rate (72 to 144 Hz). A semi-implicit Euler step is
half a step late in position, so the same launch gave a course that depended on the client: a fence
shot (50 m/s, 28.4 degrees, 112 m) passed the fence at 5.26 m with 72 Hz, 5.38 m with 90 Hz and
5.56 m with 144 Hz.

The course of the flight model is now **defined as the one of `BallFlightModel.ReferenceStep`**
(1/90 s), and every other step reproduces it. With 1/90 s nothing changes, bit for bit; the
tuning (presets, solvers, bounces) stays valid.

With `h` the step, `H` the reference step and `a(v)` the whole acceleration, gravity included:

```text
model (BallFlightModel.Step), state.velocity = the reference velocity v
    a  = a(v + a(v) (h - H) / 2)
    v' = v + a h
    x' = x + (v' - a (h - H) / 2) h

Rigidbody, whose velocity b is the mean velocity of the last step
    launch:       b = v - a(v) (h - H) / 2
    every step:   force a(b + a(b) (h - H) / 2) - g
```

- Snapshots, schedules, solvers and predictions all hold the **reference velocity**: what is
  published and what a solver returns has the same meaning on every client.
- Only the Rigidbody holds `b`. `BallFlightModel.BodyVelocity` and `ReferenceVelocity` convert.
  The difference is at most 0.03 m/s at 72 Hz and 0.06 m/s at 144 Hz, so it is converted where a
  whole flight follows from it (a launch, a prediction from the flying ball) and not where a speed is
  only shown, compared or used within one step (bat contact, strike crossing, sounds).
- The wake is not part of the launch conversion (below 2 mm at the plate).
- Solvers and predictions step with `ReferenceStep`, whatever the client's step: the plain step is
  then enough. A catch-up keeps the client's own step, the grid its Rigidbody continues on.
- The batter's client catches up too, from the contact to the step in which it is known (24 to
  82 ms), by the receivers' rule: whole steps, up to the last one before the ground (issue #160;
  before, a ball hit down was placed under the field, and the others followed it).
- A ground bounce is computed as before. It happens at a different phase of the step on every
  client, so what follows a bounce still differs a little: part 2.

Calculated spread between 50 and 144 Hz: 2 mm in height at the fence and in carry (before: up to
0.6 m and 0.7 m). It applies to every flight: pitches (before: 1 to 2 cm at the plate), throws, hits
and knocks.

## Part 2: the batter's contact decides

What still differs: the bounce phase, the fence contact resolved by PhysX, a frame rate below the
refresh rate, a late or cut catch-up.

### What is sent

`BallBehaviour.BattedFact(int kind, bool grounded, Vector3 position, Vector3 velocity, Vector3 spin,
double time, double hitTime)`, a network event from the batter to the others, sent at once. The batter is
the publisher of the Hit (for an automatic knock its Owner). At most two per batted ball:

| kind | When, on the batter's client | position, velocity, spin |
|---|---|---|
| `FactGround` 1 | the first contact of the batted flight is the ground | the ball right after the bounce |
| `FactObstacle` 2 | the first contact is a fence, a wall or a net | the ball right after the contact |
| `FactExit` 10 + the exit's kind | its umpire engine found the ball leaving the field ([zones and poles](automatic-umpire.md#out-of-play)) | the exit point, the ball's velocity and spin then |

`grounded`: the ball had touched the ground before (an exit). The exit is needed because a ball that
passes over the fence has no contact to send. For it the batter's own umpire engine samples the
batted ball as the MatchManager Owner's does; it rules nothing.

A receiver matches a fact to its batted ball by sender and `hitTime`. A fact that arrives before
its Hit (a ball hit into the ground at the bat bounces before the Hit is sent) is kept (the newest one) and used when the Hit starts. Nothing is synced: a player who joins later flies the
Hit alone.

### The ball

A receiver compares the batter's contact with the first contact of its own ball:

| The receiver's own ball | Answer |
|---|---|
| touched the same kind of thing within `factDistance` (0.3 m), and left it within `factSpeed` (1 m/s) of the batter's velocity | nothing |
| touched something else, or elsewhere, or left differently | takes the batter's state |
| has touched nothing `factWaitSeconds` (0.1 s) after the fact | takes the batter's state |
| an exit without a contact before it: its own ball has touched something | takes the batter's state |
| is held, or no batted flight any more | nothing: a catch made meanwhile stands |

"Takes the batter's state": advanced by its age like a received snapshot, on the client's own step
grid, up to the next ground contact, and not through anything else: where the ball meets another
surface within its age (the step on top of a fence and the wall behind it), it starts before that
contact, late by the rest. The flight goes on (same `flightSequence`): listeners are not told of
a new batted ball, and the jump is not swept for a catch. It is a visible jump of about the network
delay's flight, at a contact, only where the clients disagreed.

### The umpire

The ruling is the MatchManager Owner's as before, from the batter's facts where they arrive:

- A ground or fence contact replaces what the Owner's own ball decided by its first contact, and
  drops an exit its own ball made.
- An exit replaces the Owner's own exit, and drops a contact its own ball made when the batter's had
  none.
- After a fact the Owner's own ball makes no exit any more: the batter's client tells of one.
- Everything else (a bag, passing a base, rest, early foul, a fielder's touch) stays with the
  Owner's own ball, which follows the batter's.
- Nothing waits longer than today: the decisions concerned already wait `decisionDelaySeconds`
  (0.5 s), and the facts took 0.08 s (median) to 0.15 s (longest) in the log of issue #125. No fact by then (the
  batter left): the Owner's own ball decides, as before. A ruling made is never taken back.

A batter who is the MatchManager Owner needs no fact: its own ball is the reference already.

### Cost

One or two events of about 100 bytes per batted ball. The batter's client samples its batted ball
(`trackIntervalSeconds`) until its fair / foul is known and it has left the field or come to rest. The other
clients run nothing but one short check per fact.

### Logs

`[VVBC-EVT]`, comp `ball`: `ball.factSend` and `ball.factRecv` (`kind`, position, `t`, `hitT`), `ball.factAlign`
when a ball took the batter's state (`gap` in metres, -1 without an own contact). `umpire.fact` on the Owner when a fact
changed its decision or exit.

## Not covered

- Throws: their receivers are usually their targets, and a catch decides.
- Later bounces and the roll after the first contact: from the same state they differ by centimetres.

## Verification

- T# tests: the step's course at 50 to 144 Hz against the reference, the body's course, the
  answer table above, the engine's facts.
- Simulation (`FlightSync`): the same launch at 72, 90 and 144 Hz; a receiver whose ball is made to clear
  the fence the batter's hits, and the reverse: the balls and the ruling follow the batter.
- Devices: in the logs `marker.local` and `marker.recv` agree in kind, and `ball.factAlign` is rare.
