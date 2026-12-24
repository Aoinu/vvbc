# Common configuration (VVBC Config)

Settings that must be the same everywhere in a world (Phase 1: every audio clip and the volume,
pitch and speed ranges that go with it; then the throw and catch balance values, see
[Fielding settings](#fielding-settings)) have one canonical source, a `VVBCConfigAsset`, instead of
copies on each prefab and scene instance. The Editor bakes that asset into one `VVBCConfigRoot` per
scene; Behaviours read the root at runtime. The pre-implementation audit and the decisions behind
this design are in [config-data-audit.md](config-data-audit.md).

## Pieces

| Piece | Where | Role |
|---|---|---|
| `VVBCConfigAsset` (ScriptableObject) | `Packages/org.vvbc.core/Editor/Config/VVBCConfigAsset.cs` | Canonical values. Editor only; never referenced at runtime |
| Package default | `Packages/org.vvbc.core/Editor/Config/VVBC Default Config.asset` | Applies to every scene that no other asset lists. Clips are the `org.vvbc.assets` sounds (`Runtime/Sounds/`) |
| Project assets | anywhere in `Assets/` | List the scenes they replace the default for (`scenes`). A scene may be listed by one asset only |
| `VVBCConfigRootBehaviour` (T#) | `Packages/org.vvbc.core/Runtime/Gameplay/VVBCConfigRootBehaviour.cs` | The scene's baked copy. Fields have the same names as the asset's fields |
| Bake, validation, build check | `Packages/org.vvbc.core/Editor/Config/VVBCConfigBake.cs` | Below |

The development project's `Assets/VVBCPrivate/Development/Config/VVBC Development Config.asset` lists
`Ballpark` and `TestStadium` and assigns the development recordings in `Assets/VVBCPrivate/Development/Sounds`
(fast-pitch catch threshold 100 km/h). Prefab overrides of these settings are not used.

## Scene setup

Each scene that contains a Behaviour from `org.vvbc.core` has exactly one root GameObject named
`VVBCConfigRoot`: active, not a prefab instance, with the `VVBCConfigRootBehaviour` UdonBehaviour as
its only UdonBehaviour. **Tools > VVBC > Config > Add Config Root to Active Scene** creates it.
The root needs no references and no sync.

## Bake

The asset's values are written into the root's UdonBehaviour variables:

- when the scene is saved (`EditorSceneManager.sceneSaving`; the write is part of that save);
- when Play mode is entered (`ExitingEditMode`; the scene is marked dirty if anything changed);
- before a VRChat build: the SDK saves the open scenes after the build-request callbacks, which runs
  the save bake;
- on demand: **Bake Now** in the root's Inspector, **Tools > VVBC > Config > Bake Open Scenes**.

Never while values are edited in the Inspector. Only values that differ from the stored value are
written, without Undo. Nothing is converted: clips are references, floats and colours are copied as they are.
A root whose Program lacks one of the asset's fields (an uncompiled or outdated Program) is not
baked, and the problem is reported.

## Validation

`VVBCConfigBuildCheck` (VRChat build-request callback, order 20) stops a world build when an open
scene that uses VVBC has no root, more than one, a root that breaks the rules above, a Program
without the asset's fields, no resolvable config asset, or two assets that list it. It writes
nothing, so it never conflicts with TsukimiSharp's own build check (order 10).
**Tools > VVBC > Config > Validate Open Scenes** runs the same check. The root's Inspector shows the
asset it is baked from and any problem.

## Reading at runtime

A reader copies the values it needs into private fields the first time it is about to play a
sound, and then uses them as before. It looks the root up with `GameObject.Find("VVBCConfigRoot")`
once (found or not); a scene without a root keeps the readers' built-in defaults, which play no
clip. Only a reader that has an AudioSource to play on looks the root up, so unit tests (which
assign no sources) never search.

TsukimiSharp shows a Behaviour only the types of its own folder and the folders below it, so:

- Behaviours in `Runtime/Gameplay/`, the folder of `VVBCConfigRootBehaviour`
  (`FeedbackImpactAudioBehaviour`), read the root by type;
- Behaviours in other folders (`Gameplay/Ball/`, `Gameplay/Ball/Fielding/`, `Match/`) read it with
  `UdonBehaviour.GetProgramVariable("<field name>")`. A float is taken only when the value is not
  null; the bake and the build check make sure every name exists.

Remote sounds are unchanged: each client plays them with its own copy of the scene's settings.

## Phase 1 settings

| Setting | Root fields | Reader |
|---|---|---|
| `bat.swing` | `batSwingClip`, `batSwingVolume` (0.55) | `UmpirePitchReporterBehaviour` on HomePlate, local 2D |
| `bat.contact` | `batContactClip`, `batContactMin/MaxVolume`, `batContactMin/MaxPitch` | `FeedbackImpactAudioBehaviour` (Bat) |
| `bat.buntContact`, `bat.criticalContact` | `batBuntContactClip`, `batCriticalContactClip`, `batCriticalContactSpeedKmh` | same |
| `bat.drop` | `batDropClip`, `batDropMinimum/MaximumSpeed`, `batDropMinimum/MaximumVolume`, `batDropPitch` | same |
| `ball.bounce` | `ballBounceClip`, `ballBounceMinimum/MaximumSpeed`, `ballBounceMinimum/MaximumVolume`, `ballBouncePitch` | `BallBehaviour` (every ball) |
| `ball.wind` | `ballWindClip`, `ballWindStartSpeed`, `ballWindMaxSpeed`, `ballWindMaxVolume` | same |
| `glove.catch`, `glove.fastPitchCatch` | `gloveCatchClip`, `gloveFastPitchCatchClip`, `gloveFastPitchThresholdKmh`, `gloveCatchSlow/FastSpeedKmh`, `gloveCatchMin/MaxVolume`, `gloveCatchMin/MaxPitch` | `GloveBehaviour` |
| `tag.contact` | `tagContactClip`, `tagContactVolume` | `TagContactFeedbackBehaviour` |
| `umpire.*` (12 calls) | `umpire<Call>Clip`, `umpire<Call>Volume` | `UmpireCallBehaviour` |
| `umpire.effect` | `umpireEffectOut/SafeColor` (Color), `umpireEffectEmission`, `umpireEffectTextHeight/Size/Seconds`, `umpireEffectBarrierHeight/Radius/Seconds`, `umpireEffectShatterDelay` | `UmpireCallEffectBehaviour` ([call effects](automatic-umpire.md#call-effects)) |
| `crowd.*` | `crowdAmbient*`, `crowdDuckVolume`, `crowdTension*`, `crowd<Reaction>Clips` (AudioClip arrays) / `crowd<Reaction>Volume`, `crowdStrongHit*`, `crowdBigFlyMinAngle`, `crowdPickoffMoundRadius`, `crowdOrgan<Moment>Clips` / `crowdOrgan<Moment>Volume`, `crowdOrganFadeSeconds` | `CrowdBehaviour` ([crowd audio](crowd-audio.md); read once at Start; the package default has the `org.vvbc.assets` crowd and organ clips) |
| `umpire.review` | `umpireReviewClip`, `umpireReviewVolume` | `MatchPresentationBehaviour` ([review beep](automatic-umpire.md#review-items-manual-rulings-and-corrections); the package default is `Runtime/Sounds/UmpireReviewBeep.wav`) |
| `knock.hitSoundFullSpeedKmh` | `knockHitSoundFullSpeedKmh` | `AutomaticKnockBehaviour` |

An empty clip keeps its meaning: no sound, or the documented fallback (the fast-pitch catch uses
the normal catch clip; the Bunt and critical bat contacts use the contact clip; Play Ball, Strike Three and Walk use the Play, Strike and Ball clip and volume; an umpire
call without a clip still shows its text).

AudioSources and their 3D settings, cooldowns, collision layers, haptics, timing limits and the
`playHitSound` switch stay on the prefabs (scene- or prefab-local).

## Fielding settings

The throw and catch balance values moved here from `ThrowAimBehaviour` and `BallBehaviour`
([fielding system](fielding-system.md#release)). The package default and the development config
hold the same values (the ones `Ballpark` used); no scene overrides them.

| Root field | Behaviour field | Value | Reader |
|---|---|---|---|
| `throwAimDistance` | `aimDistance` | 1.5 m | `ThrowAimBehaviour`, at its first hold |
| `throwMaxAimElevation` | `maxAimElevation` | 30° | same |
| `throwAimElevationGain` | `aimElevationGain` | 1.5 | same |
| `throwReferenceSpeedKmh` | `referenceSpeedKmh` | 110 km/h | same |
| `throwMinSpeedKmh`, `throwMaxSpeedKmh` | `minThrowSpeedKmh`, `maxThrowSpeedKmh` | 90 / 120 km/h | same |
| `throwSlowArmSpeed`, `throwFastArmSpeed` | `slowArmSpeed`, `fastArmSpeed` | 5 / 20 m/s | same |
| `throwMinArmSpeed` | `minThrowArmSpeed` | 2.5 m/s (5 until 2026-12-07) | same |
| `throwMaxLaunchElevation` | `maxLaunchElevation` | 30° | same |
| `throwSpinRpm` | `throwSpinRpm` | 1500 rpm | same |
| `throwPerfectAimRadius`, `throwWildAimRadius` | `perfectAimRadius`, `wildAimRadius` | 0.15 / 1 m | same |
| `throwMinErrorDegrees`, `throwMaxErrorDegrees` | `minErrorDegrees`, `maxErrorDegrees` | 0 / 0° | same |
| `throwMaxSampleGapSeconds` | `maxSampleGapSeconds` | 0.1 s | same |
| `throwMinDirectionSpeed` | `minDirectionSpeed` | 1 m/s | same |
| `throwReceiverHeight` | `receiverHeight` | 1.5 m | same ([player targets](fielding-system.md#player-targets)) |
| `throwFallbackSpeedKmh` | `fallbackThrowSpeedKmh` | 90 km/h | `BallBehaviour`, at `Start` |
| `throwSelfCatchDelay` | `selfCatchDelay` | 0.3 s | same |
| `throwCatchRadiusMultiplier` | `throwCatchRadiusMultiplier` | 2 | same |

The Behaviour fields are private; their initializers hold the same values and apply when a
scene has no root. ThrowAim reads at `BeginHold` rather than `Start` because its object is
inactive until the first hold, and the Ball's tests never raise `Start`, so neither reader
searches during unit tests. Targets (`TargetBehaviour`), markers, the release feedback, the
glove's catch capsule, scale limits and haptics stay on the prefabs and scenes.

## Adding a setting

1. Add the field to `VVBCConfigAsset` (AudioClip, float or Color) and a field with the same name and type,
   **without an initializer**, to `VVBCConfigRootBehaviour`. A computed initializer would run at the
   first event and replace the baked value.
2. Read it in the Behaviour that uses it, as above, and remove that Behaviour's own public field.
3. Recompile the root Program, bake the scenes, and remove the old stored values from prefabs and
   scenes in the same change.
