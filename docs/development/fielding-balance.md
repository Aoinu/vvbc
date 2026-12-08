# Fielding balance report

VVBC aims at a balance where batted balls start turning from outs into hits at an exit speed of
about 140 km/h. The fielding coverage report measures, for a grid of batted balls on the
Ballpark, which ones the eight fielders at standard positions turn into outs with the current
[Locomotion](locomotion.md) fielder profile. It is a tool for tuning the fielder profile
(`fielderMaximumSpeed`, `fielderAcceleration`, `fielderInitialSpeed`): **results are for human
review; nothing passes or fails yet.** How to read "the speed at which hits start" is still
open; the report shows several candidate metrics side by side.

Run it from **Tools > VVBC > Fielding > Run Coverage Report** (output under
`Library/VVBC/FieldingCoverage/<yyyyMMdd-HHmmss>/`). In this repository, write it to the untracked
toolchain state instead, from isuzu-unity-cli (`FieldingCoverage` is internal to `VVBC.Editor`, so
the snippet uses reflection; any other `Settings` field can be set the same way):

```
isuzu-unity-cli call execute_code --code "var t = System.Type.GetType(\"VVBC.Editor.FieldingCoverage, VVBC.Editor\"); var f = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static; var st = t.GetNestedType(\"Settings\", System.Reflection.BindingFlags.NonPublic); var s = System.Activator.CreateInstance(st); st.GetField(\"outputRoot\").SetValue(s, \"Tools/VVBC.Toolchain/.state/fielding-coverage\"); return t.GetMethod(\"Start\", f).Invoke(null, new object[] { s });"
isuzu-unity-cli call execute_code --code "return System.Type.GetType(\"VVBC.Editor.FieldingCoverage, VVBC.Editor\").GetProperty(\"Status\", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static).GetValue(null);"
```

The run is an Editor background job (about a quarter second of work per Editor update, so it
advances while the Editor updates) that logs `[VVBC Fielding Coverage]` progress every 5% and
ends with `done: <folder>`. The open scenes are not changed: the Ballpark's colliders are copied
into an isolated PhysX preview scene, and the Ballpark is opened additively and closed without
saving when it is not loaded.

| File | Content |
|---|---|
| `shots.csv` | One row per shot: speed, launch angle, spray, spin, type, outcome, reason, deciding fielder, fielding point, first ground contact, time breakdown (reaction, run, ball, slack, transfer, throw, out, runner), infield margin, the best fielder's air-catch deficit |
| `summary.csv`, `summary.md` | Hit rate per speed, overall and by type; reasons; outs per fielder; reference metrics; fielders; run conditions |
| `report.html` | Self-contained page: metric tiles, hit rate lines, stacked reasons, per-cell transition heatmap and histogram, outcome maps per speed, field scatter with the positions, tables, run conditions |

## Shots

- Exit speed 120–160 km/h in 5 km/h steps; launch angle −10° to 60° in 2° steps; spray −44° to
  44° in 2° steps (+ = right field, first base side). Every shot has the same weight
  (9 × 36 × 45 = 14,580). Fouls are not part of the grid, and the catcher is left out.
- Types by Statcast launch angle: grounder < 10°, liner 10–25°, fly 25–50°, popup ≥ 50°.
- Spin follows the batting model of a level swing (`BallResultMath`, attack angle 0):
  `L = 12 − 38 yn`, so `yn = (12 − L) / 38`; `maxSpinRpm × spinCurve(|yn|)` about the bat's long
  axis (field right): topspin below 12°, backspin above. Values are read from the Ballpark's
  `BatContactBehaviour` (3000 rpm there).
- The ball leaves 0.9 m above home plate and is flown in PhysX with `BallBehaviour`'s
  aerodynamics, batted spin decay, bounce spin retention and rolling drag, on copies of every
  enabled, non-trigger, static collider of the Ballpark within 250 m that the ball's layer
  collides with. Home run zones are the `DeadBallZoneBehaviour` boxes of type Home Run Boundary.

## Fielders

- Reaction: 50 ms sync delay + 150 ms judgement + one 60 fps frame = 216.7 ms. The sync delay
  only delays the start; the ball is not shifted (the client catches it up).
- Then a straight run from rest with the fielder profile (`RunningMath`, the closed form of
  Locomotion's run: initial speed at once, `a(v) = a0 (1 − v / Vmax)`), toward the point where the
  ball is at each 20 ms sample.
- Catch range around the body: radius 1 m up to 1.5 m above the ground, then a hemisphere centred
  at 1.5 m up to 2.5 m; nothing above. The reach is taken off the run. The same range is used for
  balls in the air and on the ground.
- In the air, the first fielder to reach the ball catches it (out). A ball entering a home run
  zone before touching anything is a home run.
- After the first contact (ground, mound, fence), the first fielder to reach it fields it. An
  outfielder (LF, CF, RF) means a hit; an infielder (P, 1B, 2B, SS, 3B) transfers for 0.8 s and
  throws at 120 km/h with the production solver (`FieldingMath.SolveLaunchElevation`, 1500 rpm
  backspin, 30° limit) from 1.5 m to 1 m above first base. The first baseman runs to the bag
  himself (no transfer, no pitcher cover).
- The batter-runner: 0.3 s reaction, then 27.43 m with the runner profile, no sync delay. The
  throw must arrive strictly earlier (a tie is safe). No errors.
- Reasons: **caught**, **ground out**, **infield hit**, **over head** (the first contact is farther
  from home than the fielder who reached it, or than the fielder nearest to it when nobody did),
  **through gap** (any other hit an outfielder or nobody reached), **home run**.

## Positions

Standard alignment (no shift), depth from home plate and the Statcast angle (0° centre field,
+45° first base line, −45° third base line). The values are rounded recent MLB averages of the
standard (non-shift) alignment as reported from Statcast positioning; Baseball Savant does not
publish one league table, so they must be confirmed before results are used for tuning. NPB has
no public tracking data of this kind; the NPB column is a rough comparison only.

| Position | MLB depth | MLB angle | Metres | NPB (rough) |
|---|---:|---:|---:|---|
| P (after the delivery) | 55 ft | 0° | 16.8 m | same |
| 1B | 110 ft | +33° | 33.5 m | slightly shallower |
| 2B | 150 ft | +14° | 45.7 m | slightly shallower |
| SS | 148 ft | −15° | 45.1 m | slightly shallower |
| 3B | 115 ft | −31° | 35.1 m | similar |
| LF | 295 ft | −27° | 89.9 m | about 80–85 m (smaller parks) |
| CF | 320 ft | 0° | 97.5 m | about 85–90 m |
| RF | 295 ft | +27° | 89.9 m | about 80–85 m |

The table is `FieldingCoverage.Positions` in `Packages/org.vvbc.core/Editor/FieldingCoverage`.

## Reference metrics

None of these is a criterion yet; they are shown so a criterion can be chosen.

- Hit rate per speed (overall and by type) and the speeds at which it first exceeds 10, 20 and
  30% (linear between grid speeds).
- `v_mid`: the speed at which the hit rate reaches the midpoint of its values at 120 and
  160 km/h.
- Per cell (launch angle × spray): the transition speed, the lowest speed at which the cell is a
  hit; its median over all cells, the histogram, and the number of cells that turn back into an
  out at a higher speed (a faster ball can reach a fielder sooner or carry to one).

## Limits

- One straight run from rest per fielder: no route correction, no anticipation, no dive, no
  wall play, no relay. The ball's path is known exactly after the reaction time.
- Ball contacts are detected from the velocity change (as `KnockPresetVerifier` does), so a
  graze along a surface may be missed.
- Outfield bounces are always hits, also when an outfielder could throw the runner out.
