# Clubhouse (start room)

Players start in a room of their own, the clubhouse (a locker room), and enter the ballpark through
its double door.

## Rule

- A player who joins stands at the clubhouse's `SpawnPoint`, facing the room: the signs of both doors
  (FIELD and TUTORIAL) are in view.
- The double door under the FIELD sign (interact text `To Field`) moves the player to `FieldArrival`, the
  place where players started before the clubhouse, facing the field.
- A respawn goes to the clubhouse, except for a player registered in a team: `RosterPanelBehaviour` moves
  them on to their team's dugout ([locomotion](locomotion.md), [dugout voice](dugout-voice.md)).
- There is no door back from the field. Respawn is the way.
- The door under the TUTORIAL sign (interact text `To Tutorial`) leads to the [tutorial space](#tutorial-space), whose
  door (`To Locker Room`) leads back to it.

## Ballpark

| Object | What it is |
|---|---|
| `Clubhouse` | root at (-1500, 50, -80), no rotation |
| `Clubhouse/Room` | the prefab `org.vvbc.assets/Runtime/Clubhouse/Prefabs/Clubhouse.prefab`: model, colliders, baked light |
| `Clubhouse/SpawnPoint` | the only entry of `VRCWorld`'s `spawns` |
| `Clubhouse/FieldGate` | `TeleportGateBehaviour` (interact) on a trigger box in front of the double door |
| `Clubhouse/FieldArrival` | the gate's destination, on the field |
| `Clubhouse/ClubhouseLineupBoards` | the pictures on the column's four screens ([below](#screens-on-the-column)) |
| `Clubhouse/TutorialGate` | `TeleportGateBehaviour` (interact) in front of the single door |
| `Clubhouse/TutorialReturn` | where the tutorial space's door leads: in front of the same door, facing the room |

Beside the way to the field stand two scene objects of their own, not children of `Clubhouse`:

- `VVBCMainMenu`, on the wall left of the entrance to the field when one comes from the room. This is its start pose;
  elsewhere it is summoned ([menu](menu.md)).
- `QvPen`, the pens of the white board opposite. Facing the board: the eraser, black and white on its left with the
  buttons for all pens, blue, red and yellow on its right. The other pens and erasers of the prefab are removed from
  the instance.

The assets package holds no VRChat components, so the spawn point and the gate are scene objects beside
the prefab, not inside it.

**Why 1500 m away.**

- Players' cameras draw up to 1000 m (the scene's reference camera). From either place the other one is
  never drawn, without anything to switch on and off.
- Voices carry 300 m (`WorldSettingsBehaviour`). The clubhouse and the ballpark do not hear each other.

**Why exactly there.** The room's own light is baked into its textures, but avatars take theirs from the
scene's light probes, and those are all in the ballpark. Outside them Unity continues the light of the
nearest edge: black or almost black in most directions, an even, soft light (0.30 to 0.32 in the whole
room) at this place. No real-time light is needed, and every avatar shader gets it. **Check this value again
after a new light bake of Ballpark** (the simulation case below does) and move the root if it has gone dark.

The room must stay above the respawn height (−100 m) and more than 1000 m from the stadium's outer wall.

**Dugout voice.** Every gate has the scene's `DugoutVoice` as `teleportListener`.

## Screens on the column

`Runtime/Prefabs/ClubhouseLineupBoards.prefab`: four canvases on the screens of the column, each with one team's
registration. Home's two face the entry, Away's two the other way.

| Board | Faces | Behaviour | Shows |
|---|---|---|---|
| `Home Order` | +X | `BattingOrderBehaviour` | rows 1 to 9: order, position, player; the P in a tenth row |
| `Home Positions` | +Z | `FieldingBoardBehaviour` | the ten positions on the menu's field picture, a name where one is registered |
| `Away Order` | -X | `BattingOrderBehaviour` | as Home |
| `Away Positions` | -Z | `FieldingBoardBehaviour` | as Home |

- They show the roster and nothing else. Nothing is pressed or synced, and they are drawn only when the roster, the
  team names or the team colours change. `BattingOrderBehaviour.match` stays unset, so no batter is lit and no pitches
  are counted, unlike on the stadium's displays.
- An open row or position is empty. Before a team is named the title is HOME or AWAY.
- **VVBC > Clubhouse > Build Lineup Boards** builds the prefab (`Editor/ClubhouseLineupBoardsBuilder.cs`), **Place Lineup
  Boards In Open Scene** stands it under `Clubhouse` and connects it. The poses belong to the model's column: change
  both together.
- The panel's own face is dark and 3 cm behind the picture, because of the depth errors [below](#known-limits).
- The two screens in the room's corners are off.

## Tutorial space

The room for the [tutorial](tutorial.md). What happens in it is that document's.

| Object | What it is |
|---|---|
| `TutorialSpace` | root at (1500, 50, −95), no rotation |
| `TutorialSpace/Room` | the prefab `org.vvbc.assets/Runtime/TutorialRoom/Prefabs/TutorialRoom.prefab` |
| `TutorialSpace/Arrival` | the destination of `Clubhouse/TutorialGate` |
| `TutorialSpace/LockerRoomGate` | `TeleportGateBehaviour` (interact) in front of the room's door |
| `TutorialSpace/Tutorial` | the prefab `org.vvbc.core/Runtime/Prefabs/Tutorial.prefab`: the lessons, their panels and two practice lanes |
| `TutorialSpace/Base` | the field's base, only to look at, with a brighter material (the field's sun does not reach the room) |

It is on the other side of the ballpark, 1500 m from it and 3000 m from the clubhouse, for the same reasons: neither is
drawn or heard from here, and the ballpark's light probes give an even light (0.28 to 0.30 in the whole room). The
colliders' physics materials are overrides on the scene's `Room`, because the assets package does not know the core's.

## Known limits

- The crowd's ambient sound and the umpire's calls are mostly 2D and are heard in the clubhouse too.
- 1500 m from the origin the depth of ordinary shaders is up to a few centimetres off on OpenGL ES (Android,
  Quest), because it has no reversed depth buffer. The room's shaders avoid this. Avatars' shaders cannot be
  changed: in the clubhouse, and only on these devices, thin layers of clothes can flicker. PC (Direct3D 11)
  is not affected. The pens' ink on the white board and the column's pictures use such shaders too.

## Validation

- ClientSim, `F0_S1_Clubhouse_StartAndDoorToTheField` (category `Startup`): a player starts at `SpawnPoint`
  and is lit there; the gate, not the door behind it, is what they point at; it moves only the player who used it;
  a respawn without a team comes back.
- ClientSim, `F0_S1_Tutorial_DoorThereAndBack` (category `Startup`): the tutorial space is far enough from both other
  places, lit and walkable at all four stations; the gates there and back move only the player who used them; a respawn
  goes to the clubhouse.
- T#: `FieldingBoardBehaviour.Tests.cs`, `BattingOrderBehaviour.Tests.cs`.
- ClientSim, `F0_S1_Clubhouse_ScreensMenuAndPens` (category `Startup`): the screens follow a registration and its
  removal; the menu and the pens are in the room and in reach.
- Real clients: drawing on the white board and the look of the ink (Quest), the interaction with the doors, the view of avatars in the rooms, comfort after the teleport,
  and avatars' clothes on Quest.
