using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

// Bounce and flight wind sounds. The clips, volumes, pitch and speed ranges come from the scene's
// VVBCConfigRoot (ball.bounce, ball.wind), read on the first sound
// (docs/development/config-system.md); without a root the defaults below play no clip.
public partial class BallBehaviour
{
    [Header("Bounce Audio")]
    // An empty mask accepts all layers; assign a mask to restrict collisions.
    [Tooltip("Collision layers that produce audio; zero accepts all layers.")] public LayerMask impactLayers;
    [Tooltip("Play only on the local owner when enabled.")] public bool requireLocalOwner;
    [Tooltip("Minimum time between impacts, in seconds.")] public float cooldown = 0.1f;
    private float _nextImpactTime;

    // From VVBCConfigRoot (ball.bounce, ball.wind).
    private bool _audioConfigLoaded;
    private AudioClip impactClip;
    private float minimumSpeed = 0.8f;
    private float maximumSpeed = 10f;
    private float minimumVolume = 0.35f;
    private float maximumVolume = 1f;
    private float pitch = 1f;
    private AudioClip windClip;
    private float windStartSpeed = 20f;
    private float windMaxSpeed = 40f;
    private float windMaxVolume = 0.35f;

    // Once, before the first sound. The root sits outside this folder, so its values are read by
    // name; a value the root does not hold keeps the default.
#if VVBC_PROFILING
    private void LoadAudioConfig()
    {
        double vvbcStart = VvbcBegin(22, false);
        VvbcBody_LoadAudioConfig();
        VvbcEnd(22, vvbcStart);
    }
    private void VvbcBody_LoadAudioConfig()
#else
    private void LoadAudioConfig()
#endif
    {
        if (_audioConfigLoaded) return;
        _audioConfigLoaded = true;
        GameObject rootObject = GameObject.Find(ConfigRootName);
        if (rootObject == null) return;
        UdonBehaviour config = (UdonBehaviour)rootObject.GetComponent(typeof(UdonBehaviour));
        if (config == null) return;
        impactClip = (AudioClip)config.GetProgramVariable("ballBounceClip");
        minimumSpeed = ConfigFloat(config, "ballBounceMinimumSpeed", minimumSpeed);
        maximumSpeed = ConfigFloat(config, "ballBounceMaximumSpeed", maximumSpeed);
        minimumVolume = ConfigFloat(config, "ballBounceMinimumVolume", minimumVolume);
        maximumVolume = ConfigFloat(config, "ballBounceMaximumVolume", maximumVolume);
        pitch = ConfigFloat(config, "ballBouncePitch", pitch);
        windClip = (AudioClip)config.GetProgramVariable("ballWindClip");
        windStartSpeed = ConfigFloat(config, "ballWindStartSpeed", windStartSpeed);
        windMaxSpeed = ConfigFloat(config, "ballWindMaxSpeed", windMaxSpeed);
        windMaxVolume = ConfigFloat(config, "ballWindMaxVolume", windMaxVolume);
    }

    private const string ConfigRootName = "VVBCConfigRoot";

    private static float ConfigFloat(UdonBehaviour config, string name, float fallback)
    {
        object value = config.GetProgramVariable(name);
        return value != null ? (float)value : fallback;
    }

#if VVBC_PROFILING
    private void PlayImpact(Collision collision)
    {
        double vvbcStart = VvbcBegin(23, false);
        VvbcBody_PlayImpact(collision);
        VvbcEnd(23, vvbcStart);
    }
    private void VvbcBody_PlayImpact(Collision collision)
#else
    private void PlayImpact(Collision collision)
#endif
    {
        if (impactAudio == null) return;
        LoadAudioConfig();
        if (collision == null || collision.contactCount == 0 || impactClip == null ||
            Time.time < _nextImpactTime || (impactLayers.value != 0 &&
            (impactLayers.value & (1 << collision.gameObject.layer)) == 0)) return;
        if (requireLocalOwner && !IsLocalOwner()) return;
        ContactPoint point = collision.GetContact(0);
        float speed = Mathf.Abs(Vector3.Dot(collision.relativeVelocity, point.normal));
        float volume = ImpactVolume(speed, minimumSpeed, maximumSpeed, minimumVolume, maximumVolume);
        if (speed < minimumSpeed) return;
        _nextImpactTime = Time.time + Mathf.Max(0f, cooldown);
        impactAudio.clip = impactClip;
        impactAudio.pitch = pitch;
        impactAudio.volume = volume;
        impactAudio.Play();
    }

    private float ImpactVolume(float speed, float minimum, float maximum, float lowVolume, float highVolume)
    {
        if (speed < minimum) return 0f;
        if (maximum <= minimum) return highVolume;
        return Mathf.Lerp(lowVolume, highVolume, (speed - minimum) / (maximum - minimum));
    }

    // Wind playback is one-shot until reset.
#if VVBC_PROFILING
    private void UpdateWind()
    {
        double vvbcStart = VvbcBegin(24, false);
        VvbcBody_UpdateWind();
        VvbcEnd(24, vvbcStart);
    }
    private void VvbcBody_UpdateWind()
#else
    private void UpdateWind()
#endif
    {
        if (windAudio == null) return;
        if (!_audioConfigLoaded) LoadAudioConfig();
        if (!flying || body == null || windClip == null)
        { if (windAudio.isPlaying) windAudio.Stop(); windAudio.volume = 0f; return; }
        float volume = WindVolume(body.velocity.magnitude, windStartSpeed, windMaxSpeed, windMaxVolume);
        windAudio.volume = volume;
        if (volume > 0f && !windAudio.isPlaying && windAudio.clip != windClip)
        { windAudio.clip = windClip; windAudio.Play(); }
    }

    private float WindVolume(float speed, float start, float maximum, float volume)
    {
        if (maximum <= start) return speed >= start ? volume : 0f;
        return Mathf.Clamp01((speed - start) / (maximum - start)) * volume;
    }

    private void StopBallAudio()
    {
        if (windAudio != null) { windAudio.Stop(); windAudio.volume = 0f; windAudio.clip = null; }
        if (impactAudio != null) impactAudio.Stop();
    }
}
