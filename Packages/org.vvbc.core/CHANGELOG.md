# Changelog

## [0.1.0]

First release, for the Ballpark world. The package itself is not distributed yet.

### Added

- Batting, manual pitching, pitch repertoire, pitching machine, throwing and glove catching.
- Official match with roster, batting order, automatic umpire, hit count and manual corrections.
- Practice mode with automatic knock, local practice lanes and the batting result panel.
- AI fielders, including the catcher.
- Perk builds for batting, pitching, fielding and running.
- Main menu with configuration, stadium and crowd settings and the Debug / FPS page.
- Play record: after an umpire's correction, or by hand on the Debug / Record page, the swing and play data of the
  last pitch is sent to the umpire's log (#101).
- Broadcast camera with score display and pitch panel; back screen displays and movies.
- Crowd audio, umpire calls and dugout voice.

### Known issues

- A full swing is sometimes ruled as no swing (#67).
- Dropped third strikes are not confirmed as fixed on devices (#102): a caught third strike while the host
  pitches (#68), and a late foul beside home plate ruled as a foul tip and a dropped third strike (#69).
- Nothing announces a dropped third strike, so umpires overruled some correct rulings by hand.
- Without a play, runs and bases are confirmed about 5.5 seconds after the touch.
- The broadcast follow shot can start before the swing is seen.
- Players other than the one who starts the automatic knock may not see the knocker or hear the hit (#100).
- Quest is not verified.

## [0.0.1]

- Initial package setup.
