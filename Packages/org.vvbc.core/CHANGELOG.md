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
- Broadcast camera with score display and pitch panel; back screen displays and movies.
- Crowd audio, umpire calls and dugout voice.

### Known issues

- A player's pitch results can stop arriving at the umpire; the pitches are then ruled as not swung at.
- A full swing is sometimes ruled as no swing (#67).
- Dropped third strikes are not confirmed as fixed: a caught third strike while the host pitches (#68), and a
  late foul beside home plate ruled as a foul tip and a dropped third strike (#69).
- Nothing announces a dropped third strike, so umpires overruled some correct rulings by hand.
- Without a play, runs and bases are confirmed about 5.5 seconds after the touch.
- Broadcast close-ups cut off the head of tall avatars, and the follow shot can start before the swing is seen.
- The AI catcher sometimes ignores a runner going to second (#92).
- Players other than the one who starts the automatic knock may not see the knocker or hear the hit.
- Late in a match the sent data can exceed the provisional ten-second limit (#43).
- Quest is not verified.

## [0.0.1]

- Initial package setup.
