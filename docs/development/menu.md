# VVBC menus

The **VVBC Main Menu** is a local, portable panel placed in the world and summoned in front of the
player by an input gesture: the place VVBC's features are reached through. The frame summons,
places, carries, closes and resets it; the content (the **unified menu**, below) shows the pages
that draw and operate existing features. The menu holds no match, pitching, fielding, roster, perk or
umpire logic of its own, and nothing of it is synced: each player's client summons, moves, closes
and resets its own copy, and chooses its own page.

Source: `Packages/org.vvbc.core/Runtime/Gameplay/Menu/`.

| File | Responsibility |
|---|---|
| `MenuMath.cs` | Pure rules: the summon pose, the release-velocity mean and the throw decision |
| `MainMenuSummonBehaviour.cs` | The summon input: right-stick up-and-down flick (VR), `desktopKey` (desktop) |
| `MainMenuBehaviour.cs` | VVBC Main Menu: start pose, summon, Reset Position, Close, pickup, throw, flight and the reset after it |
| `UnifiedMenuNavigationBehaviour.cs` | Categories and pages: selection, the last page per category, showing / hiding the page views |
| `BattingInfoPageBehaviour.cs` | Batting Info page: keeps and draws the latest batting result |
| `BattingPanelSettingsBehaviour.cs` | RESULT PANEL / SHOW ON MISS settings of the [batting result panel](batting-result-panel.md#settings-main-menu) (PlayerData); its page row and Logic object are not built yet |
| `Editor/MenuBuilder.cs` | Builds the two prefabs from `black.kit.vrcui` parts and places the menu in the open scene |
| `Editor/UnifiedMenuBuilder.cs` | Builds the menu's categories, tabs and pages; connects them in the open scene and retires the old world UIs |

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
A completed flick summons nothing while one of `stickUsers` holds the right stick (its
`rightStickInUse`): every mound the player is ready to pitch on and the [catcher lead](catcher-lead.md) in catcher
mode, where the stick selects the pitch type. Connect Unified Menu In Open Scene wires the list;
a local practice lane adds its runtime mound at Start.

**Desktop: `desktopKey` (Tab).** Udon has no input event for an arbitrary key, so `Update` polls
`Input.GetKeyDown`; for a VR player `Update` returns at once. Whether the player is in VR is read
once in `Start`.

VRChat sends no Udon input while its own menus (Main Menu, desktop Quick Menu, text input) are
open, and releases held inputs when one opens. Summoning works from every Main Menu state (below).

## VVBC Main Menu

```text
VVBCMainMenu             container (the effect must not move with the menu)
├── Menu                 layer Pickup: kinematic Rigidbody (interpolated), VRC Pickup (AutoHold No),
│   │                    grab BoxCollider 1.75 m x 1.06 m x 0.05 m (10 cm rim around the panel),
│   │                    3 cm behind the panel centre,
│   │                    MainMenuBehaviour; origin = panel centre
│   ├── FlightCollider   BoxCollider covering the panel, enabled only while flying
│   ├── Visual           hidden while resetting
│   │   └── UiBody       kinematic Rigidbody (the desktop layout; in VR the Screen moves to Visual)
│   │       └── Screen   World Space Canvas 2060 x 1143 units x 1.55/2060 (1.55 m x 0.86 m), layer
│   │           │        Default, VRCUiShape, trigger BoxCollider
│   │           ├── Background (VRCUI Panel)
│   │           ├── Header   Title "VVBC", Subtitle "Main Menu", Reset Position, Close (VRCUI Buttons)
│   │           ├── Divider  (VRCUI HorizontalLine)
│   │           ├── CategoryNavigation   Match, Practice, Player, Perks, Pitch, Config, Debug (VRCUI CategoryItem
│   │           │                        with its icon, one ToggleGroup)
│   │           └── ContentHost
│   │               ├── TabNavigation    MatchTabs (Umpire, Roster, Perk Rules), PracticeTabs (Settings,
│   │               │                    Batting Pitcher, Knock), PlayerTabs (Fielding, Batting), PerksTabs
│   │               │                    (Build, Perks, Players), PitchTabs (Repertoire), ConfigTabs (Ball, Glove,
│   │               │                    Sound, Stadium), DebugTabs (FPS, Record)
│   │               └── PageHost         one page per page id in use (UmpirePage ... PerkPlayersPage)
│   └── Logic            always active (outside Visual): Navigation, UmpireConsole, RosterPanel,
│                        ManualPitchPanel, GloveLocker, BattingInfo, FieldModeMenu, PracticeEquipment,
│                        KnockPanel, LocationRoute, PitcherSettings, VVBCBallVisibility,
│                        VVBCFieldingSettings, Perks, PerkBuild, PerkPlayers, PerkRules,
│                        PitchRepertoire, StadiumSettings, Fps, Record
└── DisappearEffect      VVBCMenuDisappearEffect.prefab
```

How the panel is grabbed depends on the client, decided once at `Start` (`IsUserInVR`; a client
does not switch during a session, and the summon input already follows the same split: the flick
in VR, `desktopKey` on desktop):

- **Desktop** (the layout as built): UiBody's kinematic Rigidbody keeps the Screen's UI colliders
  out of the pickup's grab shape. The pointer ray stops at the UI collider in front, so a click on
  the panel presses buttons, and the menu is picked up where the grab collider (the whole back of
  the panel and a little beyond its edges) is reached: its rim.
- **VR**: `MainMenuBehaviour` moves the Screen from UiBody to Visual (`uiScreen`, world pose
  kept), so its UI colliders, the vrcui parts' own included, join the Menu Rigidbody's grab shape:
  pointing anywhere at the panel, the trigger presses buttons and the grip picks the menu up.
  Device check 2026-12-17: this does not make the face grabbable (the UI colliders are triggers
  and a grip while pointing at UI does not pick up), so in VR too the menu is held by its rim.
  The rim was widened to 10 cm on every side for both clients.

There is no separate handle bar. The pickup's `AutoHold` is **No**: the menu is held only while the grip
is held, and letting go of the grip drops it (VVBC pickups do not use `AutoHold` Yes, whose
toggle-style hold is poor UX with Pickup 1.1). The flight collider exists only during a flight.
Every collider under the Screen is a trigger: `VRC_UiShape` adds a solid BoxCollider at Awake to an
object that has none, and the vrcui CategoryItem and ConfirmModal parts carry their own
`VRCUiShape`, so the builder gives each shape a trigger BoxCollider (otherwise the category column
blocks players and the thrown menu's flight collider catches on its own UI). No VRC Object Sync, no
synced field, no network event; picking it up moves only the local copy. Both menus' UdonBehaviours are set to Sync Method
**None** by the builder (the component default, Unknown, runs as Continuous). The scene object is the same on every client and
nothing is instantiated.

### States

| State | Rigidbody | Pickup | Shown | Per-frame work |
|---|---|---|---|---|
| Placed | kinematic, no gravity | pickupable | yes | none |
| Held | VRChat's pickup | held | yes | velocity sample |
| Flying | dynamic, gravity, flight collider | not pickupable | yes | one frame (the launch) |
| Resetting | kinematic, at the start pose | not pickupable, grab collider off | no | none |
| Closed | kinematic, where it was | not pickupable, grab collider off | no | none |

The start pose is the menu's world pose at `Start`. **Summon** (the summon input) and **Reset
Position** (button) work from every state: they end the hold (`Drop`, after the state is already
Placed so the resulting `OnDrop` finds nothing to end), cancel a pending launch, a flight or a
reset, zero the Rigidbody's velocities, make it kinematic, move it and show it. Summon puts it
`summonDistance` (1.5 m) ahead of the head on the level and `summonHeight` (-0.15 m) relative to the
head, upright and turned to face the player (VR and desktop values are separate); it then stays
there. Reset Position goes back to the start pose and plays no effect. Neither touches match state
or any menu setting.

**Close** (header button) ends a hold (`Drop`, after the state is already Closed), a flight or a
pending reset, stops the body and hides the panel where it is; nothing is pickupable or clickable
until a summon or Reset Position shows it again. The page selection is kept. Every change of the
panel's visibility is sent to `contentListener` (the navigation): `_OnMenuShown` / `_OnMenuHidden`.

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

## Unified menu

The content of the Main Menu: one fixed wide layout for every page, built from `black.kit.vrcui`
0.14.2 parts (Panel, PanelWithBorder, HorizontalLine, Button, CategoryItem, TextTabItem,
WideSlider, TmpInputText, SlideSwitch, SelectButton, ConfirmModal), nested and never copied. Each part is laid out at 1 / 2.5 of its size
and scaled by 2.5, so its own paddings, borders and animations stay as vrcui made them. Small
parts keep a rounded rectangle: a sliced sprite's corner radius is held to at most 0.3 of the
part's shorter side (`FitCorners`), and a filled Button's indicator sits inside the frame line
with the frame's radius less that line, so fills match their frames instead of turning oval. Labels
outside the parts are TextMeshPro in vrcui's font. **VVBC > Menu > Build Menu Prefabs** rebuilds
it with the frame.

**Icons.** Each category item shows its icon in vrcui's IconContainer, and each perk card its
ability's icon. VVBC's own icons are white line art on a 64 x 64 grid in the VRC Icons style
(`Runtime/Textures/MenuIcons/*.svg`: `Category<Name>` for the categories, the perk series name
without spaces for the perks), imported as textured sprites that keep the
square viewport (`com.unity.vectorgraphics`, which core gets through its VPM dependency
`black.kit.launchpadicons`) and tinted by the views.

| Region | Design units |
|---|---|
| Canvas | 2060 x 1143 (1.55 m x 0.86 m) |
| Header | full width, height 88 |
| Categories | x 0..272 |
| Content | x 288..2060 (width 1772; gap 16) |
| Sub tabs | height 64 |
| Page | height 991; inner padding 48 left / right, 24 top / bottom (1676 x 943) |

### Navigation

`UnifiedMenuNavigationBehaviour` (local, Sync None). Category ids: Match 0, Player 1, Practice 2,
Config 3 (the id once reserved as System), Perks 4, Pitch 5, Debug 6; they are shown in the order Match,
Practice, Player, Perks, Pitch, Config, Debug. Page ids: Umpire 0, Roster 1 (Match), Fielding 2, Batting Info 3 (Player),
Practice Settings 4, Batting Pitcher 5, Knock 6 (Practice), Ball Visibility 7 (Config), Perks 8,
Build 15, Players 16 (Perks; Build is its first tab), Pitch Repertoire 13 (Pitch), Perk Rules 14
(Match, the third tab), Glove Style 9 (Player), Glove Display 10, Sound 11 and Stadium 17 (Config),
FPS 12 and Record 18 (Debug). No summon route opens a Perks, Pitch, Perk Rules or Debug page.

- **The page it opens on** is chosen on every summon (`_OnMenuSummoned`, sent by the Main Menu
  before it is placed), never while it stays open, in this order:
  1. in pitcher mode on any mound → Fielding (its Pitcher section is at the top);
  2. standing in any lane's batter box → Batting;
  3. practice mode, or the field mode not known yet → the Practice page last shown this session
     (Settings at first);
  4. match mode and the local player is the umpire → Umpire;
  5. match mode otherwise → Roster, on its POSITIONS tab (the page opens there each time it is
     shown).

  The menu asks two route objects, since Menu/ cannot see Ball/ or Match/: `locationRoute`
  (`MenuLocationRouteBehaviour`, the mounds and lanes) and `modeRoute`
  (`FieldModeMenuBehaviour`), each answering `_UpdateMenuRoute` in its `menuRouteKind`
  (`MenuMath.SummonRoute` combines them). A page already shown is drawn again.
- A category item selects its category and shows the page it was left on (its first page before
  that); a sub tab selects its page. Category items and tabs are vrcui toggles in one
  ToggleGroup per row; each sends its change to the navigation, which reads which one is on and
  sets them back (a press can never leave two on, or none).
- There is no back button and nothing is synced; switching pages sends nothing over the network.
- Only the selected page's object is active, and only its category's tab bar.

**Views.** Each page has a view, the Behaviour that draws it. The views live on the always-active
`Logic` object, not on the pages, so hiding a page or the whole menu never stops what they do
besides drawing. The navigation tells the selected page's view `_OnPageShown` (it draws the
current state once and then on every change) and every other view `_OnPageHidden` (it stops
drawing). While the menu is closed or resetting no view draws; reopening draws the selected
page. Features never depend on a view: the views read and request, the features decide. A page
made of sections has one view per section: `pageViews` holds the first, and `extraViews` with
`extraViewPages` (the page of each) the others; every view of a page is told the same.

Every navigation press also sends `_OnMenuClick` to `clickObserver` (the Pitcher view): the VR
trigger that pressed the menu must not toggle the course lock of the mound the player is
pitching on, as with the Pitcher row's own button.

### Pages

| Page | View | Feature it operates |
|---|---|---|
| Umpire | `UmpireConsoleBehaviour` (+ `UmpireConsoleButtonBehaviour` per control) | [umpire console](umpire-console.md) |
| Roster | `RosterPanelBehaviour` | [roster](roster.md) |
| Fielding / Pitcher | `ManualPitchPanelBehaviour` (+ `ManualPitchPlayerSettingsBehaviour`) | [manual pitching](manual-pitching.md) |
| Fielding / Throwing, Feedback | `FieldingPlayerSettingsBehaviour` (`Logic/VVBCFieldingSettings`) | [fielding settings](fielding-system.md#player-settings) |
| Fielding / Glove | `GloveLockerBehaviour` | [glove](roster-glove-equipment.md) |
| Batting | `BattingInfoPageBehaviour` (fed by `BattingFeedbackBehaviour`) | [batting feedback](batting-feedback.md) |
| Practice / Settings | `FieldModeMenuBehaviour` | [field mode](match-state.md#field-mode) through the [umpire console](umpire-console.md) |
| Practice / BP | `PracticeEquipmentToggleBehaviour` + the nested `PitchSettingsPage` | [batting pitcher](home-plate-set.md#main-field) |
| Practice / Knock | `AutomaticKnockPanelBehaviour` (+ `PracticeEquipmentToggleBehaviour`) | [automatic knock](automatic-knock.md) |
| Config / Ball | `BallVisibilitySettingsBehaviour` (`Logic/VVBCBallVisibility`) | [ball visibility](ball-visibility.md) |
| Config / Sound | `CrowdSoundSettingsBehaviour` (`Logic/VVBCSoundSettings`) | [crowd audio](crowd-audio.md#personal-volume-d6) |
| Config / Stadium | `StadiumSettingsBehaviour` (`Logic/StadiumSettings`) | the drawing of the ballpark ([Config](#config)) |
| Debug / FPS | `FpsPageBehaviour` (`Logic/Fps`) | [FPS page](fps-page.md) |
| Debug / Record | `RecordPageBehaviour` (`Logic/Record`) | [play record](play-record.md) |
| Match / Perk Rules | `PerkRulesPageBehaviour` (`Logic/PerkRules`) | [perk build](perk-build.md#62-match--perk-rules-ページ新規) |
| Perks / Build | `PerkBuildPageBehaviour` (`Logic/PerkBuild`) | [perk build](perk-build.md#115-build-タブ) |
| Perks / Perks | `PerkPageBehaviour` (`Logic/Perks`) | [player perks](player-perks.md#menu-pages) |
| Perks / Players | `PerkPlayersPageBehaviour` (`Logic/PerkPlayers`) | [perk build](perk-build.md#122-players-タブ) |

**Umpire.** The umpire console's controls and data in vrcui parts: left the scoreboard (team
names, 12 innings, R, H / E / BB with ±, bases, status, RESET), then the away order, the
centre (PLAY / TIME, BALL TO P, B / S / O lamps, the umpire and CLAIM / RELEASE, the four effects)
and the home order; right the event log (ServerTime, Event, By, Target; 28 rows as on the world
console, since the row count is the log's capacity). As on the world scoreboard, nine inning
columns are shown and an extra inning adds one (`GetInningsToShow`, at most 12); the shown columns
share the inning area (618 units). Only the current inning's column (the first before a match is
ready, the last past 12) is wide (120) and has the run ±, the others share the rest (62.25 with
nine, 45.3 with twelve); to correct another inning, select its cell first. The console moves the
columns (`inningColumns`, `inningCellRects`, `inningRunButtons`) only when the current column or
the shown count changes.
H / E / BB keep their ± at 40 units wide with thin label margins so the signs stay readable. Colours the console draws (cells, lamps,
bases, rows, PLAY / TIME) fill a vrcui Panel inside the part. The console's requests, queue, timeouts, authority claim and rules are
unchanged; while the page is hidden the console keeps its listeners, its queue and the answers
and only skips drawing. Everyone sees the page; only the confirmed umpire can press (the
console's existing rule). The menu has the scene's only console, so no request is sent twice.

**Roster.** POSITIONS / BATTING ORDER tabs (local) switch what both teams' panels show: Away on
the left and Home on the right (822 wide each, 32 apart), each with its heading in the top-left
corner (a team-coloured chip and "AWAY · BATS FIRST" / "HOME · BATS SECOND"). Positions: each
team's field image (806 x 736, at the bottom of its panel; the width sets the size, since the
foul poles span about 1.19 fence radii) drawn for that space (`Editor/RosterFieldImage.cs` → `Runtime/Textures/MenuRosterField.png`,
**VVBC > Menu > Generate Roster Field Image**; Build Menu Prefabs makes it again when the space
changes size). It follows the Official Baseball Rules in feet: 90 ft base lines, the rubber's
front 60.5 ft from home, the 18 ft mound centred 59 ft out, the infield arc 95 ft from the
rubber, the 26 ft home circle, 325 ft down the lines and 400 ft to centre, 1B / 3B bags wholly in
fair territory; chalk, bags and plate are drawn larger than life to show. It is shown with the
infield enlarged: directions from home are kept, distance from home is uniform up to 160 ft (the
infield keeps its true shape, 2B at half the fence radius) and the outfield beyond is compressed
into the rest; the outfield grass is one colour. Each role's tag and TP over its Entry / name
stand at a spot given in that shown space (`RoleSpots`: degrees from centre field and a fraction
of the fence radius), near the fielding spot and about evenly apart without overlapping (C on
home plate, DH level with C in foul ground; the image keeps only 0.09 of the radius below home).
Entry is 170 x 52 (room for the taller lines of the fallback fonts that draw Japanese names; the
closest groups, 2B-RF and SS-LF, stay 7 apart). Batting order: each team's nine rows (row, name,
role, up / down) in its panel. The status line at the bottom. The roster's own rules (pending request, live lock, DH / P, operator) are
unchanged. TP (the VRC Icons Join icon, `black.kit.launchpadicons`, in the label's colour) closes the menu after the teleport. The points come from the per-team arrays
(`teamTeleportPoints`, team x 10 + role) and the team respawn from `teamRespawnPoints`: after a
respawn the local player goes to their own team's dugout, whichever tab the page shows and
whether or not the menu is open (the panel's object is always active).

**Fielding.** One page in three sections, top to bottom: Glove, Pitcher, Throwing (issue #46). All
of it fits the page: no scroll view. Each section is a heading over one row of large buttons, for
the VR laser and the desktop alike. The timing cap and the OUT / SAFE barrier are not on the page;
their settings and PlayerData keys are unchanged (`ManualPitchPlayerSettingsBehaviour`,
`FieldingPlayerSettingsBehaviour.barrierShown`), and whether they get a screen of their own is open.

**Glove.** The glove locker's row (`GloveLockerBehaviour`): the worn state on the left (Equipped /
Not equipped, and Manual or the roster's reason), **Equip / Unequip** (not while the roster equips
automatically, while adjusting or while the ball is in a worn glove) and **Adjust**, with a short
hint when an action is not possible now (release the ball, only as a fielder while the ball is
dead, equipping once the ball is released). **Adjust** opens the adjust panel over the whole page
only when adjusting could start: throwing hand **Left / Right**, size **− / value / +**, a status
line and **Save / Cancel**. Position and angle are still set by grabbing the glove in the world;
the panel stays inside the menu. Saving ([fielding system](fielding-system.md#calibration)):

- **Save** commits a valid draft; **Cancel** goes back to the fitting before adjusting.
- Closing the menu or leaving the page (`_OnPageHidden`) saves a valid change if the glove is
  released; held, out of range or unchanged, adjusting ends with the saved fitting.
- **Autosave:** a valid change with the glove released saves itself after `autosaveSeconds` (15);
  the last `countdownSeconds` (5) show `Saving in 5s`. Grabbing the glove stops the wait; releasing
  it or changing the size or the hand starts it again.
- A save made while the page was hidden shows `Glove saved` for `noticeSeconds` (3) the next time
  the page opens (a Save or an autosave on the open page shows it at once).
- Every path uses the glove's one validation and commit (`_ConfirmCalibration`), which leaves
  adjusting: Cancel, the page hiding and the wait ending together save at most once. Losing the
  right to adjust (live play, sides changing) cancels as before (`SetAutomaticEquipment`).

Under the row, **CATCH AREA** (issue #50): a vrcui `TextLSlideSwitch` row like Throwing's, Off / On
texts `OFF` / `ON` (`catchVolumeToggle`, `_CatchVolumeToggled`). It shows the glove's catch volume to
its owner only (`GloveBehaviour.showCatchVolume`): drawn while the glove is worn or being adjusted,
never to other players, and catching does not change. It is not saved: every join starts OFF. Each
drawing of the row moves the switch to the glove's setting without counting it as a press; without a
glove the switch is off and not interactable.

The glove is still found once among the local PlayerObjects and the locker is its one listener;
the glove's own rules decide every operation.

**Pitcher.** One row and a switch (`ManualPitchPanelBehaviour`). The row: where the release plate stands, a short guide
and one **Reset** button. The position is the plate the pitch
leaves from (`P0`, after the release range): height above the mound
surface, and left / right and forward / back from the pitcher's plate (`MoundCenter`), shown for
the mound the local player pitches on, else the nearest; `Release plate: —` when it cannot be
placed. The plate's position is the player's own and every mound shares it; it is moved on the
mound itself, by grabbing the plate and holding the trigger
([manual pitching](manual-pitching.md#moving-the-release-plate)), so the page neither selects a
mound nor starts anything: the guide says how the plate is moved (off a mound: to stand on one in
VR with the glove on), or shows the mound's last message about the plate. **Reset** puts the plate
back on its default position at once (no hold), on the mound in pitcher mode, else the nearest,
and every mound receives it.
Every mound tells the page when its state changes (`statusListener`). The button and any menu
press first cancel the trigger press that made the click. Recall Ball is the mound's world switch
behind the pitcher's plate; the last release, its analysis, Record Pose and the mound name are
no longer on the menu.

Under the row, **PITCHER MODE** (issue #127): a vrcui `TextLSlideSwitch` row, Off / On texts `Mound` / `Plate`
(`rubberToggle`, `_RubberContactToggled`). Mound (default): pitcher mode anywhere on the mound. Plate: only with a foot on
the pitcher's plate ([rubber contact](manual-pitching.md#rubber-contact)). It is the player's own setting
for every mound, bullpens included, kept in PlayerData (`vvbc.pitching.rubberContact`,
`ManualPitchPlayerSettingsBehaviour`). With Plate and an avatar without foot bones its description says that it works
as with Mound. The row is 100 units high (the others 110), so that the page holds its sections. A menu built before it gets the row from **VVBC > Menu > Add Pitcher Mode Switch To Main Menu**.

**Throwing.** Two vrcui `TextLSlideSwitch`es, the value inside each (its Off / On texts): **Glove grip throws to**
Players / Bases (`vvbc.throw.invertTarget`, default Players) and **Release the ball with** Trigger
/ Grip (`vvbc.throw.triggerRelease`, default Trigger: the trigger also throws; Grip: only the grip). Meanings, defaults and
keys are unchanged ([player settings](fielding-system.md#player-settings)); both are VR settings.

**Batting.** The latest result only, in three groups: Swing (bat speed, peak, angular, peak
angular), Contact (result, quality, swing type / bunt, impact point, normalized point, timing
yaw, contact time, closest distance for a miss, power raw / cap / final) and Ball (exit speed,
launch angle, direction, spin). The batting feedback keeps measuring whether or not the menu is
open and hands every new or updated result (`infoPage.ShowResult`) to the page, which keeps it
and draws it when shown. A value the result has none of shows `—`. Nothing is synced and no
history is kept; the feedback's phantoms and contact marker stay in the world.

### Practice

The Practice category operates the main field's practice equipment and its field mode. Nothing
here is synced by the menu: every switch is a request to the feature that owns it.

**Settings.** PRACTICE / MATCH (the current mode highlighted), `UMPIRE: <name>`, CLAIM /
CLAIMING… / RELEASE (the umpire console's authority press) and a reason line: why the mode cannot
be switched now (`SYNCING...`, `UMPIRE AUTHORITY REQUIRED`, `BALL IS LIVE: CALL TIME FIRST`,
`MATCH IN PROGRESS: PRACTICE UNAVAILABLE`) or the console's last refusal. A switch is the console's
`SetFieldMode` with all its checks ([umpire console](umpire-console.md)); the console has no MODE
button of its own any more. The view draws on match and authority changes, one frame later so the
console has taken the same change first.

Below it, AI FIELDERS: one cell per team (AWAY, HOME) and role (C … RF) showing the slot's
[AI field duty](ai-fielders.md#settings) (`IF EMPTY`, `ALWAYS`, `OFF`; `-` until the match is
known). A press is the console's `ActAiField` (index team * 10 + role): it steps the duty
IF EMPTY → ALWAYS → OFF through `SetAiDuty`. The cells are enabled for the umpire while the ball
is dead (`CanSetAiField`), in match and practice mode alike.

**Overlays.** A semi-transparent panel that blocks input covers a page of the other mode: in
practice mode the Umpire page, in match mode the BP and Knock tabs. Each shows the mode, SWITCH
(to the mode its page belongs to), CLAIM and the reason line, as on the Settings tab.

**BP.** A DISPLAY switch and the main lane's `PitchSettingsPage` nested in the page (its own
1280 x 720 layout scaled to fit). DISPLAY ON shows the machine (lane state out of Hidden) and
turns the knock's display OFF; OFF hides the machine and stops it. Settings stay editable while it
is OFF.

**Knock.** Owner, status (`DISPLAY OFF`, `MATCH MODE` and the knock's phases) with START / STOP,
the DISPLAY switch, the 27 presets (nine positions x FLY / LINER / GROUNDER, `EDITED` once a value
differs), a MIN / MAX WideSlider pair per parameter (speed 20-200 km/h step 1, angle -10-85 step 1,
direction -180-180 step 1, spin 0-3500 rpm step 50, roll -180-180 step 5), the four timings (two
columns, each half the page wide with a shorter slider, so the value labels stay on the page) and
the last shot as drawn. Dragging a MIN past its MAX pushes the MAX with it (and the other way round),
except for the roll, whose MIN above MAX is the range through +-180. Slider edits are a local draft
sent after `commitDelaySeconds` (0.5 s) as one `RequestRange` per parameter; the page does not
overwrite a draft that is waiting or edits the knock has not applied yet.

**Display ON / OFF.** The batting pitcher and the knock are never shown together: turning one ON
turns the other OFF ([automatic knock](automatic-knock.md#main-field-knock-and-batting-pitcher)).
Both start OFF. In match mode both are OFF and ON is refused. After a press the switch waits
`settleSeconds` (3 s) for the synced answer before it draws again, so a press is not undone by a
state that has not arrived yet.

### Config

**Ball.** The local player's [ball visibility](ball-visibility.md) settings: FLIGHT PATH,
DISTANCE ENLARGEMENT, MARKER, OUTLINE and UNLIT BALL, and the strike zone frame's ZONE FRAME BORDER, each a row with a short description and a
vrcui SlideSwitch; ENLARGEMENT, MARKER and OUTLINE also have a DISTANCE slider (whole metres) with
its value, and OUTLINE a WIDTH slider (degrees, 0.01-0.20 step 0.005). The controls show the saved settings (PlayerData). The view is also the settings store:
it lives on `Logic/VVBCBallVisibility`, the name every ball and strike zone frame looks it up by. Connect gives it the main
field's Ball (the knock's) and the knock's waiting ball.

**Glove.** The local player's [glove display](glove-variants.md) settings (page 10): MY GLOVE,
OTHERS' GLOVES (AI fielders included) and OTHERS' CUSTOM SKINS, each a row with a SlideSwitch (on =
shown). The view is the settings store on `Logic/VVBCGloveDisplay`, the name every glove and AI body
looks it up by.

**Sound.** The local player's [crowd volumes](crowd-audio.md#personal-volume-d6) (page 11): AMBIENT,
REACTIONS and ORGAN, each a row with a VOLUME slider (0-100 %, step 5, default 100). The values are
kept in PlayerData (`vvbc.volume.*`). The view is the settings store on `Logic/VVBCSoundSettings`, the
name the crowd looks it up by; umpire calls and the sounds of play are not affected. The CHEER row
comes with the cheer-song package.

**Stadium.** How the local client draws the ballpark (page 17, decided 2026-12-24): STADIUM MODEL
(HIGH QUALITY / LIGHT) and CROWD (MOVING / STILL / NONE), each a row of buttons of which one is on.
Every platform offers every choice; only the first one differs:

| Client | First choice | PlayerData |
|---|---|---|
| PC | HIGH QUALITY, MOVING | `vvbc.stadium.model`, `vvbc.stadium.crowd` |
| Android, iOS | LIGHT, STILL | `vvbc.stadium.mobile.model`, `vvbc.stadium.mobile.crowd` |

The keys are apart because PlayerData is shared between a player's devices: a headset must not draw
what was chosen for a PC. Each choice is an object of the ballpark (`BallparkStadium.prefab` of
org.vvbc.assets: `High` and `Low`, each with `Crowd_Moving`, `Crowd_Still` and `Crowd_None`), and the
view keeps one model and one crowd active. The colliders are outside those objects, so play is the
same in every choice; the crowd's sounds stay on the Sound page. In a build without the high quality
model (its object tagged `EditorOnly` for an Android build) the light one is drawn and HIGH QUALITY
cannot be pressed. The view is the settings store on `Logic/StadiumSettings`. Connect writes the
objects of the scene's `BallparkStadium`: run it again after the ballpark is placed again.

Player / **Glove** (page 9, `GloveStylePageBehaviour`): the glove type buttons (in a match only the
role's types while the ball is dead), the worn type's fine adjustment and its reset, the worn type's
preset skins with previews, and the custom skin row (URL field, CUSTOM SKIN switch and its status).
A skin slot (button and preview) is shown only for a preset skin that has a texture, and the SKIN
heading only while the worn type shows one; the custom skin row stays for every type.

### Debug

**FPS.** The local client's frame rate graph and every player's average and lowest frame rate, measured
only while somebody has the page open ([FPS page](fps-page.md)).

**Record.** The standing notice that recent swing and play data may be sent to the umpire's log, the
umpire's COLLECT LAST PLAY button, how the last collection went, and the players whose swing judge
stopped ([play record](play-record.md)).

### Perks

Implemented 2026-12-14 (device check pending; [perk build](perk-build.md#6-メニュー)). Three tabs:

- **Build** (page id 15, first tab, `PerkBuildPageBehaviour`): BUILD 1 / 2 / 3 toggles and CLEAR
  (confirmation), the build as icons (four buff slots with dashed empty frames, the free perks in
  force, up to two rows of debuffs) and the abilities the build changes. The points are a large
  `used / available pt` block at the top right (caption `POINTS USED / AVAILABLE`, green within the
  budget, red over it; issue #51), and an invalid build shows `BUILD INVALID: reason` in red under
  the header with its paid perks dimmed (issue #52). Pressing an icon opens the Perks tab at that
  perk's section. The toggles and CLEAR wait for the saved builds.
- **Perks** (page id 8, `PerkPageBehaviour`): one vertical scroll view (`ScrollRect` built in code,
  masked viewport, vrcui VScrollbar) with a section per category (Batting ... Visual Aids) and jump
  buttons above it; the stage buttons show the points (`II -14`, `DEBUFF +4`), `BAN` or `FREE`.
  The same points block as the Build tab sits at the top right; the header carries
  `BUILD INVALID: reason` in red for an invalid build.
  Every category's abilities are on the right. The builder works out each section's scroll position
  (`sectionPositions`).
- **Players** (page id 16, `PerkPlayersPageBehaviour`): one card per player in PlayerID order (name,
  `used / available pt` in green or red with a red `INVALID` for an invalid build, the perks in
  force as icons with the stage under each: `I` / `II` / `III`, the debuff mark, `ON` for a perk
  without stages), 40 cards made up front (the list's height follows the
  players). It reads each player's PlayerPerkBehaviour and draws only while shown.

The icons come from the same `MenuIcons` sprites (`EmptySlot.svg` is the dashed empty frame); the
card order everywhere is `PerkCards.AllCards`.

### Pitch

Implemented 2026-12-14 (device check pending). Category **Pitch** (id 5, shown after Perks), one tab
**Repertoire** (page id 13, `PitchRepertoirePageBehaviour` on `Logic/PitchRepertoire`): the local
player's pitch type slots and the type selection. All six slot rows are always built; rows past the
stage's slot count are locked (grey, `Lock.svg` from `black.kit.launchpadicons`, issue #53), and
every type toggle carries a lock image shown for a locked type. See
[player perks: Pitch page](player-perks.md#pitch-page). No summon route opens it.

### Perk Rules

Implemented 2026-12-14 (device check pending). The third Match tab **Perk Rules** (page id 14,
`PerkRulesPageBehaviour` on `Logic/PerkRules`): BAN / GRANT mode, every series as a compact card with
all its stages (STD included; no ToggleGroup, the page keeps them exclusive), RESET TO DEFAULTS with a
confirmation, the last result and the umpire's name. Everyone sees it; only the umpire (the owner of
the rules Behaviour on `MatchManager/UmpireAuthority`, the same player `IsMatchOperator` answers) can
press. It finds the rules through the local player's `PlayerPerkBehaviour.instanceRules`. See
[perk build](perk-build.md#62-match--perk-rules-ページ新規).

### Old world UIs

**VVBC > Menu > Connect Unified Menu In Open Scene** connects the menu in the open scene (match,
authority, roster, team names, event log, presentation, roster manager, every mound, every batting
feedback, the ballpark's models and crowds) and retires the world UIs it replaces that remain in
other prefabs. The scene keeps a connected Behaviour's whole Udon variable table as one override, so
Connect first reverts the menu's console, roster panel, pitch panel, field-mode view, practice
toggles, knock page, location route, pitcher settings, nested pitch settings page and stadium
settings to the prefab (keeping the roster panel's per-team points, which are scene references) and
then writes the scene references: run it again after **Build Menu Prefabs**, or the scene keeps the
old table (missing variables, references into the rebuilt prefab mixed up). Connect is safe to run
repeatedly.

| Old UI | Done |
|---|---|
| Umpire console (`UmpireConsole.prefab`) | deleted from the package; `UmpireConsoleBehaviour` draws the Umpire page |
| Roster panels (`RosterPanel.prefab`, Away and Home) | deleted from the package; `RosterPanelBehaviour` draws the Roster page with both teams' points |
| Glove locker (`GloveLocker.prefab`) | deleted from the package; `GloveLockerBehaviour` draws the Fielding page's Glove section |
| Game control panel (`GameControlPanel.prefab`, `GameControlPanelBehaviour`) | deleted from the package with its Behaviour; the Umpire page operates the match |
| Batting metrics display (`BattingFeedback.prefab`'s `Metrics Display`) | deleted with `metrics`; the Batting Info page shows the result |
| Perk panel (`PerkPanel.prefab`) | deleted from the package and the scenes; replaced by the Perks category |
| Mound panels | removed from the mound prefab; Connect removes any left in a scene (the timing cap is the player's own, `ManualPitchPlayerSettingsBehaviour`) |
| Main field knock panel | removed from the knock prefab; the Knock tab |
| Main field batting pitcher settings panel and SHOW / HIDE switch | Connect deactivates them and clears the lane's `settingsCanvas`, collider and `visibilitySwitch`, `settingsPage` = the menu's page; bullpens keep theirs (`PitchSettingsPanel.prefab`) |

The samples (Match, Roster, Bullpen) place the Main Menu in front of their spawn instead of the
deleted panels. The review list and **Clear reviews** were shown only by the game control panel;
no page shows them (see [automatic umpire](automatic-umpire.md#review-items-manual-rulings-and-corrections)).

## Scene

TestStadium has `VVBCMainMenu` at (2.6, 1.45, 3.4) facing the spawn (the default of **Place Menus
In Open Scene**); Ballpark has it beside the QvPen tray on the 3B camera-well wall at
(14.67, 1.45, 10.71), yaw 45°, facing the field, with the FPS viewer between the two at
(15.66, 1.22, 9.87) (moved 2026-12-17). Both are connected with **Connect Unified Menu In Open
Scene**. The start pose (Reset Position) is wherever the menu stands in the scene. The package sample `PracticeSpace.unity` has one too,
for its perks, and `Match.unity`, `Roster.unity` (0, 1.45, 1.0) and `Bullpen.unity` (-6.5, 1.45,
-21.5) have one in front of their spawn. The Legacy simulation scene is generated from `Match.unity`
(**VVBC > Simulation > Create Simulation Scene**), so it has one as well.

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
- VR and desktop: the 10 cm rim picks the menu up all around the panel while the panel's face
  presses buttons;
- that another player's copy does not move.
