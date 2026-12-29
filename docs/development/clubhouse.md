# Clubhouse (start room)

Players start in a room of their own, the clubhouse (a locker room), and enter the ballpark through
its double door.

## Rule

- A player who joins stands at the clubhouse's `SpawnPoint`, facing the room: the signs of both doors
  (FIELD and TUTORIAL) are in view.
- The double door under the FIELD sign (interact text `To Field`) moves the player to `FieldArrival`, the
  place where players started before: in front of the main menu.
- A respawn goes to the clubhouse, except for a player registered in a team: `RosterPanelBehaviour` moves
  them on to their team's dugout ([locomotion](locomotion.md), [dugout voice](dugout-voice.md)).
- There is no door back from the field. Respawn is the way.
- The door under the TUTORIAL sign does nothing yet. The tutorial space is a separate task.

## Ballpark

| Object | What it is |
|---|---|
| `Clubhouse` | root at (-1500, 50, -80), no rotation |
| `Clubhouse/Room` | the prefab `org.vvbc.assets/Runtime/Clubhouse/Prefabs/Clubhouse.prefab`: model, colliders, baked light |
| `Clubhouse/SpawnPoint` | the only entry of `VRCWorld`'s `spawns` |
| `Clubhouse/FieldGate` | `TeleportGateBehaviour` (interact) on a trigger box in front of the double door |
| `Clubhouse/FieldArrival` | the gate's destination, on the field |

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

**Dugout voice.** The gate has the scene's `DugoutVoice` as `teleportListener`, like every other gate.

## Known limits

- The crowd's ambient sound and the umpire's calls are mostly 2D and are heard in the clubhouse too.
- 1500 m from the origin the depth of ordinary shaders is up to a few centimetres off on OpenGL ES (Android,
  Quest), because it has no reversed depth buffer. The room's shaders avoid this. Avatars' shaders cannot be
  changed: in the clubhouse, and only on these devices, thin layers of clothes can flicker. PC (Direct3D 11)
  is not affected.

## Validation

- ClientSim, `F0_S1_Clubhouse_StartAndDoorToTheField` (category `Startup`): a player starts at `SpawnPoint`
  and is lit there; the gate, not the door behind it, is what they point at; it moves only the player who used it;
  a respawn without a team comes back.
- Real clients: the interaction with the door, the view of avatars in the room, comfort after the teleport,
  and avatars' clothes on Quest.
