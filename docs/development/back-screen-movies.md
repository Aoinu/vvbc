# Back screen movies

Status: **approved 2026-12-25 (sample videos), implemented 2026-12-25** (runtime, shaders, builder
`VVBC/Match/Build Back Screen Movies (Prefab And Open Scene)`). [Introductions](#introductions) added 2026-12-30
(#128). Device check pending.

Short movies on the two screens in centre field: solid colour surfaces and large letters in the
[teams' colours](team-colors.md), no team marks. They cover the boards behind them for a few seconds and leave them as they were.

## What is shown

| Movie | Screen | Length | Starts with | Texts |
|---|---|---|---|---|
| Hit | lower | 2.9 s | the hit count of the board rises while a fair ball's batter is known | batter, order and position |
| Strikeout | lower | 3.1 s | the ruling that ends the plate appearance as a strikeout | pitcher, speed of the pitch (by hand only) |
| Run | lower | 3.2 s | a team's runs rise, 0.5 s later | runs gained, both teams' score, old and new |
| Walk | lower | 3.1 s | the ruling that ends the plate appearance as a walk (a hit by pitch is not counted as one yet) | batter, order and position |
| Play ball | centre | 5.4 s | the umpire's PLAY BALL call (first live play of a match) | team names |
| Change of sides | centre | 4.4 s | the half inning moves on, 1.5 s later | inning, team at bat, its next three batters, score |
| Home run | centre | 7.4 s | `_OnHomeRun` of `MatchPresentationBehaviour` (automatic or the umpire's button) | batter, order and position, runs it brought |
| End of the game | centre | 8 s | the match ends, 1.5 s later | winner, score |
| Draw | centre | 6.5 s | the match ends in a tie, 1.5 s later | team names, score |
| Batter | lower | 4 s | a new batter is up, 1 s later | [introduction](#introductions) |
| Pitcher | lower | 4 s | a half inning begins or another pitcher takes the mound, 1 s later | [introduction](#introductions) |

- Practice shows only the home run, without the number of runs.
- A hit and the runs it brought are shown one after the other. A strikeout and a walk take the lower
  screen at once. A home run takes the place of its hit and its runs.
- The match state (score) and the rulings are two synced objects: on every client but the owner's they can arrive
  in either order. Runs therefore wait 0.5 s for the ruling of a home run that made them, and the home run movie
  counts its runs from the score at the last pitch and corrects its text when the score arrives after it.
- The home run is the batter's who hit it: the player logged with the award, or, for the umpire's button, the
  batter of the last fair ball. The next batter is already up once the fair ball is ruled.
- A pitch ends every movie: nothing moves in centre field while the ball is on its way to the batter.
- What the umpire corrects by hand (`CorrectionRevision`) is only remembered. A client that joins later
  shows nothing of the past.

### Introductions

The batter and the pitcher with their [picture](player-profile.md) and their numbers of the day. Design agreed on 2026-12-30.

| | Batter | Pitcher |
|---|---|---|
| Left end | the picture, 430 square, and a stripe in the team's colour; without a picture the team's colour with the order | the same, with a `P` |
| Upper line | position (`FIRST BASE`), before it a badge with the order when the picture has its place | `NOW PITCHING` |
| Lower line | a tile per plate appearance, hits on yellow, the last 7; `FIRST AT-BAT` | pitches, strikeouts, walks, hits, runs |
| Right end | `TODAY`: hits and at-bats, up to two of home runs, RBI, steals | top speed of the day |
| When there is any | [career statistics](player-profile.md#career-statistics), four values | the same |

- Only in a match, once per plate appearance and once per half inning or change of the pitcher. When both are due the
  pitcher comes first.
- They come after everything else, on both screens: a hit, its runs or the change of sides are shown before them. They
  wait until the play is over, and a pitch ends or drops them.
- A client that joins later, or that has no numbers of the present match, shows them without the numbers; the pitch
  count comes from the match state and is always there.
- A picture that arrives while the introduction runs waits for the next one; one that goes (removed or switched off)
  goes at once.

## Parts

| Part | Where | Role |
|---|---|---|
| `BackScreenMovieBehaviour` | `Runtime/Match/`, on `BackScreenMovies.prefab` | decides what plays when, writes the texts, switches one object per movie on and off. Local only, no sync. |
| `BackScreenMovieBallAdapterBehaviour` | `Runtime/` (root adapter), child `BallAdapter` | Match/ cannot see Ball/: forwards `_OnBallPitchReleased` of the main ball with the pitcher and the speed. |
| `BackScreenIntroBehaviour` | `Runtime/` (root), child `Introductions` | Match/ cannot see the pictures and the day's record: writes the texts, tiles and picture of an introduction when the movies ask for it (`BackScreenIntroSourceBehaviour`). |
| `UmpireCallBehaviour` (changed) | `Runtime/Match/` | already reads each applied ruling once: forwards it (`ForwardToMovies`) and the PLAY BALL call (`ForwardPlayBall`). Optional reference `movies`. |
| `MatchPresentationBehaviour` | unchanged | the movies are one more entry of `homeRunReceivers`. |
| `VVBC/Back Screen Movie Flat`, `VVBC/Back Screen Movie Text`, `VVBC/Back Screen Movie Picture` | `Runtime/Shaders/` | move, grow and cut every shape and letter. |
| `BackScreenMovieBuilder` | `Editor/` | the drawings: makes meshes, texts, motion table, materials and prefab, and connects the prefab in the open scene. |

## How a movie runs

Nothing runs per frame in Udon. A movie is one flat mesh and its texts (TextMeshPro). When it starts, the
Behaviour writes the texts, stores the start time in the global shader vector `_UdonBackScreenMovieStart`
(x: lower screen, y: centre screen, in `Time.timeSinceLevelLoad` = `_Time.y`; z, w: whose movie it is) and switches the movie's object
on; one delayed event switches it off. The vertex shader looks up the element's row in the **motion table**
(`BackScreenMovieMotion.asset`, 12 columns, one row per element or wipe): when it arrives and from where,
moves, grows, is shown, and inside which wipes. The row of a flat shape is in `TEXCOORD0.x`; the row of a text is the
alpha byte of its colour, so rows 1-255 are texts and shapes start at row 256. Column 10, w gives an element a
[team's colour](team-colors.md#what-changes-colour) in place of its own.

The [LED bands](team-colors.md#led-bands) take their event from the movie that starts (`TakeBands`), in a second global
vector.

The only repeated events are the runs that count up at the end of a game (eight a second for one second) and, while an
introduction waits for a ball that is still loose, a look every 0.5 s.

The flat pass also writes depth, so the boards' own texts behind a movie are covered (movies are drawn at queue
2460, sorting order 1-3). A movie object that is off costs nothing.

## Changing a movie

Edit the drawing in `BackScreenMovieBuilder` (coordinates of the sample videos: x right, y down from the upper left
corner; lower screen 1724 x 430, centre screen 2262 x 473) and run the menu again. It writes over the same assets and
connects the prefab in the open scene. `VVBC/Match/Render Back Screen Movie Stills` writes the moments of the sample
videos to `Temp/BackScreenMovies`, one folder per pair of team colours. The screens' places are `ScreenPlaces` and `ScreenScales` in the same file.

Fonts: Archivo SemiExpanded Black (OFL, capitals kerned; `Runtime/Fonts/Archivo`) for the large words and
team names, Barlow Semi Condensed Bold for player names and numbers. Letters neither has (Japanese names) come from the
client's fallback fonts.

## Verification

- Unit tests: `BackScreenMovieBehaviour.Tests.cs` (what asks for which movie, order, texts, introductions).
- Simulation: `BallparkTests.Movies.cs` checks the movies of every client in the official match and in the
  practice cases ([simulation](clientsim-simulation.md)).
- Cost on a PC client in VR, three hours with matches (2026-12-25): the two programs together took 0.03 % of all
  Udon time, the longest call 1.3 ms, and no strikeout (13) had a frame over 30 ms when its movie started.
- Device check: the pictures from the batter's box and the stands, Japanese names, Quest, the frame in which
  a movie starts for the first time.
