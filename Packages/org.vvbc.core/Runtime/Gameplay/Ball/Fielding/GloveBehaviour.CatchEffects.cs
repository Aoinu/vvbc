using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

// Catch sound and haptics. The Ball decides that a catch happened and passes the catch
// position, the ball speed just before the catch and whether that flight was a pitch.
// Sound plays from a source that does not move with Mount or the ball; haptics only on
// the catcher's own client. Nothing here is synced or runs outside a catch. The clips, the
// fast-pitch threshold and the volume and pitch ranges come from the scene's VVBCConfigRoot
// (glove.catch, glove.fastPitchCatch), read on the first catch
// (docs/development/config-system.md); without a root the defaults below play no clip.
public partial class GloveBehaviour
{
    [Header("Catch Sound")]
    [Tooltip("3D AudioSources placed once at the catch point; not under Mount. Only an idle source is used, so a playing sound never moves. Spatial Blend, distances and rolloff are set on each source.")]
    public AudioSource[] catchAudioSources;

    // From VVBCConfigRoot. normalCatchClip: hits, throws, slower pitches and unknown flights (none =
    // no catch sound). fastPitchCatchClip: a pitch at or above fastPitchThresholdKmh (none = the
    // normal clip). Volume and pitch move from the Min to the Max values between
    // catchSlowSpeedKmh and catchFastSpeedKmh.
    private bool _catchConfigLoaded;
    private AudioClip normalCatchClip;
    private AudioClip fastPitchCatchClip;
    private float fastPitchThresholdKmh = 130f;
    private float catchSlowSpeedKmh = 30f;
    private float catchFastSpeedKmh = 150f;
    private float catchMinVolume = 0.35f;
    private float catchMaxVolume = 1f;
    private float catchMinPitch = 0.9f;
    private float catchMaxPitch = 1.1f;

    [Header("Catch Haptics")]
    [Tooltip("Vibrate the glove-hand controller of the local catcher in VR. Default on.")]
    public bool catchHaptics = true;
    [Range(0f, 0.5f), Tooltip("Vibration length, in seconds. Default 0.05.")] public float catchHapticDuration = 0.05f;
    [Range(0f, 1f), Tooltip("Vibration strength. Default 0.3.")] public float catchHapticAmplitude = 0.3f;
    [Range(0f, 320f), Tooltip("Vibration frequency passed to PlayHapticEventInHand. Default 0.5, as for bat contact.")]
    public float catchHapticFrequency = 0.5f;

    private const float MinCatchPitch = 0.5f;
    private const float MaxCatchPitch = 2f;
    private const float MaxCatchHapticDuration = 0.5f;
    private const float MaxCatchHapticFrequency = 320f;
    private int _nextCatchAudio;

    // Diagnostics: sounds started and haptic events requested on this client.
    [HideInInspector] public int catchSoundsPlayed;
    [HideInInspector] public int catchHapticsPlayed;

    // speedMetersPerSecond below zero means unknown: the slow settings and the normal clip.
    // position is the catch position the Ball judged; a remote catch sounds at this glove instead.
    public void PlayCatch(Vector3 position, float speedMetersPerSecond, bool pitch, bool local)
    {
        if (catchAudioSources != null && catchAudioSources.Length > 0) LoadCatchConfig();
        float speedKmh = CatchSpeedKmh(speedMetersPerSecond);
        bool gloveShown = !local && equipped && socket != null;
        Vector3 soundPosition = CatchSoundPosition(local, gloveShown, gloveShown ? socket.position : position, position);
        PlayCatchSound(CatchClip(pitch, speedKmh), soundPosition, CatchVolume(speedKmh), CatchPitch(speedKmh));
        if (local) PlayCatchHaptics();
    }

    // The personal volume of the play sounds (docs/development/crowd-audio.md#personal-volume-d6), 0-1. The
    // settings sit outside this folder, so the value is read by name; without them the sounds are unscaled.
    private const string SoundSettingsName = "VVBCSoundSettings";
    private UdonBehaviour _soundSettings;

    private void FindSoundSettings()
    {
        GameObject settingsObject = GameObject.Find(SoundSettingsName);
        if (settingsObject != null) _soundSettings = (UdonBehaviour)settingsObject.GetComponent(typeof(UdonBehaviour));
    }

    private float PlayVolume()
    {
        if (_soundSettings == null) return 1f;
        object value = _soundSettings.GetProgramVariable("playVolume");
        return value != null ? (float)value : 1f;
    }

    // Once, before the first catch sound. The root sits outside this folder, so its values are
    // read by name; a value the root does not hold keeps the default.
    private void LoadCatchConfig()
    {
        if (_catchConfigLoaded) return;
        _catchConfigLoaded = true;
        FindSoundSettings();
        GameObject rootObject = GameObject.Find(ConfigRootName);
        if (rootObject == null) return;
        UdonBehaviour config = (UdonBehaviour)rootObject.GetComponent(typeof(UdonBehaviour));
        if (config == null) return;
        normalCatchClip = (AudioClip)config.GetProgramVariable("gloveCatchClip");
        fastPitchCatchClip = (AudioClip)config.GetProgramVariable("gloveFastPitchCatchClip");
        fastPitchThresholdKmh = ConfigFloat(config, "gloveFastPitchThresholdKmh", fastPitchThresholdKmh);
        catchSlowSpeedKmh = ConfigFloat(config, "gloveCatchSlowSpeedKmh", catchSlowSpeedKmh);
        catchFastSpeedKmh = ConfigFloat(config, "gloveCatchFastSpeedKmh", catchFastSpeedKmh);
        catchMinVolume = ConfigFloat(config, "gloveCatchMinVolume", catchMinVolume);
        catchMaxVolume = ConfigFloat(config, "gloveCatchMaxVolume", catchMaxVolume);
        catchMinPitch = ConfigFloat(config, "gloveCatchMinPitch", catchMinPitch);
        catchMaxPitch = ConfigFloat(config, "gloveCatchMaxPitch", catchMaxPitch);
    }

    private const string ConfigRootName = "VVBCConfigRoot";

    private static float ConfigFloat(UdonBehaviour config, string name, float fallback)
    {
        object value = config.GetProgramVariable(name);
        return value != null ? (float)value : fallback;
    }

    // A local catch sounds at the judged catch position. A remote catch sounds at the socket of
    // the glove this client shows, where the ball is put, since the catcher's judged position can
    // be far from that glove (avatar pose latency, a different flight). Before the glove is shown,
    // or for a non-finite socket position, the judged position is used.
    public static Vector3 CatchSoundPosition(bool local, bool gloveShown, Vector3 socketPosition, Vector3 catchPosition)
    {
        if (local || !gloveShown) return catchPosition;
        return FieldingMath.Finite(socketPosition.x) && FieldingMath.Finite(socketPosition.y) &&
            FieldingMath.Finite(socketPosition.z) ? socketPosition : catchPosition;
    }

    // A speed that is negative, NaN or infinite is treated as 0 km/h.
    public static float CatchSpeedKmh(float speedMetersPerSecond)
    {
        float speedKmh = speedMetersPerSecond * 3.6f;
        return speedKmh >= 0f && speedKmh <= float.MaxValue ? speedKmh : 0f;
    }

    public const int CatchClipNone = 0;
    public const int CatchClipNormal = 1;
    public const int CatchClipFastPitch = 2;

    public AudioClip CatchClip(bool pitch, float speedKmh)
    {
        int choice = CatchClipChoice(pitch, speedKmh, fastPitchCatchClip != null, normalCatchClip != null);
        if (choice == CatchClipFastPitch) return fastPitchCatchClip;
        return choice == CatchClipNormal ? normalCatchClip : null;
    }

    // Only a pitch at or above the threshold uses the fast-pitch clip; everything else, and a
    // missing fast-pitch clip, uses the normal clip; without a normal clip nothing plays.
    public int CatchClipChoice(bool pitch, float speedKmh, bool hasFastPitchClip, bool hasNormalClip)
    {
        if (pitch && hasFastPitchClip && speedKmh >= fastPitchThresholdKmh) return CatchClipFastPitch;
        return hasNormalClip ? CatchClipNormal : CatchClipNone;
    }

    public float CatchVolume(float speedKmh)
    {
        return Mathf.Clamp01(SafeLevel(CatchLevel(speedKmh, catchMinVolume, catchMaxVolume), 0f));
    }

    public float CatchPitch(float speedKmh)
    {
        return Mathf.Clamp(SafeLevel(CatchLevel(speedKmh, catchMinPitch, catchMaxPitch), 1f), MinCatchPitch, MaxCatchPitch);
    }

    private float CatchLevel(float speedKmh, float low, float high)
    {
        return Mathf.Lerp(low, high, Mathf.InverseLerp(catchSlowSpeedKmh, catchFastSpeedKmh, speedKmh));
    }

    private float SafeLevel(float value, float fallback)
    {
        return FieldingMath.Finite(value) ? value : fallback;
    }

    private void PlayCatchSound(AudioClip clip, Vector3 position, float volume, float pitch)
    {
        if (clip == null || !FieldingMath.Finite(position.x) || !FieldingMath.Finite(position.y) ||
            !FieldingMath.Finite(position.z)) return;
        AudioSource source = IdleCatchAudio();
        if (source == null) return;
        source.transform.position = position;
        source.clip = clip;
        source.volume = volume * PlayVolume();
        source.pitch = pitch;
        source.Play();
        catchSoundsPlayed++;
    }

    // The next idle source in turn; none when every source is still playing.
    private AudioSource IdleCatchAudio()
    {
        if (catchAudioSources == null) return null;
        int count = catchAudioSources.Length;
        for (int i = 0; i < count; i++)
        {
            int index = (_nextCatchAudio + i) % count;
            AudioSource source = catchAudioSources[index];
            if (source == null || source.isPlaying) continue;
            _nextCatchAudio = (index + 1) % count;
            return source;
        }
        return null;
    }

    // The glove is worn on the hand opposite the throwing hand.
    public static VRC_Pickup.PickupHand GloveHapticHand(int throwingHand)
    {
        return throwingHand == HandLeft ? VRC_Pickup.PickupHand.Right : VRC_Pickup.PickupHand.Left;
    }

    private void PlayCatchHaptics()
    {
        if (!catchHaptics || !_isLocalOwner) return;
        VRCPlayerApi player = Networking.LocalPlayer;
        if (!Utilities.IsValid(player) || !player.IsUserInVR()) return;
        player.PlayHapticEventInHand(GloveHapticHand(throwHand),
            Mathf.Clamp(SafeLevel(catchHapticDuration, 0f), 0f, MaxCatchHapticDuration),
            Mathf.Clamp01(SafeLevel(catchHapticAmplitude, 0f)),
            Mathf.Clamp(SafeLevel(catchHapticFrequency, 0f), 0f, MaxCatchHapticFrequency));
        catchHapticsPlayed++;
    }
}
