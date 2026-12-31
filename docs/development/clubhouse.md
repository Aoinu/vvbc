# Clubhouse (start room)

Players start in a room of their own, the clubhouse (a locker room), and enter the ballpark through
its double door.

## Rule

- A player who joins stands at the clubhouse's `SpawnPoint`, in the middle of the room, facing the door to the field.
- A player who has not been through the tutorial finds the way to the field closed by the
  [guide](#guide-to-the-tutorial), which sends them to the tutorial or lets them pass with SKIP.
- The double door under the FIELD sign (interact text `To Field`) moves the player to `FieldArrival`, the
  place where players started before the clubhouse, facing the field.
- A respawn goes to the clubhouse, except for a player registered in a team: `RosterPanelBehaviour` moves
  them on to their team's dugout ([locomotion](locomotion.md), [dugout voice](dugout-voice.md)).
- There is no door back from the field. Respawn is the way.
- The door under the TUTORIAL sign (interact text `To Tutorial`) leads to the [tutorial space](#tutorial-space). Its
  door under LOCKER ROOM, in front of the first lesson, leads back; its door under FIELD, after the last one, leads
  to `FieldArrival`.

## Ballpark

| Object | What it is |
|---|---|
| `Clubhouse` | root at (-70, -25, 0), no rotation |
| `Clubhouse/Room` | the prefab `org.vvbc.assets/Runtime/Clubhouse/Prefabs/Clubhouse.prefab`: model, colliders, baked light |
| `Clubhouse/SpawnPoint` | the only entry of `VRCWorld`'s `spawns` |
| `Clubhouse/FieldGate` | `TeleportGateBehaviour` (interact) on a trigger box in front of the double door |
| `Clubhouse/FieldArrival` | the gate's destination, on the field |
| `Clubhouse/TutorialGuide` | the board and the arrows for a new player ([below](#guide-to-the-tutorial)) |
| `Clubhouse/TutorialGate` | `TeleportGateBehaviour` (interact) in front of the single door |
| `Clubhouse/TutorialReturn` | where the tutorial space's door leads: in front of the same door, facing the room |
| `Clubhouse/OcclusionArea` | the room's view volume for occlusion culling |

Beside the way to the field stand two scene objects of their own, not children of `Clubhouse`:

- `VVBCMainMenu`, on the wall left of the entrance to the field when one comes from the room. This is its start pose;
  elsewhere it is summoned ([menu](menu.md)).
- `QvPen`, the pens of the white board opposite. Facing the board: the eraser, black and white on its left with the
  buttons for all pens, blue, red and yellow on its right. The other pens and erasers of the prefab are removed from
  the instance.

The assets package holds no VRChat components, so the spawn point and the gate are scene objects beside
the prefab, not inside it.

**Why under the stadium.** The rooms stood 1500 m away until issue #159. So far out a position is only exact to 0.1 mm
and rounding shows: held things and avatars shake. Now both rooms are within 100 m of the origin, below the field.

- Nothing of the stadium reaches them: the clubhouse is clear of the broadcast desk's room under the mound, and
  their ceilings are below the ground and the foundations.
- What is drawn. `RoomsOcclusionCeiling`, a slab of 400 x 5 x 400 m between the rooms' ceilings and the floor of the
  broadcast room (y −18 to −13), hides the stadium from the rooms and the rooms from the field; `OcclusionArea` under
  `Clubhouse` and `TutorialSpace` let the cameras of the rooms use it. **Bake again after moving a room, the slab or the
  stadium** (Window > Rendering > Occlusion Culling). About 300 to 490 of the stadium's 1300 renderers in view, its
  distant crowd and seats, remain in a room's frustum.
- **Nothing of the rooms may be `Occluder Static`, and no box may stand around a room.** Both were tried: with a closed
  shell around the camera Unity loses lockers, sofas and panels on the far side of the same room.
- Voices carry 300 m (`WorldSettingsBehaviour`), so the clubhouse, the tutorial and the field hear each other. That was
  accepted with the move; [dugout voice](dugout-voice.md) is as before.

**Light on avatars.** The room's own light is baked into its textures, but avatars take theirs from the scene's light
probes, and those are all in the ballpark. Below them Unity continues the light of the nearest edge. **Check it again
after a new light bake of Ballpark** (the simulation case below does).

The rooms must stay above the respawn height (−100 m).

**Dugout voice.** Every gate has the scene's `DugoutVoice` as `teleportListener`.

## Guide to the tutorial

`Runtime/Prefabs/TutorialGuide.prefab`, `TutorialGuideBehaviour` (Sync Method None): a board as wide as the way to the
field, with a collider behind it, and arrows on the floor from there to the tutorial's door.

- It is there for a player until they press **SKIP** or the Perk lesson's last page comes up. The other three lessons may
  be open, and steps of the Perk lesson passed over with its own Skip count too.
- Each player has their own; it is not synced. What ended it is kept in `PlayerData` (`vvbc.tutorial.guide` = 1), so it is
  not there on the next visit. A player who had done the Perk lesson before the guide existed (`vvbc.tutorial.done4`)
  does not see it either.
- Until the saved data is read the way is open: a returning player never meets the board.
- Its first row chooses the language: a flag and the language's own name for Japanese, English and Korean, the one in use
  marked. It is the menu's own setting ([Languages](menu.md#languages)), so everything changes with it, it is kept as before,
  and a change in the menu shows here. A player who chooses nothing keeps VRChat's language. Choosing does not close the board.
- The Perk panel tells it (`TutorialPanelBehaviour.finishListener`, `_OnTutorialFinished`). Nothing runs between events.
- The room's menu and pens stand behind the board; the menu can be summoned anywhere.
- **VVBC > Tutorial > Build Guide** builds the prefab, **Place In Open Scene** stands it under `Clubhouse` and connects it
  (`Editor/TutorialBuilder.cs`). Its texts are in `Editor/MenuTexts.tsv` (`tut.guide*`). The poses belong to the room's
  model: change both together.

The screens in the room's corners are off. The column with the four screens in the middle of the room is gone, and with
it `ClubhouseLineupBoards` and `FieldingBoardBehaviour`.

## Tutorial space

The room for the [tutorial](tutorial.md). What happens in it is that document's.

| Object | What it is |
|---|---|
| `TutorialSpace` | root at (74, −25, −60), no rotation |
| `TutorialSpace/Room` | the prefab `org.vvbc.assets/Runtime/TutorialRoom/Prefabs/TutorialRoom.prefab` |
| `TutorialSpace/Arrival` | the destination of `Clubhouse/TutorialGate` |
| `TutorialSpace/LockerRoomGate` | `TeleportGateBehaviour` (interact) in front of the door to the locker room |
| `TutorialSpace/FieldGate` | `TeleportGateBehaviour` (interact) in front of the door to the field; destination `Clubhouse/FieldArrival` |
| `TutorialSpace/OcclusionArea` | the room's view volume for occlusion culling |
| `TutorialSpace/Tutorial` | the prefab `org.vvbc.core/Runtime/Prefabs/Tutorial.prefab`: the lessons, their panels and two practice lanes. The lanes' `partsPrefab` is the ballpark's variant without marks: the plate and the batter's boxes belong to the room's floor, and there is no catcher's box |
| `TutorialSpace/Base` | the field's base, only to look at, with a brighter material (the field's sun does not reach the room) |

It is under the other side of the ballpark, for the same reasons as the clubhouse. The
colliders' physics materials are overrides on the scene's `Room`, because the assets package does not know the core's.

## Known limits

- The crowd's ambient sound and the umpire's calls are mostly 2D and are heard in the clubhouse too.
- Quest (OpenGL ES) has no reversed depth buffer. The room's shaders work around it; since the rooms are near the
  origin, ordinary shaders (avatars, the pens' ink) are no worse off here than on the field.

## Validation

- ClientSim, `F0_S1_Clubhouse_StartAndDoorToTheField` (category `Startup`): a player starts at `SpawnPoint`
  and is lit there; the gate, not the door behind it, is what they point at; it moves only the player who used it;
  a respawn without a team comes back.
- ClientSim, `F0_S1_Tutorial_DoorThereAndBack` (category `Startup`): both rooms are near the origin and below the field;
  the tutorial space is lit and walkable at all four stations; the gates there, back and to the field move only the
  player who used them; a respawn goes to the clubhouse.
- ClientSim, `F0_S1_Tutorial_GuideBoard` (category `Startup`): the board closes the way for each player until their own
  SKIP or the end of their own Perk lesson, and that is kept.
- ClientSim, `F0_S1_Clubhouse_MenuAndPens` (category `Startup`): the menu and the pens are in the room and in reach, and
  the menu has left its root.
- T#: `TutorialGuideBehaviour.Tests.cs`.
- Real clients: drawing on the white board and the look of the ink (Quest), the interaction with the doors, the view of avatars in the rooms, comfort after the teleport,
  and avatars' clothes on Quest.
