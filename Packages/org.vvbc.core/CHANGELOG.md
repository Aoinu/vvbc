# Changelog

## [Unreleased]

### Added

- Batting practice: the pitcher of the main field has ten pitching forms, five right-handed overhand, four left-handed
  overhand and a right-handed underhand one, chosen for everyone in the details of the pitch settings. Each releases the
  ball from its own hand and height, the breaking balls of the left-handers move the other way, and after the
  follow-through the pitcher regains balance and stands until shortly before the next pitch.

## [0.2.0]

The clubhouse and the tutorial, a new main menu in three languages, team colours, player pictures and the batted ball
that is the same for everyone.

### Added

- Clubhouse: players start in a locker room under the stadium, facing the door to the field. The main menu and the
  pens with their white board are there; on the field the menu is summoned (the right stick up and down, or Tab).
- Clubhouse: until a player has been through the tutorial (or presses SKIP), a board at the way to the field and
  arrows on the floor show the way to it. The choice is kept for the next visits.
- Tutorial: a room of its own, behind the clubhouse's TUTORIAL door, teaches fielding, batting, pitching and perks
  step by step in Japanese, English and Korean. What is set there stays set on the field, and nothing of it is seen by
  others. A door beside the last lesson leads to the field (#144).
- Main menu in Japanese, English and Korean. It starts in VRChat's own language and the flags in the header change it;
  the dugout panels and the bullpens follow (#114).
- Main menu: a Home page that shows what can be done now, in practice, before joining a match and after (#114).
- Main menu: Batting, Pitching and Fielding practice each start with one press, on the main field or in a bullpen; the
  glove is put on when it is needed. The player stays where they are (#114, #145).
- Main menu: a Licences page (#114).
- Player pictures: Prepare / Profile sets a picture by its address, tries it for yourself first, and keeps it for the
  next visit. The back screen introduces who is up and who pitches, and the broadcast cards, the due-up and the
  line-ups show the pictures; Settings / Display hides everyone's for your own view (#128, #114).
- Today's record of every player reaches everyone, late joiners and a broadcast started during the game too (#128).
- Images load one after another, those needed next first: pictures, team logos, glove skins (#128).
- Pitch types: a slot of its own for each type; the slots that need the Pitch slots perk can be filled in advance
  (#114).
- Pitch & throw: where a pitch counts from. With the plate, for players with foot tracking, a release is a pitch only
  with the pivot foot (right for a right-hander, left for a left-hander) on the pitcher's plate; off it the ball is
  thrown normally, to home and the catcher too. The mound (default) is as before (#127).
- Batting practice: courses outside the strike zone (#114).
- Bullpen practice lanes show the batting result panel, the bat trail and the contact point, and their results appear
  on the Batting result page. The panel's settings cover the lanes too (#112).
- Match settings: the umpire can give each team its name, its logo's address and its colour (#114).
- Umpire: End game ends the match with the present score, with the same crowd, organ and back screen as any other end
  (#145).
- Roster and dugout panels: a bar and locks show that nothing can be registered or changed during PLAY (#114).
- Dugout panels: the rear wall of each dugout shows its team's positions and batting order; a player in that dugout
  can register, change the order and move to a position without opening the menu.
- Team colours: the umpire gives each team one of 18 colours; the back screen movies, the scoreboards, the line-ups,
  the LED bands, the spectators' clothes and the broadcast graphics follow (#119).
- LED bands show play ball, runs, home runs, strikeouts, the change of sides and the end of the game together with the
  centre screen (#119).
- AI fielders wear the uniform of the TITANS, with the number of their position. Its colours do not follow the team
  colours.
- Crowd: a walk is cheered, with one of TIME's organ pieces until the next pitch; a walk that wins the game leaves the
  organ to the game's end (#154).
- Broadcast: hits and throws are easier to follow. Where the ball would be a few pixels, the picture (and only the
  picture) shows it larger, white and with a black outline (#155).

### Changed

- Main menu: ordered by purpose, Home / Match / Prepare / Practice / Umpire / Settings, with one look for every page.
  The header holds the glove, PLAY / TIME, the languages and Close on every page. Whether the match is in PLAY or TIME
  is shown apart from the umpire's two buttons (#114).
- Main menu: it opens on Home, or on the Umpire page for the umpire of a match; the Reset Position button is gone, and
  the perk Build tab is part of the Perks page (#114).
- Batting machine: a pitch is changed by pressing it and needs no save; its new spin rate is 2000 rpm (#114).
- The batting result panel shows misses too, unless the player turns it off (#114).
- Perks have new names, the same in every place, and their stages read ▼, I, II, III; bans and grants read BAN and
  FREE (#114).
- Dugout voice: the corridor behind a dugout belongs to the dugout, so players there are no longer heard on the field.
- Ballpark: new signs on the outfield and foul fences, the outfield wall, the dugout roofs and under the balcony,
  larger ones outside the foul poles, and two signs of community groups in right field; the distances and the foul
  lines on the fence have the colour of the signs' letters.
- Ballpark: the LED band on the outfield fence shows one advertiser at a time, eight in turn.
- Ballpark: new flags under the roof, with those of Virtual League Baseball and VRChat in the middle.
- Ballpark: the dugouts, the camera wells beside them and the corridors behind them are modelled in detail, from the
  seats, the bat rack and the water unit to the lights, pipes and signs; the exit lights follow the Japanese standard.
- Ballpark: the corridor behind each dugout can be walked, with a door at each end. Using a door leads to its other
  side: to the bullpen of that side or into the camera well, and back. Nothing moves a player on entry any more.
- Spectators: new ones near the field, and new faces for all the others (#119).
- Broadcast: the shots that follow a batted ball zoom in once and hold their width, no longer out and in again with
  every throw and catch; their closest view is a little wider.

### Fixed

- Ballpark: a ball that rolled to the wall in front of a camera well or dugout fell through a 17 cm gap in the
  ground's collider.
- Ballpark: the name on the broadcast room's door ran over both edges of its plate.
- Broadcast: at a change of sides the picture stayed on the batter who was out, with the wipe starting over and over,
  when the next batter was already in the box; the break is shown now. The same after a home run whose batter does not
  come home.
- Broadcast: the home run's sequence (stands, batter's close-ups) did not start in Ballpark, and its last shot moved
  on to the next batter while the runs were shown.
- Broadcast: with a runner on second base every return throw from the catcher to the pitcher was shown as a pickoff.
- On a display of 200 Hz or more, other players' hits and throws were stopped and hidden, so the broadcast's automatic
  camera did not follow them either; pitching machines and automatic knocks did not launch there.
- Automatic knock: the other players could not see the knocker or hear the hit, because the knock's state never
  reached them (#100). Not confirmed on devices yet.
- The picture froze for 20 to 34 ms when a crowd sound played for the first time, often at the moment of contact; the
  crowd, organ and umpire call sounds are now loaded when the world loads (#126).
- A batted ball flew farther and higher for the other players than for the batter, so a ball at the top of the fence
  was a home run for some of them and hit the fence for others (#125).
- Balls fly the same course at every refresh rate (90 Hz is as before; at 72 Hz a fly carries a little farther, at 120
  and 144 Hz a little less far), and the batter's view of the fence and the first bounce decides for everyone and for
  the umpire (#125).
- A ball hit down hard fell through the ground for its batter, or came back up without its first bounce, and the other
  players' ball was moved after it (#160). Not confirmed on devices yet.
- Back screen: the home run movie named the next batter, or nobody in practice, instead of the batter who hit it; the
  umpire console's record of the play did the same.
- A bat turned slowly in the stance, behind the plate, was still ruled as a swing (#105).

### Added since rc.1

- Main menu, Settings, Sound: the volume of the umpire calls, and one of the play sounds (bat, ball, glove, tags and
  bases).
- Main menu, Perks: how many of the four upgrade slots are used, and which of the chosen perks use one. The list shows the
  paid upgrades first, then the weaker perks, then the free ones (#178).
- The board at the way to the field lets a player choose Japanese, English or Korean before the tutorial. It is the
  menu's own setting: both show the same (#175).
- The broadcast room has an entry behind the third-base dugout too. Its EXIT leads back to the side the player came
  from.
- Tutorial, breaking ball: a drawing of the hand shows where to turn the palm for the type, and every pitch is told by
  its palm and its release, on the panel and in one line at the release plate, with what to put right (#173).
- Tutorial, release plate: an arrow points at the mound, then at the release plate until it is grabbed.

### Changed since rc.1

- Tutorial, pitching: the release plate is called by its name and "the mark" in every text, and the pictures show it as
  it looks on the mound.
- The required VRChat Worlds SDK is 3.10.7. It asks for the use of AI in the world ("AI Usage") before an upload.
- Tutorial: the glove comes off when the batting place is entered and goes on when the pitching place is, once per
  visit (#172).
- Tutorial, breaking ball: done with three pitches with a good palm, or after eight whatever they were (#173).
- Main menu and tutorial in Korean: perks are written "Perk" instead of "퍼크" (#178).

### Fixed since rc.1

- Tutorial, pitching: the mound and its release plate did not work for anyone in Ballpark: a stale object list in the
  scene made the batting lane hide the parts prefab, and the pitching lane was made from it hidden. Connect now wires
  the tutorial's lanes from the prefab again, and entering Play or building a world reports a lane wired wrongly.
- Ballpark, bullpens and tutorial: the catcher's box no longer reaches past the net, and plates and boxes are drawn once.
  Connect had put the lanes back to the standard parts; it now keeps the scene's own.
- Tutorial, pitching: the release plate did not show up for a player whose PITCHER MODE is "Plate". The tutorial's
  mound now always works as "Mound"; the setting itself stays.
- Tutorial: the text and the picture of throwing to the base name the mark's real colour, gray (#171).
- Broadcast: the larger ball of hits and throws and its trail fit together. The ball is drawn at its real centre and
  the trail is as wide as the ball (#155).
- Leaving the broadcast room no longer puts the player into the wall of the corridor.
- The stairs from the dugouts to the field are a flat slope for players, who no longer catch on the steps (#174).
- A full swing was ruled as no swing when the batter's frame rate was low (about 20 to 25 fps), or when the bat rose
  before it had come around although it was well in front of the plate (#67). A swing stopped only after the bat is more
  than 0.2 m past the plate's front edge now counts as a swing.

### Known issues

- Much of this version is not confirmed on devices yet (#102).
- A full swing is sometimes ruled as no swing when the bat is pulled up before it is well in front of the plate, or when
  the batter's picture stops for about 0.1 seconds during it (#67).
- A hit by pitch is not ruled automatically (#169).
- Nothing announces a dropped third strike, so umpires overruled some correct rulings by hand.
- Without a play, runs and bases are confirmed about 5.5 seconds after the touch.
- Team logos are kept and sent to everyone, and not drawn anywhere yet.
- The menu's Bat page only holds the place of its settings.
- The large signs, the wall signs and the LED behind home plate stretch their pictures by up to 3% (#153).
- Quest is not verified.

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
- Broadcast: steals, pickoffs and runs at home plate have their own shots.
- Broadcast: cards for the batter (today's results), the out, the home run and the pitcher; boards for the home run,
  the score, the break (line score, due up), the line-ups and the final score; steal tag and stadium wipe.
- Play record: after an umpire's correction, or by hand on the Debug / Record page, the swing and play data of the
  last pitch is sent to the umpire's log (#101).
- Config / Ball: ZONE FRAME BORDER, a black line around the strike zone frame for your own view; off by default
  (#109).
- Broadcast: the pitching shot shows the strike zone frame (#109).

### Changed since rc.1

- Strikes are judged at the front edge of home plate, where the strike zone frame and the ball phantom are, no longer
  at the plate's middle. The pitch fade rings, the pitch panels and the pitch timing follow it (#109).
- Base touches: hands and feet reach 10 cm (before 5 cm) for bases and for tags, a foot at the edge is one touch, and
  the controllers vibrate stronger and longer (#110).
- The batter's name on the ground is in front of the batter's boxes, clear of their lines; long names are drawn
  smaller. The cross and TIME / STANDBY stand on the strike zone frame and follow the batter's height (#117).
- Ballpark: players start in front of the main menu (#111).
- Broadcast: the backstop net is not in the feed, and the swing stays in the picture for 0.8 seconds after contact.
- Broadcast: close-ups of the batter and the pitcher show 2 m of height, so tall avatars keep their heads (#99).

### Fixed since rc.1

- Homing: a pitch that passes behind the grip end no longer hits a bat held still in the stance (#108).
- Broadcast: the low cameras are farther from the wall, and the close-up of a batter who is out ends when he enters
  the dugout, so the picture no longer fills with the wall (#106).
- A batter's pitch results could stop arriving at the umpire; the pitches were then ruled as not swung at (#98).
- AI fielders caught a hit that was leaving their reach, such as a late foul beside home plate (#69).
- AI outfielders stood short of a fly and let it pass over their heads, or left it to a player who could not get there
  and did not move; they now also stand behind a player who goes for a fly (#113).
- Practice: a hit from another player's pitching machine could get no ruling when the delay was long (#115).
- A ruling that waited for a runner ahead got no call and no crowd reaction once it was applied (#116).
- A bat waggled in the stance was ruled as a swing (#105).
- A full swing was ruled as no swing when the bat pointed steeply down or up for a frame (#67).

### Known issues

- A full swing is sometimes ruled as no swing when the bat rises steeply before it has come around (#67).
- A bat turned slowly in the stance is sometimes ruled as a swing (#105).
- Dropped third strikes are not confirmed as fixed on devices (#102): a caught third strike while the host
  pitches (#68), and a late foul beside home plate ruled as a foul tip and a dropped third strike (#69).
- Nothing announces a dropped third strike, so umpires overruled some correct rulings by hand.
- Without a play, runs and bases are confirmed about 5.5 seconds after the touch.
- Players other than the one who starts the automatic knock may not see the knocker or hear the hit (#100).
- Quest is not verified.

## [0.0.1]

- Initial package setup.
