using Tsukimi;
using UnityEngine;
using VRC.SDKBase;

// Put this on the colliding Rigidbody, independently of physics observers. The clips, volumes,
// pitches and speed range come from the scene's VVBCConfigRoot (bat.contact, bat.buntContact,
// bat.criticalContact, bat.drop), read on
// the first sound (docs/development/config-system.md); without a root the defaults below play
// no clip.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class FeedbackImpactAudioBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md). T# cannot share a helper type across
    // module folders, so every profiled Behaviour carries this same block; keep the copies identical.
    // _vvbcNames: component, sync mode, then the events by VvbcBegin index. _vvbcStats: [0] period start,
    // [1] next flush, [2] requests, [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes,
    // then calls, samples, summed seconds and max seconds per event.
    private string[] _vvbcNames = { "FeedbackImpactAudioBehaviour", "none", "PlayRemoteImpact", "PlayRemoteContact", "OnCollisionEnter" };
    private double[] _vvbcStats = new double[8 + 4 * 3];
    // Counts the call; returns the start time when it is timed (sampled events: one call in 16), else -1.
    private double VvbcBegin(int index, bool sampled)
    {
        int k = 8 + 4 * index;
        double calls = _vvbcStats[k] + 1.0;
        _vvbcStats[k] = calls;
        if (sampled && ((int)calls & 15) != 1) return -1.0;
        return Time.realtimeSinceStartupAsDouble;
    }
    private void VvbcEnd(int index, double start)
    {
        if (start < 0.0) return;
        double now = Time.realtimeSinceStartupAsDouble;
        double elapsed = now - start;
        int k = 8 + 4 * index;
        _vvbcStats[k + 1] += 1.0;
        _vvbcStats[k + 2] += elapsed;
        if (elapsed > _vvbcStats[k + 3]) _vvbcStats[k + 3] = elapsed;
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
    // Writes one CPU line per event called in the period (and one NET line), then starts the next period.
    public void _VvbcFlush()
    {
        double now = Time.realtimeSinceStartupAsDouble;
        string head = " t0=" + VvbcFixed(_vvbcStats[0], 3) + " t1=" + VvbcFixed(now, 3) + " component=" + _vvbcNames[0]
            + " obj=" + gameObject.name.Replace(' ', '_') + " id=" + gameObject.GetInstanceID();
        for (int k = 8, i = 2; k < _vvbcStats.Length; k += 4, i++)
        {
            double calls = _vvbcStats[k];
            if (calls <= 0.0) continue;
            double samples = _vvbcStats[k + 1];
            Debug.Log("[VVBC-PROF] type=CPU" + head + " event=" + _vvbcNames[i] + " calls=" + (int)calls
                + " samples=" + (int)samples
                + " avg_us=" + (samples > 0.0 ? VvbcFixed(_vvbcStats[k + 2] / samples * 1000000.0, 1) : "0.0")
                + " max_us=" + VvbcFixed(_vvbcStats[k + 3] * 1000000.0, 1));
            _vvbcStats[k] = 0.0; _vvbcStats[k + 1] = 0.0; _vvbcStats[k + 2] = 0.0; _vvbcStats[k + 3] = 0.0;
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

    // Once, before the first sound: the Body starts inactive and the remote sounds arrive as calls
    // from other Behaviours, so there is no earlier event that always runs.
    private void LoadConfig()
    {
        if (_configLoaded) return;
        _configLoaded = true;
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
        double vvbcStart = VvbcBegin(0, false);
        VvbcBody_PlayRemoteImpact();
        VvbcEnd(0, vvbcStart);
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
        impactAudio.volume = volume;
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
        double vvbcStart = VvbcBegin(1, false);
        VvbcBody_PlayRemoteContact();
        VvbcEnd(1, vvbcStart);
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
        contactAudio.volume = ContactVolume(strength);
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
        double vvbcStart = VvbcBegin(2, false);
        VvbcBody_OnCollisionEnter(collision);
        VvbcEnd(2, vvbcStart);
    }
    private void VvbcBody_OnCollisionEnter(Collision collision)
#else
    public void OnCollisionEnter(Collision collision)
#endif
    {
        if (impactAudio == null) return;
        LoadConfig();
        if (collision == null || collision.contactCount == 0 || impactClip == null ||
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
