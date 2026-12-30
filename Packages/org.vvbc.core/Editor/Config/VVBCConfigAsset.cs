using UnityEditor;
using UnityEngine;

namespace VVBC.Editor
{
    // The canonical common VVBC settings (docs/development/config-system.md). The Editor bakes them
    // into each scene's VVBCConfigRoot; nothing reads this asset at runtime.
    //
    // Every AudioClip, float and Color field below is baked into the VVBCConfigRoot field of the same
    // name, so the names are part of that contract. The package default asset applies to every
    // scene that no other asset lists in `scenes`; a project asset lists the scenes it replaces the
    // default for (one asset per scene).
    [CreateAssetMenu(fileName = "VVBC Config", menuName = "VVBC/Config Asset")]
    public sealed class VVBCConfigAsset : ScriptableObject
    {
        [Tooltip("Scenes baked from this asset instead of the package default. A scene may be listed by one asset only. Ignored on the package default asset.")]
        public SceneAsset[] scenes = new SceneAsset[0];

        [Header("Local bat swing (including practice swings)")]
        public AudioClip batSwingClip;
        [Range(0f, 1f)] public float batSwingVolume = 0.55f;

        [Header("Bat contact (hit and automatic knock)")]
        [Tooltip("Played at the contact point. Empty: no contact sound.")]
        public AudioClip batContactClip;
        [Range(0f, 1f), Tooltip("Volume of the weakest contact.")] public float batContactMinVolume = 0.45f;
        [Range(0f, 1f), Tooltip("Volume of a full-strength contact.")] public float batContactMaxVolume = 1f;
        [Range(0.1f, 3f), Tooltip("Pitch of the weakest contact.")] public float batContactMinPitch = 0.8f;
        [Range(0.1f, 3f), Tooltip("Pitch of a full-strength contact.")] public float batContactMaxPitch = 1.2f;
        [Tooltip("Played instead of the contact clip for a Bunt, at its own pitch. Empty: the contact clip.")]
        public AudioClip batBuntContactClip;
        [Tooltip("Played instead of the contact clip when the batted ball leaves at or above the critical speed (not a Bunt), at its own pitch. Empty: the contact clip.")]
        public AudioClip batCriticalContactClip;
        [Tooltip("Launch speed of the batted ball from which the critical clip plays, in km/h.")]
        public float batCriticalContactSpeedKmh = 150f;

        [Header("Bat drop")]
        [Tooltip("Played where the bat hits something. Empty: no drop sound.")]
        public AudioClip batDropClip;
        [Tooltip("Normal collision speed below which nothing plays, in m/s.")] public float batDropMinimumSpeed = 1f;
        [Tooltip("Normal collision speed for maximum volume, in m/s.")] public float batDropMaximumSpeed = 10f;
        [Range(0f, 1f), Tooltip("Volume at the minimum speed.")] public float batDropMinimumVolume = 0.35f;
        [Range(0f, 1f), Tooltip("Volume at the maximum speed.")] public float batDropMaximumVolume = 1f;
        [Range(0.1f, 3f), Tooltip("Playback pitch.")] public float batDropPitch = 1f;

        [Header("Ball bounce (every ball)")]
        [Tooltip("Played when a ball hits something. Empty: no bounce sound.")]
        public AudioClip ballBounceClip;
        [Tooltip("Normal collision speed below which nothing plays, in m/s.")] public float ballBounceMinimumSpeed = 0.8f;
        [Tooltip("Normal collision speed for maximum volume, in m/s.")] public float ballBounceMaximumSpeed = 10f;
        [Range(0f, 1f), Tooltip("Volume at the minimum speed.")] public float ballBounceMinimumVolume = 0.35f;
        [Range(0f, 1f), Tooltip("Volume at the maximum speed.")] public float ballBounceMaximumVolume = 1f;
        [Range(0.1f, 3f), Tooltip("Playback pitch.")] public float ballBouncePitch = 1f;

        [Header("Ball flight wind")]
        [Tooltip("Played once per flight above the start speed. Empty: no wind.")]
        public AudioClip ballWindClip;
        [Tooltip("Speed where the wind begins, in m/s.")] public float ballWindStartSpeed = 20f;
        [Tooltip("Speed where the wind reaches its maximum volume, in m/s.")] public float ballWindMaxSpeed = 40f;
        [Range(0f, 1f), Tooltip("Maximum wind volume.")] public float ballWindMaxVolume = 0.35f;

        [Header("Glove catch")]
        [Tooltip("Hits, throws, slower pitches and unknown flights. Empty: no catch sound.")]
        public AudioClip gloveCatchClip;
        [Tooltip("A pitch caught at or above the fast-pitch threshold. Empty: the normal catch clip.")]
        public AudioClip gloveFastPitchCatchClip;
        [Tooltip("Ball speed just before the catch from which a pitch uses the fast-pitch clip, in km/h.")]
        public float gloveFastPitchThresholdKmh = 130f;
        [Tooltip("Speed at or below which a catch uses the minimum volume and pitch, in km/h.")]
        public float gloveCatchSlowSpeedKmh = 30f;
        [Tooltip("Speed at or above which a catch uses the maximum volume and pitch, in km/h.")]
        public float gloveCatchFastSpeedKmh = 150f;
        [Range(0f, 1f)] public float gloveCatchMinVolume = 0.35f;
        [Range(0f, 1f)] public float gloveCatchMaxVolume = 1f;
        [Range(0.5f, 2f)] public float gloveCatchMinPitch = 0.9f;
        [Range(0.5f, 2f)] public float gloveCatchMaxPitch = 1.1f;

        [Header("Tag contact")]
        [Tooltip("Played at a tag contact. Empty: no tag sound.")]
        public AudioClip tagContactClip;
        [Range(0f, 1f)] public float tagContactVolume = 0.8f;

        [Header("Umpire calls (empty clip: text only)")]
        public AudioClip umpirePlayClip;
        [Tooltip("The first PLAY of a match. Empty: the Play clip and volume.")] public AudioClip umpirePlayBallClip;
        public AudioClip umpireBallClip;
        public AudioClip umpireStrikeClip;
        [Tooltip("Empty: the Strike clip and volume.")] public AudioClip umpireStrikeThreeClip;
        public AudioClip umpireFoulClip;
        public AudioClip umpireFairClip;
        public AudioClip umpireOutClip;
        public AudioClip umpireSafeClip;
        public AudioClip umpireTimeClip;
        [Tooltip("Empty: the Ball clip and volume.")] public AudioClip umpireWalkClip;
        public AudioClip umpireHitByPitchClip;
        [Range(0f, 1f)] public float umpirePlayVolume = 1f;
        [Range(0f, 1f)] public float umpirePlayBallVolume = 1f;
        [Range(0f, 1f)] public float umpireBallVolume = 1f;
        [Range(0f, 1f)] public float umpireStrikeVolume = 1f;
        [Range(0f, 1f)] public float umpireStrikeThreeVolume = 1f;
        [Range(0f, 1f)] public float umpireFoulVolume = 1f;
        [Range(0f, 1f)] public float umpireFairVolume = 1f;
        [Range(0f, 1f)] public float umpireOutVolume = 1f;
        [Range(0f, 1f)] public float umpireSafeVolume = 1f;
        [Range(0f, 1f)] public float umpireTimeVolume = 1f;
        [Range(0f, 1f)] public float umpireWalkVolume = 1f;
        [Range(0f, 1f)] public float umpireHitByPitchVolume = 1f;

        [Header("Umpire review (every client, 2D)")]
        [Tooltip("Played once on every client when the automatic umpire raises a review item. Empty = silent.")]
        public AudioClip umpireReviewClip;
        [Range(0f, 1f)] public float umpireReviewVolume = 0.6f;

        [Header("Umpire call effects (OUT / SAFE over the player)")]
        [Tooltip("Colour of the OUT text, barrier, shards and sparks.")] public Color umpireEffectOutColor = new Color(1f, 0.16f, 0.12f, 1f);
        [Tooltip("Colour of the SAFE text, barrier and motes.")] public Color umpireEffectSafeColor = new Color(0.16f, 1f, 0.36f, 1f);
        [Range(0f, 8f), Tooltip("Brightness multiplier of every effect (above 1 blooms with post-processing).")] public float umpireEffectEmission = 1.5f;
        [Tooltip("Height of the text centre above the player's feet, in m.")] public float umpireEffectTextHeight = 2.3f;
        [Tooltip("Width of the text, in m.")] public float umpireEffectTextSize = 1.2f;
        [Tooltip("How long the text stays, in s (the pop and the fade scale with it).")] public float umpireEffectTextSeconds = 2f;
        [Tooltip("Height of the barrier centre above the player's feet, in m.")] public float umpireEffectBarrierHeight = 1f;
        [Tooltip("Radius of the barrier, in m.")] public float umpireEffectBarrierRadius = 1.5f;
        [Tooltip("How long the SAFE barrier stays, in s.")] public float umpireEffectBarrierSeconds = 1.4f;
        [Tooltip("How long the OUT barrier shows before it shatters, in s.")] public float umpireEffectShatterDelay = 0.2f;

        [Header("Crowd ambient (docs/development/crowd-audio.md#ambient)")]
        [Tooltip("Base murmur loop (a seamless loop), played from the ambient emitter.")] public AudioClip crowdAmbientBaseClip;
        [Tooltip("Excited murmur loop, faded in with the tension.")] public AudioClip crowdAmbientExcitedClip;
        [Range(0f, 1f), Tooltip("Base layer volume at tension 0.")] public float crowdAmbientBaseQuietVolume = 0.25f;
        [Range(0f, 1f), Tooltip("Base layer volume at tension 1.")] public float crowdAmbientBaseLoudVolume = 0.4f;
        [Range(0f, 1f), Tooltip("Excited layer volume at tension 1 (silent up to tension 0.3).")] public float crowdAmbientExcitedMaxVolume = 0.5f;
        [Tooltip("Seconds the ambient takes to move across the whole volume range.")] public float crowdAmbientFadeSeconds = 2f;
        [Range(0f, 1f), Tooltip("Ambient multiplier while a reaction, an interlude or a cheer song plays (0.63 = -4 dB).")] public float crowdDuckVolume = 0.63f;

        [Header("Crowd tension (weights and fixed levels, 0..1)")]
        [Tooltip("Always added.")] public float crowdTensionBase = 0.1f;
        [Tooltip("From three innings before the last up to the last.")] public float crowdTensionLate = 0.2f;
        [Tooltip("Score within one run (half within three).")] public float crowdTensionClose = 0.2f;
        [Tooltip("Runner in scoring position (0.4 of it for 1B only).")] public float crowdTensionRunners = 0.25f;
        [Tooltip("Two strikes (full for a full count).")] public float crowdTensionCount = 0.1f;
        [Tooltip("Two outs with a runner in scoring position.")] public float crowdTensionTwoOuts = 0.1f;
        [Tooltip("Bottom of the last inning or later, the winning run at the plate or on base.")] public float crowdTensionWalkOff = 0.2f;
        [Tooltip("Level between half innings.")] public float crowdTensionBetweenInnings = 0.3f;
        [Tooltip("Level before the game and long after it.")] public float crowdTensionPreGame = 0.2f;
        [Tooltip("Level right after the game.")] public float crowdTensionPostGame = 0.7f;
        [Tooltip("Level in practice and without a match.")] public float crowdTensionPractice = 0.1f;
        [Tooltip("Seconds the post-game level lasts.")] public float crowdTensionPostGameSeconds = 30f;

        [Header("Crowd reactions (clip variations, picked at random without repeats)")]
        public AudioClip[] crowdCheerSmallClips = new AudioClip[0];
        public AudioClip[] crowdCheerLargeClips = new AudioClip[0];
        public AudioClip[] crowdHomeRunClips = new AudioClip[0];
        public AudioClip[] crowdSighClips = new AudioClip[0];
        public AudioClip[] crowdApplauseClips = new AudioClip[0];
        public AudioClip[] crowdSurpriseClips = new AudioClip[0];
        public AudioClip[] crowdBooClips = new AudioClip[0];
        public AudioClip[] crowdGameEndClips = new AudioClip[0];
        [Range(0f, 1f)] public float crowdCheerSmallVolume = 1f;
        [Range(0f, 1f)] public float crowdCheerLargeVolume = 1f;
        [Range(0f, 1f)] public float crowdHomeRunVolume = 1f;
        [Range(0f, 1f), Tooltip("Background reaction: quiet, under the ambient lift.")] public float crowdSighVolume = 0.3f;
        [Range(0f, 1f)] public float crowdApplauseVolume = 1f;
        [Range(0f, 1f), Tooltip("Background reaction: quiet, under the ambient lift.")] public float crowdSurpriseVolume = 0.3f;
        [Range(0f, 1f), Tooltip("Background reaction: quiet, under the ambient lift.")] public float crowdBooVolume = 0.3f;
        [Header("Ambient lift of the background reactions (crowd-audio.md#background-reactions)")]
        [Tooltip("Ambient gain at the lift's peak, in dB.")] public float crowdSurpriseLiftDb = 3f;
        [Tooltip("Ambient pitch at the lift's peak, in percent (+ higher).")] public float crowdSurpriseLiftPitch = 4f;
        [Tooltip("Seconds the lift takes to return.")] public float crowdSurpriseLiftSeconds = 1.5f;
        public float crowdSighLiftDb = 2f;
        public float crowdSighLiftPitch = -4f;
        public float crowdSighLiftSeconds = 2f;
        [Tooltip("A boo's lift holds while its clip plays, then returns.")] public float crowdBooLiftDb = 2f;
        public float crowdBooLiftPitch = -3f;
        public float crowdBooLiftSeconds = 1f;
        [Range(0f, 1f)] public float crowdGameEndVolume = 1f;
        [Tooltip("A batted ball toward fair territory is cheered at the contact: CheerLarge from this exit speed (km/h) within the angles below, else CheerSmall.")] public float crowdStrongHitMinSpeedKmh = 120f;
        [Tooltip("Lowest launch angle of a strong hit, in degrees.")] public float crowdStrongHitMinAngle = 5f;
        [Tooltip("Highest launch angle of a strong hit, in degrees.")] public float crowdStrongHitMaxAngle = 50f;
        [Tooltip("A strong hit from this launch angle (degrees) is a big fly: its catch plays CheerLarge instead of Applause.")] public float crowdBigFlyMinAngle = 15f;
        [Tooltip("A batted-ball play holds the ambient at least at this tension (0-1) from the contact until the pitcher holds the ball, the ball is dead or the next pitch.")]
        [Range(0f, 1f)] public float crowdPlayLevel = 1f;
        [Tooltip("A batted-ball play's excitement ends after this many seconds at most.")] public float crowdPlayMaxSeconds = 20f;
        [Tooltip("A pitcher's throw published within this distance of the pitching plate is a pickoff, in m.")] public float crowdPickoffMoundRadius = 2.5f;

        [Header("Organ interludes (crowd-audio.md#interludes-d8)")]
        public AudioClip[] crowdOrganHalfInningClips = new AudioClip[0];
        [Tooltip("At TIME, and on a walk (with its cheer).")] public AudioClip[] crowdOrganTimeClips = new AudioClip[0];
        public AudioClip[] crowdOrganGameStartClips = new AudioClip[0];
        public AudioClip[] crowdOrganGameEndClips = new AudioClip[0];
        [Tooltip("Short sting on a strikeout that puts the batter out, over the applause.")] public AudioClip[] crowdOrganStrikeoutClips = new AudioClip[0];
        [Tooltip("Sting on a home run (automatic or the umpire's button), over the cheer.")] public AudioClip[] crowdOrganHomeRunClips = new AudioClip[0];
        [Range(0f, 1f)] public float crowdOrganHalfInningVolume = 1f;
        [Range(0f, 1f)] public float crowdOrganTimeVolume = 1f;
        [Range(0f, 1f)] public float crowdOrganGameStartVolume = 1f;
        [Range(0f, 1f)] public float crowdOrganGameEndVolume = 1f;
        [Range(0f, 1f)] public float crowdOrganStrikeoutVolume = 1f;
        [Range(0f, 1f)] public float crowdOrganHomeRunVolume = 1f;
        [Tooltip("Fade-out when play resumes during an interlude, in s.")] public float crowdOrganFadeSeconds = 1f;

        [Header("Automatic knock")]
        [Tooltip("Launch speed that sounds as a full-strength bat contact, in km/h; slower shots are softer and lower.")]
        public float knockHitSoundFullSpeedKmh = 160f;

        [Header("Throw (ThrowAim; docs/development/fielding-system.md#release)")]
        [Tooltip("Distance of the aim markers from the thrower's eye point, in metres.")]
        public float throwAimDistance = 1.5f;
        [Tooltip("Largest aim marker elevation, in degrees.")]
        public float throwMaxAimElevation = 30f;
        [Tooltip("Multiplier on the no-drag marker elevation at the reference speed.")]
        public float throwAimElevationGain = 1.5f;
        [Tooltip("Reference speed for the marker elevation, in km/h.")]
        public float throwReferenceSpeedKmh = 110f;
        [Tooltip("Throw speed at or below the slow arm speed, in km/h.")]
        public float throwMinSpeedKmh = 90f;
        [Tooltip("Throw speed at or above the fast arm speed, in km/h, without the player perk system (with it, the thrower's Ball Speed perk).")]
        public float throwMaxSpeedKmh = 120f;
        [Tooltip("Arm speed (player movement removed) giving the minimum throw speed, in m/s.")]
        public float throwSlowArmSpeed = 5f;
        [Tooltip("Arm speed (player movement removed) giving the maximum throw speed, in m/s.")]
        public float throwFastArmSpeed = 20f;
        [Tooltip("Below this arm speed (player movement removed) a release is not a throw: the ball leaves with the arm's own velocity and no spin, in m/s.")]
        public float throwMinArmSpeed = 2.5f;
        [Tooltip("Largest launch elevation (and depression), in degrees.")]
        public float throwMaxLaunchElevation = 30f;
        [Tooltip("Backspin of a throw, in rpm.")]
        public float throwSpinRpm = 1500f;
        [Tooltip("Arm-ray miss at or below which the smallest control error applies, in metres.")]
        public float throwPerfectAimRadius = 0.15f;
        [Tooltip("Arm-ray miss at or above which the largest control error applies, in metres.")]
        public float throwWildAimRadius = 1f;
        [Tooltip("Smallest control error cone, in degrees. 0: no random error.")]
        public float throwMinErrorDegrees = 0f;
        [Tooltip("Largest control error cone, in degrees. 0: no random error.")]
        public float throwMaxErrorDegrees = 0f;
        [Tooltip("Longest gap between two throwing-controller samples still joined into one motion, in seconds.")]
        public float throwMaxSampleGapSeconds = 0.1f;
        [Tooltip("Below this arm speed the aim ray uses the head direction, in m/s.")]
        public float throwMinDirectionSpeed = 1f;
        [Tooltip("Player throw targets: height of the aimed point above the receiver's feet, in metres.")]
        public float throwReceiverHeight = 1.5f;

        [Header("Throw and catch (Ball)")]
        [Tooltip("Speed of a throw when the scene has no ThrowAim, in km/h.")]
        public float throwFallbackSpeedKmh = 90f;
        [Tooltip("Time after the local player's own release during which their glove cannot catch, in seconds.")]
        public float throwSelfCatchDelay = 0.3f;
        [Tooltip("Multiplier on the glove's catch radius (Catch Radius perk included) when the flight is a throw.")]
        public float throwCatchRadiusMultiplier = 2f;
    }
}
