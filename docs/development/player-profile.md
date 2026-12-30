# Player profile

Status: **designed in #128 (menu page: #114), design reviewed 2026-12-30, implemented 2026-12-30**. Checks in ClientSim
and on devices pending, see [verification](#verification).

A player gives themselves a profile picture. The stadium screen introduces the batter and the pitcher with it and with
their numbers of the day; the broadcast shows it on its cards and lists. The place for career statistics is there, the
statistics are not (#94).

## Rules

- **One picture per player**, an image address typed into Prepare / Profile. The address is the player's own: only they
  publish, change or remove it, at any time, also during a match. It is kept for their next visit.
- **Checked in private first.** The picture found at an address is shown to the player alone; the others learn the
  address with **Use this picture**. Until then the published one stays.
- **Pictures are square (1:1).** One that is not is drawn squeezed into the square: nothing is cut off or filled up.
- **Whether pictures are shown is each viewer's own setting** ([on and off](#on-and-off)).
- Without a picture (none published, not loaded yet, failed, or switched off) every display has a form of its own. A
  picture that arrives later comes in with the next display.

## Parts

| Part | Where | Role |
|---|---|---|
| `PlayerPictureBehaviour` | `VVBCPlayerPictureTemplate.prefab`, a PlayerObject with persistence | the published address (`pictureUrl`), Manual sync, written by its player only |
| `PlayerPicturesBehaviour` | `Logic/VVBCPlayerPictures`, local | downloads, keeps and hands out the pictures; the private check; the setting |
| `ImageQueueBehaviour` | `Logic/VVBCImageQueue`, local | one download at a time for the whole world |
| `ProfilePageBehaviour` | menu page Prepare / Profile | draws the page, no state of its own |
| `TodayRecordBehaviour` | `MatchManager/TodayRecord`, Manual sync | [today's record](#todays-record) |
| `BackScreenIntroBehaviour` | `BackScreenMovies.prefab`, local | fills the [introductions](back-screen-movies.md#introductions) |
| `CareerStatsSourceBehaviour` | none yet | [career statistics](#career-statistics) |

## Loading

VRChat downloads one image per five seconds for the whole scene and takes requests that are made together in any
order. So whoever wants an image asks `ImageQueueBehaviour` and downloads only when told. The lowest rank goes first,
within a rank who asked first:

| Rank | What |
|---|---|
| 0 | the private check, and the player's own picture while their Profile page is open |
| 1 | the pitcher, the batter and the next three batters |
| 2 | the other registered players |
| 3 | the teams' logos |
| 4 | custom glove skins |

- Only registered players' pictures are loaded, except the player's own for the page. The order is looked at again when
  the match or the roster changes and pictures still wait; nothing polls.
- Each picture is copied to 512 x 512 with mipmaps (about 1.3 MB) and the download is let go. 24 are kept
  (`maxPictures`); the one not used for the longest goes first and is loaded again when it is needed.
- A download that failed is tried again once after 60 s. An address that is refused or is no picture is not.
- A turn ends after 60 s without a word, or when its user is gone, so that the others go on.
- `https` only. Hosts outside VRChat's list are accepted with a hint: they load only for players who allow untrusted
  URLs. The list is `ListedHosts` in `PlayerPicturesBehaviour` (read 2026-12-30).

## On and off

Settings / Display, **Players' pictures** (decided with the user 2026-12-30; #128 had proposed a switch of the umpire
for everyone). It counts for the own screen only, anyone can set it, nothing is synced, and it is kept in PlayerData
(`vvbc.pictures.hide`). It starts on.

- Off: no picture on this client, stadium screen and broadcast included, and none is downloaded except a private check
  on the Profile page. What is loaded stays in memory, so that switching on shows it at once.
- The broadcast follows the setting of the client that films.
- Nobody can take a picture away from everyone. A viewer who does not want to see one switches them off; the player
  removes their own.

## Today's record

What every player did in the present match, for everyone and for those who join in the middle of it. It follows the
match and never writes to it; losing it changes no ruling.

- **Kept**: every plate appearance (batter, pitcher, result, runs driven in), and per player steals, runs allowed and the
  fastest pitch. The pitch count is the match state's.
- **Who records**: the Owner of `MatchManager/TodayRecord`, and the client whose broadcast runs, which must not wait for a
  send. The others take the tables that came last. A new Owner goes on from them.
- **Sent** once per plate appearance, when its play is over and at least 3 s after the play began, and once empty when a match
  begins. A clogged network puts it off by 1 s at a time. Only the parts in use are sent: 3 bytes per plate appearance
  and 11 per player, plus the arrays' own overhead. That is about 0.6 KB late in a nine-inning game (calculated, not measured).
- **Corrections**: plate appearances are kept by their id. The result of the last one follows the umpire's corrections
  until the next pitch; one taken back loses its result.
- **Runs allowed** belong to the pitcher who was in when the run came in. RBI are the runs of the batter's play. Errors are not
  known to the match state.
- **People** are kept by player id, and by a hash of the display name for one who leaves and comes back.
- `complete` is false when nobody has followed the match from its first plate appearance. The numbers are then left out, not
  shown wrong.
- At most 400 plate appearances and 80 people.

`FillBatter` and `FillPitcher` write a player's day into fields; the stadium screen and the broadcast read the same ones.

## Career statistics

`CareerStatsSourceBehaviour.Fill(playerId, pitching)` gives up to four values, each with a caption (`AVG`, `.312`). Whoever
keeps the statistics implements it and sets it as `career` of `BackScreenIntroBehaviour` and `BroadcastStatsAdapterBehaviour`.
Without one, or when it has no value for a player, no display leaves a gap.

| Display | Values shown |
|---|---|
| Introductions on the stadium screen | 4 |
| Broadcast: batter's and pitcher's card | 4 |
| Broadcast: due up | the first 2 |
| Broadcast: line-ups | the first, without its caption |

## Verification

- Unit tests: `ImageQueueBehaviour`, `PlayerPicturesBehaviour`, `TodayRecordBehaviour`, `BroadcastStatsAdapterBehaviour`,
  `BackScreenMovieBehaviour`.
- Device check, all open:
  1. A published address comes back after leaving and joining again (persistence of a synced `VRCUrl` on a PlayerObject).
  2. Pictures, logos and glove skins load in the order above, on PC and Quest.
  3. A host outside VRChat's list with and without "Allow Untrusted URLs".
  4. A player who joins in the middle of a match sees the numbers of the day.
  5. The introductions and cards with a Japanese name, with and without a picture.
