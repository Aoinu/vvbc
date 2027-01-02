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
| `MainMenuBehaviour.cs` | VVBC Main Menu: start pose, summon, Close, pickup, throw, flight and the reset after it |
| `UnifiedMenuNavigationBehaviour.cs` | Categories and pages: selection, the last page per category, showing / hiding the page views |
| `BattingInfoPageBehaviour.cs` | Batting result page: keeps and draws the latest batting result |
| `BattingPanelSettingsBehaviour.cs` | The [batting result panel](batting-result-panel.md#settings-main-menu)'s two switches on the Display page (PlayerData) |
| `MenuLanguageBehaviour.cs`, `MenuTextsBehaviour.cs` | The language and the texts ([Languages](#languages)) |
| `Editor/MenuBuilder.cs` | Builds the two prefabs from `black.kit.vrcui` parts and places the menu in the open scene |
| `Editor/UnifiedMenuBuilder*.cs` | Build the menu's header, categories, tabs and pages; connect them in the open scene and retire the old world UIs |
| `Editor/MenuTexts.tsv`, `Editor/MenuTextTable.cs` | Every text in three languages, and what puts them into a prefab |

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
VVBCMainMenu             container (the effect must not move with the menu); Menu leaves it at Start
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
│   │           ├── CategoryNavigation   Home, Match, Prepare, Practice, Umpire, Settings (one ToggleGroup)
│   │           ├── ContentHost
│   │           │   ├── TabNavigation    one tab bar per category
│   │           │   └── PageHost         one page per page id (HomePage ... RecordPage)
│   │           └── Header, Divider      title, glove, PLAY / TIME, languages, Close
│   └── Logic            always active (outside Visual): the navigation, the pages' views, the player's
│                        settings and the texts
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

At `Start` the menu becomes a root of its own (`Detach`, world pose kept; the effect stays under `VVBCMainMenu`): an
interpolated Rigidbody under a parent far from the origin gets a rounded local pose every frame, and a held menu shook
with it (issue #159). The interpolation stays on.

The start pose is the menu's world pose at `Start`. **Summon** (the summon input)
works from every state: it ends the hold (`Drop`, after the state is already
Placed so the resulting `OnDrop` finds nothing to end), cancels a pending launch, a flight or a
reset, zeroes the Rigidbody's velocities, makes it kinematic, moves it and shows it. It puts it
`summonDistance` (1.5 m) ahead of the head on the level and `summonHeight` (-0.15 m) relative to the
head, upright and turned to face the player (VR and desktop values are separate); it then stays
there. It touches neither match state nor any menu setting.

**Close** (header button) ends a hold (`Drop`, after the state is already Closed), a flight or a
pending reset, stops the body and hides the panel where it is; nothing is pickupable or clickable
until a summon shows it again. The page selection is kept. Every change of the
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

The content of the Main Menu: one header, six categories by purpose, and their pages (issue #114).
The frame, the roster page and the scene's connections are built by `UnifiedMenuBuilder.cs`; the pages
by `UnifiedMenuBuilder.<Header|Home|Match|Prepare|Practice|Umpire|Settings>.cs` and their elements
(cards, rows, segments, sliders, flat buttons) by `UnifiedMenuBuilder.Parts.cs`. Sliders, input boxes,
scrollbars, tabs and the roster page's parts are `black.kit.vrcui` 0.14.2 parts, nested and never copied:
each is laid out at 1 / 2.5 of its size and scaled by 2.5, so its own paddings, borders and animations stay
as vrcui made them. **VVBC > Menu > Build Menu Prefabs** rebuilds it with the frame.

**Look.** Rows stand in cards with a thin grey frame; a whole row is one press target, brighter under the
pointer, with a quiet mark at the right end when it opens another page. The one main button of a page is at
its bottom (the Umpire page keeps its own layout). What takes effect on a second press says so on the button
itself. Only the end of the match and a new match, which cannot be taken back, are asked in a window over their
page ([umpire console](umpire-console.md#end-of-the-match-and-a-new-match)). Texts and buttons are at least 28 units high in type, notes at least 24,
buttons at least 64 tall.

**Icons.** VVBC's own icons are white line art on a 64 x 64 grid in the VRC Icons style
(`Runtime/Textures/MenuIcons/*.svg`), imported as textured sprites that keep the square viewport
(`com.unity.vectorgraphics`, which core gets through its VPM dependency `black.kit.launchpadicons`) and tinted
by the views. The flags, the controller pictures and the bat are PNGs in `Runtime/Textures/MenuPictures/`.

| Region | Design units |
|---|---|
| Canvas | 2060 x 1143 (1.55 m x 0.86 m) |
| Header | full width, height 88 |
| Categories | x 0..272 |
| Content | x 288..2060 (width 1772; gap 16) |
| Sub tabs | height 64 (none on Home, which starts at y 112) |
| Page | height 991; inner padding 48 left / right, 24 top / bottom (1676 x 943) |

### Languages

Japanese, English and Korean. Every text is a row of `Editor/MenuTexts.tsv` (key, Japanese, English, Korean);
the words and the translations are reviewed there. Player and team names, positions, B / S / O, units,
PLAY / TIME, BAN / FREE and AUTO are the same in every language.

- A label whose text never changes is written in the builder as `@key`. `MenuTextTable.Apply` (the last step of
  a build) puts the English text there and lists the label in the prefab's `MenuTextsBehaviour`.
  `@=key` only puts the first text there, for a label that a view writes: the view alone changes it.
- A view that writes its texts itself has them in `texts[TextXxx]`; the keys are the rows named after the view
  (`PracticeStart.Start` → `PracticeStartBehaviour.TextStart`). `python3 Tools/VVBC.Toolchain/menu_texts.py`
  generates the constants and the English texts (`<View>Behaviour.Texts.cs`, checked in) from the table: run it
  after a row is added, removed or moved. A `=prefix.` row takes every row that starts with the prefix.
- `MenuLanguageBehaviour` (`Logic/VVBCMenuLanguage`) holds the choice: the flags in the header, kept in PlayerData;
  before a choice is made it follows VRChat's own language, and English for the others. A change is sent to every
  `MenuTextsBehaviour` in the world (the menu, the dugout panels, the bullpens), which fills its labels and gives
  each view its texts with `_OnTextsChanged`.
- The [tutorial's guide board](clubhouse.md#guide-to-the-tutorial) in the clubhouse has a second set of buttons for it:
  `TutorialGuideBehaviour` calls `SetChoice` and registers as a listener (`_OnLanguageSet`) to mark the language in use.

### Header

Always there, whatever the page:

- **Glove** (`GloveLockerBehaviour`): the switch puts the glove on or takes it off. While the roster decides
  (registered for the match) it is grey and says so.
- **PLAY / TIME** (`FieldModeMenuBehaviour`): a lamp and the state in the middle, "practice mode" in practice
  mode. PLAY and TIME are two buttons apart from the state, shown to the confirmed umpire only; each sends the
  [umpire console](umpire-console.md)'s own request with all its checks.
- **Languages**, and **Close** with the key that opens and closes the menu (the right stick in VR, Tab on desktop).

### Navigation

`UnifiedMenuNavigationBehaviour` (local, Sync None).

| Category (id) | Pages (id) |
|---|---|
| Home (0) | Home (0) |
| Match (1) | Roster (1), All perks (2) |
| Prepare (2) | Glove (3), Pitch types (4), Perks (5), Bat (6), Pitch & throw (7), Profile (8) |
| Practice (3) | Batting (9), Pitching (10), Fielding (11) with its details (22), Batting result (12) |
| Umpire (4) | Umpire (13), Match settings (14), Regulations (15) |
| Settings (5) | Ball (16), Sound (17), Ballpark (18), Display (19), FPS (20) with the play record's notice (23), Licences (21) |

- **The page it opens on** is chosen on every summon (`_OnMenuSummoned`, sent by the Main Menu before it is
  placed), never while it stays open: `modeRoute` (`FieldModeMenuBehaviour`) answers `_UpdateMenuRoute` in its
  `menuRouteKind`, and `PageForRoute` turns that into a page: the umpire of a match gets Umpire, practice mode keeps
  the Practice page last shown, everyone else Home. A page already shown is drawn again.
- A category item selects its category and shows the page it was left on (its first page before that); a sub tab
  selects its page. Rows and cards on a page open other pages with the navigation's `_Select<Page>` events. A page
  without a tab of its own (the fielding details, the play record's notice) opens from a row of its parent and
  goes back with `_Back`; its parent's tab stays lit.
- Nothing is synced; switching pages sends nothing over the network. Only the selected page's object is active,
  and only its category's tab bar.

**Views.** Each page has a view, the Behaviour that draws it (Bat and Licences have none). The views live on the
always-active `Logic` object, not on the pages, so hiding a page or the whole menu never stops what they do
besides drawing. The navigation tells the selected page's view `_OnPageShown` (it draws the current state once
and then on every change) and every other view `_OnPageHidden` (it stops drawing). While the menu is closed or
resetting no view draws; reopening draws the selected page. Features never depend on a view: the views read and
request, the features decide. A page made of sections has one view per section: `pageViews` holds the first, and
`extraViews` with `extraViewPages` (the page of each) the others; one view can serve several pages.

Every navigation press also sends `_OnMenuClick` to `clickObserver` (`ManualPitchPanelBehaviour`): the VR
trigger that pressed the menu must not toggle the course lock of the mound the player is pitching on.

### Pages

| Page | View | Feature it operates |
|---|---|---|
| Home | `HomePageBehaviour` (+ `PracticeStartBehaviour`) | [Home](#home) |
| Roster | `RosterPanelBehaviour` | [roster](roster.md) |
| All perks | `PerkPlayersPageBehaviour` (`Logic/PerkPlayers`) | [player perks](player-perks.md#menu-pages) |
| Glove | `GloveStylePageBehaviour`, `GloveLockerBehaviour` | [glove variants](glove-variants.md), [glove](roster-glove-equipment.md) |
| Pitch types | `PitchRepertoirePageBehaviour` (`Logic/PitchRepertoire`) | [player perks: Pitch page](player-perks.md#pitch-page) |
| Perks | `PerkPageBehaviour` (`Logic/Perks`) | [player perks](player-perks.md#menu-pages) |
| Bat | none | the place of the bat's settings: every control is off and marked as coming |
| Pitch & throw | `ManualPitchPanelBehaviour`, `FieldingPlayerSettingsBehaviour` | [manual pitching](manual-pitching.md), [throwing settings](fielding-system.md#player-settings) |
| Profile | `ProfilePageBehaviour` (`Logic/Profile`) | [player profile](player-profile.md) |
| Batting | `PitchSettingsBehaviour`, `PracticeStartBehaviour` | [batting pitcher](batting-pitcher.md) |
| Pitching | `PracticeStartBehaviour`, `ManualPitchPanelBehaviour` | [manual pitching](manual-pitching.md) |
| Fielding, its details | `AutomaticKnockPanelBehaviour`, `PracticeStartBehaviour` | [automatic knock](automatic-knock.md) |
| Batting result | `BattingInfoPageBehaviour` (fed by `BattingFeedbackBehaviour`) | [batting feedback](batting-feedback.md) |
| Umpire | `UmpireConsoleBehaviour` (+ `UmpireConsoleButtonBehaviour` per control) | [umpire console](umpire-console.md) |
| Match settings | `FieldModeMenuBehaviour`, `TeamProfilePanelBehaviour`, `TeamColorPanelBehaviour`, `RecordPageBehaviour` | [field mode](match-state.md#field-mode), [team colours](team-colors.md), [AI fielders](ai-fielders.md#settings), [play record](play-record.md) |
| Regulations | `PerkRulesPageBehaviour` (`Logic/PerkRules`) | [perk build](perk-build.md) |
| Ball | `BallVisibilitySettingsBehaviour` (`Logic/VVBCBallVisibility`) | [ball visibility](ball-visibility.md) |
| Sound | `CrowdSoundSettingsBehaviour` (`Logic/VVBCSoundSettings`) | [crowd audio](crowd-audio.md#personal-volume-d6) |
| Ballpark | `StadiumSettingsBehaviour` (`Logic/StadiumSettings`) | [below](#settings) |
| Display | `GloveDisplaySettingsBehaviour`, `PlayerPicturesBehaviour` (`Logic/VVBCPlayerPictures`), `BattingPanelSettingsBehaviour`, `FieldingPlayerSettingsBehaviour` | [glove variants](glove-variants.md), [player pictures](player-profile.md#on-and-off), [batting result panel](batting-result-panel.md) |
| FPS | `FpsPageBehaviour` (`Logic/Fps`) | [FPS page](fps-page.md) |
| Licences | none | [below](#settings) |

### Home

Large cards for what the player most likely came for, small ones for the rest. Three layouts
(`HomePageBehaviour`): practice mode (the three practices first), match mode for a player without a place in it
(joining first), and a registered player (their own place, their perks and their pitch types first). The join
cards show the open places on small copies of the roster page's field. During PLAY the join card is grey and says
that nobody can join now; pressing it still opens the roster page. The practice cards say which bullpen or field
the practice would run at. The cards draw on the match's, the roster's, the authority's and the perks' own change
events, only while Home is shown.

### Match

**Roster.** POSITIONS / BATTING ORDER tabs (local) switch what both teams' panels show: Away on
the left and Home on the right (822 wide each, 32 apart), each with its heading in the top-left
corner (a team-coloured chip, the team's name and which side bats first). Positions: each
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

**Locked during PLAY.** The roster takes no registration, position change or order change while the ball is live.
The page and the dugout panels show it: a yellow bar says so (`lockedBar`), open places carry a lock instead of
"Entry", and the other buttons go dark (`roleLockIcons`, `orderLockIcons`).

**All perks.** One card per player in PlayerID order: name, points used and available, and the perks in force.

### Prepare

**Glove.** The type, size and skins ([glove variants](glove-variants.md)) and the fitting
(`GloveLockerBehaviour`): **Adjust** opens the adjust panel over the page only when adjusting could start:
throwing hand, size and **Save / Cancel**. Position and angle are still set by grabbing the glove in the world.
Saving ([fielding system](fielding-system.md#calibration)):

- **Save** commits a valid draft; **Cancel** goes back to the fitting before adjusting.
- Closing the menu or leaving the page (`_OnPageHidden`) saves a valid change if the glove is
  released; held, out of range or unchanged, adjusting ends with the saved fitting.
- **Autosave:** a valid change with the glove released saves itself after `autosaveSeconds` (15);
  the last `countdownSeconds` (5) count down on the page. Grabbing the glove stops the wait; releasing
  it or changing the size or the hand starts it again.
- Every path uses the glove's one validation and commit (`_ConfirmCalibration`), which leaves
  adjusting: Cancel, the page hiding and the wait ending together save at most once. Losing the
  right to adjust (live play, sides changing) cancels as before (`SetAutomaticEquipment`).

The catch volume switch (issue #50, `showCatchVolume`) shows the glove's catch volume to its owner only. It is
not saved: every join starts off.

**Pitch types.** Six slots in order on the left, every type on the right: choose a slot, then the type for it.
A slot past the Pitch repertoire perk's count carries a lock; it can be filled, and counts once the perk covers it.

**Perks.** Three builds, one scroll view with a section per category and jump buttons, the points used and
available at the top; a perk's stages read ▼, I, II, III. Beside the heading of the chosen perks, four marks and a number
show the upgrade slots used; in the list the same mark stands at the perks that use one (paid upgrades, listed first).
The page saves by itself.

**Bat.** Nothing of the bat can be set yet. The page holds the place of its settings: every control is off, and
each heading says that it is being prepared.

**Pitch & throw.** Where a pitch counts from ([rubber contact](manual-pitching.md#rubber-contact)), the release
plate's position and its reset, what the glove's grip aims a throw at and what lets go of the ball.

**Profile.** The player's [profile picture](player-profile.md): the present one with its state and **Remove** (pressed
twice), the address field, and the preview of the address in the forms it will have on the stadium screen and in the
broadcast. The player alone sees it until **Use this picture**. **How to** covers the preview with the hosts that work.

### Practice

`PracticeStartBehaviour` starts and stops the three practices from one place. Its page buttons stand at the
bottom: **Start** begins the practice and leaves the player where they are, with the menu open; while it runs the
button is **Stop**.

- **Place.** The bullpen or the main field. It is chosen from where the player stands and can be changed on the
  page. The main field belongs to one practice at a time: when another player's is running, the first press names
  them and the second stops theirs. In match mode the main field's practices are refused.
- Starting the main field's machine puts the knock away and the other way round, as the features themselves
  decide ([automatic knock](automatic-knock.md#main-field-knock-and-batting-pitcher)). Stopping puts the machine
  or the knock away.
- Pitching and fielding put the glove on.

**Batting.** The machine's pitch list (up to ten) on the left; on the right the place, the speed and the chosen
pitch: its type and its courses, a 5 x 5 grid whose nine middle cells are the strike zone. The details (the
[pitching form](batting-pitcher.md#pitching-forms), spin, order, the wait, the pitch's shape) are on a sheet of their own. The controls are `BuildMachine`'s, and the same
ones make `PitchSettingsPage.prefab`, a bullpen's own panel (**VVBC > Menu > Build Pitch Settings Page**).

**Pitching.** The place, the pitch types and the release plate, then the three things the pitcher does with the
controllers. **Call the ball** brings the bullpen's ball back. Pitching needs VR: on desktop Start is off.

**Fielding.** The knock's 27 presets (a position on the field picture, and fly / liner / grounder), what it does
now and its last ball. The details hold a minimum and a maximum per parameter (speed 20-200 km/h, launch angle
-10-85, direction ±180, spin 0-3500 rpm, spin axis ±180) and the four waits. Dragging a minimum past its maximum
pushes the maximum with it (and the other way round), except for the spin axis, whose minimum above its maximum is
the range through ±180. Slider edits are a local draft sent after `commitDelaySeconds` (0.5 s) as one
`RequestRange` per parameter; the page does not overwrite a draft that is waiting or edits the knock has not
applied yet.

**Batting result.** The latest result only: the ball, the swing and the contact. The batting feedback keeps
measuring whether or not the menu is open and hands every new or updated result (`infoPage.ShowResult`) to the
page, which keeps it and draws it when shown. A value the result has none of shows `—`. Nothing is synced.

### Umpire

**Umpire.** The umpire console's controls and data: left the scoreboard (team
names, 12 innings, R, H / E / BB with ±, bases, status, the end of the match), then the away order, the
centre (PLAY / TIME, the ball to the pitcher, B / S / O lamps, the umpire and the claim, the four effects)
and the home order; right the event log (28 rows: the row count is the log's capacity). Nine inning
columns are shown and an extra inning adds one (`GetInningsToShow`, at most 12); the shown columns
share the inning area (618 units). Only the current inning's column (the first before a match is
ready, the last past 12) is wide (120) and has the run ±, the others share the rest (62.25 with
nine, 45.3 with twelve); to correct another inning, select its cell first. The console moves the
columns (`inningColumns`, `inningCellRects`, `inningRunButtons`) only when the current column or
the shown count changes. The console's requests, queue, timeouts, authority claim and rules are its own; while
the page is hidden the console keeps its listeners, its queue and the answers and only skips drawing. Everyone
sees the page; only the confirmed umpire can press. The menu has the scene's only console, so no request is sent
twice.

**Match settings.** Practice or match mode (the console's `SetFieldMode` with all its checks), each team's name,
logo (an image address) and colour, the play record's collection, and the [AI field duty](ai-fielders.md#settings)
per team and position (AUTO, always, off). A line says why nothing can be changed now, beside the button that
takes the authority.

**Regulations.** Every series with all its stages, set to BAN or FREE by the umpire
([perk build](perk-build.md)).

**Overlays.** A panel that blocks input covers a page of the other mode: in practice mode the Umpire page, in
match mode the Fielding page. Each names the reason, the switch to the mode its page belongs to and the claim.

### Settings

**Ball.** The local player's [ball visibility](ball-visibility.md) settings; a line at the top says that they make the
ball easier to see, for this player only. The view is also the settings store:
it lives on `Logic/VVBCBallVisibility`, the name every ball and strike zone frame looks it up by. Connect gives it
the main field's Ball (the knock's) and the knock's waiting ball.

**Sound.** The local player's [crowd volumes](crowd-audio.md#personal-volume-d6), kept in PlayerData
(`vvbc.volume.*`). The view is the settings store on `Logic/VVBCSoundSettings`, the name the crowd looks it up by;
umpire calls and the sounds of play are not affected.

**Ballpark.** How the local client draws the ballpark (decided 2026-12-24): the model (high quality / light) and
the crowd (moving / still / none). Every platform offers every choice; only the first one differs:

| Client | First choice | PlayerData |
|---|---|---|
| PC | high quality, moving | `vvbc.stadium.model`, `vvbc.stadium.crowd` |
| Android, iOS | light, still | `vvbc.stadium.mobile.model`, `vvbc.stadium.mobile.crowd` |

The keys are apart because PlayerData is shared between a player's devices: a headset must not draw
what was chosen for a PC. Each choice is an object of the ballpark (`BallparkStadium.prefab` of
org.vvbc.assets: `High` and `Low`, each with `Crowd_Moving`, `Crowd_Still` and `Crowd_None`), and the
view keeps one model and one crowd active. The colliders are outside those objects, so play is the
same in every choice; the crowd's sounds stay on the Sound page. In a build without the high quality
model (its object tagged `EditorOnly` for an Android build) the light one is drawn and high quality
cannot be pressed. The view is the settings store on `Logic/StadiumSettings`. Connect writes the
objects of the scene's `BallparkStadium`: run it again after the ballpark is placed again.

**Display.** What this client draws of gloves, batting results and calls: the own glove, the others' gloves (AI
fielders included) and their custom skins ([glove variants](glove-variants.md), `Logic/VVBCGloveDisplay`), the
[batting result panel](batting-result-panel.md) and whether it shows a miss, and the barrier of a call. Whether the
[players' pictures](player-profile.md#on-and-off) are shown on the stadium screen and in the broadcast.

**FPS.** The local client's frame rate graph and every player's average and lowest frame rate, measured
only while somebody has the page open ([FPS page](fps-page.md)). A row opens the standing notice that recent swing
and play data may be sent to the umpire's log ([play record](play-record.md)).

**Licences.** What the world uses under a licence that asks to be shown, with the licence's own text read from the
packages at build time (`Licences()` in `UnifiedMenuBuilder.Settings.cs`). Add an asset there when it is taken
into the world. The list switches the texts by itself; the page has no Behaviour.

### Old world UIs

**VVBC > Menu > Connect Unified Menu In Open Scene** connects the menu in the open scene (match,
authority, roster, team names, event log, presentation, roster manager, every mound, every batting
feedback, the ballpark's models and crowds) and retires the world UIs it replaces that remain in
other prefabs. The scene keeps a connected Behaviour's whole Udon variable table as one override, so
Connect first reverts the menu's console, roster panel, pitch panel, field-mode view, practice
start, Home, knock page, pitcher settings, pitch settings, team panels and stadium
settings to the prefab (keeping the roster panel's per-team points, which are scene references) and
then writes the scene references: run it again after **Build Menu Prefabs**, or the scene keeps the
old table (missing variables, references into the rebuilt prefab mixed up). Connect is safe to run
repeatedly.

**Network IDs.** A rebuilt prefab keeps the names of its objects, not the objects: rows of the scene descriptor's
network ID list become empty or point to another object, and Connect does not repair them. Before the rebuild write
down the ID and the hierarchy path of every row (with the index among siblings of the same name), and afterwards link
every row by its path again, not only the empty ones; no row may stay empty or name an object twice.
`PitchSettingsPage.prefab` has the same effect on the rows of the bullpens and the tutorial.

| Old UI | Done |
|---|---|
| Umpire console (`UmpireConsole.prefab`) | deleted from the package; `UmpireConsoleBehaviour` draws the Umpire page |
| Roster panels (`RosterPanel.prefab`, Away and Home) | deleted from the package; `RosterPanelBehaviour` draws the Roster page with both teams' points |
| Glove locker (`GloveLocker.prefab`) | deleted from the package; `GloveLockerBehaviour` draws the header's glove switch and the Glove page's fitting |
| Game control panel (`GameControlPanel.prefab`, `GameControlPanelBehaviour`) | deleted from the package with its Behaviour; the Umpire page operates the match |
| Batting metrics display (`BattingFeedback.prefab`'s `Metrics Display`) | deleted with `metrics`; the Batting result page shows the result |
| Perk panel (`PerkPanel.prefab`) | deleted from the package and the scenes; replaced by the Perks category |
| Mound panels | removed from the mound prefab; Connect removes any left in a scene (the timing cap is the player's own, `ManualPitchPlayerSettingsBehaviour`) |
| Main field knock panel | removed from the knock prefab; the Fielding page |
| Main field batting pitcher settings panel and SHOW / HIDE switch | Connect deactivates them and clears the lane's `settingsCanvas`, collider and `visibilitySwitch`, `settingsPage` = the menu's page; bullpens keep theirs (`PitchSettingsPanel.prefab`) |

The samples (Match, Roster, Bullpen) place the Main Menu in front of their spawn instead of the
deleted panels. The review list and **Clear reviews** were shown only by the game control panel;
no page shows them (see [automatic umpire](automatic-umpire.md#review-items-manual-rulings-and-corrections)).

## Scene

TestStadium has `VVBCMainMenu` at (2.6, 1.45, 3.4) facing the spawn (the default of **Place Menus
In Open Scene**); Ballpark has it in the [clubhouse](clubhouse.md), on the wall by the
way to the field at (-68.7, -23.55, -6.7), yaw 90° (moved with the room 2026-12-31; until 2026-12-30 on the 3B camera-well
wall, where the FPS viewer still is at (15.66, 1.22, 9.87)). Both are connected with **Connect Unified Menu In Open
Scene**. The start pose is wherever the menu stands in the scene. The package sample `PracticeSpace.unity` has one too,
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
down and up summons again); pickup and a still drop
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
