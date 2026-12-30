# Catcher lead

The defense's catcher points a course and picks a pitch type, and sends both to the pitcher on
the main mound, whose course lock takes them when it is free. The pitcher keeps the last word:
the lock is the mound's own ([manual pitching](manual-pitching.md#lock-and-solver)), changed or
released as any other.

Runtime: `Runtime/Gameplay/Ball/CatcherLeadBehaviour.cs` (one per main mound, Manual sync), with
hooks in `ManualPitchBehaviour` (`AttachLead`, `LockToLead`, `UnlockLead`, the report in `Notify`,
the release mark in `EndRelease`, the click forwarded by `CancelTriggerPress`). Bullpens have none.

## States

- **FREE**: no course is locked. The pitcher aims with the head cursor as before; the catcher may
  lead. A FREE release pitches to the centre (the default course); the selected type stays.
- **LOCKED**: the mound's lock is solving or ready. The pitcher may unlock at any time (glove-hand
  trigger) but cannot change the type while locked (the right stick is refused, decided
  and implemented 2026-12-14; see
  [manual pitching](manual-pitching.md#selection-and-type-tooltip)): to pitch another type than the
  lead's, the pitcher unlocks, switches and locks again. A lead arriving now is refused. The
  catcher may take back a lock that is still exactly their own lead (see [Cancel](#cancel)), and
  then lead again; a lock the pitcher made or changed is not theirs to end. A lead's lock now
  changes only through the repertoire's forced return to the 4-Seam.
- Any release (a pitch, a pickoff, any other throw from the mound) frees the lock; the pitcher's
  selected type stays, the catcher's goes back to 4-Seam.

## Authority

The pitcher who entered pitcher mode on the main mound first holds the lead's authority (Owner
of the CatcherLead and its occupied bit) until they leave pitcher mode. A second pitcher does not
take it; they take it when it is freed. With [rubber contact](manual-pitching.md#rubber-contact) pitcher
mode here means standing ready on the mound, with or without the pivot foot on the pitcher's plate: the catcher leads,
cancels and is refused before the pitcher takes the plate, the lock outlives stepping off, and the feet
never change the authority or cause a send. A new holder starts FREE, with no lead of the previous one.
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
- **Type**: right stick up and down, one switch per deflection (back to neutral first), wrapping.
  The selection is local and not synced. It starts at 4-Seam and goes back to 4-Seam at every
  release the catcher's client sees (`ReleaseSeen`): the catcher chooses anew for each pitch. The
  pitcher's own selection is not touched.
- **Repertoire** (implemented 2026-12-14, device check pending): with the perk system the catcher
  selects only from the repertoire of the pitcher who holds the lead's authority (the
  CatcherLead's Owner), cycling in its slot order, read from that player's synced `Perks`
  ([Pitch Repertoire](player-perks.md#pitch-repertoire-pitching-ids-2061--2071-2073)). The
  catcher's client finds it when the holder changes and follows its `_OnPerksChanged`; a selected
  type that leaves the repertoire goes back to 4-Seam (always in it). Without a holder or without
  the perk system every type is selectable as before. The Owner refuses a lead whose type is not
  in the pitcher's repertoire (a stale view), as a refused lead (REJECTED).
- **Lead**: the glove-hand trigger, while FREE, with a valid ray and the ball not held by this
  player, sends the course and the type (one network event to the Owner). The catcher sees it
  LOCKED at once; the next published state corrects that view.
- **Cancel**: see below.
- A trigger press acts `ClickWindowFrames` + 1 frames (3) after it went down, and not at all when
  a menu click came within that window (or earlier in the same frame): the press that clicks a
  Main Menu button leads and cancels nothing. The click reaches the lead through the mound's
  `CancelTriggerPress` (the navigation's click observer and the Manual Pitch page's buttons, as
  for the pitcher's own trigger).
- While in catcher mode the Main Menu summon ignores the right stick (as in pitcher mode).

Desktop catchers lead nothing; behind the plate they see the published lock.

### Cancel

Decided 2026-12-11 (issue #17). While the published lock is exactly the catcher's last lead
(`FromCatcherBit`, the same lead number), or while that lead is still unanswered, the glove-hand
trigger takes it back instead of leading:

- The catcher's client sends the same `Lead` event with `CancelBit` (bit 0 of the payload) and the
  lead's number; no other event exists, and both share the 5 per second limit.
- The catcher sees the white preview again at once and no REJECTED for it. A cancel that was lost
  is sent again by the next press, as long as the lock is still theirs.
- The Owner accepts it only from the defense's C, while it holds the authority and its lock is
  still that lead (`CancelAcceptable`), and calls `ManualPitchBehaviour.UnlockLead` (the pitcher's
  own unlock, then the report). A refused cancel re-sends the state as it is.
- A cancel is accepted at any time, also during the pitching motion (the start and the end of a
  motion cannot be told reliably).
- A lock the pitcher changed (`FromCatcherBit` gone) cannot be cancelled by the catcher.

## Display (local)

| Who | FREE | LOCKED |
| --- | --- | --- |
| Pitcher | the mound's head cursor and its type tooltip | the mound's orange cursor and its locked type tooltip |
| Catcher (behind the plate) | in catcher mode: the ray cursor (white) and the selected type's tooltip | the orange cursor (`lockedCursorColor`, the mound's colour) and the locked type tooltip |
| Anybody else | nothing | nothing |

The cursor and the tooltip lie on the course plane, facing their viewer. **REJECTED** replaces the
catcher's tooltip for `rejectedSeconds` (1.5 s) once per lead when the pitcher changes or unlocks a
lock that was exactly the catcher's lead; a release or the pitcher leaving is no rejection, and a
new lead clears it. Since the stick cannot change a locked type, a change is only the
repertoire's forced 4-Seam; in practice REJECTED follows an unlock.

**Tooltip and outline** (decided and implemented 2026-12-14; scene leads get it from
`VVBC/Manual Pitch/Add Type Tooltip To Catcher Leads In Open Scene`; replaces the plain `typeLabel`
text). The catcher's display uses the pitcher's parts
([type tooltip](manual-pitching.md#type-tooltip), outlined reticle):

- The CatcherLead's `cursor` is a copy of the mound's `Cursor` **with its `TypeTooltip`**, so the
  tooltip is a child of the catcher's cursor and moves, turns and hides with it. It scales with the
  CatcherLead's `cursorSize` (0.12): about 0.07 x 0.03 m, a code cap height of about 1.6 cm, read
  from 1 to 1.5 m (about 0.6-0.9°). To be tuned on devices.
- The same texts (code, `REJECTED`) and colours: FREE preview as the pitcher's FREE, LOCKED as the
  pitcher's Locked (padlock shown), **REJECTED** a red panel (0.78, 0.16, 0.16, 1) with white text
  and no padlock, the panel stretched to fit the word (`rejectedPanelWidth` 1.5 times the prefab
  width on `Border` and `Fill`, set only when REJECTED starts or ends) and the text area widened to
  that panel less 0.05 m on each side and centred (`RejectedTextWidth`; the prefab's area, right of
  the padlock, comes back after it). No Denied state: the catcher's stick has no lock to
  refuse.
- Written only when the shown state, type or REJECTED changes, as `Show` does now; `labelOffset`
  and `labelFontSize` are removed (the prefab sets size and place). `typeLabel` becomes the
  tooltip's references, also found under `cursor` at `Start` by path.
- The pitcher's side of the CatcherLead shows nothing any more: a lead's lock is the mound's
  lock, and the mound's own tooltip shows its type, on the main mound and on bullpens alike.
  `Show` drops the pitcher's branch (`pitcher` hides everything).
- The reticle's outline comes with the shared `reticle.png` (see
  [manual pitching: course](manual-pitching.md#course)).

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
| 25-30 | lead number (mod 64): the catcher's last lead, one more after every release |

The lead event (`Lead(int)`, at most 5 per second) carries the type, the course and the lead
number in the same layout (bit 0 set: a [cancel](#cancel) of that number). The Owner accepts a
lead only from the defense's C while it holds the authority and is FREE, and then calls
`ManualPitchBehaviour.LockToLead` (same preconditions as the pitcher's own lock except the head
ray: targeting, the release plate not being moved). A refused lead re-sends the state as it
is, which corrects the catcher's optimistic LOCKED.

There is no timeout, resend, expiry or queue. A lost lead leaves the catcher's optimistic view
only until one of these: the next state (every release publishes one, because the lead number
goes up with it, so the FREE state after a release always differs from the one before), the
catcher's own cancel, or entering catcher mode again.

Diagnostics (`[VVBC-EVT]`, component `lead`): `lead.lead` and `lead.cancel` with `action`
`send` (catcher), `accept` / `refuse` (Owner), and `lead.state` with `publish` (Owner) and `seen`
(the catcher's client), each with the state's fields.

## Scene setup

The Ballpark's main mound has a `CatcherLead` child: `manualPitch` = the mound, `catcherSource` =
the scene's CatcherAdapter, `cursor` / `cursorRenderer` = a copy of the mound's cursor, `typeLabel`
= a TextMeshPro (planned: the copy includes the mound cursor's `TypeTooltip`, which replaces
`typeLabel`; see [Display](#display-local)). **VVBC > Menu > Connect Unified Menu In Open Scene** wires the Main Menu summon's
`stickUsers` with every mound and every CatcherLead.

## Tests

`CatcherLeadBehaviour.Tests.cs`: packing, the catcher's-lead bit, who may lead, rejection versus
release, the catcher area, the type stick, the lead's preconditions, the cancel (catcher and
Owner side), every release publishing a new state and resetting the catcher's type (two clients),
the menu click window, and the first pitcher keeping the authority (two clients). `ManualPitchBehaviour.Tests.cs`
(`ACatcherLeadLocksAFreeMoundOnItsCourseAndType`): the mound's lock on a lead. The ray, the
display and the network event need Unity (ClientSim) and devices. With the tooltip change: a test
that the pitcher's stick keeps a lead's lock and type (no REJECTED), and the rejection tests reach
REJECTED by an unlock.
