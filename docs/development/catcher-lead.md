# Catcher lead

The defense's catcher points a course and picks a pitch type, and sends both to the pitcher on
the main mound, whose course lock takes them when it is free. The pitcher keeps the last word:
the lock is the mound's own ([manual pitching](manual-pitching.md#lock-and-solver)), changed or
released as any other.

Runtime: `Runtime/Gameplay/Ball/CatcherLeadBehaviour.cs` (one per main mound, Manual sync), with
hooks in `ManualPitchBehaviour` (`AttachLead`, `LockToLead`, the report in `Notify`, the release
mark in `EndRelease`). Bullpens have none.

## States

- **FREE**: no course is locked. The pitcher aims with the head cursor as before; the catcher may
  lead. A FREE release pitches to the centre (the default course); the selected type stays.
- **LOCKED**: the mound's lock is solving or ready. The pitcher may change the type or unlock at
  any time (glove-hand trigger, right stick). The catcher cannot change or unlock it, and a lead
  arriving now is refused.
- Any release (a pitch, a pickoff, any other throw from the mound) frees the lock; the selected
  type stays.

## Authority

The pitcher who entered pitcher mode on the main mound first holds the lead's authority (Owner
of the CatcherLead and its occupied bit) until they leave pitcher mode. A second pitcher does not
take it; they take it when it is freed. A new holder starts FREE, with no lead of the previous one.
When the holder leaves the instance, the new Owner keeps it if they are in pitcher mode, else frees
it. Without a holder nobody leads and no lead is kept.

## The catcher

Only the defense's C (`CatcherSourceBehaviour.CatcherPlayerId`, the scene's CatcherAdapter: the
play's roster snapshot while live, the roster while dead) standing behind the plate's rear tip
(`catcherMaxBehind` 3 m, `catcherMaxFront` 0.5 m, `catcherMaxSide` 1.5 m) sees the lead. In VR with
the glove worn they also lead (catcher mode). Who may lead is checked every `catcherCheckSeconds`
(0.5 s) only while a pitcher holds the authority; nothing else runs then. C registration changes
nothing of the pitcher's state; a new catcher sees the published state at once.

Catcher mode:

- **Course**: the glove-hand controller's fingertip ray (tracking X axis, either hand) meets the
  mound's course plane (the plate's front edge, `StrikeZone.plateDepth`); the mound's course
  rectangle clamps it and its cursor smoothing steadies it. Without a hit the last cursor stays,
  but no lead is sent. The ray itself is not drawn.
- **Type**: right stick up and down, one switch per deflection (back to neutral first), wrapping,
  4-Seam at first. The selection is local and not synced. Every type is selectable.
- **Lead**: the glove-hand trigger, while FREE, with a valid ray and the ball not held by this
  player, sends the course and the type (one network event to the Owner). The catcher sees it
  LOCKED at once; the next published state corrects that view.
- While in catcher mode the Main Menu summon ignores the right stick (as in pitcher mode).

Desktop catchers lead nothing; behind the plate they see the published lock.

## Display (local)

| Who | FREE | LOCKED |
| --- | --- | --- |
| Pitcher | the mound's head cursor | the mound's orange cursor, and the type name above it |
| Catcher (behind the plate) | in catcher mode: the ray cursor (white) and the selected type above it | the orange cursor (`lockedCursorColor`, the mound's colour) and the type above it |
| Anybody else | nothing | nothing |

The cursor and the label lie on the course plane, facing their viewer. **REJECTED** replaces the
catcher's label for `rejectedSeconds` (1.5 s) once per lead when the pitcher changes or unlocks a
lock that was exactly the catcher's lead; a release or the pitcher leaving is no rejection, and a
new lead clears it.

## Sync

One `[UdonSynced] int`, Manual, sent by the holder whenever its mound's report changes:

| Bits | |
| --- | --- |
| 0 | occupied (a pitcher holds the authority) |
| 1 | locked |
| 2 | the lock is exactly the catcher's lead (same course to 1 cm and type) |
| 3 | the last lock ended with a release |
| 4-7 | type |
| 8-16 | course h, 1 cm from -2.55 m |
| 17-24 | course v, 1 cm from 0 |
| 25-30 | number of the catcher's last lead (mod 64) |

The lead event (`Lead(int)`, at most 5 per second) carries the type, the course and the lead
number in the same layout. The Owner accepts it only from the defense's C while it holds the
authority and is FREE, and then calls `ManualPitchBehaviour.LockToLead` (same preconditions as the
pitcher's own lock except the head ray: targeting, not calibrating, a usable calibration). A
refused lead re-sends the state as it is, which corrects the catcher's optimistic LOCKED. There is
no timeout, resend, expiry or queue: a lost event leaves the catcher's view until the next state.

## Scene setup

The Ballpark's main mound has a `CatcherLead` child: `manualPitch` = the mound, `catcherSource` =
the scene's CatcherAdapter, `cursor` / `cursorRenderer` = a copy of the mound's cursor, `typeLabel`
= a TextMeshPro. **VVBC > Menu > Connect Unified Menu In Open Scene** wires the Main Menu summon's
`stickUsers` with every mound and every CatcherLead.

## Tests

`CatcherLeadBehaviour.Tests.cs`: packing, the catcher's-lead bit, who may lead, rejection versus
release, the catcher area, the type stick, the lead's preconditions, and the first pitcher keeping
the authority (two clients). `ManualPitchBehaviour.Tests.cs`
(`ACatcherLeadLocksAFreeMoundOnItsCourseAndType`): the mound's lock on a lead. The ray, the
display and the network event need Unity (ClientSim) and devices.
