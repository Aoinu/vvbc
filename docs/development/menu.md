# VVBC menus

The **VVBC Main Menu** is a local, portable panel placed in the world and summoned in front of the
player by an input gesture: the base that VVBC's features will later be reached through. This
stage is only the frame: summoning, placing, carrying and resetting. It holds no match, pitching,
fielding, roster or umpire logic, and nothing of it is synced: each player's client summons,
moves and resets its own copy.

Source: `Packages/org.vvbc.core/Runtime/Menu/`.

| File | Responsibility |
|---|---|
| `MenuMath.cs` | Pure rules: the summon pose, the release-velocity mean and the throw decision |
| `MainMenuSummonBehaviour.cs` | The summon input: right-stick up-and-down flick (VR), `desktopKey` (desktop) |
| `MainMenuBehaviour.cs` | VVBC Main Menu: start pose, summon, Reset Position, pickup, throw, flight and the reset after it |
| `Editor/MenuBuilder.cs` | Builds the two prefabs from `black.kit.vrcui` parts and places the menu in the open scene |

Prefabs (`Runtime/Prefabs/`): `VVBCMainMenu.prefab`, `VVBCMenuDisappearEffect.prefab`.
**VVBC > Menu > Build Menu Prefabs** rebuilds both (it creates the Program Assets first);
**VVBC > Menu > Place Menus In Open Scene** places the Main Menu (once). The VRCUI parts (Panel,
Button, HorizontalLine) are nested prefab instances, never copied.

## Summoning

`MainMenuSummonBehaviour` sits on the `VVBCMainMenu` root (Sync Method None) and calls the Main
Menu's `_SummonToPlayer`. It replaces an earlier VVBC Quick Menu, a panel shown while the VRChat
Quick Menu was open: Udon has no event or value for VRChat's menus, the only detection is a count
of VRChat's InternalUI colliders around the view, and those counts are undocumented and changed
(a desktop Quick Menu measured 21 colliders, outside the community's 15..20 band). An input
gesture of VVBC's own does not depend on VRChat's menu build.

**VR: right stick up and down.** The `InputLookVertical` event (no polling) feeds `AcceptStick`:
reaching one end (|value| >= `flickThreshold`, 0.65), then the opposite end within `flickSeconds`
(0.75 s), in either order, summons. A single push either way never does; the same end again, or
the opposite end after the window, starts a new flick from that end. After a summon the stick has
to come back below `neutralThreshold` (0.3) before the next flick counts, so swinging on does not
summon repeatedly. The window is a deadline compared on each input, not a delayed reset event, so
nothing left from an earlier flick can cancel a later one. The gesture follows the right-stick flick
of SylanTroh's GMMenu (`GMMenuToggle`, MIT: down then up, -0.65 / 0.5, 0.75 s, Tab on desktop).

**Desktop: `desktopKey` (Tab).** Udon has no input event for an arbitrary key, so `Update` polls
`Input.GetKeyDown`; for a VR player `Update` returns at once. Whether the player is in VR is read
once in `Start`.

VRChat sends no Udon input while its own menus (Main Menu, desktop Quick Menu, text input) are
open, and releases held inputs when one opens. Summoning works from every Main Menu state (below).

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

The start pose is the menu's world pose at `Start`. **Summon** (the summon input) and **Reset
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

TestStadium (a local, untracked scene) has `VVBCMainMenu` at (2.6, 1.45, 3.4) facing the spawn.

## Validation

T# tests (`*.Tests.cs` beside each Behaviour): the flick (up then down, down then up, a single
push, the window and a fresh flick after it, neutral required after a summon, defaults), the throw
decision (threshold, relative to the player, mean of the last frames), flight and reappear
deadlines, stale events after a summon and a second throw, cancelling from every state, the summon
pose. The Transform rotation is not modelled by the test runner, so applying poses is checked in
ClientSim.

ClientSim: the flick driven through the UdonBehaviour's `_inputLookVertical` input event (up alone
does nothing; up then down summons 1.5 m ahead; swinging on without neutral does not; neutral then
down and up summons again); Reset Position through its Button wiring; pickup and a still drop
through ClientSim's hand; a 6 m/s sweep thrown, flown 0.6 s, effect, hidden reset and
reappearance; a summon 0.25 s into a flight that stays put after the old deadline; a summon while
held. Keys sent to the Game view by the Editor do not reach `Input.GetKeyDown`, so the desktop key
was not exercised there.

ClientSim does not prove controller input, pickup, pointer or physics behaviour of the real
client. The following need Build & Test and an uploaded world, VR and desktop:

- the right-stick flick on each controller (Index, Touch, Vive wand trackpad), that a deliberate
  flick summons and ordinary looking, snap turning and jumping do not;
- the desktop key, and that it does not clash with a VRChat binding;
- pickup on desktop and VR, the throw threshold with a real hand, the flight and the effect;
- that another player's copy does not move.
