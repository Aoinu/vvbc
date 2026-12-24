using Tsukimi;
using UnityEngine;

// The scene's copy of the common VVBC settings (docs/development/config-system.md). One per scene,
// on an active root GameObject named VVBCConfigRoot that is not a prefab instance, as its only
// UdonBehaviour. Every value is baked into it by the Editor from the scene's VVBC config asset
// (on scene save, entering Play mode, and through the save before a VRChat build); it is never
// edited by hand. Readers find it by name on first use and copy what they need: Behaviours in
// this folder read the fields by type, Behaviours in subfolders with GetProgramVariable, using
// these field names.
//
// No field has an initializer: a computed initializer would run at the first event and replace
// the baked value, and an unbaked root then reads as empty (no clips, zero volumes).
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class VVBCConfigRootBehaviour : TsukimiBehaviour
{
    public const string ObjectName = "VVBCConfigRoot";

    [Header("Local bat swing")]
    public AudioClip batSwingClip;
    public float batSwingVolume;
    [Header("Bat contact")]
    public AudioClip batContactClip;
    public float batContactMinVolume;
    public float batContactMaxVolume;
    public float batContactMinPitch;
    public float batContactMaxPitch;
    public AudioClip batBuntContactClip;
    public AudioClip batCriticalContactClip;
    public float batCriticalContactSpeedKmh;

    [Header("Bat drop")]
    public AudioClip batDropClip;
    public float batDropMinimumSpeed;
    public float batDropMaximumSpeed;
    public float batDropMinimumVolume;
    public float batDropMaximumVolume;
    public float batDropPitch;

    [Header("Ball bounce")]
    public AudioClip ballBounceClip;
    public float ballBounceMinimumSpeed;
    public float ballBounceMaximumSpeed;
    public float ballBounceMinimumVolume;
    public float ballBounceMaximumVolume;
    public float ballBouncePitch;

    [Header("Ball wind")]
    public AudioClip ballWindClip;
    public float ballWindStartSpeed;
    public float ballWindMaxSpeed;
    public float ballWindMaxVolume;

    [Header("Glove catch")]
    public AudioClip gloveCatchClip;
    public AudioClip gloveFastPitchCatchClip;
    public float gloveFastPitchThresholdKmh;
    public float gloveCatchSlowSpeedKmh;
    public float gloveCatchFastSpeedKmh;
    public float gloveCatchMinVolume;
    public float gloveCatchMaxVolume;
    public float gloveCatchMinPitch;
    public float gloveCatchMaxPitch;

    [Header("Tag contact")]
    public AudioClip tagContactClip;
    public float tagContactVolume;

    [Header("Umpire calls")]
    public AudioClip umpirePlayClip;
    public AudioClip umpirePlayBallClip;
    public AudioClip umpireBallClip;
    public AudioClip umpireStrikeClip;
    public AudioClip umpireStrikeThreeClip;
    public AudioClip umpireFoulClip;
    public AudioClip umpireFairClip;
    public AudioClip umpireOutClip;
    public AudioClip umpireSafeClip;
    public AudioClip umpireTimeClip;
    public AudioClip umpireWalkClip;
    public AudioClip umpireHitByPitchClip;
    public float umpirePlayVolume;
    public float umpirePlayBallVolume;
    public float umpireBallVolume;
    public float umpireStrikeVolume;
    public float umpireStrikeThreeVolume;
    public float umpireFoulVolume;
    public float umpireFairVolume;
    public float umpireOutVolume;
    public float umpireSafeVolume;
    public float umpireTimeVolume;
    public float umpireWalkVolume;
    public float umpireHitByPitchVolume;

    [Header("Umpire review")]
    public AudioClip umpireReviewClip;
    public float umpireReviewVolume;

    [Header("Umpire call effects")]
    public Color umpireEffectOutColor;
    public Color umpireEffectSafeColor;
    public float umpireEffectEmission;
    public float umpireEffectTextHeight;
    public float umpireEffectTextSize;
    public float umpireEffectTextSeconds;
    public float umpireEffectBarrierHeight;
    public float umpireEffectBarrierRadius;
    public float umpireEffectBarrierSeconds;
    public float umpireEffectShatterDelay;

    [Header("Crowd (CrowdBehaviour)")]
    public AudioClip crowdAmbientBaseClip;
    public AudioClip crowdAmbientExcitedClip;
    public float crowdAmbientBaseQuietVolume;
    public float crowdAmbientBaseLoudVolume;
    public float crowdAmbientExcitedMaxVolume;
    public float crowdAmbientFadeSeconds;
    public float crowdDuckVolume;
    public float crowdTensionBase;
    public float crowdTensionLate;
    public float crowdTensionClose;
    public float crowdTensionRunners;
    public float crowdTensionCount;
    public float crowdTensionTwoOuts;
    public float crowdTensionWalkOff;
    public float crowdTensionBetweenInnings;
    public float crowdTensionPreGame;
    public float crowdTensionPostGame;
    public float crowdTensionPractice;
    public float crowdTensionPostGameSeconds;
    public AudioClip[] crowdCheerSmallClips;
    public AudioClip[] crowdCheerLargeClips;
    public AudioClip[] crowdHomeRunClips;
    public AudioClip[] crowdSighClips;
    public AudioClip[] crowdApplauseClips;
    public AudioClip[] crowdSurpriseClips;
    public AudioClip[] crowdBooClips;
    public AudioClip[] crowdGameEndClips;
    public float crowdCheerSmallVolume;
    public float crowdCheerLargeVolume;
    public float crowdHomeRunVolume;
    public float crowdSighVolume;
    public float crowdApplauseVolume;
    public float crowdSurpriseVolume;
    public float crowdBooVolume;
    public float crowdSurpriseLiftDb;
    public float crowdSurpriseLiftPitch;
    public float crowdSurpriseLiftSeconds;
    public float crowdSighLiftDb;
    public float crowdSighLiftPitch;
    public float crowdSighLiftSeconds;
    public float crowdBooLiftDb;
    public float crowdBooLiftPitch;
    public float crowdBooLiftSeconds;
    public float crowdGameEndVolume;
    public float crowdStrongHitMinSpeedKmh;
    public float crowdStrongHitMinAngle;
    public float crowdStrongHitMaxAngle;
    public float crowdBigFlyMinAngle;
    public float crowdPlayLevel;
    public float crowdPlayMaxSeconds;
    public float crowdPickoffMoundRadius;
    public AudioClip[] crowdOrganHalfInningClips;
    public AudioClip[] crowdOrganTimeClips;
    public AudioClip[] crowdOrganGameStartClips;
    public AudioClip[] crowdOrganGameEndClips;
    public AudioClip[] crowdOrganStrikeoutClips;
    public AudioClip[] crowdOrganHomeRunClips;
    public float crowdOrganHalfInningVolume;
    public float crowdOrganTimeVolume;
    public float crowdOrganGameStartVolume;
    public float crowdOrganGameEndVolume;
    public float crowdOrganStrikeoutVolume;
    public float crowdOrganHomeRunVolume;
    public float crowdOrganFadeSeconds;

    [Header("Automatic knock")]
    public float knockHitSoundFullSpeedKmh;

    [Header("Throw (ThrowAim)")]
    public float throwAimDistance;
    public float throwMaxAimElevation;
    public float throwAimElevationGain;
    public float throwReferenceSpeedKmh;
    public float throwMinSpeedKmh;
    public float throwMaxSpeedKmh;
    public float throwSlowArmSpeed;
    public float throwFastArmSpeed;
    public float throwMinArmSpeed;
    public float throwMaxLaunchElevation;
    public float throwSpinRpm;
    public float throwPerfectAimRadius;
    public float throwWildAimRadius;
    public float throwMinErrorDegrees;
    public float throwMaxErrorDegrees;
    public float throwMaxSampleGapSeconds;
    public float throwMinDirectionSpeed;
    public float throwReceiverHeight;

    [Header("Throw and catch (Ball)")]
    public float throwFallbackSpeedKmh;
    public float throwSelfCatchDelay;
    public float throwCatchRadiusMultiplier;
}
