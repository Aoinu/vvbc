using UnityEditor;
using UnityEngine;

namespace VVBC.Editor
{
    // The canonical common VVBC settings (docs/development/config-system.md). The Editor bakes them
    // into each scene's VVBCConfigRoot; nothing reads this asset at runtime.
    //
    // Every AudioClip and float field below is baked into the VVBCConfigRoot field of the same
    // name, so the names are part of that contract. The package default asset applies to every
    // scene that no other asset lists in `scenes`; a project asset lists the scenes it replaces the
    // default for (one asset per scene).
    [CreateAssetMenu(fileName = "VVBC Config", menuName = "VVBC/Config Asset")]
    public sealed class VVBCConfigAsset : ScriptableObject
    {
        [Tooltip("Scenes baked from this asset instead of the package default. A scene may be listed by one asset only. Ignored on the package default asset.")]
        public SceneAsset[] scenes = new SceneAsset[0];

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

        [Header("Crowd effects (umpire console)")]
        public AudioClip crowdCheerClip;
        public AudioClip crowdGroanClip;
        public AudioClip crowdApplauseClip;
        [Tooltip("Played on every client at a home run (no umpire call), and by the console's HOMER effect. Empty = silent.")]
        public AudioClip crowdHomeRunClip;
        [Range(0f, 1f)] public float crowdCheerVolume = 1f;
        [Range(0f, 1f)] public float crowdGroanVolume = 1f;
        [Range(0f, 1f)] public float crowdApplauseVolume = 1f;
        [Range(0f, 1f)] public float crowdHomeRunVolume = 1f;

        [Header("Automatic knock")]
        [Tooltip("Launch speed that sounds as a full-strength bat contact, in km/h; slower shots are softer and lower.")]
        public float knockHitSoundFullSpeedKmh = 160f;
    }
}
