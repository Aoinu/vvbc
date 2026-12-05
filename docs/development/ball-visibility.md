# Ball visibility

Source: `Runtime/Ball/BallVisibilitySettingsBehaviour.cs` (settings, eligibility, Config page),
`Runtime/Ball/BallBehaviour.Visual.cs` (what a ball draws), `Runtime/Shaders/VVBCBallMarker.shader`
with `Runtime/Materials/MT_BallMarker.mat` and `Runtime/Textures/BallMarker.png`, the duty hand-over
in `Runtime/RosterGloveEquipmentBehaviour.cs` and the equip notice in
`Runtime/Ball/Fielding/GloveBehaviour.cs`.

Against some ballpark roofs and skies a fly ball is hard to follow. Three local visual aids make
the ball easier to see, and each player switches them for themselves on the unified menu's
**Config** category:

| Aid | What it shows | Default |
|---|---|---|
| Flight path | the existing world-space flight path line | off |
| Distance enlargement | the ball model drawn larger the farther it is from the player | off |
| Marker | a camera-facing ring around the ball, beyond a distance, at a fixed apparent size | on |

The speed trail (the short TrailRenderer behind the ball) is not a setting and stays as it is.

**Who may use them.** Only the defensive side: during a match the defense's fielders (and players
outside the roster), otherwise players wearing the glove. The offense and the defense DH have every
aid off during a match, whatever their settings ([eligibility](#eligibility)).

All three are client-local presentation. None changes the ball's collider, flight, contact, catch
or strike judgment, or any synchronised state; nothing is sent over the network. Each client draws
every ball by its own player's settings.

## Scope and window

The aids apply to every `BallBehaviour` (SharedRig and LocalRig HomePlates, knock, fielding) while
the ball is **flying** on this client: from `StartFlight` (`BeginFlight`) to the hold or `Stage`
that ends it (`EndFlight`). That includes a ball rolling or lying in the field until someone picks
it up, which is where a fielder needs it most. A held or staged ball shows none of them and its model
is at scale 1.

Batting phantoms (`BallPhantomBehaviour`), the bat swing trail of the batting feedback, the
landing indicator and Pitch Fade are not touched.

## Settings store

`BallVisibilitySettingsBehaviour` (`Runtime/Ball/`, Sync None) on `VVBCMainMenu/Menu/Logic/VVBCBallVisibility`
(`Logic` is always active; the object name is `BallBehaviour.VisibilitySettingsName`). It is both the store of the
three local settings and the view of the Config page (the menu's views live on `Logic`, see
[menu](menu.md#navigation)).

- Settings: flight path (default off), enlargement (off), marker (on).
- Edit API used by the page switches (`_PathToggled`, `_EnlargeToggled`, `_MarkerToggled`):
  `SetPath(bool)`, `SetEnlarge(bool)`, `SetMarker(bool)`. Each stores the value, writes PlayerData
  (below), redraws the switches and pushes the effective values to the registered balls.
- `RegisterBall(BallBehaviour ball)`: a ball registers the first time it starts a flight and is
  pushed the current values at once. Destroyed balls (an ended LocalRig) leave null entries that
  are skipped and reused.
- Persistence: PlayerData keys `vvbc.view.ballPath`, `vvbc.view.ballEnlarge`,
  `vvbc.view.ballMarker` (bool). Restored in `OnPlayerRestored` for the local player, then pushed;
  until then the defaults apply. Same pattern as the glove and the pitching calibration.

The Behaviour sits in `Ball/` so that it and `BallBehaviour` see each other's types
(T# shows a Behaviour only its own folder and below).

### How a ball finds it

At its first `BeginFlight` a ball looks the store up once with
`GameObject.Find("VVBCBallVisibility")` (found or not, as the config root is looked up) and
registers. A scene without the menu keeps today's look (flight path on, no enlargement, no
marker): the ball's own defaults. Unit tests never start a flight through `BeginFlight` with a store, so they
never search.

The ball keeps three private copies of the **effective** values (setting and eligibility,
`_showPath`, `_enlarge`, `_showMarker`) and applies a push immediately, also mid-flight:

- flight path turned off: cleared and disabled; turned on mid-flight: the path starts from the
  current position;
- enlargement turned off: model back to scale 1;
- marker: renderer enabled only while flying and on.

## Flight path switch

The switch covers only `flightPath` (the world-space LineRenderer of the whole flight). When off,
`UpdateFlightVisual` skips `AppendPath` (no per-step path work) and the renderer stays disabled;
`BeginFlight` / `EndFlight` still clear it. When on, the behaviour is exactly today's. The speed
trail (`speedTrail`) is unchanged and always follows its speed rule.

## Distance enlargement

Only the model is scaled: `ballRenderer`'s Transform (`Visual/BallModel`), never the root, so the
SphereCollider, the Rigidbody and the strike observer's radius stay as they are.

```text
d     = distance from the local player's head (GetTrackingData Head) to the ball
scale = clamp(d / enlargeStartDistance, 1, enlargeMaxScale)
```

| Field (`BallBehaviour`, Inspector) | Default | Reason |
|---|---|---|
| `enlargeStartDistance` | 20 m | beyond the 18.44 m pitching distance: a batter or catcher never sees an enlarged pitch, and a ball coming in to a fielder is back to true size before it reaches the glove |
| `enlargeMaxScale` | 4 | 7.3 cm drawn at most 29 cm; apparent size held constant from 20 m to 80 m, then it shrinks again |

Between the two distances the ball keeps the apparent size it has at `enlargeStartDistance`.
The speed trail's `widthMultiplier` is scaled with it (its width is the ball's diameter); the
flight path keeps its width.

Update: in the existing flight `FixedUpdate` (`UpdateFlightVisual`), only while flying and
enabled; no new Update loop. The ball has no Rigidbody interpolation, so its drawn position
already changes at the physics rate (50 Hz); the scale follows at the same rate. The scale is
written only when it changes (a ball within the start distance writes nothing after its first
step at 1). `EndFlight` restores scale 1 and the trail's base width.

Known look: an enlarged ball lying on the ground sinks into it by up to (scale - 1) x radius.
It is accepted (it happens only beyond 20 m, where the marker helps).

## Marker

A ring around the ball that keeps the same apparent size at every distance and always faces the
viewer. It is drawn entirely by a shader; Udon only enables or disables the renderer.

```text
Ball
└── FlightVisual
    └── Marker     Quad, MeshRenderer (MT_BallMarker), disabled; no collider, no shadows
```

`VVBC/Ball Marker` (`Runtime/Shaders/`, beside `VVBCLandingMarker.shader`):

- Billboard in the vertex shader around the object's origin, facing the centre eye
  (the mean of both eyes in VR, so the ring has no stereo disparity of its own).
- Fixed apparent size: the quad's half-size is `distance x tan(_AngularSize / 2)`
  (`_AngularSize` 2.5°).
- Distance gate: fully hidden nearer than `_ShowDistance` (25 m), faded in over `_FadeDistance`
  (5 m). Measured from the rendering camera, so it is also right on desktop and for VRChat's
  photo camera.
- Drawn on top (`ZTest Always`, Overlay queue): the point is to find the ball behind roof beams,
  the fence or players. Not drawn in mirrors (`_VRChatMirrorMode`).
- Look: `BallMarker.png` (1024 x 1024, imported at 512 with mipmaps), a red ring with a black
  outline on both edges and a transparent inside, readable against both a bright sky and a dark
  roof; `_Color` tints it. Unlit, no shadows, no depth write.

Udon work: `BeginFlight` / `EndFlight` and a settings push set `marker.enabled`; nothing per frame.
The ball's `flightMarker` reference is set in `Ball.prefab`; an instance that overrides the Ball's
Udon variables does not get it, so at the first flight the ball takes `FlightVisual/Marker` itself
when the reference is empty.
Unity culls the quad by its own small bounds at the ball, so a marker whose ball is just outside
the view is not drawn; that is acceptable.

## Menu: Config category

The reserved System category becomes **Config**, and it gets the first page:

| Id | Today | After |
|---|---|---|
| Category 3 | System (reserved, hidden) | **Config** (`CategoryConfig`), shown after Player; `CategoryCount` stays 4 |
| Page 5 | - | **Ball** (`PageBallVisibility`), category Config; `PageCount` 6 |

Training stays reserved and hidden. The page (built by `UnifiedMenuBuilder`, vrcui parts
as the other pages) has one row per aid: name, a one-line description, and an ON / OFF button
(vrcui Button, filled when on). The view is `BallVisibilitySettingsBehaviour`; it draws on
`_OnPageShown` and on every change, and draws nothing while hidden. The menu's `clickObserver`
rule (cancel the pitching trigger) applies to these buttons as to every navigation press.
**Connect Unified Menu In Open Scene** needs nothing new: the store has no scene references.

## Performance

- Flight path off (the default) removes today's per-step path work.
- Enlargement on: one `GetTrackingData`, a distance and at most one `localScale` write per physics
  step per flying ball; off: nothing.
- Marker: no Udon per frame; one extra transparent quad per flying ball.

## Validation (planned)

T# tests (`BallBehaviour.Visual.Tests.cs`, `BallVisibilitySettingsBehaviour.Tests.cs`):
the scale curve (below start, between, at and beyond the cap); path off leaves the line disabled
and empty while the speed trail still follows its speed rule; enabling mid-flight; `EndFlight` restores scale and trail width; the
marker follows flying x setting; the store pushes to registered balls and skips destroyed ones;
the page draws the three states; the eligibility table (every duty, glove on / off, unknown keeps
the previous answer) and that ineligibility turns the effective values off without changing the
settings; `RosterGloveEquipmentBehaviour` hands its duty also without a glove. PlayerData and head tracking are not modelled by the test runner
(the distance is passed in), so restore and the head distance are checked in ClientSim.

ClientSim: a knocked fly ball with each aid on and off, toggled mid-flight, and a LocalRig ball;
equipping and unequipping the glove in practice; a match with the local player on offense, on
defense, as DH and unregistered, and the change of sides mid-flight.
Real clients (VR and desktop): readability against the Ballpark roof and sky, the marker's size
and fade distances, that the enlarged ball does not disturb catching, and that another player's
settings do not change this client's view.

## Eligibility

The aids work only for an **eligible** viewer. Eligibility is about the local player, not the
ball: it applies to every ball (main field, bullpens, batting lanes, LocalRigs). An ineligible
viewer sees all three aids off; the saved settings are not changed, and the Config page stays
operable and shows the settings as saved (no reason is shown).

| Situation | Eligible |
|---|---|
| Match in progress (`PhaseInProgress`): defense P, C, 1B, 2B, 3B, SS, LF, CF, RF | yes |
| Match in progress: defense DH | no |
| Match in progress: every player of the offense | no |
| Match in progress: not in the roster (spectators, the umpire) | yes |
| No match in progress (practice mode; match mode before or after a match) | yes while the local glove is equipped |
| Match state not known yet or recovering | the previous answer is kept (no glove-based guess while a match may be live) |

Before the first answer the glove rule applies (a player with no glove equipped is not eligible).

The roles during a match are the ones the glove's automatic equipment uses
([roster glove equipment](roster-glove-equipment.md#who-wears-it)): live, the play's roster
snapshot; dead, the current roster registration. So sides change at the same commit as the
gloves. In a match the role, not the glove, decides (an unregistered spectator has no glove but
is eligible).

### Where it is decided

T# lets a Behaviour see only its own folder and below, so no single Behaviour of `Ball/` can read
the match. The decision is split along what each side can see:

- **Match duty** (`Runtime/`): `RosterGloveEquipmentBehaviour` already decides the local player's
  duty (`DutyManual`, `DutyDefense`, `DutyOffense`, `DutyDesignatedHitter`, `DutyNotRegistered`,
  `DutyUnknown`) on `_OnMatchChanged`, `_OnRosterChanged` and at Start. It also hands that duty
  to the settings store (`SetMatchDuty(int)`, typed: `Runtime/` sees `Ball/`), decided before and
  independently of finding the local glove. No second copy of the rule.
- **Glove** (`Ball/`): the store finds the local player's `GloveBehaviour` among their
  PlayerObjects (as the roster equipment does) and registers as its equip listener. The glove is
  in `Ball/Fielding/` and cannot see the store's type, so it gets an `UdonBehaviour`
  listener (`SetEquipListener`) sent `_OnGloveEquipChanged` when `equipped` changed since it was
  last told (its existing typed listener, the glove locker, is unchanged). The store retries the
  search once a second (`gloveSearchRetries`, 30) while the PlayerObject is not there yet.
- **Store**: `eligible` = by the table above from the last known duty and `glove.equipped`. When
  it changes it pushes the effective values (setting and eligible) to the registered balls.
  Changes take effect at once, also mid-flight.

Nothing runs per frame; everything is event driven.

## Decisions

1. Config: the reserved System category (id 3) is used as Config.
2. The switch covers the flight path only; the speed trail stays.
3. Defaults: flight path off, enlargement off, marker on.
4. Settings are saved in PlayerData.
5. The marker is drawn through walls.
6. Distances and sizes: enlargement 20 m / x4, marker 25 m / 2.5° (to be tuned on device).
7. Without a match in progress the glove decides (equipped = defensive side).
8. In a match: defense fielders and unregistered players (spectators, umpire) eligible; the
   offense and the defense DH not.
9. Eligibility applies to every ball, not only the main field's.
10. While ineligible the Config page stays operable and shows no reason.
