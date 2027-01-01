# Team colors

Status: **all four stages implemented 2026-12-28** ([issue #119](https://github.com/Aoinu/vvbc/issues/119)): the patterns,
their sync, the umpire's controls, the back screen movies, the boards, the LED bands, the crowd and the
broadcast graphics. Device check pending.

The umpire gives each team one of 18 colour patterns. Only the colour's name is shown in the world.

## Patterns

| No. | Name | Main | Accent | Group |
|---|---|---|---|---|
| 0 | ORANGE | `#f97709` | `#ffd21f` | – |
| 1 | YELLOW | `#fce300` | `#fce300` | – |
| 2 | RED | `#e70012` | `#ffffff` | – |
| 3 | CRIMSON | `#7d001a` | `#f8b500` | – |
| 4 | PINK | `#c7004e` | `#ffc2d8` | – |
| 5 | PURPLE | `#5f259f` | `#c4ced4` | – |
| 6 | BLUE | `#003377` | `#8db8ff` | blue |
| 7 | NAVY GOLD | `#004583` | `#ecb819` | blue |
| 8 | NAVY RED | `#01214b` | `#ff6f62` | blue |
| 9 | OCEAN | `#016299` | `#7fd0ff` | blue |
| 10 | SKY | `#6cace4` | `#f5d130` | – |
| 11 | TEAL | `#008489` | `#30ced8` | – |
| 12 | GREEN | `#00a051` | `#fff100` | – |
| 13 | FOREST | `#003831` | `#efb21e` | dark |
| 14 | GOLD | `#a27b0a` | `#e6c35a` | – |
| 15 | BROWN | `#473729` | `#ffc425` | dark |
| 16 | BLACK | `#1b1b1d` | `#ff4a45` | dark |
| 17 | WHITE | `#e5e1e6` | `#ffffff` | – |

- A new instance starts with Home ORANGE and Away BLUE.
- Two teams never wear the same pattern, nor two of the same group: from far away those cannot be told apart
  (`TeamColorRules.CanMeet`).
- The number is what is synced. Add a pattern at the end; never renumber.

From these colours (some patterns also name their dark end) 16 **roles** are worked out, so that whatever stands on
a surface can be read on it (contrast 3 or more, tested for every pattern):

| Role | Use |
|---|---|
| Surface, Stripe, OnSurface | large areas, their stripes, the letters on them (home run, run) |
| Panel | dark area behind white letters (play ball, final, draw, the stadium's name) |
| Side, OnSide | smaller area beside dark ones, letters on it (change of sides, current inning) |
| Accent | words, numbers and marks on dark; the lit batter row, under dark letters |
| Row, RowQuiet | the pitcher's row, lit and not lit |
| BandDark, BandPeak, BandWord | LED bands: the ends of the glow and the words on it |
| Cloth, OnCloth | the crowd's clothes in the main colour, letters and lines on them |
| DarkCloth, OnDarkCloth | the crowd's dark clothes, letters and lines on them |

The roles are worked out once, outside the world: `node Tools/VVBC.TeamColors/team_colors.js` writes the table in
`StadiumColorsBehaviour.cs`; with `--check` it only compares and lists the lowest contrasts.

## Parts

| Part | Where | Role |
|---|---|---|
| `TeamColorRules` | `Runtime/Match/` | names, groups, roles; which two patterns can meet |
| `MatchTeamMetadataBehaviour` | MatchManager | syncs both patterns beside the team names |
| `StadiumColorsBehaviour` | `MatchManager/TeamColors`, no sync | the colour table; on a change it writes the shaders' global table once and tells the boards |
| `TeamColorPanelBehaviour` | menu, `Logic/TeamColorPanel`, no sync | the two colours and the list on the Umpire page, the colour rows on Match settings, the mark beside each team on the Roster page and the dugout panels |
| `TeamColorBuilder` | `Editor/` | `VVBC/Match/Set Up Team Colors (MatchManager And Open Scene)` |

## Sync

- `SubmitColors(away, home)` sends both patterns in one request (`RequestColors`), so a swap never passes through two
  equal teams. The Owner checks it as it checks a name: the caller is the umpire, the umpire's generation, the
  revision the request was made from, and `CanMeet`.
- The patterns share the names' revision, recovery (`ProvideState`) and late join. A recovered pair that cannot meet
  is replaced by the first colours.
- A match reset keeps them, as it keeps the names.
- Two integers more in an object that is only sent when a name or a colour changes. Nothing is polled.

## What changes colour

`_UdonTeamColors` is a global array of 32 vectors (team * 16 + role, colours as they are seen, w = 1). While it was never
written (w = 0), as in the Editor, the movies keep the colours of their drawing.

| Where | Colour |
|---|---|
| Play ball | left half Away's panel, right half Home's; the ball and its letters are always ivory and dark |
| Change of sides | block and arrows: the team that bats next; its name in its accent |
| Home run, run | the team that scored; practice: Home |
| End of the game | the winner's and the loser's panel, the winner's runs in its accent |
| Draw | both panels |
| Hit, strikeout, walk, B-S-O lamps | unchanged: their colours are the play's |
| Inning boards | runs and the team at bat in each team's accent, the current inning in Home's side colour |
| Line-ups | the lit batter in the team's accent, the pitcher's row in its row colours |
| The stadium's name (both screens) | on Home's panel |
| LED bands | see [LED bands](#led-bands) |
| Crowd | see [The crowd](#the-crowd) |
| Broadcast | name plates, chips, tabs, home run band, score and final boards, the lit batter's box, the wipe: `Row`, behind white letters ([broadcast-camera.md](broadcast-camera.md#drawing)) |

The picture behind the centre boards (`TX_Scoreboard`) still has its green strip; a surface in the canvas
(`BackScreenCanvas/Surfaces/Name`) stands over it, with the name texture of the screen behind home plate.

A shape or text of a movie takes a team's colour through its row of the motion table (column 10, w):
`Element.Team(side, role)` in `BackScreenMovieBuilder`. The movie's own team is in
`_UdonBackScreenMovieStart` (z lower, w centre screen). A change of colours while a movie runs shows at once.

## LED bands

`VVBC/Stadium/Led Band` (`org.vvbc.assets`) draws the band under the upper stands (`MT_LedRibbon`), the outfield fence
(`MT_LedFence`) and the board behind home plate (`MT_LedBackstop`). The world gives it only two globals: the colours, and
`_UdonStadiumEvent` (x event, y its start in level time, z the team), which `BackScreenMovieBehaviour` writes together with
the movie on the centre screen. The motion is worked out in the shader; nothing runs in Udon between events.

| Event (`BackScreenMovieBehaviour.Band*`) | On the bands |
|---|---|
| None | stands: the words in Home's glow; fence: nine sponsors in turn, one over the whole band for eight seconds; behind home plate: three sponsors, still |
| Play ball | `PLAY BALL!!` dark on ivory with the ball, the same for every pair of colours |
| Home run, run | the scoring team's colours and the word |
| Strikeout | the play's own red, for every pair of colours; stands only |
| Change of sides | the team that bats next |
| Final | the winner's colours |
| Draw | Home's colours |

- The bands follow the movie that starts. While one plays on the centre screen, a run or a strikeout on the lower
  screen leaves them alone, also after the centre's has ended. Hits and walks never change them.
- Behind home plate the picture stands still, and only what stops the game is shown (home run, final, draw): the
  pitcher and the center camera look at that board.
- `_UdonStadiumEvent.w` above 0 holds the event still at w - 1 seconds, for the Editor's stills.
- The fence's sponsors are the rows of `TX_LedFence` (`_Rows`, `_Hold`). The turn follows the time since the world was loaded, so two
  players can see different ones; both sides always show the same. Every row is 16:1 like the band; the texture is a square
  power of two, so the rows look stretched in the file and right on the band.
- Words and marks are masks (`TX_LedWords`, `TX_LedRibbon`), so another colour needs no other texture.

## The crowd

Every spectator who supports a team wears its colours: `Cloth` and `OnCloth` for shirts, caps, towels and megaphones,
`DarkCloth` and `OnDarkCloth` for the dark uniform. `StadiumTeamColors.cginc` (`org.vvbc.assets`) reads the same global
array as the movies. The moving, the still and the light crowd follow alike: the pictures of the distant rows
and of the light tier have a mask (`TX_CrowdFarMask`, `TX_Low_Crowd*Wear`) that says where the clothes are.

- Shirts say "Baseball" and caps carry a white ball, so nothing on them names a team.
- Sixteen spectators of their own design take about three of four seats in the first two rows near the field, where
  players come close and the broadcast looks longest. The same one is at least 1.7 m away. The light tier has one
  picture for all rows, so they appear all over its stands.
- While the table was never written, the clothes keep the material's orange and blue.

## The umpire's controls

Umpire page, under the scoreboard: AWAY and HOME show the teams' colours and open the list of patterns over the orders
(press again or CLOSE to close it); patterns that cannot meet the other team are dim and cannot be pressed. SWAP COLORS
exchanges the two. Everybody sees the two colours; only the umpire can press them. The list closes when the umpire
changes.

## Verification

- Unit tests: `StadiumColorsBehaviour.Tests.cs` (table, contrast), `MatchTeamMetadataBehaviour.Tests.cs` (checks, swap,
  late joiner, recovery), `TeamColorPanelBehaviour.Tests.cs`, `BackScreenMovieBehaviour.Tests.cs` (whose movie).
- Stills: `VVBC/Match/Render Back Screen Movie Stills` makes one folder per pair of patterns.
- Simulation: `BallparkTests.TeamColors.cs` (`VVBC/Simulation/Run Team Color Tests`): the umpire's choice, a swap,
  another player's request and a late joiner, on the boards of every client.
- Device check: the colours from the batter's box and the stands, the swatches with a VR pointer, two clients, Quest.
