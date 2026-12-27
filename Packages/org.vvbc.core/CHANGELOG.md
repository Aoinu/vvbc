# Changelog

## [Unreleased]

### Added

- Broadcast: steals, pickoffs and runs at home plate have their own shots.
- Broadcast: cards for the batter (today's results), the out, the home run and the pitcher; boards for the home run,
  the score, the break (line score, due up), the line-ups and the final score; steal tag and stadium wipe.

### Changed

- Broadcast: the backstop net is not in the feed, and the swing stays in the picture for 0.8 seconds after contact.

## [0.1.0]

First release, for the Ballpark world. The package itself is not distributed yet.

### Added

- Batting, manual pitching, pitch repertoire, pitching machine, throwing and glove catching.
- Official match with roster, batting order, automatic umpire, hit count and manual corrections.
- Practice mode with automatic knock, local practice lanes and the batting result panel.
- AI fielders, including the catcher.
- Perk builds for batting, pitching, fielding and running.
- Main menu with configuration, stadium and crowd settings and the Debug / FPS page.
- Broadcast camera with score display and pitch panel; back screen displays and movies.
- Crowd audio, umpire calls and dugout voice.

### Known issues

- A batter's pitch results can stop arriving at the umpire; the pitches are then ruled as not swung at (#98).
- A full swing is sometimes ruled as no swing (#67).
- Dropped third strikes are not confirmed as fixed: a caught third strike while the host pitches (#68), and a
  late foul beside home plate ruled as a foul tip and a dropped third strike (#69).
- Nothing announces a dropped third strike, so umpires overruled some correct rulings by hand.
- Without a play, runs and bases are confirmed about 5.5 seconds after the touch.
- Broadcast close-ups cut off the head of tall avatars (#99).
- Players other than the one who starts the automatic knock may not see the knocker or hear the hit (#100).
- Quest is not verified.

## [0.0.1]

- Initial package setup.
