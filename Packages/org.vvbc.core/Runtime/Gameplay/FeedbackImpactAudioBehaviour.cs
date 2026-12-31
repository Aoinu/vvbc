using Tsukimi;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

// Put this on the colliding Rigidbody, independently of physics observers. The clips, volumes,
// pitches and speed range come from the scene's VVBCConfigRoot (bat.contact, bat.buntContact,
// bat.criticalContact, bat.drop), read on
// the first sound (docs/development/config-system.md); without a root the defaults below play
// no clip.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class FeedbackImpactAudioBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "FeedbackImpactAudioBehaviour", "none" };
    private double[] _vvbcStats = new double[14];
    private int _vvbcDepth;
    private double _vvbcWeight;
    // Counts an outermost call; returns the start time when it is timed (sampled events: one call in 16), else -1.
    private double VvbcBegin(bool sampled)
    {
        _vvbcDepth++;
        if (_vvbcDepth > 1) return -1.0;
        _vvbcStats[8] += 1.0;
        _vvbcWeight = 1.0;
        if (sampled)
        {
            double count = _vvbcStats[13] + 1.0;
            _vvbcStats[13] = count;
            if (((int)count & 15) != 1) return -1.0;
            _vvbcWeight = 16.0;
        }
        return Time.realtimeSinceStartupAsDouble;
    }
    private void VvbcEnd(double start)
    {
        _vvbcDepth--;
        if (start < 0.0) return;
        double now = Time.realtimeSinceStartupAsDouble;
        double elapsed = now - start;
        _vvbcStats[9] += 1.0;
        _vvbcStats[10] += elapsed;
        _vvbcStats[11] += elapsed * _vvbcWeight;
        if (elapsed > _vvbcStats[12]) _vvbcStats[12] = elapsed;
        if (_vvbcStats[1] == 0.0)
        {
            // First period: spread the flushes of Behaviours that start in the same frame.
            _vvbcStats[0] = start;
            _vvbcStats[1] = now + 10.0 + (now * 100000.0) % 10.0;
        }
        else if (now >= _vvbcStats[1])
        {
            // Log one frame later, outside every measured interval.
            _vvbcStats[1] = now + 10.0;
            SendCustomEventDelayedFrames(nameof(_VvbcFlush), 1);
        }
    }
    // Writes one CPU line for the component (and one NET line), then starts the next period.
    public void _VvbcFlush()
    {
        double now = Time.realtimeSinceStartupAsDouble;
        string head = " t0=" + VvbcFixed(_vvbcStats[0], 3) + " t1=" + VvbcFixed(now, 3) + " component=" + _vvbcNames[0]
            + " obj=" + gameObject.name.Replace(' ', '_') + " id=" + gameObject.GetInstanceID();
        double calls = _vvbcStats[8];
        if (calls > 0.0)
        {
            Debug.Log("[VVBC-PROF] type=CPU" + head + " calls=" + (int)calls + " samples=" + (int)_vvbcStats[9]
                + " total_ms=" + VvbcFixed(_vvbcStats[11] * 1000.0, 3)
                + " avg_us=" + VvbcFixed(_vvbcStats[11] / calls * 1000000.0, 1)
                + " max_us=" + VvbcFixed(_vvbcStats[12] * 1000000.0, 1));
            for (int k = 8; k < 13; k++) _vvbcStats[k] = 0.0;
        }
        _vvbcStats[0] = now;
        _vvbcStats[1] = now + 10.0;
    }
    // Culture-independent fixed-point text (a client locale may use a decimal comma).
    private static string VvbcFixed(double value, int digits)
    {
        long scale = digits >= 3 ? 1000L : digits == 2 ? 100L : 10L;
        bool negative = value < 0.0;
        long scaled = (long)((negative ? -value : value) * scale + 0.5);
        long whole = scaled / scale;
        string fraction = ((int)(scaled - whole * scale)).ToString();
        while (fraction.Length < digits) fraction = "0" + fraction;
        return (negative ? "-" : "") + ((int)whole).ToString() + "." + fraction;
    }
#endif
    public AudioSource impactAudio;
    // An empty mask accepts all layers; assign a mask to restrict collisions.
    public LayerMask impactLayers;
    public bool requireLocalOwner;
    public float cooldown = 0.2f;
    // Optional: the owning Bat relays the owner's impacts to the other players. With a Bat the
    // impact is detected only by the Body owner, whatever requireLocalOwner says.
    public BatBehaviour bat;
    [Header("Bat Contact")]
    public AudioSource contactAudio;
    public float hapticDuration = 0.08f;
    public float hapticAmplitude = 0.5f;
    public float hapticFrequency = 0.5f;
    [HideInInspector] public float remoteContactStrength;
    [HideInInspector] public float remoteContactSpeedKmh;
    [HideInInspector] public bool remoteContactBunt;
    [HideInInspector] public Vector3 remoteContactPosition;
    [HideInInspector] public float remoteImpactVolume;
    [HideInInspector] public Vector3 remoteImpactPosition;
    private float _nextImpactTime;

    // From VVBCConfigRoot (bat.drop, bat.contact).
    private bool _configLoaded;
    private AudioClip impactClip;
    private float minimumSpeed = 1f;
    private float maximumSpeed = 10f;
    private float minimumVolume = 0.35f;
    private float maximumVolume = 1f;
    private float pitch = 1f;
    private AudioClip contactClip;
    private float contactMinVolume = 0.45f;
    private float contactMaxVolume = 1f;
    private float contactMinPitch = 0.8f;
    private float contactMaxPitch = 1.2f;
    private AudioClip buntContactClip;
    private AudioClip criticalContactClip;
    private float criticalContactSpeedKmh = 150f;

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

    // Once, before the first sound: the Body starts inactive and the remote sounds arrive as calls
    // from other Behaviours, so there is no earlier event that always runs.
    private void LoadConfig()
    {
        if (_configLoaded) return;
        _configLoaded = true;
        FindSoundSettings();
        GameObject rootObject = GameObject.Find(VVBCConfigRootBehaviour.ObjectName);
        if (rootObject == null) return;
        VVBCConfigRootBehaviour config = rootObject.GetComponent<VVBCConfigRootBehaviour>();
        if (config == null) return;
        impactClip = config.batDropClip;
        minimumSpeed = config.batDropMinimumSpeed;
        maximumSpeed = config.batDropMaximumSpeed;
        minimumVolume = config.batDropMinimumVolume;
        maximumVolume = config.batDropMaximumVolume;
        pitch = config.batDropPitch;
        contactClip = config.batContactClip;
        contactMinVolume = config.batContactMinVolume;
        contactMaxVolume = config.batContactMaxVolume;
        contactMinPitch = config.batContactMinPitch;
        contactMaxPitch = config.batContactMaxPitch;
        buntContactClip = config.batBuntContactClip;
        criticalContactClip = config.batCriticalContactClip;
        criticalContactSpeedKmh = config.batCriticalContactSpeedKmh;
    }

    // Called by the Bat for an impact its owner detected and sent.
#if VVBC_PROFILING
    public void PlayRemoteImpact()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_PlayRemoteImpact();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_PlayRemoteImpact()
#else
    public void PlayRemoteImpact()
#endif
    {
        PlayImpact(remoteImpactPosition, remoteImpactVolume);
    }

    private void PlayImpact(Vector3 position, float volume)
    {
        if (impactAudio == null) return;
        LoadConfig();
        if (impactClip == null) return;
        // A spatial source placed once at the collision point.
        impactAudio.transform.position = position;
        impactAudio.clip = impactClip;
        impactAudio.pitch = pitch;
        impactAudio.volume = volume * PlayVolume();
        impactAudio.Play();
    }

    // speedKmh is the batted ball's launch speed.
    public void PlayLocalContact(Vector3 position, float strength, float speedKmh, bool bunt, int hands)
    {
        PlayContact(position, strength, speedKmh, bunt);
        VRCPlayerApi player = Networking.LocalPlayer;
        if (player == null || !player.IsUserInVR()) return;
        if ((hands & 1) != 0) player.PlayHapticEventInHand(VRC_Pickup.PickupHand.Left, hapticDuration, hapticAmplitude, hapticFrequency);
        if ((hands & 2) != 0) player.PlayHapticEventInHand(VRC_Pickup.PickupHand.Right, hapticDuration, hapticAmplitude, hapticFrequency);
    }

#if VVBC_PROFILING
    public void PlayRemoteContact()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_PlayRemoteContact();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_PlayRemoteContact()
#else
    public void PlayRemoteContact()
#endif
    {
        PlayContact(remoteContactPosition, remoteContactStrength, remoteContactSpeedKmh, remoteContactBunt);
    }

    private void PlayContact(Vector3 position, float strength, float speedKmh, bool bunt)
    {
        if (contactAudio == null) return;
        LoadConfig();
        AudioClip clip = ContactClip(speedKmh, bunt);
        if (clip == null) return;
        strength = Mathf.Clamp01(strength);
        // Contact Audio is a Bat-root child (does not follow Body); place it once at the contact point.
        contactAudio.transform.position = position;
        contactAudio.clip = clip;
        contactAudio.volume = ContactVolume(strength) * PlayVolume();
        // The Bunt and critical clips are recorded for their case and play at their own pitch.
        contactAudio.pitch = clip == contactClip ? ContactPitch(strength) : 1f;
        contactAudio.Play();
    }

    // A Bunt uses the Bunt clip; any other contact at or above the critical launch speed uses the
    // critical clip; an empty special clip falls back to the normal contact clip.
    private AudioClip ContactClip(float speedKmh, bool bunt)
    {
        int kind = ContactKind(speedKmh, bunt);
        if (kind == BuntContact && buntContactClip != null) return buntContactClip;
        if (kind == CriticalContact && criticalContactClip != null) return criticalContactClip;
        return contactClip;
    }

    private const int NormalContact = 0, BuntContact = 1, CriticalContact = 2;

    private int ContactKind(float speedKmh, bool bunt)
    {
        if (bunt) return BuntContact;
        return speedKmh >= criticalContactSpeedKmh ? CriticalContact : NormalContact;
    }


    private float ContactVolume(float strength)
    {
        return Mathf.Lerp(contactMinVolume, contactMaxVolume, strength);
    }

    private float ContactPitch(float strength)
    {
        return Mathf.Lerp(contactMinPitch, contactMaxPitch, strength);
    }

#if VVBC_PROFILING
    public void OnCollisionEnter(Collision collision)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_OnCollisionEnter(collision);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_OnCollisionEnter(Collision collision)
#else
    public void OnCollisionEnter(Collision collision)
#endif
    {
        if (impactAudio == null) return;
        LoadConfig();
        // A protected object (a player, an avatar, a user's Item) reports no GameObject.
        if (collision == null || !Utilities.IsValid(collision.gameObject) || collision.contactCount == 0 || impactClip == null ||
            Time.time < _nextImpactTime || (impactLayers.value != 0 &&
            (impactLayers.value & (1 << collision.gameObject.layer)) == 0)) return;
        if ((requireLocalOwner || bat != null) &&
            (Networking.LocalPlayer == null || !Networking.IsOwner(Networking.LocalPlayer, gameObject))) return;
        ContactPoint point = collision.GetContact(0);
        float speed = Mathf.Abs(Vector3.Dot(collision.relativeVelocity, point.normal));
        float volume = ImpactVolume(speed, minimumSpeed, maximumSpeed, minimumVolume, maximumVolume);
        if (speed < minimumSpeed) return;
        _nextImpactTime = Time.time + Mathf.Max(0f, cooldown);
        PlayImpact(point.point, volume);
        if (bat != null) bat.SendImpact(point.point, volume);
    }

    private float ImpactVolume(float speed, float minimum, float maximum, float lowVolume, float highVolume)
    {
        if (speed < minimum) return 0f;
        if (maximum <= minimum) return highVolume;
        return Mathf.Lerp(lowVolume, highVolume, (speed - minimum) / (maximum - minimum));
    }
}
