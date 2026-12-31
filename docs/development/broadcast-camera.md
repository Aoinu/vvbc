# Broadcast camera

Status: **implemented** (designed 2026-12-15, decisions D1–D7 settled). Where the text below and the
code differ, a note marked "as built" or with a later date says so.

A TV-style broadcast of a match: cameras placed around Ballpark and switched by an automatic
director (or by hand) render into a RenderTexture, a score bug and batter captions are drawn on
top, and the result is shown full-frame in the user's VRChat camera (any mode) or on the desktop
screen, from where OBS or any other tool records or streams it.

## Requirements (agreed 2026-12-15)

| # | Requirement |
|---|---|
| R1 | Automatic director by default; a manual mode (desktop keyboard shortcuts + a switcher desk in the hidden room). |
| R2 | Camera positions and shots modelled on NPB broadcasts (MLB conventions where NPB sources are silent), as complete as practical. |
| R3 | Score bug (inning, score, B-S-O, runners, pitch count) and batter caption (batting order, position, name). Player display names shown; caption text English only, names in any script. Replay: not in v1. |
| R4 | Usable by participating and non-participating players. **Off by default with zero runtime cost**; a streamer starts it, and it runs only on that client (local, no sync). |
| R5 | Fit shader: a VRChat camera placed inside a designated volume shows the feed filling its frame, in every camera mode. On desktop, the feed also fills the normal screen while the player stands in that volume (2026-12-23, [Desktop full-screen](#desktop-full-screen)). |
| R6 | 1920×1080 default; selectable 4K / 1080p / 720p; the RenderTexture is created dynamically (none while off). |
| R7 | Audio: a hidden streaming room under the mound; the streamer's listener stays there (or the VRChat camera's *Audio from Camera*). Participating streamers fix their VRChat camera in the room and use *Audio from Camera* (D1). |
| R8 | UI, menus, batting result panel, practice markers and switches never appear in the feed. |
| R9 | Room for an in-world screen later (not v1). PC only. Ballpark only (TestStadium is no longer maintained). |
| R10 | Cinemachine is added as a dependency of `org.vvbc.core` at implementation time. Implemented: Cinemachine 2.9.7 already comes with `com.vrchat.worlds`, so only the `Cinemachine` assembly reference was added to `VVBC.Runtime` and `VVBC.Editor` (2026-12-16). |

## Research summary

Broadcast practice (sources: Sun TV / Kobe Shimbun 2024, NiTRo 2015, Digi-C 2024, TV Technology
"Directing Baseball", Slate 2009, SVG 2026):

- NPB core: **center camera** (beside the back screen, mid height, ~100x telephoto), a **high
  ball-follow camera** (1B side upper stand or behind home), and **low 1B / 3B dugout cameras**
  that split batter and pitcher by the batter's side. 4 cameras for farm games, ~8 for a regular
  Hanshin home game, up to ~15 for large OB vans.
- Center camera offset: MLB parks mostly sit 10–15° toward left-center at 3–9 m, so the pitcher
  does not hide batter and catcher; dead center needs ≥ ~14 m.
- Low cameras: for a right-handed batter the 1B low camera takes the batter and the 3B low
  camera the pitcher (mirrored for a left-handed batter); if both want the same subject the
  batter wins. Runners are handed between the low cameras ("leapfrog").
- During the pitch: center camera only. Batted ball: high follow camera, wide enough to keep the
  diamond and runners; switching to the fielder close-up before the catch is a director's choice.
  Plays at the plate: high-home or a low camera (directors disagree).
- Cutaways (dugout, bullpen) only when the shot can be back on pitcher/batter before the next pitch.
- Graphics: NPB shows the count as **BSO** since 2010; score bug in a top corner; pitch count
  is broadcaster-dependent. No primary source on NPB caption timing; the usual practice (inferred)
  is a lower-third caption on the batter close-up as the batter steps in, removed before the first pitch.

VRChat (sources: creators.vrchat.com shader globals / VRCCameraSettings / camera dolly, VRChat
patch notes 2020.4.1, 2021.3.2, 2024.4.1, 2025.1.3, feedback.vrchat.com, community gimmicks
LiveDimensions ScreenSpace-CameraOverride, NickAcPT vrchat-3d-capture, lereldarion unity-shaders,
VRChatCameraWorks, PZCameraSystem, FanCam):

- Cinemachine was allowlisted for SDK3 worlds with Udon nodes (2020.4.1); the client ships 2.8.x.
  It is missing from today's allowlist page (assumed an omission; to be verified on a test upload).
  Community Udon code toggles `CinemachineVirtualCamera` GameObjects/`enabled`, sets `Priority`
  and `LookAt`. **Whether T# (Tsukimi 0.10.x) can reference these types is unverified.**
- Shader globals: `_VRChatCameraMode` (0 normal, 1 VR handheld, 2 desktop handheld,
  3 screenshot), `_VRChatMirrorMode`, `_VRChatPhotoCameraPos/Rot`, `_VRChatScreenCameraPos/Rot`.
  Known bugs: the mode set on the main camera in VR stream mode (status unclear), the mode reset
  to 0 with Spout when the camera UI is closed (fix announced 2025-09). **A position test is
  therefore the primary condition, the mode only a secondary one; mirrors must be excluded.**
- `VRCCameraSettings.PhotoCamera` gives Udon the user's camera `Active`, position, rotation,
  pixel size, aspect and FOV (null in ClientSim). Stream vs. photo is not distinguishable.
- *Audio from Camera* exists for Stream / Drone / Spout since 2025.1.3, without a dolly.
  Spout stream resolution is configurable 720p–4K.
- Full-screen technique used by the community: a clip-space quad (`ZTest Always`, Overlay queue)
  with bounds kept inside the view; aspect by `_ScreenParams` vs. the texture.
  Desktop full-screen: a camera with a higher depth and Target Eye None, or a screen-space canvas.

## Structure

```
BroadcastSystem (Ballpark, inactive by default)
├── Rig
│   ├── CinemachineBrain camera  → RenderTexture (program feed, no UI layers)
│   ├── Graphics camera          → same RenderTexture, depth-only clear, UI layer only, short far clip
│   └── Virtual cameras C1…Cn    (Cinemachine, Follow/LookAt targets set by the director)
├── Director        (T#: chooses the shot; auto or manual)
├── Graphics        (T#: score bug + batter caption on a world-space canvas in an isolated spot, UI layer)
├── Output
│   ├── FitVolume   (box mesh + fit shader, in the hidden room)
│   └── DesktopFullScreen (quad, shows the feed full-screen to a desktop player in the volume)
├── Controller      (T#: start/stop, resolution, mode, keyboard input)
└── HiddenRoom      (under the mound: switcher desk, fit volume, start switch, spawn/teleport point)
```

Responsibilities:

| Part | Responsibility | Runs |
|---|---|---|
| Controller | Start/stop, resolution switch (RenderTexture created and destroyed dynamically), output mode, keyboard shortcuts, the only entry point | `Update` only while started (keys) |
| Director | Reads match and ball events, picks the active virtual camera and its targets; manual override | Event-driven + a light `Update` while started |
| Graphics | Score bug and caption text, refreshed on match change | Event-driven only |
| Fit shader | Draws the feed full-frame when the user's camera is inside the volume | GPU only |
| Cinemachine | Smooth follow / aim of the active virtual camera | Native, only while the Brain is active |

All state is local. Nothing is synced; no ownership is involved.

### As built (units 1–8, 2026-12-16)

Built into the open scene by **VVBC > Broadcast > Build In Open Scene** (`Editor/BroadcastBuilder.cs`;
an existing `VVBCBroadcast` root is replaced):
This replaces the whole object, which clears its entries in the scene descriptor's network ID
list: give the new objects the same IDs again (or use the SDK's Network ID utility) before saving.
**VVBC > Broadcast > Rebuild Graphics** (`Editor/BroadcastGraphicsBuilder.cs`) replaces only `Graphics`
(its UdonBehaviours) and keeps everything else, also the network IDs, by the objects' paths. **VVBC > Broadcast > Update In Open Scene** (2026-12-27)
adds to an existing broadcast what is newer than it (the shots of *Steals and runs*, `StatsAdapter`, the culling
mask, the net's layer) and rebuilds the graphics.

```
VVBCBroadcast (active)
├── Logic
│   ├── Controller   BroadcastControllerBehaviour: START / STOP, RenderTexture, settings, outputs
│   ├── Director     BroadcastDirectorBehaviour: shot choice, manual hold, 10 Hz follow tick
│   ├── Adapter      BroadcastAdapterBehaviour (Runtime/ root): ball, match, roster, team names
│   ├── PitchAdapter BroadcastPitchAdapterBehaviour (Runtime/ root): type, speed and place of each pitch
│   └── StatsAdapter BroadcastStatsAdapterBehaviour (Runtime/ root): results of the players in this match
├── Rig (inactive until START)
│   ├── ProgramCamera   Camera + CinemachineBrain (Late Update; default Cut; EaseInOut 1.2 s for
│   │                   C2Wide→C2Follow, C5Wide→C5Follow, C3PlateWide→C3Plate, StealC5Wide→StealC5,
│   │                   StealC2Wide→StealC2)
│   ├── Targets      Focus, Batter, Pitcher, Fielder, Runner, Plate, SkyAim, PlayBase, PlayRunner,
│   │                FrameTop, FrameBottom (moved by the director) + target groups (Follow, Frame,
│   │                Batter, Pitcher, Fielder, Plate, Runner, Play)
│   ├── Shots        30 virtual cameras in BroadcastDirectorBehaviour.Shot* order
│   │                (priority 100 = on air, else 0; standby update Never); C13 rides a
│   │                CinemachineDollyCart on a smooth path, C14 a tracked dolly (auto dolly) on a
│   │                looped track inside the base paths
│   ├── GraphicsCamera  orthographic, UI layer only, depth-only clear, same RenderTexture;
│   │                both rig cameras Target Eye None and saved disabled: the controller enables
│   │                them (the VRChat client turns a scene camera's component off at load)
│   └── Keys         BroadcastKeysBehaviour (desktop only)
├── Room             12 m under the mound (floor y −12), closed 8 × 6 × 3.2 m box
│   ├── Shell        floor, ceiling, walls (colliders, emissive MT_BroadcastRoom)
│   ├── FitVolume    fit quad (its transform is the volume) + translucent marker cube
│   ├── DesktopFullScreen   full-screen quad, PlayerLocal layer
│   ├── Desk         BroadcastDeskBehaviour on the vrcui canvas
│   └── Exit         TeleportGateBehaviour (interact) back to the passage the player came from
├── Gates            Entry, EntryThird (interact plates in the dugouts' back passages) + arrival points
└── Graphics         BroadcastGraphicsBehaviour: world-space 1920 × 1080 canvas at (0, −200, 0), UI layer
    ├── ScoreBug     bottom right (Animator: In, InFolded, Fold, Unfold)
    ├── PitchPanel   BroadcastPitchPanelBehaviour, bottom left (Animator: In, First, Pitch, Settle)
    ├── LowerThird   BroadcastLowerThirdBehaviour, bottom left: batter, out, home run, pitcher; the steal
    │                tag it fills stands on the score bug's two lines
    ├── Boards       BroadcastBoardsBehaviour: home-run band, score, break, due up, line-ups, final
    └── Wipe         the stadium's name over the picture (run by Boards)
```

Cinemachine from Udon: `Priority`, `LookAt`, `Follow`, `enabled`, path and dolly-cart members are
exposed; `LensSettings.FieldOfView` is **not**, so zoom is never set from Udon: each zooming shot
is its own virtual camera with a `CinemachineGroupComposer` (zoom only, FOV range per shot) and
the zoom-in is a brain blend from the wide shot.

Desk: 15 camera buttons (5 × 3, labelled with the desktop key; K = keypad), AUTO, resolution,
GRAPHICS (on by default, saved as `vvbc.broadcast.graphics`) and the desktop full-screen hint.

Graphics ([Graphics](#graphics)): shown in a match only; drawn on match changes, pitches and the
director's calls, never per frame.

Streaming room (R7, D4): reached only by the entry plates in the dugouts' back passages, one on each side.
The room has one Exit, which leads back to the side the player came in from: each entry sets the exit's
destination on that client (`returnGate`, `returnDestination`; [locomotion](locomotion.md#teleport-gates-and-climbable-fences)).
A player comes out in the middle of the passage (1.94 m wide), about 0.97 m from both walls. The passages
are in the dugouts' [voice zones](dugout-voice.md) and the room is not, so every gate reports its teleports
to it (`teleportListener`). The 1B entry's position is a builder constant (`EntryPoint`), and the 3B one is its
mirror image.

Aids (unit 6): **VVBC > Broadcast > Move Aids To UI Layer** (`Editor/BroadcastAidLayers.cs`) puts
the aid renderers of HomePlate, Ball (outline, flight path, marker; the speed trail stays on Default
and is part of the feed, 2026-12-17), HomePlateSet (machine
switch), ThrowAim, ManualPitchMound (cursor, feedback), LocalPracticeLane (switches),
BattingResultPanel and BattingFeedback on UI in the prefabs, and the scene's CatcherLead cursor
in the open scene. BatSpawnSwitch and MoundRecallSwitch had renderer and collider on one object:
their mesh moved to a `Visual` child on UI. Re-run it after a builder recreates an aid (the
result panel, the type tooltips).

Verified in ClientSim (Ballpark, 2026-12-16): every desk button puts its camera on air; the auto
director cuts C1 on the pitch, C2Wide → C2Follow on contact, keeps the follow through the
home-run stands phase and falls back to C1 without a batter-runner; the graphics are composited
into the feed (score bug, caption, full form); the desk monitor shows the feed; both gates
teleport; the aids are gone from the feed while the player camera still draws the UI layer.

Deviations from the draft (2026-12-16):

- Play over = the pitcher holds the ball at the pitching plate for 1 s, then the shot is held 2 s.
- C6 stays at its catalogue position (behind the 3B-side net, which the broadcast does not draw).
- The ball's distance enlargement scales the ball model itself (for every camera), so it is
  **suspended on the streamer's client while the broadcast runs** (decided 2026-12-16): the
  director's start / stop calls `SuspendBallEnlargement` on the source, the adapter forwards it to
  `BallBehaviour.SuspendEnlargement`, the model goes back to scale 1 at once, and the player's
  setting is kept (a push from the settings store does not lift it). The outline needs nothing:
  its shader sizes it per rendering camera (and it is on the UI layer). The feed enlarges and outlines
  a [ball of its own](#broadcast-ball) (#155).
- Interactive canvases (PitchSettingsPanel ×5, the main menu) stay on their layer until the
  nested-canvas device check below.
- Weak contact (class bunt, unchanged: launch speed < 15 m/s) still follows on C3PlateWide →
  C3Plate, but **hands over to C2Follow once the ball is 12 m from home** on the ground plane
  (`BuntLeaveDistance`, 2026-12-17): C3 frames home plate within 14°, so a throw to 1B left the
  picture. The hand-over cuts at once and holds for the rest of the play.
- C3 / C4 lenses moved **out of the camera wells** to (±16.15, 1.6, 8.95) (2026-12-17; since 2026-12-27 at (±13.9, 1.6, 7.7), [Low cameras](#low-cameras)): inside
  the wells (±17.9, 1.6, 10.7) the front wall (top ≈1.2 m, 1.8–1.9 m ahead, roof to ≈2.05 m)
  entered the frame whenever the shot tilted down or panned toward 1B / 3B.

### Zero cost while off (R4)

`BroadcastSystem` is inactive in the scene. Its Behaviours register their listeners only on
the first start. `BallBehaviour.RegisterPresentationListener` and `MatchControllerBehaviour.AddChangeListener`
have no removal, so after a stop the handlers return on their first line (D5).
Before the first start the cost is exactly zero; after a stop it is one empty event call per
ball/match notification.

### Event sources

Read only, through existing APIs (public fields preferred over getters, per T# performance rules):

- Ball presentation listener: `_OnBallPitchReleased`, `_OnBallBattedFlightStarted`,
  `_OnBallGroundContact`, `_OnBallObstacleContact`, `_OnBallPresentationChanged` (possession),
  `_OnBallRecalled` (2026-12-23: sent locally where the recall is applied, by its own player and,
  through the existing `RecallOwner` event, on the other clients; nothing new is sent).
  The director follows the **client-local visual ball** transform.
- Match change listener `_OnMatchChanged`: inning, half, outs, count, runners, batter, score,
  pitch count, phase (live / dead), plate appearance id.
- Batter side: the `BatterBoxBehaviour.isLeft` of the box the batter stands in.
- Names: roster player → `VRCPlayerApi.displayName`.

Added 2026-12-23: `MatchControllerBehaviour.IsLastBatterOut(playerId)` (is the batter whose plate
appearance ended last out?). The batter's box is read through the existing `ballQuery.BatterInBox()`.

## Cameras (v1 catalogue)

Ballpark coordinates (world): home plate at the origin, center field toward **−Z**, first base
toward **−X** (1B (−19.07, 0, −19.40), 3B (19.07, 0, −19.40), 2B (0, 0, −38.79), pitching
plate (0, 0.18, −18.52)), outfield fence 100 m at the poles and 120 m at center, back screen
z −122…−131, camera wells beside the backstop at (±17.87, 0, 10.66), dugouts around (±27, 0, 2).

A camera is a fixed body (position); a **shot** is a framing preset of a camera (aim point and
vertical FOV). Values below were rendered in Ballpark on 2026-12-16 with the AI actors at their
default positions (previews: `broadcast_shots_1.png`, `broadcast_shots_2.png`, not committed).
"35 mm eq." is the full-frame focal length for that vertical FOV (24 mm sensor height).

| Shot | Camera position (x, y, z) | Aim (x, y, z) | vFOV | 35 mm eq. | Use |
|---|---|---|---|---|---|
| 01 C1 Center: standard | (12.5, 6, −121) | (0.22, 1.43, −9.01) (rotation x 2.32°, y −6.26°) | 2.4° | ≈570 mm | every pitch. NPB composition (user reference, 2026-12-16): pitcher on the left vertical third line, batter on the right one, catcher and umpire between; pitcher's feet ≈13 % above the bottom edge. Solved by fitting pitcher feet (0.33, 0.13), pitcher head (0.35, 0.56), batter feet (0.69, 0.30), batter head (0.68, 0.64) in viewport coordinates (RMS error 0.011). The ≈5.9° offset toward left-center and the 6 m height produce the side-by-side spacing. A left-handed batter stands on the 1B side, left of the plate in this view, so he appears between the pitcher and the catcher (about 0.15 of the width right of the pitcher); the shot is unchanged, as in real broadcasts. |
| 02 C1 Center: batter tight | same (12.5, 6, −121) | (0.9, 1.2, 0) | 0.94° (dynamic) | ≈1460 mm | batter over the pitcher's shoulder (follows the batter side) |
| 03 C1W Center wide | same | (0, 0.5, −20) | 10° | ≈140 mm | steals, throws to 2B, plays up the middle |
| 04 C2 High 1B: infield | (−45, 17.5, 24) | (−6, 0, −16) | 26° | ≈52 mm | batted-ball follow start, diamond with runners |
| 05 C2 High 1B: follow | same | ball (dynamic) | 16° (dynamic 10–30°) | ≈85 mm | fly / line drive follow (preview aimed at LF) |
| 06 C3 Low 1B: RHB batter | (−13.9, 1.6, 7.7) | (0.9, 1.3, −0.1) | 6.9° (dynamic) | ≈200 mm | right-handed batter, whole body from the front |
| 07 C3 Low 1B: pitcher (LHB) | same | (0, 1.6, −18.7) | 3.6° (dynamic) | ≈380 mm | pitcher when a left-handed batter is up |
| 08 C3 Low 1B: play at the plate | same | (0, 1.0, −1) | 11.5° (dynamic 7–23°) | ≈120 mm | runner coming home, slides, tags |
| 09 C4 Low 3B: pitcher (RHB) | (13.9, 1.6, 7.7) | (0, 1.6, −18.7) | 3.6° (dynamic) | ≈380 mm | pitcher when a right-handed batter is up |
| 10 C4 Low 3B: LHB batter | same | (−0.9, 1.3, −0.1) | 6.9° (dynamic) | ≈200 mm | left-handed batter (preview empty: no LHB placed) |
| 11 C5 High home | (0, 17, 38) | (0, 0, −35) | 28° | ≈48 mm | whole diamond, alternative follow, pickoffs |
| 12 C6 High 3B: fielder | (45, 17.5, 24) | fielder (dynamic) | 6° | ≈230 mm | fielder close-ups, pickoffs to 1B (preview: SS) |
| 13 C7 LF stand | (62, 14, −112) | LF (dynamic) | 7° | ≈200 mm | LF catches, wall plays, home-run landing |
| 14 C8 RF stand | (−62, 14, −112) | RF (dynamic) | 7° | ≈200 mm | mirror of C7 |
| 15 C9 1B dugout | (−21.5, 2.2, −2.5) | (−28, 0.4, 2.5) | 35° | ≈38 mm | bench cutaway (dead ball only) |
| 16 C10 3B dugout | (21.5, 2.2, −2.5) | (28, 0.4, 2.5) | 35° | ≈38 mm | mirror of C9 |
| 17 C11 Wide stadium | (0, 40, 58) | (0, 0, −45) | 45° | ≈29 mm | opening, inning breaks, game end |
| 18 C12 Dirt cam | (0, 0.12, −2.3) | (0.6, 1.0, 0.2) | 40° | ≈33 mm | batter walk-in, slides at home |
| 19 C13 Sky cam | start (0, 28, 12), dolly over the infield | (0, 0, −35) | 50° | ≈26 mm | long fly balls, inning breaks |
| 25 C1 Center: batter-runner | same as 01 | batter-runner's chest (dynamic) | 1–6° (dynamic) | — | home run: from the stands shot until he rounds 2B |
| 26 C5 High home: steal | same as 11 | wide: rotation x 18°, y 184.5°; then the base and its runner (dynamic) | 16°, then 5–11° | ≈85 mm | steal of 2B, pickoffs: catcher, 1B, runner and 2B in one picture, then the play |
| 27 C2 High 1B: steal | same as 04 | wide: (9, 0.5, −21.5); then 3B and the runner (dynamic) | 17°, then 6.5–12° | ≈80 mm | steal of 3B |
| 28 C3 Low 1B: run at home | same as 06 | home plate and the runner (dynamic) | 11.5–23° | ≈90 mm | a run coming in, steal of home |
| 20 C14 Infield dolly | on a track inside the diamond, 1.6 m high (see *Home run*) | batter-runner's chest | ≈12–14° (dynamic 8–30°) | ≈100 mm | home-run trot, side to front |

Notes from the previews:

- The low cameras stand on the field in front of the existing camera wells, lens at **1.6 m**
  ([Low cameras](#low-cameras)).
- C2, C5, C6, C11 and the low cameras look through the backstop net or its supports, which the
  broadcast does not draw since 2026-12-27 (see [Layers and exclusion](#layers-and-exclusion-r8)).
- C7 / C8 see the fielder from behind with only grass around at 7°; whether they stay as
  close-ups or widen to show the fence is tuned with a real home-run play.
- Dynamic shots (05, 12, 13, 14, runner tracking on C3 / C4) keep the camera body fixed and
  aim / zoom with Cinemachine at the ball or a player; the vFOV above is their default.
- Batter side swaps C3 and C4 roles (06/09 for a right-handed batter, 07/10 for a left-handed one).

Replay-only cameras (high speed) are out of scope.

### Low cameras

C3 / C4 stand at (∓13.9, 1.6, 7.7), 3 m in front of the wall line of the camera wells and the dugouts
(2026-12-27, #106). At 0.6 m from it (∓16.15, 1.6, 8.95) they looked along the wall at a player on
their own side: an out batter going down into the dugout left a picture of nothing but wall.

The place was chosen with a line-of-sight check in Ballpark: every place a player can stand within 60 m of
home plate, 0.5 m apart (20,018 of them, foul ground, the fences and the front of the dugouts included, the
dugouts excluded), from each camera to his head (1.55 m) and chest (1.2 m), against every opaque thing the
broadcast draws. A line that also meets the legs (0.5 m) is counted apart.

| Position | Head or chest hidden by a wall or a net frame | Only the legs hidden |
|---|---|---|
| (∓16.15, 1.6, 8.95) | 8 (by the bullpen's net frame) | 173 |
| (∓13.9, 1.6, 7.7) | **0** | 49 |

At both places some 20 spots right against the backstop have a spectator of the first row between the player and
the lens. No place is hidden by a wall, so the out batter's close-up needs no other camera.

The new places are on the lines from home plate to the old ones: the batter is seen from the same side.
The close-ups keep their 2 m of height at any distance; the plate shots are about 15 % wider in angle to
show the same (C3PlateWide 16°, C3Plate 7–23°, C3Home 11.5–23°).

## Automatic director

Draft 2026-12-16 for review. Shot numbers refer to the camera table above.

### Inputs

All are read on the streamer's client from existing state; nothing new is synced.

| Input | Source | Used for |
|---|---|---|
| Pitch released (the ball leaves the pitcher's hand) | ball listener `_OnBallPitchReleased` | force C1 |
| Recall | ball listener `_OnBallRecalled` | end the play at once |
| Batter in the box | `BatterInBox()` = the batter of the plate appearance | when the batter close-up may start |
| Batter out | `IsLastBatterOut` for the batter whose plate appearance ended last | out batter's close-up |
| Batted flight started | `_OnBallBattedFlightStarted` + ball velocity at that moment | batted-ball class |
| Ground / obstacle contact | `_OnBallGroundContact`, `_OnBallObstacleContact` | bounce, fence, stands |
| Possession changed | `_OnBallPresentationChanged` + `IsHeld()` | caught / fielded / thrown |
| Predicted landing point | the Landing Indicator's transform position (already computed for batted flights; read, not recomputed) | where a fly lands, fence |
| Match state | `_OnMatchChanged`: phase, live / dead, half, outs, count, plate appearance id, batter, runners, runs | plate appearance, inning, scoring |
| Batter side | `BatterBoxBehaviour.isLeft` of the box the batter is in | C3 / C4 roles |
| Positions | ball transform; players by `VRCPlayerApi` (only the current shot's target); AI actors by transform | tracking, nearest fielder |

The holder of a held ball is the fielder (player or AI) nearest to the ball.

### Batted-ball class

Computed once at `_OnBallBattedFlightStarted` from the ball's Rigidbody velocity **v** (the sampled
velocity is still the pitch's at that moment; home plate at the
origin, center field −Z, first base −X):

- exit speed `s = |v|`, launch angle `θ = asin(v.y / s)`;
- spray angle `φ = atan2(−v.x, −v.z)` in degrees: 0 = center, +45 = first-base line, −45 = third-base line;
- landing point and distance `D` from the Landing Indicator (first prediction, refreshed while flying).

| Class | Condition | First follow shot |
|---|---|---|
| Foul back / side | `|φ| > 50°` or `v.z > 0` | 11 C5 High home, follow |
| Ground ball | `θ < 10°` | 04 C2 High 1B, follow |
| Line drive | `10° ≤ θ < 25°` | 04 C2 (D < 60 m) / 05 C2 follow (D ≥ 60 m) |
| Fly ball | `25° ≤ θ < 50°` | 05 C2 follow |
| Pop-up | `θ ≥ 50°` | 11 C5 High home, follow |
| Bunt / weak contact | `s < 15 m/s` | 08 C3 Low 1B wide on the plate area (10°), follow |

Thresholds are constants in the director, tuned on device.

### Switching rules

Hard cuts between camera bodies (as on TV). Only the aim and zoom of a dynamic shot move
smoothly. A shot lasts at least **1.2 s**, except the forced cuts marked ★, which always happen at once.

| # | Situation (condition) | Shot | Exit |
|---|---|---|---|
| 1 | **New plate appearance** (plate appearance id changed) **and the batter stands in the batter's box** (2026-12-23; C1 while waiting) | batter close-up from the batter-side low camera (06 RHB / 10 LHB), batter caption on | 8.0 s → 2 |
| 2 | **Pitcher close-up** | 09 (RHB) / 07 (LHB) | rule 3 |
| 3 | **Pitcher set**: the pitcher holds the ball within 1.5 m of the pitching plate for 1.0 s | 01 C1 standard (caption off at the first pitch of the appearance) | release |
| 4 | ★ **Pitch released**, whatever is on air | 01 C1 | 5 or 6 |
| 5 | **Pitch not hit** (caught by the catcher, or dead ball without contact) | stay on 01 for 1.5 s, then batter close-up 2.5 s, then pitcher close-up until rule 3 | 3 |
| 6 | **Batted ball** | stay on 01 until **1.5 s after contact or the ball's first bounce (`_OnBallGroundContact`), whichever comes first, but not before 0.8 s after contact** (2026-12-27: a bounce at once took the swing out of the picture). A fence or stands hit before any bounce (`_OnBallObstacleContact`) does not count: the cut then waits for 1.5 s (decided 2026-12-16); then the class's follow shot, opening wide and zooming in (see *Entry zoom*). A batted ball is never cut away from before that | 7–10 |
| 7 | **Fly to the outfield**: class fly / line drive, `D ≥ 60 m`, ball descending, 1.5 s before the predicted landing | fielder close-up from the side camera: 13 C7 (`φ < −15°`), 14 C8 (`φ > 15°`), else stay on 05 | catch → 9 |
| 8 | **Home run** (`_OnHomeRun`) | the stands for 3 s, then the batter-runner from center (25 C1) until he rounds 2B, then on 20 C14 infield dolly to home (see *Home run*); full profile adds the batting-team dugout and the pitcher after he touches home | 1 |
| 9 | **Caught or fielded, play continues** (a runner is still advancing) | follow shot framing the holder and the base the runners head to | throw → 10 |
| 10 | **Throw** (ball leaves a fielder's hand) | follow the ball with its target base in frame; ★ when the target is home and the ball is within 25 m of home or a runner within 10 m of home: 08 C3 play at the plate | play ends → 11 |
| 11 | **Play over** (dead ball, or the pitcher holds the ball on the mound) | hold the last shot 1.5 s; if runs scored: 15 / 16 batting-team dugout 2.5 s | new appearance → 1, same batter → 5 |
| 12 | **Steal** (see *Steals and runs*) | 26 C5 (2B), 27 C2 (3B), 28 C3 (home) | 2 s after the ruling → 1 or 3 |
| 13 | **Pickoff** (the pitcher or the catcher throws to an occupied base) | 26 C5 on that base | as 12 |
| 14 | **Third out / half inning ends** | hold 2 s, then 17 C11 wide 8 s with the two pages of the break, then 19 C13 sky cam drift 6 s | next appearance → 1 |
| 19 | **A run comes in** (see *Steals and runs*) | 28 C3 with home plate and the runner | 1 s after the touch → the ball, or 11 |
| 20 | **Runs scored** at the end of a play | the last shot 5 s longer, with the score | what is next |
| 21 | **New pitcher** (start of a half inning, change) | 01 C1 with the pitcher's card, 5 s | first pitch, or 3 |
| 17 | **Batter out** (see *Batter who is out*) | his close-up, 3–6 s | next batter in the box, or 14 |
| 18 | ★ **Recall** during a play (not during a home run) | whatever is next, normally 01 C1 | — |
| 15 | **Game start / game end** | 17 C11 wide with the line-ups (until the first batter is in the box) / the final score | — |
| 16 | **Cutaway** (variety) | 15 / 16 dugout or 12 C6 on a fielder, only during rule 5 when the ball is not with the pitcher on the mound | rule 3 always wins |

The stadium's name wipes over the cut into and out of a break and after a home run (`WantsWipe`,
0.95 s; the cut is made after 0.4 s, when it covers the picture). Once it runs the cut is
decided: the end of the shot before it, told again meanwhile, does not start the wipe anew.

Practice mode (no match): rules 3–10 on ball events only; no captions.

### Tracking (追い方)

Each dynamic shot aims with a Cinemachine composer at a **target group** (Udon moves one proxy
transform per target; the ball transform is used directly). Fixed shots (C1 standard, low-camera
pitcher / batter, dugouts, wide) do not track except the close-ups below.

| Shot | Targets (weight) | Dead zone / soft zone | Damping (h / v) | Look-ahead | Zoom |
|---|---|---|---|---|---|
| 04 / 05 C2 follow | ball (1.0) + focus (0.5) | 10 % / 60 % | 0.3 s / 0.5 s | 0.25 s | group fills 45 % of the frame height when the width is chosen, then it holds (*Held width*); vFOV 12–35°, zoom damping 2.5 s |
| 11 C5 follow | ball (1.0) + focus (0.5) | 10 % / 60 % | 0.3 s / 0.5 s | 0.25 s | same, vFOV 12–40° |
| 12 / 13 / 14 fielder close-up | fielder (1.0) + ball (1.0) | 15 % / 70 % | 0.4 s / 0.4 s | 0.1 s | group 60 % of height, vFOV 3–12°; ball out of frame for 0.5 s → back to the follow shot |
| 03 C1W | ball (1.0) + target base (1.0) | 15 % / 70 % | 0.5 s / 0.5 s | 0 | vFOV 6–14° |
| 08 play at the plate | home plate (1.0) + runner (0.7) + ball (0.7) | 20 % / 80 % | 0.3 s / 0.3 s | 0 | vFOV 7–23° (2026-12-27) |
| runner (C3 / C4) | runner's head | 10 % / 50 % | 0.2 s / 0.6 s | 0.2 s | runner's body 50 % of the frame height |
| batter / pitcher close-up (02, 06, 07, 09, 10) | the player, 0.33 m below the eyes | 20 % / 80 % (batter: 40 % of the width) | 1.0 s / 1.0 s | 0 | 2 m of height at the player at any distance (*Close-up framing*), vFOV 0.5–15°, zoom damping 1 s |

**Close-up framing** (2026-12-27, #99). A close-up of a batter or pitcher always shows
`BroadcastRules.CloseUpFrame` = 2 m of height at the player, so the lens angle follows his distance:
`vFOV = 2 atan(1 m / distance)`, 0.94° for the batter from C1 (122 m), 5.9° for him from C3 / C4
(19 m), 3.6° for the pitcher (32 m). His target group has a radius of 1 m and fills the frame
(framing size 1). The middle of the frame is 0.33 m below his avatar's eyes, which puts the eyes on
the upper third and leaves 0.67 m above them; the first version framed 0.9–1.6 m around a fixed
1.3 m and cut off the head of tall avatars. An AI actor, or a player whose eye height is not known, is
framed around 1.3 m. The runner shots (14, 25) keep their own framing.

The **focus** of a follow shot is, in order: the predicted landing point while a batted ball
flies (landing indicator), the nearest fielder to the ball on the ground, the target base of a throw.
(As built the focus is always the nearest fielder; see *Follow framing*.)

Look-ahead puts the ball behind the frame's center in its direction of travel, leaving room ahead.

#### Follow framing (2026-12-23)

Udon cannot change a target group's weights or a composer, so the director moves the group's
members every frame while the ball is followed (`_Frame`):

- **Fielder change**: the new fielder fades in and the last one fades out over **1 s** (ease
  in-out). A member's weight is emulated by its position: at weight 0 it lies on the ball, at
  weight 1 at 0.67 of the way from the ball to the fielder.
- **The ball stays in the picture**: the fielder's point is limited to 20° from the ball as seen
  from the camera (8° for C1W), so at the zoom limit the fielder leaves the frame, not the ball.
- **Lead**: a third point leads the ball by 0.25 s of its smoothed velocity, 8 m at most.
- **Zoom damping 0.8 s** on the frame size (close-ups 1 s, C2 / C5 follow 2.5 s). Cinemachine damping is the time to 1 %
  of the difference: 0.8 s has a time constant of about 0.17 s, so the fade does most of the smoothing.
- **Held width** (C2 / C5 follow, 2026-12-28): framed anew every frame, these shots zoomed out with every
  throw (8° to 16–19°) and in again with its catch, 16 changes of direction in the 17 follow shots of a
  match. Now the width follows the group for 1 s after the cut (the entry zoom) and then stays. It opens
  when the ball and the fielders need 1.5 times of it, and narrows only when they have needed less than
  1/1.8 of it for 1.5 s. The lead moves the picture, not its width. The narrowest angle is 12° (before 8° /
  10°), so that a throw to the next base mostly stays inside. The director works the width out
  (`BroadcastDirectorBehaviour.Width.cs`) and hands it to the composer as two points, above and below the
  middle of the picture, that take half its height. C1W keeps the group framing of every frame.
- **Weak contact** on C3 (widest vFOV 23°) also hands over to C2Follow when the ball is 27° from
  home plate as seen from C3, before both stop fitting.
- **A shot starts on its target**: its virtual camera is disabled and enabled just before it goes on
  air, so that Cinemachine drops the pose it had when it was last on air and does not swing over.

#### Batter who is out (2026-12-23)

| Case | Shots |
|---|---|
| Strikeout | C1 for 1 s, then the batter's close-up |
| Ground out, fly out | the play's shot is held 2 s, then the batter's close-up |
| Third out | as above, before the wide shot of rule 14 |
| Only another runner is out | none |

The close-up (06 / 10, from the side he is on) lasts at least 3 s, until the next batter stands
in the box, 6 s at most. It ends at once when he left or moved over 10 m within a tick
(teleported). He is followed every frame, because he usually walks off. With runners on base the play first has to end (rule 11). A pitch always cuts to C1.

He is no longer shown once he enters a dugout (2026-12-27, #106): the director compares his position
with the boxes of the [dugout voice zones](dugout-voice.md) (`dugouts`) and goes on to the next shot
at once, also before the 3 s are over; a batter who is in a dugout already gets no close-up.

#### Steals and runs

Decided 2026-12-27. Judged on the streamer's client from where the runners and the ball are
(`BroadcastDirectorBehaviour.Bases.cs`), not from the catcher's throw: a steal he does not throw at is
shown too. The runners are looked at 10 times a second only with runners on base, between pitches of a
live play, while a pitch flies and during the shots below.

| Case | Condition | Shots |
|---|---|---|
| Steal | he is 6 m on his way to the next base, or 4.5 m and at least 4 m/s fast; and the pitch reached the catcher (or is over) 0.15 s ago | 2B: 26 C5 wide, 0.6 s later zoomed in on 2B; 3B: the same from 27 C2; home: 28 C3 |
| Pickoff | the ball leaves the mound or the catcher at 10 m/s or more, within 12° of an occupied base, and comes nearer to it than the mound is; from the catcher to 2B only within 8 m of the base (the return throw goes the same way, and is seen to fly on past the pitcher until his catch arrives) | 26 C5 wide, 0.25 s later zoomed in on that base |
| Two runners at once, a runner who goes on after the ruling, nothing settled after 5 s | — | the ball from C5 (11, follow) |
| A run | a runner who was on base at the pitch, or the batter, is 11 m from home plate on the third-base side and comes nearer | 28 C3, home plate and the runner, until 1 s after his touch (the winning run 3 s) |

- **During the pitch C1 stays** (rule 4). If the pitch is hit, the batted-ball rules win. A new pitch cuts to C1.
- A steal is over with the ruling in the match state (on the base, or out): 2 s more, then on. A runner
  who is back on his base with the ball there: 1 s, then 1 s more.
- **Home comes first**: a run coming in takes the picture from a play at another base. After it the ball is
  followed again if the play goes on. Another runner close behind stays in the same shot. Not during a home run.
- These cuts wait for the shot before them only 1 s (not the 2 s of the low profile).
- An advance on a passed ball looks like a steal and is shown like one.

#### Home run (decided 2026-12-16, sequence changed 2026-12-23)

Both profiles. "Dolly" here is a Cinemachine tracked dolly of the world camera, not the
VRChat Camera Dolly API.

1. **Trigger**: `_OnHomeRun`, which `MatchPresentationBehaviour` already sends locally on every
   client to its `homeRunReceivers` when the calls meet a home-run award. The director is added
   to that list in Ballpark (scene wiring, no API change). Until then the follow shot keeps the ball.
2. **Stands, 3.0 s** from the trigger: the follow camera stays on the ball's landing area in the
   stands (the last ball position if the ball is gone).
   Then **25 C1, the batter-runner from center**, his body 65 % of the frame height, until he has
   passed 1B and rounded 2B (his way is also tracked during the stands shot). A recall does not
   end the sequence. Outside a match there is no batter-runner: straight to C1.
3. **Cut to 20 C14 infield dolly** once he has rounded 2B, following the **batter-runner only** (runners ahead are not followed):
   - Track: a closed smooth path inside the diamond, the base square scaled by 0.6 toward the
     diamond center (0, 0, −19.4): (0, −7.8) home side, (−11.4, −19.4) 1B side,
     (0, −31.0) 2B side, (11.4, −19.4) 3B side, corners rounded (≈3 m), lens 1.6 m high.
     It runs 5.5 m inside the base lines and ≥7 m from the mound center.
   - Position on the track: the point nearest the runner plus **4 m lead** in the running
     direction (home → 1B → 2B → 3B → home), damping 0.5 s. The camera is ahead of the runner
     on the infield side, so it sees him from the side to the front, never from behind.
     Ballpark preview: between 1B and 2B 70° from his running direction, approaching 3B 31°.
   - Aim: the runner's chest; dead zone 10 %, damping 0.3 s; the runner on the trailing third
     with room ahead.
   - Zoom (寄り): his body fills 65 % of the frame height, vFOV = 2·atan(2.77 m / 2d)
     (≈12–14° at the preview's 12 m), limits 8–30°.
4. **End**: he touches home (within 1.5 m of the plate, or the run is recorded for him) → hold
   1.5 s → C1 (full profile: dugout, pitcher). Fallback to C1 if he is not found (not a player,
   left the instance) or has not reached home 40 s after the stands shot. **A pitch release (`_OnBallPitchReleased`) at any point of this sequence (stands, center, dolly or the hold) cuts to C1 at once** (rule 4 always wins).

#### Entry zoom (decided 2026-12-16)

A follow shot entered from C1 after a batted ball (rule 6) starts **wide** and then zooms in
until the ball and the nearest fielder fill the frame:

1. **Cut in wide**: the shot's widest vFOV (04 / 05 C2: 35°, 11 C5: 40°, 08 bunt: 16°), aimed at
   the midpoint of the ball and its focus, so the whole play area around the ball is on screen.
2. **Hold** the wide framing for 0.3 s.
3. **Zoom in** over 1.2 s (ease in-out) to the group framing: the ball and the fielder nearest to
   it (to the predicted landing point while a fly is in the air) fill 45 % of the frame height,
   never below the shot's narrowest vFOV.
4. From then on the width holds (*Held width*); it opens only when the ball and the fielder move clearly
   further apart. C3 at the plate keeps the framing of every frame (zoom damping 0.8 s).

The nearest fielder is re-chosen at 10 Hz with a 2 m hysteresis, so the framing does not jump
between two fielders at similar distances. A change of fielder is faded (see *Follow framing*).

### Composition (構図)

| Shot | Rule |
|---|---|
| 01 C1 | pitcher on the left vertical third, right-handed batter on the right one, catcher and umpire between, pitcher's feet ≈13 % above the bottom (solved values in the camera table) |
| Batter close-up 06 / 10 | 2 m of height (*Close-up framing*); eyes on the upper third; the batter on the third line away from the pitcher, so he looks across the frame (RHB on C3: left third) |
| Pitcher close-up 07 / 09 | 2 m of height; eyes on the upper third; the pitcher on the third line away from home |
| Follow 04 / 05 / 11 | ball inside the central 60 %, ahead-room in its direction of travel; the focus (landing point / fielder / base) also in frame; horizon level (no roll) |
| Fielder close-up 12–14 | fielder's whole body, ball entering from the open side |
| 08 play at the plate | plate in the center of the lower third, the runner's path entering from the side |
| Runner (C3 / C4) | runner on the trailing third, 2/3 of the width ahead of him |
| 17 C11 wide | home plate at the center of the lower third, the whole field |

### Cost

The director decides on events and at **10 Hz** while a dynamic shot is on air (proxy target
positions, the rules' distance checks); Cinemachine does the per-frame aiming natively. Only while
the ball, a batter-runner or the batter who is out is followed the director also moves the framing points every frame. Player
positions are read only for the targets of the current shot. Nothing runs while the broadcast is off.

### Switching frequency: low profile first (decided 2026-12-16)

The first version switches **little**, to see how it looks before adding cuts. The rules above
are the full set; the low profile is the default and every extra cut is a director setting
(on/off) that can be turned on later without code changes.

| Rule | Low profile (v1 default) | Full (later) |
|---|---|---|
| Minimum shot length | **2.0 s** | 1.2 s |
| 1 New plate appearance | once he is in the batter's box: batter close-up 8.0 s with caption, then **straight to C1** (no pitcher close-up) | batter → pitcher → C1 |
| 2 / 3 Pitcher close-up, pitcher set | skipped; C1 stays on air between pitches | as above |
| 5 Pitch not hit | **stay on C1** | C1 1.5 s → batter → pitcher → C1 |
| 6 Batted ball | C1 until 1.5 s or the first bounce (0.8 s at least), then the follow shot with the entry zoom | same |
| 7 Fielder close-up on outfield flies | **off**: stay on the follow shot | on |
| 8 Home run | stands 3 s → batter-runner from center (C1) → from 2B on **C14 dolly** → C1 1.5 s after he touches home | + dugout, pitcher |
| 9 / 10 Throws | **stay on the follow shot** (ball + target base) | cut to 08 near home |
| 11 Play over | hold 2.0 s, then C1 (no dugout on runs) | dugout on runs |
| 12 / 13 Steal, pickoff | on (2026-12-27) | same |
| 14 Half inning ends | C11 wide 8 s with the two pages of the break, then C1 (no sky cam) | C11 → C13 |
| 19 / 20 / 21 Runs, new pitcher | on (2026-12-27) | same |
| 15 Game start / end | C11 | same |
| 17 Batter out | close-up 3–6 s (after a strikeout C1 1 s first) | same |
| 18 Recall | cut to what is next at once | same |
| 16 Cutaways | **off** | allowed (frequency to be decided) |

Per plate appearance this gives two cuts without a batted ball (into the batter close-up and
back to C1) and four with one (plus C1 → follow → C1); an out batter's close-up adds one or two.

## Manual mode

- Desktop keys (active only while the broadcast is started; ignored otherwise):

  | Key | Action |
  |---|---|
  | `1` C1 Center, `2` C2 High 1B, `3` C3 Low 1B, `4` C4 Low 3B, `5` C5 High home, `6` C6 High 3B, `7` C7 LF stand, `8` C8 RF stand, `9` C11 Wide stadium | cut to camera |
  | `0` | back to Auto |
  | Keypad `1` C1W, `2` C9, `3` C10, `4` C12, `5` C13, `6` C14 | cut to camera |

  Number keys collide with nothing in VVBC today (to be rechecked against the menu and
  desktop avatar gestures during implementation). The keys are polled in `Update` only while
  the broadcast is started; a VR player's `Update` returns at once.
- The switcher desk (below) has the same controls.
- A manual cut **holds until Auto is selected**; the director keeps tracking state in the
  background so Auto resumes with the right shot. A manually chosen dynamic camera still
  aims and zooms by itself (same targets as in Auto).

## Switcher desk UI (draft 2026-12-16)

A world-space panel in the streaming room (during development: the 1B dugout passage behind the
bench, around (−29.7, 0.6, 2.9)), beside the fit volume. Local only, nothing synced. Built by an
editor builder (`BroadcastDeskBuilder`, **VVBC > Broadcast > Build Desk Prefab**) from
**`black.kit.vrcui` parts, nested and never copied**, with the same conventions as the
[unified menu](menu.md#unified-menu): parts laid out at 1 / 2.5 and scaled by 2.5, corner
radii held by `FitCorners`, labels in vrcui's font, each `VRCUiShape` with a trigger BoxCollider,
interactive roots on their current layer (the desk is underground, so it is never in a
broadcast camera's view anyway).

### Layout

Canvas 2060 x 1143 design units (1.55 m x 0.86 m, the Main Menu's size), panel angled 15° back
at desk height (top edge ≈1.3 m).

```text
┌──────────────────────────────────────────────────────────────────────────────────────┐
│ BROADCAST                           [● ON AIR | OFF]  1080p · AUTO     [ START / STOP ] │  header 88
├───────────────────────────────────────────────┬──────────────────────────────────────┤
│                                               │ CAMERA                     [  AUTO  ] │
│                                               │ [1 CENTER ] [K1 CENTER W] [2 HIGH 1B ]│
│        PROGRAM MONITOR (16:9, 1152 x 648)     │ [3 LOW 1B ] [4 LOW 3B   ] [5 HIGH HOME]│
│        the feed itself (RawImage of the RT)   │ [6 HIGH 3B] [7 LF STAND ] [8 RF STAND]│
│        top-left: on-air camera name           │ [K2 DUG 1B] [K3 DUG 3B  ] [9 WIDE    ]│
│        top-right: AUTO / MANUAL               │ [K4 DIRT  ] [K5 SKY     ] [K6 DOLLY  ]│
│                                               ├──────────────────────────────────────┤
│                                               │ OUTPUT                                │
├───────────────────────────────────────────────┤ RESOLUTION  [ 720p ][ 1080p ][ 4K ]   │
│ VRC CAMERA IN FRAME  ● YES / ○ NO             │ GRAPHICS            [ Off | On ]      │
│ Keys: 1–9 cameras · 0 AUTO · keypad 1–6       │ DESKTOP: STEP INTO THE AREA FOR ...   │
└───────────────────────────────────────────────┴──────────────────────────────────────┘
```

| Element | vrcui part | Behaviour |
|---|---|---|
| Background | `PanelWithBorder` | — |
| Title "BROADCAST", status texts | TextMeshPro in vrcui's font | status: ON AIR (red dot) / OFF, the resolution and AUTO / MANUAL |
| START / STOP | `Button` | START starts at once; STOP opens a `ConfirmModal` ("Stop the broadcast?") so a stray press does not cut a live stream; the modal starts transparent (vrcui Idle), so STOP also sends `FadeIn` to its ModalBG and ModalPane animators |
| Dividers | `HorizontalLine` | — |
| Program monitor | `Panel` with a RawImage showing the program RenderTexture | the actual output, score bug and captions included; "OFF" while stopped (no texture exists then) |
| AUTO | `SelectButton` (wide, in the camera ToggleGroup) | on = Auto; pressing it returns to Auto |
| Camera buttons (15) | `SelectButton` in one ToggleGroup with AUTO | label = key + name; the on-air camera is lit (tally) in Auto and in manual; pressing one cuts to it and switches to manual. Buttons sent back by the controller like the menu's tabs, so two can never be on |
| RESOLUTION | three `SelectButton`s in a ToggleGroup | 720p / 1080p / 4K; changes the RenderTexture at once (below) |
| GRAPHICS | `TextLSlideSwitch` Off / On | score bug and captions |
| DESKTOP: STEP INTO THE AREA FOR FULL SCREEN | TextMeshPro | fixed text (2026-12-23; replaces the DESKTOP FULL SCREEN switch) |
| VRC CAMERA IN FRAME | TextMeshPro + dot | YES while `VRCCameraSettings.PhotoCamera` is active and inside the fit volume, so the streamer sees that the feed reaches the VRChat camera |
| Key help | TextMeshPro | one line |

The desk is a view in the menu's sense: `BroadcastDeskBehaviour` draws the controller's state
and forwards presses; `BroadcastControllerBehaviour` decides. While the broadcast is off the desk
shows OFF and only START, RESOLUTION and GRAPHICS (preset for the next start) react; camera buttons are disabled. The desk is drawn only on changes (and the
VRC CAMERA IN FRAME dot at 2 Hz while started), never every frame.

Settings are **saved in PlayerData** (decided 2026-12-16), local to the player, restored in
`OnPlayerRestored` before they are applied (no write before the restore, as the ball-visibility
settings do): `vvbc.broadcast.resolution` (int: 0 = 720p, 1 = 1080p, 2 = 4K; default 1),
`vvbc.broadcast.graphics` (bool, default true). Whether the broadcast is running is never saved: it always starts off.

**No Main Menu page** (decided 2026-12-16): the camera UI exists only on the desk. A
participating streamer starts the broadcast and fixes the VRChat camera at the desk, then plays
with the automatic director; a desktop streamer can still use the keys from anywhere.

### RenderTexture (R6, decided 2026-12-16)

Created **dynamically** by the controller; **no RenderTexture exists while the broadcast is off**.

| Setting | Size | MSAA | Approx. VRAM (color + depth, MSAA) |
|---|---|---|---|
| 720p | 1280 x 720 | 2 | ≈15 MB |
| 1080p (default) | 1920 x 1080 | 2 | ≈33 MB |
| 4K | 3840 x 2160 | 2 | ≈133 MB |

- `new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32)`, `antiAliasing = 2`, no mipmaps,
  `Create()`; assigned to the brain camera, the graphics camera, the fit material, the desktop
  full-screen material and the desk monitor. The fit and desktop materials receive the size for
  the aspect fit. (T# accepts the constructor, `Create`, `Release` and `Object.Destroy` of a
  RenderTexture: checked with `inspect` 2026-12-16.)
- **Start**: create at the selected size. **Stop**: unassign everywhere, `Release()`, `Destroy`.
- **Change while running**: create the new texture, reassign everything in the same frame, then
  release and destroy the old one, so no frame renders into nothing.
- 4K is offered as chosen by the user; its cost (a second scene render at 4x the pixels of
  1080p, plus ≈133 MB) is measured on device before it is recommended.

## Graphics

On a world-space canvas on the UI layer in an isolated spot (see layers), rendered by the graphics camera into
the feed only. The design was agreed on 2026-12-24 after a study of NPB and MLB telecasts, the additions to its
second stage (cards with the day's results, two pages of a break, steal tag, wipe) on 2026-12-27. Team names are
never abbreviated.

| Form | Where | Shown |
|---|---|---|
| Score bug | bottom right, 460 × 172 | whenever a match runs, except in a close-up and with a board (it stands on the home-run band) |
| Pitch panel | bottom left, 444 × 288 | with the center camera (C1, C1W), outside a play and without the pitcher's card |
| [Cards](#cards) | bottom left, 980 wide | batter and out batter in their close-ups, home run during the trot, pitcher on C1 |
| Steal tag | on the score bug | 4 s after a steal or a pickoff was ruled |
| [Boards](#boards) | whole width, bottom | home run, runs, break, line-ups, final score (director) |
| Wipe | whole picture | into and out of a break, after a home run (director) |

What is shown follows **the shot on air**, also one held by hand: the director tells the graphics the view of the
shot (`BroadcastRules.GraphicsView`: close-up, pitch, play, other) at every cut and every phase of a play.

### Score bug

Two lines over the score: the pitcher with the pitch count, the batter with order and position. Under them the
teams' **full names** with runs (the side at bat is lit), the bases, the inning (▲ top / ▼ bottom, part of the
plate) and B-S-O. During a play the two lines slide behind the score (`Fold`), so that the picture is free, and
come back after it. The pitch's speed is in the pitch panel.

A name wider than its box is condensed down to 62 % and then made smaller. Udon cannot measure TextMeshPro, so
the width comes from the font's table in `BroadcastRules.TextWidth` (other scripts: one em per character).

### Pitch panel

The pitches of the plate appearance seen from the center camera: a mark for each on the strike zone and a list with
type and speed (the last one on the tile, five more above it). Colour and tip of a mark are the pitch type (a tip
points the way the ball breaks, mirrored for a left-hander), its number is the order. The lit batter's box is the
batter's side in the colour of the team at bat.

A new pitch (`Pitch`, `First` for the first one): its path runs in as nine dots, the mark lands, the list moves up,
a gold tile opens over the dark one. After 4 s (`Settle`) the tile turns dark and the path goes. A pitch that ends
the plate appearance stays until then or until the camera leaves.

- **Data**: `BroadcastPitchAdapterBehaviour` hears the ball's release and the crossing observer of the pitch
  (`PitchCrossingBehaviour.observerListener`, told after the umpire's `resultListener`), so every client has its own
  measurement and nothing is synced. The type is estimated three frames after the release
  (`PitchTypeEstimator`). A bounced pitch is drawn where it would have crossed the front of the plate; one that never
  came near the plate is listed after 2.5 s without a mark.
- Only pitches between "ball in play is possible" and the plate appearance's end count (`source.live`); machine
  pitches never do. The panel holds the pitches the client saw since the broadcast started: a streamer who starts
  in the middle of a plate appearance sees the rest of it.
- 12 marks are kept; from the 13th pitch on the oldest mark is replaced.

### Today's results

What each player did in this match comes from [today's record](player-profile.md#todays-record), which the stadium
screen reads too (since 2026-12-30, #128; before, the broadcast kept its own, which was known only when it ran from the
match's start). The broadcast's client records as well, so that a steal or a home run is told at once. When the match was
not followed from its start (`complete`), the cards show name, order and position, and the break shows what the match
state itself has. `BroadcastStatsAdapterBehaviour` puts the numbers into the cards' form, with the
[pictures and career statistics](player-profile.md), and keeps the sums of a half inning.

- **Plate appearances** come from `MatchControllerBehaviour.CopyLastPlay`, by the plate appearance's id, so an umpire's
  correction replaces the result instead of adding one.
- **Runs** belong to the pitcher who was in when the run came in. **RBI** are the runs of the
  batter's play; the match state does not know errors, so a run on an error counts as one.
- **Steals**: a runner who is on the next base, or out, without a plate appearance's end between. An advance on a
  passed ball or a wild pitch counts as a steal.
- **Home run**: distance, exit speed and launch angle from the ball's flight as it left the bat, continued without fence
  and stands to the ground.

### Cards

`BroadcastLowerThirdBehaviour`: the team's tab, the name's line and one part under it.

| Card | Under the name |
|---|---|
| Batter | his day (hits and at-bats, up to two of home runs, RBI, steals) and a tile for each plate appearance, hits on gold; `FIRST AT-BAT` |
| Out | the result on red; after a strikeout type and speed of the pitch |
| Home run | `SOLO` … `GRAND SLAM` on gold, distance, exit speed, launch angle |
| Pitcher | pitches, strikeouts, walks, hits, runs, top speed; 5 s on C1 at the start of a half inning and after a change |

The batter's and the pitcher's card have the player's [picture](player-profile.md) at the left end, a square as high as
the card (the card is that much wider), and below everything a line of career statistics when there are any. The out and
the home run have neither. Without a picture the card is as before.

The steal tag: `STOLEN BASE` on gold with his steals today, `CAUGHT STEALING` / `PICKED OFF` on red with the base. It hangs
on the bug's two lines and moves with them when they fold.

### Boards

`BroadcastBoardsBehaviour`, one at a time.

| Board | Content | Shown |
|---|---|---|
| Home run | the band in the team's colours | from the home run until the batter's card |
| Score | both teams; the old score, after 1.2 s the new one and the runs added | 5 s after a play with runs (after a home run once he is home); further runs meanwhile are added |
| Break | page 1 (4 s): `MIDDLE OF` / `END OF`, runs, hits, left on base of the half inning, line score; page 2 (4 s): `DUE UP`, three batters with their day | half inning ends |
| Line-ups | both teams' orders and pitchers | from the match's start until the first batter is in the box, 5 s at least |
| Final | score, winner, line score | the match's end |

Due up has the picture left of the order, line-ups between order and position (the team's colour when there is none).
Career statistics stand at the right of `TODAY` and at the end of a line-up's row.

The line score shows nine innings, in extra innings the last nine. `3 OUT` covers the lamps of the score bug until 2 s
after the third out.

### Drawing

- The cards and boards are plain plates of any size: their colours are the strips of `BroadcastBoards.png` (512², no
  mipmaps, uncompressed: BC7 lets the picture shine through gradients), stretched by Unity. `export.js` writes all
  three images; with a sheet's name only that one.
- Plates, gradients, shadows and marks are sprites of `Runtime/Textures/BroadcastGraphics.png` (2048², twice the
  design's size), written with `BroadcastGraphics.json` from the design by
  `node Tools/VVBC.BroadcastGraphics/export.js` (needs Chrome). Change `parts.js`, export, then **Rebuild Graphics**.
  The plates' outermost pixels go on into the gaps of the image; without that the field shows along their joints.
- Whatever has a team's colour (name plates, chips, tabs, bands, the lit batter's box, the wipe's outer bands) is a
  sprite of `BroadcastTeams.png` (1024², not sRGB). It holds amounts instead of colours: red Away's, green Home's,
  blue white, the rest ink. `VVBC/Broadcast Team Plate` mixes them with the `Row` role of the
  [team colours](team-colors.md), which white letters can stand on for every pattern. The graphics hear nothing of a
  change; the shader reads the world's table. In the plates of the score bug these places are open.
- Red of an out, gold and the pitch types' colours are never a team's.
- Texts are TextMeshPro (Barlow Semi Condensed Bold; VRChat's fallback for other scripts), set on their base line and
  never cut off: a line of a fallback font is higher than its box and would disappear. The four names are set in bold
  with a material of their own (`BarlowSemiCondensed-Bold SDF Names`), which only thickens the fallback font.
- Motions are baked by the builder into the Animator Controllers in `Runtime/Animations/Broadcast`. Each clip writes
  every animated value, and the Behaviours switch the Animator on only for the time of a motion.
- Nothing runs between events. Measured in ClientSim on the development PC (2026-12-24, sample data, three pitches):
  the score bug 0.66 ms on average per event, 4.0 ms at most; the pitch panel 0.30 ms on average, 2.5 ms at most.

## Output

### Fit shader (R5)

Mesh: the FitVolume box. The fragment draws the feed full-frame when all hold:

1. `_VRChatMirrorMode == 0`;
2. `_VRChatPhotoCameraPos` lies inside the volume (primary condition; immune to the mode bugs);
3. the current camera is the photo camera: `_VRChatCameraMode != 0`, or, when the mode reads 0
   because of the Spout bug, the rendering camera position equals `_VRChatPhotoCameraPos`.

Vertex: clip-space full-screen quad, `ZTest Always`, Overlay queue; renderer bounds enlarged so
the box is never culled. Aspect: the feed is letterboxed (or pillarboxed) by comparing
`_ScreenParams` with the texture size (fill/crop as an option). The streamer's own head inside
the volume does not trigger it (condition 2 uses the photo camera only).

### Desktop full-screen

**Implemented 2026-12-23; checked in ClientSim (in, out, STOP inside), device check pending.** The
VRChat stream camera is not usable on desktop,
so a desktop streamer needs the feed on the normal screen. The fit volume does both jobs: a VRChat
camera placed in it shows the feed (unchanged), and a desktop player who walks into it gets the
feed over the whole screen.

| State (broadcast started) | Player's own screen | VRChat camera in the volume |
|---|---|---|
| Desktop, in the volume, VRChat camera off | feed, full screen | — |
| Desktop, in the volume, VRChat camera on | normal view | feed (fit) |
| Desktop, outside the volume | normal view | feed (fit) |
| VR, anywhere | normal view | feed (fit) |

While the broadcast is off, nothing is drawn anywhere. The VRChat camera takes priority so that
walking in to place it does not cover the view needed to place it. The player leaves full screen by
walking out; STOP, a respawn or a teleport out also ends it. The number keys keep working in it.

**Why the 2026-12-16 version showed nothing.** The full-screen quad was drawn only when
`_VRChatCameraMode == 0` and the rendering camera was within 5 cm of `_VRChatScreenCameraPos`.
ClientSim (SDK 3.10.6) never sets that global, so it could not work there. On device the fit quad
works on desktop with the same mesh, texture and shader, which leaves this condition as the main
suspect; which half fails was not measured. The new design uses neither value.

**Decision** (`BroadcastControllerBehaviour._CheckCamera`, the existing 2 Hz loop that runs only
while started; no new loop, collider or trigger event):

- `cameraActive` = `PhotoCamera` is not null and `Active` (null in ClientSim = off).
- `viewerInArea` = not in VR, not `cameraActive`, and the point 1 m above
  `Networking.LocalPlayer.GetPosition()` is inside the volume (`BroadcastRules.InsideUnitBox`).
  The feet position is used, not the eyes, so the avatar's height does not matter; the 1 m lift
  is needed because the volume starts 0.3 m above the floor.
- On a change only: `ApplyOutputs`, where
  `screenRenderer.enabled = started && viewerInArea`. START and STOP clear `viewerInArea`.
- Entering and leaving take effect within 0.5 s.

The room arrival (x 0) and the desk (x ±0.8) are outside the volume (x 1.7–3.1), so arriving and
using the desk never turn full screen on.

**Drawing** (`VVBC/Broadcast Fit`, `_Mode` 1): the clip-space quad stays, and its only shader
condition is `_VRChatMirrorMode == 0`. The camera is chosen by layer instead: the
`DesktopFullScreen` object moves from Default to **PlayerLocal (10)**, which the player's own
camera draws and neither broadcast camera does (program mask excludes 10, graphics camera draws UI
only), so the feed cannot contain itself. `_Mode` 0 is not changed. Letterboxing is not changed.

**Removed**: the desk's DESKTOP FULL SCREEN switch, keypad `.`, `SetDesktopFullScreen`,
`ToggleDesktopFullScreen`, `desktopFullScreen` and its PlayerData key. A value already saved under
`vvbc.broadcast.desktopFullScreen` is left unread. Full screen outside the volume is no longer
possible. In place of the switch the desk shows one line: `DESKTOP: STEP INTO THE AREA FOR FULL SCREEN`.

**To check on device** (desktop):

1. The feed fills the screen in the volume and goes away outside it, also while moving and turning.
2. The VRChat menu (Esc) appears over the feed. If it does not, full screen has to end while the
   menu is open; that is designed only if needed.
3. The Ballpark post-processing also applies to the feed on this path; compare with the desk monitor.
4. Placing the VRChat camera in the volume works as before, and the camera never shows the
   full-screen quad.

If the quad is still not drawn, the fallback is a camera above the main camera's depth, Target Eye
None, drawing only the feed, enabled from Udon.

### Resolution (R6)

See *Switcher desk UI → RenderTexture*: 720p / 1080p / 4K, created dynamically, default 1080p.

## Layers and exclusion (R8)

Goal: UI, panels, practice markers and switches are **absent from the broadcast feed, visible in
the player's own view, and available to the ordinary VRChat camera**. Only the broadcast cameras'
culling masks are ours to choose, so the split is done by layer.

What VRChat documents (creators.vrchat.com/worlds/layers, checked 2026-12-15):

| Layer | Main camera | VRChat camera | Interaction |
|---|---|---|---|
| UI (5) | yes | when the user enables "UI" in the camera | passthrough; the UI pointer ignores it unless the VRChat menu is open |
| UiMenu (12), InternalUI (19) | menus / nameplates | | passthrough |
| PlayerLocal (10) | local player | | passthrough |
| MirrorReflection (18) | no (mirrors only) | | passthrough |
| User 22–30 | not documented | not documented | blocks by default |

**Decision (2026-12-15): aids go on the built-in UI layer (5); no user layer is added.** A
photographer who wants them turns on "UI" in the VRChat camera. A user layer would add a project
setup step and depend on VRChat's undocumented and changeable handling of user layers.

Current Ballpark inventory (renderers by layer, 2026-12-15): almost every aid is on **Default**,
mixed with stadium geometry, e.g. `Bullpens/*` (pitch settings panels, machines), `HomePlateSet`
(SharedRig already has 7 renderers on UI; Visual, PermanentObjects), `ManualPitchMound/Feedback`,
`Cursor`, `CatcherLead`, `RecallSwitch` (Interactive), `ThrowAim/Tracker` + label,
`BattingFeedback`, `MatchManager/UmpireCallEffect`, `VVBCMainMenu`, `FpsViewer2` (since removed; now the menu's [FPS page](fps-page.md)), `QvPen` (Pickup /
Ignore Raycast canvases). Stadium boards (`BackScreenCanvas`, `BacknetScreenCanvas`) stay visible.

Rules for the move:

- Move **renderers only**. The UI layer is interaction passthrough and ignored by the UI pointer,
  so anything that must be clicked or picked up (switch colliders, VRCUiShape canvases, pickups)
  keeps its current layer. Where renderer and collider share a GameObject today, the visual is
  split into a child on UI. Collision and interaction therefore do not change.
- World-space canvases are culled by their Canvas GameObject's layer. An interactive canvas
  keeps its root (VRCUiShape, collider, raycaster) on its current layer and draws through a
  nested Canvas on UI; whether the UI pointer still reaches graphics in a nested canvas on UI is
  the first device check below.
- Prefab-owned aids (VVBC prefabs) are changed in the prefabs, not as scene overrides.
- **Backstop net** (2026-12-27): the net and its supports are on the built-in **Water layer (4)**, which nothing else in
  Ballpark uses; the brain camera leaves it out, every other camera draws it. The nets keep their baked light;
  their colliders moved to children on Default, so what the net stops does not change. To check on device: the net is
  still there in the VRChat camera and in mirrors.
- Brain camera culling mask: everything except Water, UI, UiMenu, InternalUI and PlayerLocal. MirrorReflection
  stays in (2026-12-17): the streamer's own avatar is drawn there in full (PlayerLocal is the
  headless first-person copy), so excluding it left the streamer out of the feed. Ballpark has no
  other renderers on it except the broadcast's [strike zone frame](#strike-zone-frame) and [ball](#broadcast-ball).
- Broadcast graphics need no layer of their own: the graphics canvas sits alone in an isolated
  spot under the field (away from the streaming room), on UI; the graphics camera renders only UI
  with a short far clip that reaches nothing but the canvas, clearing depth only.
- Ball-visibility aids (distance enlargement, outline, marker) are client-local and tuned to the
  player's view, so the feed has none of them (aid renderers on UI, enlargement suspended). It has a
  [ball of its own](#broadcast-ball) for hits and throws; pitches show the plain ball.
- The hidden room is below the field surface and never in a broadcast camera's view.

### Strike zone frame

Decided 2026-12-27 (#109). The pitching shot 01 (C1), automatic or held by hand, shows the main field's strike
zone frame; no other shot does, and the ball phantom and the practice lanes' frames stay out of the feed.

- The players' frame is an aid on UI, so the feed has a frame of its own: `Logic/ZoneFrame`, a second
  `StrikeZoneFrameBehaviour` (`fixedBorder`) with the LineRenderers `Line` and `Border` on
  **MirrorReflection (18)**. The players' own view never draws that layer, so nobody sees two frames.
- It has no work of its own: the main field's frame redraws it when the batter or the height changes
  (`follower`). The director enables the two renderers with C1 and disables them at every other shot
  and at the stop (`zoneFrameLines`); while the broadcast is off they are never drawn, and on the other
  clients never at all.
- Line 15 mm (about 3 pixels at 1080p; the players' 5 mm would be one), black border 10 mm outside it,
  on by default (`showBorder`). Set the widths and colours on the two LineRenderers. The player's
  Settings / Ball border switch does not touch it.
- The layer is drawn in mirrors, so the streamer sees this frame in a mirror while C1 is on
  air. To check on device: mirrors, and whether the VRChat camera draws it.
- **VVBC > Broadcast > Build In Open Scene** places it; **Update Cameras And Zone Frame In Open Scene** adds
  it to an existing broadcast and leaves an existing frame's settings.

First device check (in the first Ballpark test build, no separate test world): an interactive
canvas whose root (VRCUiShape) stays on its layer with a nested Canvas on UI is still clickable in
VR and desktop with the menu closed. If the UI-layer approach fails, the fallback is a user layer
(accepted by the user, 2026-12-15).

### Broadcast ball

Decided 2026-12-30 (#155). A follow shot films a fly ball from 60-140 m at 12-40°, where the ball is 1-4 pixels at
1080p. While the real ball is that small, the feed shows a larger white ball with a black line around it in its
place. It is always on while the broadcast runs; there is no switch.

| Material `MT_BroadcastBall` | Value | 1080p | 720p |
|---|---|---|---|
| `_MinSize`, smallest diameter / picture height | 0.6 % | 6.5 px | 4.3 px |
| `_MaxScale`, largest scale | 6 (44 cm) | | |
| `_OutlineWidth` / picture height | 0.2 % | 2.2 px | 1.4 px |
| `_FadeRange` | 0.25 | | |
| `_MaxForward`, largest shift towards the camera | 2 m | | |
| `_Color`, `_OutlineColor` | white, black | | |

- **Which ball, when**: the main field's ball (knocks included) from a hit or a throw to the catch, pickup or recall, also when
  the broadcast starts or stops meanwhile. Not a pitch, the bullpens or the practice lanes. All cameras alike.
- **Size** (`VVBC/Broadcast Ball`): from the projection of the camera that draws it and the ball's depth, so distance, lens and
  resolution need no Udon. Below `_MinSize` the ball is drawn at `_MinSize`, up to `_MaxScale` times the real one.
- **Coming and going**: disc and line fade in together while the needed scale goes from 1 to 1 + `_FadeRange`. A ball that is
  large enough gets neither, and its picture does not change.
- **Unlit**, because a high ball filmed from below shows its shaded side.
- **Centre**: the real ball's. It is drawn nearer to the camera on the same line of sight, which does not change the picture,
  until its lowest point is no lower than the real ball's: a ball rolling on the grass does not sink into it. The shift
  ends at `_MaxForward`, so a wall or a player up to 2 m in front of the ball may not hide it. (Until 2027-01-01 the disc was raised instead,
  up to 1.7 times its radius, and the trail ended below it.)
- **Depth-tested**: walls, the fence and players hide it. The backstop net is not in the feed.
- **Bounds**: the renderer is a Cube of 3 m, which the vertex shader flattens to the disc; so it is not culled while the
  disc reaches into the picture.
- **Who sees it**: `Visual/BallModel/BroadcastBall` of `Ball.prefab` is on **MirrorReflection (18)**, which the players' own
  view does not draw. The shader leaves out mirrors (`_VRChatMirrorMode`) and VRChat's own camera (drawn from
  `_VRChatPhotoCameraPos`). To check on device.
- **Udon**: `SuspendBallEnlargement` (start / stop) also tells the ball that a broadcast runs; `BallBehaviour` then switches
  the renderer at the start and end of a flight. Nothing per frame, nothing synchronised, and on a client without a
  broadcast one comparison per flight.
- **Trail** (`VVBC/Broadcast Trail`, `FlightVisual/BroadcastTrail`, MirrorReflection): the feed's own trail for these flights, as
  wide at the ball as the disc and at the same depth; the size code is shared (`VVBCBroadcastBall.cginc`). Its
  TrailRenderer only gives the line (width next to nothing, lighting data for its direction, texture mode Stretch); the
  shader makes the width. `MT_BroadcastTrail` must keep the size values of `MT_BroadcastBall`.
  `BallBehaviour` shows it while the broadcast's ball and the speed trail are both on, with the speed trail's length. Meanwhile the
  speed trail is on UI on this client, so the feed shows one trail and the streamer still sees the usual one. A pitch
  keeps the speed trail in the feed.
- The flight path and the marker stay out of the feed.

The ball in Ballpark at 1080p, before | after, then both magnified: roof, fence, roof from C5, stands, turf, outfielder
([720p](images/broadcast-ball-720p.png)):

![Broadcast ball before and after at 1080p](images/broadcast-ball-1080p.png)

These pictures are from before 2027-01-01, with the disc raised and the thin trail. The ball at its centre with its own trail,
same moment and camera, 6x magnified:

![Broadcast ball and trail before and after](images/broadcast-ball-trail.png)

## Performance

- Off: zero (inactive hierarchy, no listeners before the first start).
- On: one extra scene render per frame at the chosen resolution (the main cost; 4K is roughly
  a second full render at 4x the pixels), a graphics overlay render, the fit pass, and the
  director's event handlers. Measured with the Performance Budget and in-client frame time
  before and after; numbers reported in the implementation PR.
- Director and graphics follow the T# performance rules: no cross-Behaviour calls in hot
  methods, fields read directly, side effects in small public methods.

## Validation plan

- Broadcast ball: T# tests of when it is drawn (`BallBehaviour.Visual.Tests.cs`); sizes at 1080p, 720p and 4K, occlusion, the
  ground, mirrors and VRChat's camera by rendering the material in the Editor; fly balls from C2 and C5 in ClientSim.
- T# tests: director state transitions from synthetic event sequences; caption/score text
  formatting; fit-volume inclusion maths (mirrored in C# for the shader); the desktop full-screen
  rule (VR, VRChat camera on, feet inside / outside).
- ClientSim: start/stop, zero listeners before start, shot sequence over a simulated plate
  appearance, resolution switch. `PhotoCamera` is null in ClientSim, so the fit shader is
  checked in the Editor with a test camera and the globals set by hand. Desktop full screen needs
  no VRChat global, so walking in and out of the volume is checked in ClientSim.
- Real device (required): VR and desktop handheld/stream camera, Spout, *Audio from Camera*,
  mirrors present, OBS capture at 1080p and 4K, a participating streamer.

## Decisions (2026-12-15)

- **D1** Participating streamers fix their VRChat camera inside the fit volume in the streaming
  room and use *Audio from Camera*. No personal volume, no dolly.
- **D2** A manual cut holds until Auto is selected.
- **D3** Number keys switch cameras (assignment above); keys are ignored while the broadcast is off.
- **D4** The streaming room is reached by teleport; the entry is built at the final stage.
  During development the room (desk, fit volume, start switch) sits in the passage behind a dugout.
- **D5** Ball and match listener APIs stay as they are; after a stop the handlers return on
  their first line.
- **D6** T# supports what UdonSharp supports, so Cinemachine and `VRCCameraSettings` are used
  directly (no feasibility probe).
- **D7** `Runtime/Broadcast/`, reading Ball and Match through root adapters.
- **D8** (2026-12-23) Desktop full screen follows the player standing in the fit volume; the
  VRChat camera keeps priority; the switch and keypad `.` are removed.
- **D9** (2026-12-27) A steal of 2B is shown from high home (C5), not from the center camera, also when the catcher
  does not throw. Runs are shown at home plate. The backstop net is not in the feed. All displays of the second stage
  with the five additions (batter's day, two pages of a break, pitcher's card, steal tag, wipe) are adopted.

## Open items

- Unit 1 follows the ball's root transform (the physics transform). Whether a remote client's
  ball root is smooth enough for the follow shot, or the client-local visual has to be followed,
  is checked on device.

- The first-build device check above (nested canvas interaction); fallback user layer.
- Shown in the broadcast (2026-12-15): the umpire call effect, QvPen drawings and the bullpen
  pitching machines stay on their layers.
