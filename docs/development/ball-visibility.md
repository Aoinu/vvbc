# Ball visibility

Source: `Runtime/Gameplay/Ball/BallVisibilitySettingsBehaviour.cs` (settings, Settings page),
`Runtime/Gameplay/Ball/BallBehaviour.Visual.cs` (what a ball draws), `Runtime/Shaders/VVBCBallMarker.shader`
with `Runtime/Materials/MT_BallMarker.mat`,
`Runtime/Shaders/VVBCBallOutline.shader` with `Runtime/Materials/MT_BallOutline.mat`, and
`Runtime/Shaders/VVBCBallUnlit.shader` with `Runtime/Materials/MT_BallUnlit.mat`.

Against some ballpark roofs and skies a fly ball is hard to follow. Local visual aids make the ball
easier to see, and each player switches them for themselves on the unified menu's **Settings**
category:

| Setting | What it shows | Default | Distance (slider) |
|---|---|---|---|
| Flight path | the world-space flight path line | off | - |
| Distance enlargement | the ball model drawn larger the farther it is from the player | on | start, 20 m (5-60) |
| Marker | a camera-facing ring around the ball at a fixed apparent size, through walls | on | shown beyond, 25 m (0-60) |
| Outline | a black outline of a fixed on-screen thickness | on | shown beyond, 15 m (0-60); width 0.05° (0.01-0.20) |
| Unlit ball | the ball model drawn without lighting | off | - |
| Zone frame border | a black line around the strike zone frame ([below](#strike-zone-frame-border)) | off | - |

The speed trail (the short TrailRenderer behind the ball) is not a setting and stays as it is.

**Who may use them.** Everyone, whatever their side, role or glove.

All of them are client-local presentation. None changes the ball's collider, flight, contact, catch
or strike judgment, or any synchronised state; nothing is sent over the network. Each client draws
every ball by its own player's settings.

## Scope and window

**Which ball.** The four aids (flight path, enlargement, marker, outline) are drawn on the main
field's ball only: the main HomePlateSet's shared Ball, which is also the knock's Ball. Bullpen and
other lanes' balls (local practice lanes included) never draw them. The **unlit ball** applies to every ball
(`BallBehaviour`) and to the knock's waiting ball (`DisplayBall`), at all times.

**When.** The aids are drawn while the ball is **flying** on this client: from `StartFlight`
(`BeginFlight`) to the hold or `Stage` that ends it (`EndFlight`). That includes a ball rolling or
lying in the field until someone picks it up. A held or staged ball shows none of them and its
model is at scale 1.

**Pitches.** A pitch draws no flight path and no enlargement; the marker and the outline still
apply. A flight is a pitch from its `StartFlight(pitch: true)` (machine, hand and batting pitcher
pitches) until a hit on it begins a batted flight (`BeginFlight(false)`, local or remote) or the
flight ends. A pitch nobody hits stays a pitch while it rolls on (a ball past the catcher).

**Broadcast.** While the broadcast camera runs on this client the enlargement is suspended
(`BallBehaviour.SuspendEnlargement`, from the broadcast director's start / stop): it scales the
model for every camera, so the feed would show it. The player's setting is kept and applies again
after the stop. The feed has a [ball of its own](broadcast-camera.md#broadcast-ball) instead
(`Visual/BallModel/BroadcastBall`, on MirrorReflection), which `BallBehaviour` draws for hits and throws while
the enlargement is suspended; none of the settings here changes it, and no player sees it.
Throws, hits and knocks are not pitches.

Batting phantoms (`BallPhantomBehaviour`), the bat swing trail of the batting feedback, the
landing indicator, Pitch Fade and the pitching machine's and pitchers' model balls are not touched.

## Settings store

`BallVisibilitySettingsBehaviour` (`Runtime/Gameplay/Ball/`, Sync None) on `VVBCMainMenu/Menu/Logic/VVBCBallVisibility`
(`Logic` is always active; the object name is `BallBehaviour.VisibilitySettingsName`). It is both the store of the
local settings and the view of the Settings / Ball page (the menu's views live on `Logic`, see
[menu](menu.md#navigation)).

- Edit API used by the page: `SetPath`, `SetEnlarge`, `SetMarker`, `SetOutline`, `SetUnlit` (bool)
  and `SetEnlargeDistance`, `SetMarkerDistance`, `SetOutlineDistance` (float, rounded to whole
  metres and clamped to the slider range) and `SetOutlineWidth` (degrees, rounded to 0.005 and
  clamped to 0.01-0.20; a stored value outside it is clamped the same way). Each stores the value, writes PlayerData (below),
  redraws the page and pushes the values to the registered balls.
- References: `mainFieldBall` (the main field's Ball) and `extraBallRenderers` (the knock's
  `DisplayBall` renderers), both set by **Connect Unified Menu In Open Scene** from the scene's
  `AutomaticKnockBehaviour` (`ball`, `displayBall`); `unlitBallMaterial` (`MT_BallUnlit`), set by
  the menu prefab builder.
- `RegisterBall(BallBehaviour ball)`: every ball registers at its `Start` (and, if it had not yet,
  at its first flight) and is pushed the current values at once. Destroyed balls
  leave null entries that are skipped and reused.
- Push: the main field's ball gets `ApplyVisibility(path, enlarge, marker, outline, enlargeDistance)`
  with the settings; every other ball gets all four off. Every ball gets `ApplyUnlit(material or null)`.
- The marker and outline distances and the outline width are shader globals (`VRCShader.SetGlobalFloat`,
  `_UdonVVBCBallMarkerDistance`, `_UdonVVBCBallOutlineDistance` and `_UdonVVBCBallOutlineWidth`), written from the store's `Start`
  on and at every change. The extra renderers' materials are switched at the same time.
- Persistence: PlayerData keys `vvbc.view.ballPath`, `vvbc.view.ballEnlarge`, `vvbc.view.ballMarker`,
  `vvbc.view.ballOutline`, `vvbc.view.ballUnlit` (bool) and `vvbc.view.ballEnlargeDistance`,
  `vvbc.view.ballMarkerDistance`, `vvbc.view.ballOutlineDistance`, `vvbc.view.ballOutlineWidth` (float). Restored in
  `OnPlayerRestored` for the local player, then pushed; until then the defaults apply. A stored
  distance or width outside the range is clamped.

The Behaviour sits in `Ball/` so that it and `BallBehaviour` see each other's types
(T# shows a Behaviour only its own folder and below).

### How a ball finds it

At its `Start` (renderers present) a ball looks the store up once with
`GameObject.Find("VVBCBallVisibility")` and registers. A scene without the menu keeps the ball's own
defaults (flight path on, nothing else, lit). Unit tests never run a ball's `Start` with renderers,
so they never search.

The ball keeps private copies of the pushed values (`_showPath`, `_enlarge`, `_showMarker`,
`_showOutline`, `enlargeStartDistance`) and applies a push immediately, also mid-flight:

- flight path turned off: cleared and disabled; turned on mid-flight (not a pitch): the path starts
  from the current position;
- enlargement turned off: model back to scale 1;
- marker / outline: renderer enabled only while flying and on.

The instances that override the Ball's Udon variables do not get the prefab's `flightMarker` and
`flightOutline` references, so the ball takes `FlightVisual/Marker` and `Visual/BallModel/Outline`
itself when they are empty. `Visual/BallModel/BroadcastBall` and `FlightVisual/BroadcastTrail` have no reference in the prefab: every ball looks them up there.

## Strike zone frame border

ZONE FRAME BORDER on the same page (default **off**) adds a black line around the white strike zone
frame, for this player only. It applies to every frame the player sees (the main field's, the
bullpens' and the practice lanes'); the broadcast's frame has its own setting. The white line, the
zone and the judgment do not change.

- PlayerData key `vvbc.view.zoneBorder` (bool), restored with the others.
- Every `StrikeZoneFrameBehaviour` registers at its `Start` (`RegisterZoneFrame`), as a ball does,
  and is pushed the value then and at every change (`ApplyBorder`).
- Width (5 mm) and colour are set on the `Border` LineRenderer under `StrikeZoneFrame` in
  `HomePlate.prefab`. The border's inner edge lies on the white line's outer edge at any width.

## Flight path switch

The switch covers only `flightPath` (the world-space LineRenderer of the whole flight). When off, or
during a pitch, `StartPath` leaves the line cleared and disabled, so `UpdateFlightVisual` appends
nothing; `BeginFlight` / `EndFlight` still clear it. A hit on a pitch begins the line at the contact
point. The speed trail (`speedTrail`) is unchanged and always follows its speed rule.

## Distance enlargement

Only the model is scaled: `ballRenderer`'s Transform (`Visual/BallModel`), never the root, so the
SphereCollider, the Rigidbody and the strike observer's radius stay as they are.

```text
d     = distance from the local player's head (GetTrackingData Head) to the ball
scale = clamp(d / enlargeStartDistance, 1, enlargeMaxScale)
```

| Field (`BallBehaviour`) | Default | Reason |
|---|---|---|
| `enlargeStartDistance` | 20 m, the player's slider (5-60 m) | pushed by the store |
| `enlargeMaxScale` | 4 (Inspector) | 7.3 cm drawn at most 29 cm |

Between the two distances the ball keeps the apparent size it has at `enlargeStartDistance`.
The speed trail's `widthMultiplier` is scaled with it (its width is the ball's diameter); the
flight path keeps its width. The outline, a child of the model, follows the scale.

Update: in the existing flight `FixedUpdate` (`UpdateFlightVisual`), only while flying, enabled and
not a pitch; no new Update loop. The scale is written only when it changes. A pitch's
`BeginFlight` and `EndFlight` restore scale 1 and the trail's base width.

Known look: an enlarged ball lying on the ground sinks into it by up to (scale - 1) x radius.

## Marker

A red ring around the ball that keeps the same apparent size at every distance and always faces the
viewer. It is drawn entirely by a shader, without a texture; Udon only enables or disables the renderer.

```text
Ball
├── Visual
│   └── BallModel
│       ├── Outline    Quad, MeshRenderer (MT_BallOutline), disabled; no collider, no shadows
│       └── BroadcastBall   Cube, MeshRenderer (MT_BroadcastBall), disabled; the broadcast's only
└── FlightVisual
    ├── BroadcastTrail   TrailRenderer (MT_BroadcastTrail), disabled; the broadcast's only
    └── Marker         Quad, MeshRenderer (MT_BallMarker), disabled; no collider, no shadows
```

`VVBC/Ball Marker` (`Runtime/Shaders/`):

- Billboard in the vertex shader around the object's origin, facing the centre eye
  (the mean of both eyes in VR, so the ring has no stereo disparity of its own).
- Fixed apparent size: the ring is the band whose angle from the ball is within `_RingWidth / 2`
  (0.1°) of `_RingRadius` (1.19°, the line's centre); the quad is sized to its outer edge. The
  fragment shader draws it from the angle, with a one-pixel smoothed edge (`fwidth`), so it stays a
  solid line at every size on screen. (It replaced a texture whose thin ring was averaged with its
  black edges and the transparent inside in the small mipmaps, and so looked dark and see-through.)
- Distance gate: fully hidden nearer than the player's marker distance (the global
  `_UdonVVBCBallMarkerDistance`), faded in over `_FadeDistance` (5 m). Measured from the rendering
  camera, so it is also right on desktop and for VRChat's photo camera.
- Drawn on top (`ZTest Always`, Overlay queue): the point is to find the ball behind roof beams,
  the fence or players. Not drawn in mirrors (`_VRChatMirrorMode`).
- Look: `_Color` (red, 229 / 1 / 0), no outline; unlit, no shadows, no depth write.

## Outline

A black band just outside the ball's silhouette whose width is a fixed angle, so it has the same
thickness on screen at every distance, and is readable far away where the ball itself is a few
pixels.

`VVBC/Ball Outline` (`Runtime/Shaders/`) on one Quad, a child of the ball model:

- The ball is a sphere, so its silhouette is a circle of angular radius `asin(R / d)`, with `R` the
  model's radius (`_BallRadius` 0.0366 in the model's units, times the model's world scale, so the
  enlargement is followed) and `d` the distance from the centre eye.
- The vertex shader turns the quad to face the centre eye, puts it at the ball's front surface (so
  the ground behind a lying ball does not cover it) and sizes it to the ring's outer edge.
- The fragment shader keeps the band from the silhouette to the player's outline width (the global
  `_UdonVVBCBallOutlineWidth`, 0.05° by default) beyond it, with a one-pixel smoothed edge
  (`fwidth`), in `_Color` (black).
- Distance gate: hidden nearer than the player's outline distance (the global
  `_UdonVVBCBallOutlineDistance`), faded in over `_FadeDistance` (2 m).
- Depth-tested (`ZTest LEqual`, Transparent+10 queue, no depth write): unlike the marker, it is
  hidden behind walls, players and the glove. Not drawn in mirrors.

Udon work: `BeginFlight` / `EndFlight` and a settings push set `outline.enabled`; nothing per frame.

## Unlit ball

`VVBC/Ball Unlit`: the albedo texture times a colour, no lighting, fogged, opaque; the fallback's
shadow caster keeps the shadow. `MT_BallUnlit` uses the ball's albedo (`TX_Ball_Albedo`).
`ApplyUnlit` replaces `ballRenderer.sharedMaterial` with it and puts the model's own material back
when off (read the first time it is replaced). `MT_Ball` (`org.vvbc.assets`) is not changed.

## Menu: Settings category

The Settings category's **Ball** page (`PageBall`, built by `UnifiedMenuBuilder`) has one
row per setting: its name and an ON / OFF switch. The
enlargement, marker and outline rows also have a DISTANCE slider (vrcui WideSlider, whole metres)
with the value in metres, and the outline row a WIDTH slider (0.01-0.20°, step 0.005, shown as `0.050 deg`). The view is `BallVisibilitySettingsBehaviour`; it draws on `_OnPageShown`
and on every change. **Connect Unified Menu In Open Scene** reverts the store's variables to the
prefab and sets `mainFieldBall` and `extraBallRenderers`.

## Performance

- Flight path off (the default) removes the per-step path work; a pitch has none either.
- Enlargement on: one `GetTrackingData`, a distance and at most one `localScale` write per physics
  step on the main field's ball while it flies (not during a pitch); off: nothing.
- Marker and outline: no Udon per frame; one extra transparent quad each on the main field's ball.
- Unlit: one material switch per ball when the setting changes.

## Validation

T# tests (`BallBehaviour.Visual.Tests.cs`, `BallVisibilitySettingsBehaviour.Tests.cs`):
the scale curve; path off leaves the line disabled and empty; pushed values (outline and the
enlargement distance included); a pitch draws no path and a hit begins a batted flight; `EndFlight`
restores scale and trail width; the broadcast's ball (hits and throws only, started and stopped
mid-flight, whatever the settings); defaults; each setting changes only its own value; the distances
are whole metres and the outline width multiples of 0.005° within their ranges; the main field's ball gets the aids and any other ball none.
PlayerData, the shader globals, renderers and head tracking are not modelled by the test runner,
so restore, the distances in the shaders and the unlit switch are checked in ClientSim.

ClientSim: a knocked fly ball with each aid on and off, toggled mid-flight; a pitch (no path, no
enlargement) and a hit on it; a bullpen ball (no aids, unlit follows); the sliders.
Real clients (VR and desktop): readability against the Ballpark roof and sky, the outline's width
and the distances, that the enlarged ball does not disturb catching, and that another player's
settings do not change this client's view.

## Decisions

1. The settings have a page of their own, not one per feature.
2. The switch covers the flight path only; the speed trail stays.
3. Defaults: flight path off, enlargement on, marker on, outline on, unlit off.
4. Settings are saved in PlayerData.
5. The marker is drawn through walls; the outline is depth-tested.
6. Distances: enlargement 20 m (5-60) / x4, marker 25 m (0-60) / ring 1.19° wide 0.1°, outline 15 m (0-60) with a
   player-set width of 0.05° (0.01-0.20) (to be tuned on device). The flight path has no distance.
7. Everyone may use the aids (no side, role or glove condition).
8. The aids apply to the main field's ball only; the unlit ball applies to every ball, always.
9. A pitch draws no flight path and no enlargement.
10. The unlit ball uses a VVBC shader (no lilToon / Mochie dependency).
