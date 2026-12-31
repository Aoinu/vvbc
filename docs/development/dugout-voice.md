# Dugout voice

Status: approved and implemented 2026-12-24 (device check pending).

A team can talk tactics in its dugout without being heard outside it.

## Rule

Each dugout is one zone. Every client sets how it hears each other player:

| Speaker | Listener | Heard |
|---|---|---|
| in a dugout | in the same dugout | normally |
| in a dugout | anywhere else: field (teammates too), stands, other dugout, streaming room | **not at all** |
| outside the dugouts | anywhere, dugouts included | normally |

- The zone counts, not the team: an opponent or a spectator standing in the dugout hears it.
- Always on, whatever the match state.
- Silence is voice near 0 / far 0. (Gain 0 is not silence: it only adds no boost.) "Normally" is the
  distances of the scene's `WorldSettingsBehaviour`.
- Avatar sounds, the ball, the bat and the crowd are not changed.

## Who is where

`DugoutVoiceBehaviour` (`Runtime/World/`, `NoVariableSync`) keeps, on every client, a local record of
the players inside a zone. There is no synced variable, no `Update` and no polling. The record
changes on these events only:

| Event | Effect |
|---|---|
| A player (local or remote) enters a zone's trigger | in that zone |
| A player leaves a zone's trigger | outside, only if the record still says that zone |
| The local player teleported or respawned | own position looked up once, 3 frames later; the result is sent to the others |
| That message arrives | the sender is in the zone it names |
| A player joined (for a late joiner: every player already here) | position looked up once, `joinCheckSeconds` (3 s) later |
| A player left | forgotten |

One frame after the local player's own zone changed, the behaviour also tells that zone's wall panel (`zonePanels`, in the zones' order): `_OnPageHidden` to the one left and
`_OnPageShown` to the one entered ([dugout roster panel](dugout-roster-panel.md)).

`DugoutVoiceZoneBehaviour` sits on each trigger box and passes its player triggers on; Udon delivers
them only to the collider's own GameObject.

**Why teleports are handled apart.** VRChat documents that a teleport into or out of a collider can
[skip the trigger events](https://creators.vrchat.com/worlds/udon/players/player-collisions/), and
no event tells a client that another player teleported. The team respawn and the bullpen door both
arrive inside a dugout. So the teleported player, who knows, sends the zone itself; the others need
not wait for the new position. The message (`ReceiveTeleport`, one int) is sent only when the
teleport started or ended in a zone. Of several teleports within the 3 frames (a respawn, then the
move to the team's dugout) only the last one is looked up.

**Every teleport that can start or end in a dugout must tell it.** Whatever calls `TeleportTo` sends
`_LocalTeleported` to the behaviour right after: today `TeleportGateBehaviour.teleportListener` and
`RosterPanelBehaviour.teleportListener` (TP and team respawn; **VVBC > Menu** Connect wires it when
the scene has the behaviour, and **Place Dugout Roster Panels In Open Scene** the wall panels'). Wire the field on a new gate, and send the event from any new code that
teleports. Respawns are caught by `OnPlayerRespawn`.

**Looking a position up** compares the player's position with the box. A player already recorded in
the zone stays in it up to `exitMargin` (0.5 m) outside, because the trigger touches the capsule and
the position is its centre. Keep the zones' scale at 1 and the boxes apart from each other.

## Ballpark

`DugoutVoice` (the behaviour) has the children `FirstBase` (zone 1) and `ThirdBase` (zone 2): trigger
boxes on `Ignore Raycast` (it collides with players and does not block interaction rays), turned with
the dugout, 5.55 × 2.8 × 17.6 m: from the inside of the padded rail to the far wall of the
corridor behind the dugout, from 0.25 m below the floor to the ceiling, and between the end walls. The
corridor belongs to its dugout since 2026-12-27: whoever stands there talks with the dugout and is no
longer heard on the field. The bullpen, the camera well and the field side of the rail are outside. The
eight door gates of `DugoutBullpenAccess` ([locomotion](locomotion.md#teleport-gates-and-climbable-fences)),
the menu's roster panel, the two wall panels and the broadcast room's three gates
(they start or end in one of the corridors; `BroadcastBuilder` wires them) and the
[clubhouse](clubhouse.md)'s gate have the behaviour as `teleportListener`.

## Known limits

- A player who teleports into a dugout is heard outside until the message arrives.
- A late joiner missed the earlier messages and depends on the triggers and the one look after the
  join. If a remote player's position has not arrived by then, the record can be wrong.
- A trigger event missed without a teleport is not repaired until that player's next entry, exit or
  teleport that touches a dugout.
- A streamer who stands in a dugout hears it, and so may the stream.

## Logs

One line per change of the record; `source` is `enter`, `exit`, `teleport`, `remote` (a message) or
`join`:

```text
[VVBC-EVT] {"fmt":1,"comp":"voice","ev":"voice.dugout","sv":1,"rt":812,"obs":1,"player":3,"zone":1,"localZone":0,"source":"remote"}
```

## Validation

- T# tests (`DugoutVoiceBehaviour.Tests.cs`): the rule, the box, the record, late exits, which
  teleports are sent. The runner does not model the voice calls, positions or network events.
- ClientSim (`F6_S3` / `F6_S4_DugoutPanel_*`): the corridor and the broadcast room's gates, with the
  wall panels ([dugout roster panel](dugout-roster-panel.md#7-検証)).
- ClientSim (`F6_S1` / `F6_S2_DugoutVoice_*`): the same record on every client after the bullpen door,
  teleports, walking in and out and a late join, with and without latency; the voice distances set.
- ClientSim (`F6_S6_BroadcastRoom_LeadsBackToItsSide`): into the broadcast room from both corridors, and back to the
  same one each time, clear of its walls.
- ClientSim (`F6_S5_DugoutDoors_LeadOutAndBack`): the doors at the ends of both corridors, out and back by
  interaction; walking into one does nothing.
- Real clients, three accounts (same dugout, other dugout, field): silence and recovery when walking
  in and out, the corridor, the broadcast room, TP into and out of the dugout, team respawn, both bullpen gates, climbing the rail, a late joiner with
  players already inside, and how long the voice leaks after a teleport.
