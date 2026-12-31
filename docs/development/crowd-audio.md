# Crowd audio (ambient murmur and automatic reactions)

Status: **approved 2026-12-20; implemented 2026-12-20** (runtime, config, menu page, builder
`VVBC/Match/Build Crowd Audio (Prefab And Open Scene)`). Clips, positions and levels are tuned on
device (*Open items*).

The crowd of the ballpark: a constant murmur whose excitement follows the game, and short
reactions to plays. Cheer songs (応援歌) are out of scope here: they are played by a separate
sequencer package designed elsewhere; this document only fixes the small hand-over to it
(*Cheer song hand-over*).

## Decisions (2026-12-16 / 12-19)

| # | Decision |
|---|---|
| D1 | One **neutral** crowd. No home/away split: a reaction is the same whoever benefits, and the 1B and 3B sides always sound the same (2026-12-20). |
| D2 | **Practice mode: the ambient murmur only.** No automatic reactions, no boos. The **home-run presentation** (the `HomeRun` reaction and the `HomeRun` organ sting) plays in **every mode**, practice included (2026-12-22). |
| D3 | The umpire console's manual effect buttons stay, and play **the same clips** as the automatic reactions. |
| D4 | **Boos** when the pitcher makes a pickoff throw for the **second time or more** (see *Pickoffs*). |
| D5 | **No chants** (掛け声) in the crowd. |
| D6 | **Personal volume sliders per kind** (PlayerData): ambient, reactions, organ, cheer songs (2026-12-20). |
| D7 | The current crowd clip mapping (`crowd.*`) is replaced by the categories below. |
| D8 | Short **organ interludes** at breaks (half-inning changes, Time, and similar): a few prepared organ clips (2026-12-20). Short organ **stings** on a strikeout and a home run, over the crowd's reaction (2026-12-20). A piece on a **walk**, with its cheer (2026-12-30, [#154](https://github.com/Aoinu/vvbc/issues/154)). See *Interludes*. |
| D9 | **Voice budget**: explicit AudioSource priorities, crowd ≤ 8 voices, cheer songs ≤ 8 voices, and a device measurement of virtualized voices (2026-12-20). See *Voice budget*. |

## Current state (replaced)

`MatchPresentationBehaviour` plays cheer / groan / applause / home run on one 2D AudioSource, from
the umpire's buttons (network event) and from the home-run award read by `UmpireCallBehaviour`.
Nothing plays otherwise: no ambient sound, no reaction to plays. Its fireworks and home-run
receivers (`_OnFireworks`, `_OnHomeRun`) are kept as they are.

## Overview

| Layer | Plays | Driven by | Sync |
|---|---|---|---|
| Ambient | two looping layers (base murmur, excitement) on one emitter over the middle of the ballpark | a **tension** value from the synced match state | none: every client computes it |
| Reactions | one-shots (contact cheer, cheer, sigh, applause, surprise, boo) | applied rulings, ball flight, pickoffs, the umpire's buttons | none (the buttons: the existing network event) |
| Interludes | short prepared organ clips at breaks and on a walk | half-inning change, Time, a walk, game start / end | none |

Nothing new is synced. A late joiner hears the ambient level of the current state at once and no
reaction of the past (as with the umpire calls).

## Behaviours and placement

| Behaviour | Folder | Role |
|---|---|---|
| `CrowdBehaviour` (new) | `Runtime/Match/` (on `MatchManager/Crowd`, with its 6 voices as children) | tension, ambient layers, reaction slots, organ interludes, voice probe. Reads the match itself (`_OnMatchChanged` listener). Local only, no sync (`None`). |
| `CrowdSoundSettingsBehaviour` (new) | `Runtime/Match/` (menu `Logic/VVBCSoundSettings`) | the Settings / Sound page and the PlayerData volumes; the crowd registers with it at Start and is pushed the values. |
| `CrowdBallAdapterBehaviour` (new) | `Runtime/` (root adapter) | Match/ cannot see Ball/ ([match module layout](match-state.md)): registers as the main Ball's presentation listener and forwards one call per event to `CrowdBehaviour`: a pitch's release (`OnPitchReleased`), a batted flight's speed and angle (`OnBattedFlight`), and every newly accepted Throw state's publisher and distance from the pitching plate (`OnBallThrow`; the crowd checks the defence's pitcher and counts). A Throw state republished under a new sequence (same accepted time) is not counted again. |
| `UmpireCallBehaviour` (changed) | `Runtime/Match/` | already reads each applied ruling once (event id, `maxCallAgeSeconds`): forwards each new ruling to `CrowdBehaviour.OnRuling(playId, code, result, outcome, arg, player)` and each play Time commits to `OnTime(playId)`, from small public methods (`ForwardRuling`, `ForwardTime`), so the log is not read twice. |
| `MatchPresentationBehaviour` (changed) | `Runtime/Match/` | keeps the umpire's network event, the receivers and the home-run entry; its sound goes to `CrowdBehaviour.PlayReaction(kind, manual)`. Its AudioSource field stays, unused, so the variable tables of placed instances keep their object indices. |

Cross-Behaviour calls stay out of the hot or large methods
([T# performance](tsharp-performance.md)): each forwarder is a small method holding only its
arguments.

## Ambient

### Emitters and layers

- **Emitter:** one position high over the middle of the ballpark (builder default 35 m up, 45 m
  toward the field from home plate; a scene transform, adjustable per scene). Not the 1B / 3B stands:
  two side emitters each looping on its own was heard as the crowd moving from side to side
  (ClientSim, 2026-12-20).
- **Layers:** the emitter plays two loops at once: **Base** (calm murmur) and **Excited** (dense,
  agitated murmur). 2 looping voices. No clip switching: only the two layer volumes move.
- **Localisation:** lower than the other crowd voices: `spatialBlend` 0.25, a VRC volumetric radius
  of 100 m and a linear curve flat to 150 m (`UseAudioSourceVolumeCurve` on), so the whole ballpark
  hears it at one level with almost no direction. Filters (low-pass, reverb) are tuning items.
- **Clips must be seamless loops:** the edit is done on a copy of the source recording (the tail
  cross-faded into the head), never on the original. A clip that does not loop is heard as a seam
  every cycle.
- Loops start at `Start` with a random start position per layer (`timeSamples`), so the two layers
  never phase when they share a clip.
- **Levels** (config defaults): base 0.25 quiet → 0.4 loud, excited up to 0.5, before the personal
  AMBIENT volume. Lowered from 0.35 / 0.6 / 0.8 after the ClientSim check (2026-12-20).

### Tension (0–1)

Recomputed only when the match changes (`_OnMatchChanged`, read once on the next frame like the
umpire calls), from the effective state (`GetInning`, `GetHalf`, `GetOuts`, `GetBalls`,
`GetStrikes`, `GetRuns`, `GetRunnerOnBase`, `regulationInnings`, phase / result):

```
tension = clamp01(base
          + wLate     * late        // 0 before inning L-2, rising to 1 at the last regulation inning and extras
          + wClose    * close       // |run difference|: 0-1 → 1, 2-3 → 0.5, more → 0
          + wRunners  * runners     // a runner on 2B or 3B → 1, on 1B only → 0.4, none → 0
          + wCount    * count       // two strikes → 0.5, full count → 1
          + wTwoOuts  * twoOutsRisp // two outs with a runner on 2B or 3B → 1
          + wWalkOff  * walkOff)    // bottom half, inning ≥ L, the offence trails by ≤ runners on base + 1 → 1
```

The weights, `base` and the inputs' thresholds are config values (`crowd.tension.*`).

| State | Tension |
|---|---|
| Match live or between pitches | the formula |
| Between half innings | `betweenInnings` (fixed, mid) |
| Before the first pitch | `preGame` (fixed, low-mid) |
| Game over | `postGame`, after the game-end reaction, decaying to `preGame` over `postGameSeconds` |
| Practice, or no match | `practiceLevel` (fixed, low) — D2 |

### Layer volumes

`base = lerp(baseQuiet, baseLoud, tension)`, `excited = excitedCurve(tension)` (silent below
about 0.3). Both are multiplied by the duck factor and the personal volume.

The displayed values move toward their targets over `fadeSeconds` (about 2 s) in a
delayed-event loop at about 10 Hz that runs **only while** a value is still moving and stops
when it arrives ([AGENTS.md](../../AGENTS.md): no continuously running work).

### Ducking

While a foreground reaction plays, the ambient layers duck by `duckDb` (about −4 dB) and come back
when it ends. Background reactions do not duck (*Background reactions*). The cheer-song sequencer can ask for the same duck (*Cheer song hand-over*). Umpire calls do
not duck the crowd (they are short and must be heard over it: their own volume handles that).

## Reactions

### Clip categories

Each category holds 1–3 variations; one is picked at random (never the same one twice in a row
when there are two or more).

| Category | Sound | Length (guide) |
|---|---|---|
| `CheerSmall` | cheer | 10 s or more (2026-12-25; before 1.5–3 s) |
| `CheerLarge` | big cheer | 10 s or more (2026-12-25; before 3–5 s) |
| `HomeRun` | the biggest cheer, with applause tail | 6–10 s |
| `Sigh` | "ああ…" disappointment | 1.5–3 s |
| `Applause` | applause | 2–4 s |
| `Surprise` | short "おっ" / gasp | 0.5–1.5 s |
| `Boo` | booing | 2–3 s |
| `GameEnd` | long cheer and applause | 8–15 s |

Default clips (`org.vvbc.assets` `Runtime/Sounds/`, package default config; sources in
`CrowdSources.md`, all CC0): `CheerSmall` CrowdCheerSmall, `CheerLarge`
CrowdCheerLarge1–3, `HomeRun` CrowdHomeRun, `Sigh` CrowdSigh, `Applause` CrowdApplause1–2,
`Surprise` CrowdSurprise, `Boo` CrowdBoo, `GameEnd` CrowdGameEnd (2026-12-20). `CheerSmall` and
`HomeRun` are clear recordings and play at full volume. CrowdCheer, CrowdApplause and CrowdGroan
are synthetic test sounds: kept in the package for tests, not used by the default config and not
recommended in a real world.

### Import settings (2026-12-29)

The clips the crowd plays (reactions, ambient, organ) and the umpire calls are imported with
**`Preload Audio Data` on**, `Load Type` Decompress On Load and `Load In Background` off. With preload
off, the first `AudioSource.Play()` of each clip loads and decodes the whole clip on the main thread,
often at the moment of contact ([#126](https://github.com/Aoinu/vvbc/issues/126)). Set it on every new
clip of these kinds, in `org.vvbc.assets` and in the private assets.

Measured with the 27 reaction, organ and call clips of the Ballpark config (minimal Linux development
player, Unity 2022.3.22f1; compare the settings, not the absolute times with a VRChat client):

| Settings | First `Play()`, longest | Scene load | Audio memory after loading → all played |
|---|---|---|---|
| Decompress, preload off (before) | 39 ms (`SoundManager.LoadFMODSound`) | 26 ms | 1 → 31 MB |
| **Decompress, preload on** | 0.1 ms | 327 ms, no long frame | 30 → 31 MB |
| Decompress, load in background only | 0.3 ms, but the sound starts up to about 70 ms later | 33 ms | 1 → 31 MB |
| Compressed in memory, preload on | 0.1 ms, but it decodes while playing (cost not measured) | 33 ms | 6 → 6 MB |

A clip a scene references but never plays also takes its memory once it is preloaded. Three old crowd
clips still in the Ballpark's baked config variables therefore keep preload off.

### Batted-ball play (2026-12-20, two cheers since 2026-12-25)

- Every batted ball heading into fair territory (within 45° of the plate–mound line) is **cheered at
  the contact**: `CheerLarge` for a strong hit (exit speed ≥ `crowdStrongHitMinSpeedKmh` 120 km/h at
  5–50°: a hard liner or a big fly), else `CheerSmall`. It always starts, whatever else plays, and
  replaces the earlier `Swell`.
- **The result reacts again** (*Triggers*), over the contact cheer, which steps back over 1.5 s. A foul
  fades the contact cheer out over 1 s.
- The contact cheer does not duck the ambient.
- From the contact the ambient holds at least `crowdPlayLevel` (default 1) tension, rising over 0.5 s,
  until the defence's pitcher holds the ball for 1.5 s, the ball is dead, the next pitch is ruled or
  `crowdPlayMaxSeconds` (20 s) pass; then it returns over 3.5 s.

### Background reactions

`Surprise`, `Sigh` and `Boo` sound wrong when heard alone, so they play quietly behind the
ambient (volume 0.3) and the ambient carries the reaction instead: it is not ducked but lifted in
volume and pitch with an envelope (attack, hold, release), configurable per kind
(`crowd<Kind>LiftDb`, `LiftPitch` in percent, `LiftSeconds` = release):

| Kind | Lift | Pitch | Attack | Hold | Release |
|---|---|---|---|---|---|
| `Surprise` | +3 dB | +4 % | 0.15 s | — | 1.5 s |
| `Sigh` | +2 dB | −4 % | 0.6 s | — | 2 s |
| `Boo` | +2 dB | −3 % | 0.3 s | while its clip plays | 1 s |

A new lift replaces the running one. The lift runs in the same fade loop as the layer volumes and
stops with it.

### Playback

- **Slots:** two reaction voices (A/B) at a source behind home plate (same low localisation as the
  ambient), so a new reaction can cross-fade over the old one (0.2 s). Total crowd voices: 2 + 2.
- **Priority:** `HomeRun` / `GameEnd` 4, `CheerLarge` / `Boo` 3, `CheerSmall` / `Applause` /
  `Sigh` 2, `Surprise` 1; the contact cheer always plays and gives way to anything. A reaction replaces the playing one if its priority is equal or
  higher; a lower one is dropped, for the playing one's first 5 s only (`ReactionHoldSeconds`;
  `HomeRun` / `GameEnd` to their end): the tail of a long cheer gives way to the next play's
  reaction and steps back over 1.5 s. Reactions arriving in the same frame (rulings read together):
  the highest one only.
- Practice / no match: automatic reactions are not played, except the home run (D2). The umpire's
  manual buttons always play (D3: a person asked for it).

### Triggers

From the rulings forwarded by `UmpireCallBehaviour` (applied results only, same once-per-event and
age rules as the calls):

| Situation | Ruling(s) | Reaction |
|---|---|---|
| Home run | `IsHomeRunAward` (the existing home-run path) | `HomeRun` (+ `_OnHomeRun` receivers, unchanged) |
| Run scores | `JudgeRunScored`; a walk or hit by pitch with the bases loaded (no `JudgeRunScored` is logged for a forced-in run) | `CheerLarge` |
| Walk, an intentional one too (2026-12-30) | `JudgeBall` / `JudgeWalk` that ends the plate appearance as `PaWalk` (the back screen's WALK), no run forced in | `CheerSmall`, with the `Walk` organ |
| Batter-runner reaches 2B or 3B on a fair ball | batter-runner advance / force advance to base 2–3 | `CheerLarge` |
| Batter-runner reaches 1B on a fair ball | batter-runner safe or advance to base 1 after `JudgeFairBall` | `CheerSmall` |
| Fly caught | `JudgeCatch` (runner 0) | `CheerLarge` for a big fly (a strong hit from 15°, toward fair territory; 2026-12-25), else `Applause` |
| Force out (a groundout) | `JudgeForceOut` | `Applause` (2026-12-25) |
| Strikeout | strike three with `PaStrikeout` | `Applause`, 1.5 s after the ruling (2026-12-24; see *Stings*) |
| Two or more outs on one pitch | second out ruling since the last pitch ruling (ball, strike, foul, fair, walk, hit by pitch; a live play spans plate appearances, so outs of an earlier pitch do not count) | `CheerLarge` (double play) |
| Close tag play | `JudgeTagOut` / `JudgeTagSafe` | `Surprise` |
| Hit by pitch | `JudgeHitByPitch` (bases not loaded) | `Surprise` |
| Error recorded | `RulingError` | `Sigh` |
| Third out | the half inning ends | `Applause` (an applause already playing goes on) |
| Game over | the match result is set | `GameEnd` |

The exact codes of the "batter-runner reaches" rows (force advance / force safe / runner advance
with runner id of the batter-runner) are fixed during implementation against
[automatic umpire](automatic-umpire.md); the rows describe the intent.

From the ball (through the adapter, local, before any ruling):

| Situation | Condition | Reaction |
|---|---|---|
| A ball is hit toward fair territory | `_OnBallBattedFlightStarted` | the contact cheer: `CheerLarge` for a strong hit, else `CheerSmall` (*Batted-ball play*) |

From the umpire console (manual, D3):

| Button | Reaction |
|---|---|
| Cheer | `CheerLarge` |
| Groan | `Sigh` |
| Applause | `Applause` |
| Fireworks | unchanged (`_OnFireworks` receivers only) |

### Pickoffs (D4)

**A pickoff** is an accepted Throw state (`BallBehaviour.HistoryKindThrow`, not a pitch and not
the pitch flight) whose publisher is the defence's pitcher (`AdjSnapshotRolePlayer` of the pitcher
role) and whose published position is within `pickoffMoundRadius` (about 2.5 m) of the pitching
plate, during a live match play with at least one runner on base. The adapter reads it from the
Ball's possession history when the history revision changes, so every client counts the same
accepted throws (a state a client missed is simply not counted, like every history reader).

**Counting:** per plate appearance (reset when the plate appearance id changes; not on each pitch,
decided 2026-12-20). The first pickoff
plays nothing; the second and every later one plays `Boo`. Practice: never (D2).

## Interludes (D8)

Short stadium-organ pieces played at breaks in play. The pieces are prepared audio clips (a few
per moment, made in advance); this section fixes when and how they play.

### Moments

| Moment | Starts when | Ends when |
|---|---|---|
| `HalfInning` | the half inning ends (after the third-out `Applause`) | the next plate appearance's first live play, or the clip ends |
| `Time` | a play is committed by Time (`DeadTime`, `DeadForcedTime`: the same condition as the TIME call) | the next live play, or the clip ends |
| `Walk` (2026-12-30) | a walk is ruled (*Triggers*; also one that forces a run in, not one that wins the game), with its cheer | the next pitch is released, the next live play, or the clip ends |
| `GameStart` | the match phase becomes playing (before the first pitch) | the clip ends (never faded by the first live play, 2026-12-24) |
| `GameEnd` | after the `GameEnd` reaction | the clip ends |
| `Strikeout` (sting) | a strikeout that puts the batter out (strike three with `PaStrikeout`, `StrikeoutCaught`; not an uncaught third strike the batter runs on), either team | the clip ends |
| `HomeRun` (sting) | the `HomeRun` reaction: the automatic home-run award or the umpire's HOME RUN button (every mode, D2) | the next live play, or the clip ends |

Each moment has a clip pool (0 or more clips; empty = nothing plays, so a world can leave any
moment out); `Walk` has none of its own and uses `Time`'s clips and volume. One clip is picked at random. Interludes play in matches only, never in practice; the `HomeRun` sting is the exception and plays
in every mode (D2).

**A walk** (decided 2026-12-30). The play stays live after a walk, so the next live play alone would let the
piece run into the next pitch: `CrowdBallAdapterBehaviour` forwards the main ball's `_OnBallPitchReleased` (every
client, when it shows the pitch) and the piece fades over `interludeFadeSeconds`. A TIME while it plays does not
replace it. A walk that forces in the winning run has the `CheerLarge` of its run only: the game's end, committed
later, brings its own cheer and organ. The clip's seed is the ruling's play and batter, as one live play can hold
several walks. A walk ruled while a sting plays waits for it like a break's piece, and is dropped at the next pitch.

**Stings** (decided 2026-12-20): `Strikeout` and `HomeRun` play at the same time as the crowd's
reaction (`Applause`, `HomeRun`) on the organ voices, so they never take a reaction slot. A break
interlude asked for while a sting plays waits for it: on a third-out strikeout the sting plays, then
the `HalfInning` piece; on a walk-off home run the sting plays before the `GameEnd` piece. A sting
replaces a running break interlude.

A strikeout's `Applause` and its sting start together **1.5 s after the ruling** (2026-12-24). The
reaction and the interlude of a change of sides or a game end made by that strikeout wait with it:
the highest reaction plays once after the delay, then the sting, then the interlude.

Default clips (`org.vvbc.assets` `Runtime/Sounds/StudioOrgan/`, package default config):
`GameStart` 01, `Strikeout` 03, `HomeRun` 05, `HalfInning` 04 / 06 / 09, `Time` 02 (Clap Back) / 07 (Bullfighter) /
12 (Organ Scale Chant) (2026-12-24), `GameEnd` 12. The other pieces (10, 11) are kept for later presentation.

### Playback

- **Channel:** one music voice of its own (with a second for a 0.5 s cross-fade), at the
  scoreboard / PA position, low localisation like the crowd. Total crowd-side voices: 4 + 2.
- **Ends early:** when its end condition comes first (play resumes), it fades out over
  `interludeFadeSeconds` (about 1 s). A new interlude replaces a running one.
- **Ducking:** while an interlude plays, the ambient ducks like for a reaction. Reactions still play
  over it.
- **Cheer songs:** an interlude only happens while play is stopped, when no at-bat theme should
  play. `CrowdBehaviour` exposes `interludeActive` so the song selection holds back a song while it
  is true; whether a song may cut an interlude is decided in the sequencer's design.
- **No link with the world's music player** (YamaPlayer): interludes and the crowd neither read nor
  control it (decided 2026-12-20).
- Local only, like the rest: every client starts it from the same synced state, so the clip choice
  is the only thing that may differ between clients (the random pick is seeded from the play id so
  that it does not).

## Voice budget (D9, 2026-12-20)

AudioSources that are not playing cost nothing; the limit is on **playing voices**. The project's
audio settings (32 real / 64 virtual) do not ship with a world: the VRChat client decides the real
limit, and avatars' sounds share it. Above the real limit Unity virtualizes the lowest-priority,
quietest voices (silent, position kept); above the virtual limit new sounds do not play.

### Estimate (one client, worst realistic case)

A match at-bat with a cheer song, a home run to the outfield, others batting in the local lanes:

| Sounds | Voices |
|---|---|
| ambient loops | 4 |
| reactions | 1–2 |
| cheer song | ≤ 8 (budget below) |
| main Ball wind + bounce | 2 |
| bat contact + swing | 2 |
| umpire calls (`PlayOneShot` may overlap) | 1–2 |
| catch, tag, base footstep | 2–3 |
| other players' bat contact (lanes) | 2–4 |
| world music player | 0–1 |
| **total** | **about 22–30** |

Organ interludes play only while play is stopped (no song, no play sounds), so they are not in the
peak.

### Budgets

| Group | Max voices |
|---|---|
| Crowd (this document) | 6: ambient 2, reactions 2, organ 2 |
| Cheer songs (sequencer package) | 8 — a requirement handed to the sequencer's design |

### Priorities

Every AudioSource is at the default 128 today, so which voice is dropped is left to chance. Set
explicitly (lower = kept longer), on the prefabs and the scene:

| Priority | Sources |
|---|---|
| 64 | umpire calls (`UmpireCall`) |
| 80 | bat contact, glove catch, ball bounce, tag contact |
| 96 | swing, bat drop, base footsteps, ball wind |
| 110 | crowd reactions |
| 128 | organ interludes, cheer songs |
| 200 | ambient loops (a virtualized loop resumes in place, which goes unnoticed) |

The world music player (third-party) is left as it is.

### Measurement on device

`AudioSource.isVirtual` is readable from Udon. `CrowdBehaviour` holds a list of the VVBC
AudioSources to watch (`voiceProbeSources`: crowd, umpire call, main Ball, main HomePlate) and, when
a `CheerLarge` / `HomeRun` / `GameEnd` reaction starts and again 1 s later, counts the ones that are
playing and the ones of those that are virtual, and writes one
[diagnostic](diagnostic-logging.md) line:

```text
[VVBC-EVT] {"fmt":1,"comp":"crowd","ev":"crowd.voice.probe","reaction":"HomeRun","playing":14,"virtual":0, ...}
```

Event-driven only (a few lines per game), no per-frame polling. It tells whether VVBC's own voices
are being dropped on a real client in crowded scenes; the budgets and priorities are retuned from it.

## Personal volume (D6)

The **Settings / Sound** page of the main menu with one slider per kind (0–100 %, step 5 %,
default 100 %), saved in PlayerData, applied at once and on join:

| Row | PlayerData key | Scales |
|---|---|---|
| AMBIENT | `vvbc.volume.ambient` | the murmur layers |
| REACTIONS | `vvbc.volume.reactions` | automatic reactions and the umpire's manual buttons |
| ORGAN | `vvbc.volume.organ` | interludes |
| UMPIRE | `vvbc.volume.umpire` | the umpire's calls (`UmpireCallBehaviour`), a call already playing included |
| PLAY | `vvbc.volume.play` | bat contact (the automatic knock's too), swing and drop, ball bounce and wind, glove catch, tag contact, base touch |
| CHEER | (owned by the sequencer package) | cheer songs; the row is wired when the package exists |

100 % is the level set in the config; the sliders only turn it down, since most sources already play at
their full volume there. They are local: the volume a client sends to others (a dropped bat) is never
scaled. At 0 % the call texts, effects and call spacing, and the haptics, stay as they are. The wind of a
flying ball takes the setting once per flight; the other play sounds take it when they sound. Players'
voices are not on this page: VRChat has its own volume for them.

## Cheer song hand-over

The sequencer package is designed separately. From this side only:

- `CrowdBehaviour` exposes the **situation** it already computes (tension, half, outs, runners,
  batter) through public fields, so the VVBC-side song selection reads it without recomputing.
- A duck request (`_DuckForSong(bool)`) so the murmur steps back while a song plays.

Both are kept to these two points until the sequencer's design asks for more.

## Configuration

`VVBCConfigRoot` `crowd.*` replaces the current keys (`crowdCheerClip`, `crowdGroanClip`,
`crowdApplauseClip`, `crowdHomeRunClip` and their volumes):

- `crowd.ambient.base`, `crowd.ambient.excited`: loop clips; volumes `baseQuiet`, `baseLoud`,
  `excitedMax`; `fadeSeconds`; the duck as a factor (`crowdDuckVolume` 0.63 = −4 dB).
- `crowd.reaction.<category>`: clip arrays and a volume per category.
- `crowd.tension.*`: weights, `base`, `betweenInnings`, `preGame`, `postGame`, `postGameSeconds`,
  `practiceLevel`.
- `crowdStrongHitMinSpeedKmh`, `crowdStrongHitMinAngle`, `crowdStrongHitMaxAngle` (the contact cheer),
  `crowdBigFlyMinAngle` (a strong hit from this angle is a big fly).
- `crowd.pickoff.moundRadius`.
- `crowd.interlude.<moment>`: clip arrays and a volume per moment; `interludeFadeSeconds`.

The root's field names are flat (`crowdAmbientBaseClip`, `crowdCheerLargeClips`,
`crowdOrganTimeVolume`, ...; [config system](config-system.md)); the bake accepts `AudioClip[]`.

Emitter positions, spatial blend, rolloff and filters are set on the scene's AudioSources (and
their `VRCSpatialAudioSource`), not in the config.

## Cost

- Tension: once per match change. Ruling forward: one call per new ruling. Ball: one call per
  batted flight and per new accepted state while a match play is live.
- The fade loop runs only while a volume is moving (≤ 2–3 s after a change).
- No per-frame work while nothing changes. The Performance Budget is run when the changed
  Behaviours are covered by it.

## Tests and checks

- T# tests: the tension function (table of states), the ruling → reaction mapping, priority and
  same-frame selection, the contact cheer, the delayed strikeout, the walk's organ (cue, walk-off, end at the pitch), pickoff counting and reset, interlude start / early end
  and the seeded pick, the volume setting, the background lift and its envelope, the voice probe's
  counting and log line.
- ClientSim: the official match (F5_S1, [clientsim-simulation.md](clientsim-simulation.md)) checks
  every play's reactions and organ moments as sets on all clients, and the ambient lift of
  background reactions; a late joiner hears the ambient only.
- Device: balance and localisation from the field, the stands and the broadcast room; the voice
  probe's lines from a crowded instance.

## Open items

1. Clip sourcing (the categories above, 1–3 variations each, two ambient loops).
2. Emitter positions, spatial blend and filter values in Ballpark (tuning on device).
3. Interlude moments beyond the four above (a pitching change, a mound visit, a home-run
   celebration after the cheer).
