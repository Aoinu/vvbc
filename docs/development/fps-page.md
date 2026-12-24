# FPS page (Debug / FPS)

**Status: agreed 2026-12-24. Built into the menu and Ballpark and checked in ClientSim;
the check with real clients is still to do.** It replaces the FpsViewer2 tablet, which is removed from
Ballpark.

The Debug category of the [VVBC Main Menu](menu.md) has one page, FPS (page 12, category 6), open to
every player: the local client's frame rate as a graph, and a list of every player with platform,
average and lowest frame rate. It is a display; nothing else reads these values.

| File | Responsibility |
|---|---|
| `Runtime/Profiling/PlayerFpsBehaviour.cs` | One player's measurement and its sync (`VVBCPlayerObjectTemplate/Fps`) |
| `Runtime/Profiling/PlayerFpsRules.cs` | The packed value, when a window is sent, finding a player's object |
| `Runtime/Profiling/FpsPageBehaviour.cs` | The page's view (menu `Logic/Fps`, Sync None) |
| `Runtime/Shaders/VVBCFpsHistory.shader`, `VVBCFpsGraph.shader` | The graph (no Udon) |
| `Editor/PlayerFpsBuilder.cs` | History texture and materials; **VVBC > Menu > Add Fps To Player Object Template** |
| `Editor/UnifiedMenuBuilder.cs` (`BuildFpsPage`) | The page |

It is unrelated to `VVBC_PROFILING` ([runtime profiling](runtime-profiling.md)), which logs and shows
nothing in the world.

## Graph

`Runtime/Textures/FpsHistory.asset` is a 2048 x 1 Custom Render Texture updated every frame by the GPU:
each frame shifts the row by its own duration and writes its rate. It holds the last 4 s up to 150 fps
(`_Seconds`, `_MaxFps` of `MT_FpsHistory`), also while the page is closed, so the graph is there as soon
as the page opens. The builder writes the axis labels from the material: rebuild the menu after
changing it.

## List: measured only while somebody looks

A frame rate changes all the time, so there is no event to send it on. The event is a player opening
the page:

1. The page asks through the viewer's own `Fps` object (`RequestFps`, network event to All: the menu
   itself has no sync and cannot receive one). Every client passes it to its own player's object.
2. That object measures for `LeaseSeconds` (15) after the last request, one delayed event per frame. It
   has no `Update`; objects of other players and idle ones cost nothing.
3. Every `WindowSeconds` (2) it has an average (frames / time) and a lowest rate (1 / the longest
   frame). The first window is sent; a later one only when the average differs by 5 fps or the lowest by
   10 from what was sent last (`PlayerFpsRules.ShouldSend`). While `Networking.IsClogged` it waits
   for the next window: match data comes first.
4. The open page renews the request every 10 s. There is no closing message: a viewer who leaves or a
   lost event cannot keep anybody measuring.
5. When the lease ends the object sends 0 (not measured), so the next look starts from "Measuring..."
   instead of an old value.

The page reads `syncedFps` of each player once a second while shown, and draws the rows that changed.
Several viewers share the same measurement.

Consequences: the list needs about two seconds after opening; what happened to another player before
the page was opened cannot be seen; a player who joins while it is open is asked at the next renewal
(at most 10 s). At most 40 players are listed (the highest PlayerIDs are left out).

## Checks on real clients

- Two or more clients: opening fills the list, closing stops `[VVBC-PROF]` NET lines of
  `PlayerFpsBehaviour` after about 15 s, reopening starts from "Measuring...".
- A viewer who leaves with the page open; a player who joins while it is open.
- The graph in both eyes in VR, and Japanese names in the list.
