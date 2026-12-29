# Batting Result Panel

Status: **design agreed 2026-12-12 (draft 4: panel in front of the opposite box, 25°). Runtime
implemented 2026-12-12 on `feature/batting-result-panel` (T# Behaviours and tests). Not yet
done: the Program Assets and `.meta` files, the prefab with its canvas and sprites, the menu
builder row, Connect wiring, scene overrides, and the ClientSim and device checks (see Prefab and
scenes).**

A small local display, in the spirit of a broadcast batting HUD, that shows the batter the result
of a swing at a glance: timing, pitch course / speed / estimated type, where on the Bat the ball
was met, contact quality and final Bat power, exit velocity, launch angle and a Barrel badge.

## Decisions (2026-12-11)

| Topic | Decision |
|---|---|
| Language | English labels and codes only; no Japanese text |
| Settings | Each player changes the display settings on the Main Menu (PlayerData) |
| Matches | Used in matches as well as in practice |
| Panel | One panel (2026-12-12, replaces the two faces): SWING TIMING left, PITCH right, CONTACT / EV / LA / BARREL along the bottom. In front of the box opposite the batter (across the plate) at about half the batter's circle radius (2.0 m, 25° from the pitcher direction), turned toward the batter's head and tilted up to it at show time |
| Pitch label | Type and speed directly below the ball (above it when it does not fit), as in the reference HUD |
| Existing 3D Bat trail and contact marker | Kept, shown alongside the panel |
| Barrel | Judged from exit velocity and launch angle; a badge is shown when it applies |
| Swing and miss | Shows timing, course and MISS |

## Requirements

| # | Item | Source of the value |
|---|---|---|
| R1 | Timing figure: the Bat at contact (or at its closest approach on a miss) seen from above | Feedback result: Bat root position and rotation, yaw, ball position; `contact.CenterDirection()`; `feedback.yellowDegrees / redDegrees` |
| R2 | Pitch course and speed; type estimated from spin axis / rate; contact point on the Bat | `flight.motionObserver` (`PitchCrossingBehaviour`) crossing and zone snapshot; `flight.releasedPitchPosition / Velocity / Spin / Wake*`; `contact.snapshotPlaneX`, `snapshotNormalizedY`; `contact.motion` Bat geometry |
| R3 | Contact quality and final Bat power | `contact.contactQuality`, `contact.finalBatPower` |
| R4 | Exit velocity | `contact.resultVelocity` |
| R5 | Launch angle | `contact.resultVelocity` |
| R6 | Barrel badge | R4 and R5 (below) |
| R7 | Shown on the batter's client only, after a contact or a swing and miss | `OnContactConfirmed` (hitting client only); the local reporter’s `ConfirmSwingMiss` or an independent lane’s `FinalizeMiss` |
| R8 | Hidden at the next pitch or 5 s after it appears | `OnFlightStarted` (pitches only) and a delayed event |
| R9 | Per-player settings on the Main Menu, saved in PlayerData | new settings store (below) |

The batter's client uses [the umpire's swing window](automatic-umpire.md#swing) in games and
main-field practice. A check, a take or an unknown motion cannot request MISS. A late swing or a
wide pitch can have no measured closest approach. In that case `resultTimingMissing` hides the
timing bat, fan and ball, shows “—” for timing and keeps the course information that was observed.
The independent lanes retain `missSwingSpeed`. All panel decisions are local.

## Responsibilities

```text
BatContact ──OnContactConfirmed──▶ BattingFeedbackBehaviour (existing: Scan, 3D trail, info page)
Ball ───────OnFlightStarted─────▶        │  result fields made public; three forwarded calls
                                         ▼
                           BattingResultPanelBehaviour (new, presentation only)
                             reads public fields of feedback / contact / flight / crossing / settings
                             no Update; wakes only by these calls and its own delayed events
                                         ▲ reads `enabled`, `showMiss`
                           BattingPanelSettingsBehaviour (new, Main Menu Logic: store + view, PlayerData)
```

- **BattingFeedbackBehaviour** (existing)
  - Its result fields that the panel needs become public read fields (renamed, not duplicated):
    `resultIsContact`, `resultBatPosition`, `resultBatRotation`, `resultBallPosition`,
    `timingYaw` (today `_isContact`, `_batPosition`, `_batRotation`, `_ballPosition`, `_yaw`). Both
    the contact and the miss path already fill them, so timing is computed in one place.
  - New optional field `resultPanel`. No large method calls the panel: a call into another
    Behaviour saves every local of the method that makes it. `OnContactConfirmed` (accepted
    contact) and `FinalizeMiss` (independent lanes) record the result in `_panelNotice` and
    send `NotifyPanel` one frame later (`SendCustomEventDelayedFrames`), which calls
    `resultPanel._OnContact()` or `_OnMiss()`. `OnFlightStarted` sends `NotifyPanelPitch`
    (`resultPanel._OnPitch()`) the same way, only if `resultPanel.shown` or `resultPanel.pending`
    (field reads first, so an ordinary pitch costs no call). A new sequence drops a notice not yet
    sent.
  - For an adjudicated delivery, `ConfirmSwingMiss` checks the pitcher and number and consumes a
    single notification. It calls `_OnMiss` directly after the deadline or catch. It preserves
    available geometry even if the catch already advanced the Ball sequence.
- **BattingResultPanelBehaviour** (new, `Runtime/Gameplay/BattingResultPanelBehaviour.cs`, beside
  the feedback): reads, formats, places, shows and hides. It changes no contact, Ball, strike, menu
  or synced state. `[UdonBehaviourSyncMode(None)]`.
- **PitchTypeEstimator** and **BarrelRule** (new pure static helpers beside the panel in
  `Gameplay/`; a file in `Gameplay/Ball/` would recompile every Ball program). Switch statements,
  no static arrays; the template table and the Barrel table are arrays on the panel.
- **BattingPanelSettingsBehaviour** (new, below).

References: the panel has `feedback` (from which it reads `contact`, `flight`), `settings` and its
own UI objects. The crossing is `flight.motionObserver`, the zone snapshot
`motionObserver.zone.snapshot*`, the Bat geometry `contact.motion`.

## Lifecycle

| Event | Panel |
|---|---|
| `_OnContact()` / `_OnMiss()` | Returns at once when `settings` says off (or `showMiss` is off for a miss). Copies the values into its own fields (field reads only; the pitch type is estimated later), sets `pending`, counts one more `_ShowDue` to come and schedules it after `showDelay` (default 0.25 s). The swing frame does only the copy. |
| `_ShowDue` (delayed) | Ignored while a later `_ShowDue` is still to come, or when nothing is `pending`. Reads the head, the crossing (ready by then on a miss too), estimates the pitch type, writes texts and moves figure elements in one batch, places the panel, switches the parts and `SetActive(true)` on its visual root in one small method, sets `shown`, schedules `_HideDue` after `visibleSeconds` (5 s). |
| `_OnPitch()` | The next pitch was launched: drops a pending show and hides now. |
| `_HideDue` (delayed) | Hides unless a later `_HideDue` is still to come (a later result restarts the 5 s). |
| Settings turned off | The store tells the registered panels (`_OnSettingsChanged`); a shown panel hides. |

- Delayed events reach a disabled UdonBehaviour, so the Behaviour stays on an always-active object
  and only the visual child is toggled. A stale delay is told apart by counting the delays still to
  come (each kind has one fixed delay, so the last one to arrive is the latest one); no clock and
  no polling.
- A Ball reset or staging, and leaving the box, do **not** hide the panel; only the next pitch,
  the 5 s timer or the setting do.
- The 5 s count starts when the panel appears.

## Placement

Plate frame from the pitch's zone snapshot: `origin` = the plate transform (in Ballpark the
plate's back point; "plate centre" below means this origin), `forward` = toward the
pitcher, `right` = plate +X (the first-base side in catcher's view). The right-handed batter's
box is on the `-right` side (third base), the left-handed batter's box on `+right`.

**One panel**, shown in front of the box **opposite** the batter, across the plate (an RHB sees it
in front of the LHB box and the other way round). The batter's side is taken from the local head
`H` at show time: `side = sign(Dot(H - origin, right))` (no new HomePlate API); the panel goes to
`-side`.

```text
                    pitcher (+forward)
                          ▲
  (- - - for an LHB)      │      ▬▬▬ panel for an RHB, turned toward the RHB's head
                          │ 25° ╱
                          │   ╱ 2.0 m
    RHB ● box ▯           ⬠─╱              ▯ LHB box
                     plate centre                         ──▶ right
```

```text
centre    = origin + forward * (distance * cos(frontAngle)) - right * (side * distance * sin(frontAngle)) + up * height
yaw       = the face's normal points at the head H (horizontal), set once per show
elevation = atan2(H.y - height, horizontal distance from the panel to H), clamped 5–45°
```

- Defaults: `distance` **2.0 m** (about half the batter's circle radius, 3.96 m), `frontAngle`
  **25°** from the pitcher direction (1.81 m toward the pitcher, 0.85 m to the far side), `height`
  (panel centre) 0.32 m. Turned toward the batter across the plate, the 1.0 m panel lies
  diagonally; at 30° its near end touched the foul line, at 25° it stays in fair territory. All are
  Inspector values, to be confirmed on device.
- Yaw and elevation both face the batter's head, once per show (not followed while shown), so
  tall, short and seated players read it front-on; without a valid head the panel faces the opposite
  box centre at the default elevation 25°.
- The panel is 1.00 x 0.60 m (World Space Canvas, scale 0.001, 1000 x 600 units); text cap height
  at least 2.5 cm (about 2.7–3.0 m from the eyes).
- No collider, no VRCUiShape (not interactive; a UiShape adds a solid BoxCollider); Default layer;
  outside any physics hierarchy. A ball passing through it is unaffected.

## Layout

One panel in the style of the reference HUD: SWING TIMING on the left, PITCH on the right, the
result band along the bottom.

```text
┌──────────────────────────────────────────────────────────────────────┐
│          SWING TIMING          │               PITCH                 │
│  ┃            ╱red              │          ┌───┬───┬───┐              │
│  ┃     ●═════════●   (bat)  ┃   │          │   │   │   │              │
│  ┃            ⬠  green       ┃  │          ├───┼─●─┼───┤              │
│  ┃            ╲red           ┃  │          │  ┌4SFB─┐  │              │
│  ┃     [ ON TIME +4° ]       ┃  │          └──│148 km/h│─┘            │
│                                 │  ●════════════════════○══●═▶ (bat)  │
├──────────────────────────────────────────────────────────────────────┤
│ CONTACT SWEET SPOT       EV 163.4 km/h      LA 27°       [ BARREL ]   │
│ QUALITY ██████████░ 92%             POWER ████████░░ 78%              │
└──────────────────────────────────────────────────────────────────────┘
  Miss: the bottom band shows only "CONTACT MISSED"; the bat strip is hidden.
```

### R1 Swing timing (left)

- Top-down, catcher's view (pitcher at the top, first base on the right), drawn on a dirt
  background with the batter's box chalk lines. The view is centred 0.72 m in front of the plate
  origin at 200 units / m (set by the builder as `timingViewAhead`), so it runs from just behind
  the plate to the front of the BatContact zone (0.5 m ahead, 1.2 m deep each way) and the plate
  sits in the lower part of the figure.
- The **Bat phantom** is a bar from the feedback result's Bat root along its axis (`rotation *
  up`) for `batLength`, projected to the ground: the real position, side and angle at contact or
  at the closest approach of a miss, with the ball dot at the result ball position.
- The **timing fan** is pivoted at the Bat root and centred on the perpendicular to
  `CenterDirection()`, from -40° to +40°: green within `yellowDegrees`, yellow to `redDegrees`,
  red beyond, drawn over the plate (translucent). One generated gradient image (the mockup's
  colours, continuous by angle; band edges read from the BattingFeedback prefab when the panel is
  built) shown through a Radial360 fill (`fanRed`; `fanYellow` and `fanGreen` unset); only pivot,
  rotation and mirror (batter side: the Bat root's side of the plate, so a late Bat wrapped past
  the catcher still gets a fan across the plate; on the centre line the Bat's direction) change per show. The fan is a ring: nothing is drawn over the
  grip (the inner 10 / 34 of the radius, the Bat sprite's grip).
- Label under the plate: **EARLY** (positive yaw), **LATE** (negative), **ON TIME** (`|yaw| <=
  yellowDegrees`) with degrees, in the band colour. A Bunt shows **BUNT**.

### R2 Pitch (right)

- **Zone** in catcher's view from the pitch's zone snapshot (width, bottom, top): outline and
  3 x 3 grid at 420 units / m (set by the builder; the zone fills most of the figure, and the ball
  and its label are kept within `pitchMin` / `pitchMax`, about 0.2 m around the zone). The ball circle (to scale) at the result crossing, `x = Dot(c -
  origin, right)`, `y = c.y - origin.y`, the frame of `StrikeZoneGeometry.ContainsBall`. A bounced
  pitch (`crossing.bounced`) shows its front crossing with a `BOUNCE` tag; no crossing hides the
  circle and its label.
- **Type and speed label** directly **below the ball** (type code over `km/h`), or directly above
  it when the label would not fit below inside the figure. The type is the `PitchTypeEstimator`
  code or `—`; the speed is `|releasedPitchVelocity| * 3.6`, whole km/h.
- **Bat strip** along the bottom of the figure (contact only): fixed horizontal Bat silhouette
  (knob left, tip right), sweet spot tick, contact dot at `x = PlaneX / batLength`, `y =
  snapshotNormalizedY` (upper / lower side of the barrel; its sign is confirmed against the
  `BallBehaviour.Result` tests, bottom contact = backspin, before drawing).

### R3–R6 Result band (bottom)

- First row: **CONTACT** and the rating, **EV** `|resultVelocity| * 3.6` km/h (one decimal), **LA**
  `atan2(vy, horizontal)` (whole degrees; the Batting Info page's formulas on the authoritative
  local result), and the **BARREL** badge when it applies.
- Rating from quality and side of the sweet spot (Inspector thresholds): `quality >= 0.90` SWEET
  SPOT, `>= 0.65` GOOD, else TIP (beyond the sweet spot) or HANDLE; `|normalizedY| >= 0.60` appends
  TOPPED or UNDER.
- Second row: QUALITY (`contactQuality`) and POWER (`finalBatPower`, a Bunt's cap included) bars
  with percentages.
- Miss: the band shows only **CONTACT MISSED** (MISSED in red), centred.

### Barrel rule

Statcast's barrel zone on exit velocity `v` (mph) and launch angle `a`, as a small table with
linear interpolation:

| v (mph) | km/h | angle range |
|---|---|---|
| 98 | 157.7 | 26–30° |
| 99 | 159.3 | 25–31° |
| 100 | 160.9 | 24–33° |
| 116 and above | 186.7 | 8–50° |

Below 98 mph never. Between 100 and 116 mph the bounds move linearly (lower 24 → 8, upper 33 →
50). The table is Inspector arrays on the panel (km/h, min, max) so it can be retuned to VVBC's
exit-speed scale. A Bunt is never a barrel.

## Pitch type estimation

The batter's client does not receive the pitch type (not synced for any pitcher), so it is
estimated from the release: `releasedPitchPosition`, `releasedPitchVelocity`, `releasedPitchSpin`,
`releasedPitchWakeMode / Coefficient / Direction`.

1. **Knuckle**: a Rotating wake is always KN.
2. **Pitch-local frame**: the inverse of `PitchSpin.ToWorld` with the release velocity as the
   flight direction gives the local spin axis and local wake `w = coefficient * direction`.
3. **Features**: Magnus vector `m = e * (sin t, cos t)` from the local axis (`e = sqrt(ax² + ay²)`,
   `t = atan2(ay, -ax)`, the inverse of the documented axis formula; a gyro pitch's direction
   counts for little), `w`, and rpm.
4. **Templates**: `PitchPropertiesCalculator.Calculate` for every type except KN, with the
   parameters that change the spin axis, rate or wake (2-Seam A, Sinker A and B, Cutter A, Slider
   B and C, Sweeper A, Curve A, Split A, Change B) at 7 even steps from 0 to 1 and the others at
   0.5 (141 builds), base spin 2200 rpm (the Spin perk standard), plus their `MirrorForLeftHand`
   images (282 templates). A parameter that changes only the speed adds nothing to compare. Built
   once at the first show (never on the swing frame), in flat arrays on the panel. The first
   grid, A, B, C ∈ {0, 0.5, 1} (67 builds), took a Curve at A = 0.75 for a Slider: 510 of 5849
   builds on a 1/16 grid were misread (Slider and Curve both ways); with 7 feature steps none,
   and 2 extreme Slider builds on a 1/48 grid.
5. **Hand**: `s = Dot(releasePosition - origin, right)`; the pitcher faces home, so a right-hander
   releases at `s < 0`. Beyond `handedThreshold` (0.10 m) only that hand's templates are used; a
   centred release (the machine) uses both.
6. **Distance** `d² = |Δm|² / 0.25² + |Δw|² / 0.020² + 0.25 * (ln(rpm / rpmT) / ln 2)²`; the
   nearest template's type wins; `d > unknownDistance` (2.0) shows `—`. Speed is not used (the base
   speed is unknown).

Accepted limits: a low-quality manual pitch blends toward the 4-Seam axis at 0.7x rpm and is
reported as what it flew like; neighbouring types can swap near their parameter boundaries; a
base spin far from 2200 rpm weakens only the rpm term.

Codes: 4SFB, 2SFB, SNK, CUT, SL, SWP, CB, SPL, CH, KN.

Measured (T# test runner, before the build optimizes): building the table about 146k steps
(about 2 ms), once; one show with the estimate about 40k steps (about 0.8 ms), in the delayed
show, once per swing.

## Settings (Main Menu)

`BattingPanelSettingsBehaviour` (`Runtime/Gameplay/Menu/`, Sync None) on
`VVBCMainMenu/Menu/Logic/VVBCBattingPanelSettings`, the store and the view like
`FieldingPlayerSettingsBehaviour`. It is shown on the **Player / Batting** page as a settings
row above the existing result list.

| Setting | Default | PlayerData key |
|---|---|---|
| RESULT PANEL (on / off) | on | `vvbc.view.battingPanel` (bool) |
| SHOW ON MISS (on / off) | on | `vvbc.view.battingPanelMiss` (bool) |

- Public fields `panelEnabled`, `showMiss` are what the panels read (field reads). Restored in
  `OnPlayerRestored` for the local player; defaults until then. Changes are written to PlayerData
  and told to the registered panels.
- **Connect Unified Menu In Open Scene** sets `settings` on every `BattingResultPanelBehaviour`
  in the scene (as it sets the feedback's `infoPage`). A panel with no settings uses the defaults.
  A local practice lane's panel is not in the scene: Connect sets the lane's `battingPanelSettings` and
  `battingInfoPage`, and the lane passes them on when it creates its parts.

## Cost

- No `Update`, no polling, no network. Idle except one result, one show and one hide per swing;
  other players never run it.
- The swing frame adds one cross-Behaviour call at the end of small methods and a field copy.
  Text, RectTransform and `SetActive` writes happen in the delayed show, in one small public
  method. The template table is built once.
- `inspect cost: true` before / after for `BattingFeedbackBehaviour` (externs first) and the new
  programs. No Bat Behaviour changes, so the Performance Budget is not affected.

## Prefab and scenes

- `Runtime/Prefabs/BattingResultPanel.prefab` nested as a child of `BattingFeedback.prefab`, with
  `feedback.resultPanel` set in the prefab. Scene instances (Ballpark, TestStadium, Sandbox) are
  checked for Udon variable-table overrides of BattingFeedback; where the scene overrides the
  whole table, `resultPanel` is set there too.
- The settings object and the Batting page row are added by the menu builder
  (`Editor/UnifiedMenuBuilder.cs`, vrcui toggles); re-run Connect after Build Menu Prefabs.
- Sprites are PNGs in `Runtime/Textures` (`Editor/BattingResultPanelImages.cs`):
  - the swing timing field is a top-down capture of Ballpark's home plate (VVBC/Batting/Capture
    Timing Field From Open Scene; only the `Ballpark` stadium renderers, 80 % brightness, rounded
    corners), framed like the figure: 200 / m, centred `timingViewAhead` (0.72 m) in front of the
    plate transform with the pitcher up, so the Bat and ball points land on the real plate and
    boxes. Re-capture it when the plate area of the stadium changes;
  - a drawn top-down Bat silhouette (knob left, stretched to the shown length) for the timing Bat
    and the Bat strip, and a white square for the bars (drawn by the panel builder);
  - the ball dots use the built-in circle. `org.vvbc.assets` unchanged. TextMeshPro with the
    existing font (English only).
- Local practice lanes ([LocalPracticeLane](local-practice-lane.md#batting-feedback)) carry a `BattingFeedback.prefab` in
  their parts prefab, so each player's copy of a lane has its own feedback and panel. The lane gives them the
  Batting Info page and the panel settings at Start; the content, size, placement rule and settings are those of
  the main field. In Ballpark's bullpens the panel stands about 0.5–1.2 m beside the lane's centre line and
  1.5–2.2 m in front of the plate, clear of the side walls and nets, the pitch settings panel and the switches.

## Tests

T# tests beside the implementation:

- `PitchTypeEstimator`: every type at A, B, C ∈ {0.25, 0.75} classifies as itself for both hands
  and a centred release; KN by wake; zero spin; non-finite input → unknown. (A manual-pitch ideal
  is the same build as the template and is not tested separately.)
- `BarrelRule`: table points, interpolation between them, below 98 mph, above 116 mph, bunt.
- Panel: contact → show → 5 s hide; miss shows timing, course and MISS only; taken pitch shows
  nothing; next pitch cancels a pending show and hides; a second result restarts the timer; stale
  delayed events ignored; settings off (and miss off) suppress and hide; timing label and band for
  early / late / on time / bunt; plate mapping of the crossing and Bat bar for both boxes;
  placement in front of the opposite box for each side, yaw and elevation toward the head,
  and the pitch label below / above the ball.
- Settings: PlayerData restore, defaults before restore, change → panels told.
- ClientSim: contact and miss from each box show the panel only on the batter, in front of the
  opposite box; hidden at the next pitch and after 5 s; another client sees nothing; works in match mode.
  Device check for readability, position and elevation.

## Open questions

None (settings: the two toggles are enough, 2026-12-12).

Mockups (2026-12-12): `mock2.html` in the session scratchpad (not part of the repository).
