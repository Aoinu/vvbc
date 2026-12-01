# VVBC menus

Two local menus form the base that VVBC's features will later be reached through: a small panel
that follows the VRChat Quick Menu (**VVBC Quick Menu**) and a portable panel placed in the world
(**VVBC Main Menu**). This stage is only the frame: showing, summoning, placing, carrying and
resetting. Neither menu holds match, pitching, fielding, roster or umpire logic, and nothing of
either is synced: each player's client shows, moves and resets its own copy.

Source: `Packages/org.vvbc.core/Runtime/Menu/`.

| File | Responsibility |
|---|---|
| `MenuMath.cs` | Pure rules: the menu read from a collider count, view-relative poses, follow smoothing, the release-velocity mean and the throw decision |
| `QuickMenuPanelBehaviour.cs` | VVBC Quick Menu: detects the VRChat Quick Menu, shows / hides and follows its panel, Open Main Menu |
| `MainMenuBehaviour.cs` | VVBC Main Menu: start pose, summon, Reset Position, pickup, throw, flight and the reset after it |
| `Editor/MenuBuilder.cs` | Builds the three prefabs from `black.kit.vrcui` parts and places / connects them in the open scene |

Prefabs (`Runtime/Prefabs/`): `VVBCQuickMenu.prefab`, `VVBCMainMenu.prefab`,
`VVBCMenuDisappearEffect.prefab`. **VVBC > Menu > Build Menu Prefabs** rebuilds all three (it
creates the Program Assets first); **VVBC > Menu > Place Menus In Open Scene** places one of each
(once) and sets the Quick Menu's `mainMenu`. The VRCUI parts (Panel, PanelWithBorder, Button,
HorizontalLine) are nested prefab instances, never copied.

## VVBC Quick Menu

```text
VVBCQuickMenu        QuickMenuPanelBehaviour (always active, moved to the view while shown)
└── Panel            World Space Canvas 640 x 150 units x 0.0006 (0.38 m x 0.09 m), layer UiMenu (12),
    │                VRCUiShape, trigger BoxCollider; inactive until the Quick Menu opens
    ├── Background (VRCUI PanelWithBorder), Title "VVBC", Subtitle
    └── Actions      HorizontalLayoutGroup: Open Main Menu (VRCUI Button); later buttons go here
```

The panel is on **UiMenu**: VRChat's pointer ignores that layer unless the VRChat menu is open, and
the panel is shown only while it is. Whether a UiMenu canvas is drawn and clickable over the open
Quick Menu has to be confirmed in a real client (see Validation).

### Detection

The approach of TLP UdonUtils' `VrcMenuDetector` (MIT, © Guribo): VRChat's own menus put colliders
on the **InternalUI** layer (19) around the view, and their number tells the Quick Menu from the Main
Menu. `Physics.OverlapSphereNonAlloc` around `VRCCameraSettings.ScreenCamera` (head tracking if
absent), radius `radiusPerEyeHeight` (2) x the avatar eye height (VRChat scales its menus with the
avatar), into a 64-entry buffer allocated once.

| Count (inclusive, Inspector) | Menu |
|---|---|
| `quickMenuMinColliders`..`quickMenuMaxColliders` (15..20) | Quick Menu: panel shown |
| `mainMenuMinColliders`..`mainMenuMaxColliders` (7..14) | Main Menu: panel hidden |
| anything else | closed: panel hidden |

These are TLP's bands (exclusive 14 < n < 21 and 6 < n < 15). They depend on VRChat's menu build
and are not documented by VRChat; `logColliderCounts` logs each sample's count for re-calibrating
them in a client. A sample runs every `sampleSeconds` (0.1 s) from one delayed-event loop started
in `Start`, also while the Behaviour is disabled. A state is confirmed only after `openSamples`
(2) or `closeSamples` (2) samples in a row agree, so a single wrong sample never shows or hides the
panel. No PlayerObject, sync or network event is involved.

### Placement

An approximation from the view, not the VRChat Quick Menu's own Transform (Udon cannot read it):
the view's own axes, `distance` ahead, `up` and `right` offsets, a rotation offset (Euler) and a
scale multiplying the authored canvas scale. VR and desktop each have their set
(`vr*` / `desktop*`). On opening the panel snaps to its target; while shown it follows in
`PostLateUpdate` (after VRChat's tracking and camera update) with exponential smoothing
(`*SmoothSeconds`), ignoring target changes below `positionDeadzone` (4 mm) and `angleDeadzone`
(0.8°) so head tremor does not shake it. The Behaviour is enabled only while the panel is shown;
otherwise only the 10 Hz sample runs.

The default offsets are estimates. In VR the VRChat Quick Menu is held relative to the hand, while
this panel is placed relative to the view, so the two can drift apart when the hand moves; the
offsets have to be tuned in a real client, and a hand anchor would be a design change.

**Open Main Menu** (`_OpenMainMenu`) summons the Main Menu; with no `mainMenu` assigned it logs an
error and does nothing. Closing the Quick Menu hides only this panel.

## VVBC Main Menu

```text
VVBCMainMenu             container (the effect must not move with the menu)
├── Menu                 layer Pickup: kinematic Rigidbody (interpolated), VRC Pickup (AutoHold),
│   │                    handle BoxCollider under the panel, MainMenuBehaviour; origin = panel centre
│   ├── FlightCollider   BoxCollider covering the panel, enabled only while flying
│   └── Visual           hidden while resetting
│       ├── HandleBar    the visible handle (no collider)
│       └── Screen       World Space Canvas 1200 x 720 units x 0.001 (1.2 m x 0.72 m), layer Default,
│           │            VRCUiShape, trigger BoxCollider, kinematic Rigidbody of its own
│           ├── Background (VRCUI Panel)
│           ├── Header   Title "VVBC", Subtitle "Main Menu", Reset Position (VRCUI Button)
│           ├── Divider  (VRCUI HorizontalLine)
│           └── Content  empty: category pages, tabs and settings panels go here
└── DisappearEffect      VVBCMenuDisappearEffect.prefab
```

As with the umpire console, the Screen's own kinematic Rigidbody keeps its UI collider out of the
pickup's grab shape: pointing at the panel presses buttons, the bar under it picks the menu up, and
the flight collider exists only during a flight. No VRC Object Sync, no synced field, no network
event; picking it up moves only the local copy. Both menus' UdonBehaviours are set to Sync Method
**None** by the builder (the component default, Unknown, runs as Continuous). The scene object is the same on every client and
nothing is instantiated.

### States

| State | Rigidbody | Pickup | Shown | Per-frame work |
|---|---|---|---|---|
| Placed | kinematic, no gravity | pickupable | yes | none |
| Held | VRChat's pickup | held | yes | velocity sample |
| Flying | dynamic, gravity, flight collider | not pickupable | yes | one frame (the launch) |
| Resetting | kinematic, at the start pose | not pickupable, handle off | no | none |

The start pose is the menu's world pose at `Start`. **Summon** (from the Quick Menu) and **Reset
Position** (button) work from every state: they end the hold (`Drop`, after the state is already
Placed so the resulting `OnDrop` finds nothing to end), cancel a pending launch, a flight or a
reset, zero the Rigidbody's velocities, make it kinematic, move it and show it. Summon puts it
`summonDistance` (1.5 m) ahead of the head on the level and `summonHeight` (-0.15 m) relative to the
head, upright and turned to face the player (VR and desktop values are separate); it then stays
there. Reset Position goes back to the start pose and plays no effect. Neither touches match state
or any menu setting.

A missed `OnDrop` is recovered: while Held, a frame in which the pickup is no longer held settles
the menu where it is. An `OnPickup` during a flight or reset (reordered events) takes the menu over.

### Throw

While held, each frame stores the menu's velocity (position change / `Time.deltaTime`) and angular
velocity in a 16-entry ring, together with the velocity relative to the player
(`VRCPlayerApi.GetVelocity` subtracted). Frames faster than `maxSampleSpeed` (25 m/s: a teleport,
a respawn or a hitch) are not stored. `OnDrop` decides from the mean of the last `velocityFrames`
(5) frames before the release, never from the release frame itself:

- relative speed below `throwSpeedThreshold` (2.5 m/s): stays where it was let go (Placed);
- otherwise **Flying**: not pickupable; on the next frame (after VRChat's own drop handling) the
  Rigidbody becomes dynamic with gravity and the flight collider, with the mean world velocity
  and angular velocity of those frames;
- after `flightSeconds` (0.6 s, fixed; collisions and distance do not end it) the
  `DisappearEffect` is moved to the panel and played, the menu is hidden, stopped and moved to
  its start pose (**Resetting**); `reappearSeconds` (0.3 s) later it is shown there (**Placed**).

The flight end and the reappearance are delayed events that check the deadline of the current
flight / reset: an event left from an earlier throw (one cancelled by a summon, then followed by a
new throw) arrives before the current deadline and does nothing, and outside Flying / Resetting
nothing happens.

**VRCVelocityTracker is not used.** It is in the Udon extern database of SDK 3.10.6, but
TsukimiSharp 0.10.2 carries no C# type information for it (`CS0246 VRCVelocityTracker` from
`inspect`, while `VRCPickup` resolves), so T# code cannot reference it. The position difference is
the fallback the requirement allows. Using the tracker needs a TsukimiSharp version that knows the
type; the sampling then changes in `Update` only.

### Disappear effect

`VVBCMenuDisappearEffect.prefab`: one Particle System, not looping, not playing on awake, an
80-particle burst over a 1.2 m x 0.72 m box, world simulation space, the built-in
`Default-ParticleSystem` material (a placeholder look). It is a sibling of `Menu`, so hiding and
moving the menu never interrupts it; the effect is local only. Another effect can replace it: any
Particle System assigned to `disappearEffect` is moved to `effectAnchor` and played with
`Play(true)` (children included).

## Scene

TestStadium (a local, untracked scene) has `VVBCMainMenu` at (2.6, 1.45, 3.4) facing the spawn and
`VVBCQuickMenu` connected to it.

## Validation

T# tests (`*.Tests.cs` beside each Behaviour): detection bands, the open / close debounce (no
flicker on a single sample, a run restarting after an interruption, Main Menu hides), panel axes
and follow (tremor ignored, smoothing factor), the throw decision (threshold, relative to the
player, mean of the last frames), flight and reappear deadlines, stale events after a summon and a
second throw, cancelling from every state, the summon pose. The Transform rotation is not modelled
by the test runner, so applying poses is checked in ClientSim.

ClientSim was checked with colliders added on InternalUI by script (ClientSim itself has one there):
open, follow at the desktop offsets, Main Menu band hides, close and reopen; Open Main Menu and
Reset Position through their Button wiring; pickup and a still drop through ClientSim's hand; a
6 m/s sweep thrown, flown 0.6 s, effect, hidden reset and reappearance; a summon 0.25 s into a
flight that stays put after the old deadline; a summon while held.

ClientSim cannot open the VRChat menus and does not prove pickup, pointer or physics behaviour of
the real client. The following need Build & Test and an uploaded
world, VR and desktop:

- the collider-count bands, for Quick Menu / Main Menu / closed, and the absence of flicker;
- that the UiMenu panel is drawn and its button clickable while the Quick Menu is open;
- the panel's offsets relative to the VRChat Quick Menu (VR hand-held menu vs view placement);
- pickup on desktop and VR, the throw threshold with a real hand, the flight and the effect;
- that another player's copy does not move.
