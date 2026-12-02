using Tsukimi;
using UnityEngine;
using VRC.SDKBase;

// Put this on the colliding Rigidbody, independently of physics observers. The clips, volumes,
// pitches and speed range come from the scene's VVBCConfigRoot (bat.contact, bat.drop), read on
// the first sound (docs/development/config-system.md); without a root the defaults below play
// no clip.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class FeedbackImpactAudioBehaviour : TsukimiBehaviour
{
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
    }

    // Called by the Bat for an impact its owner detected and sent.
    public void PlayRemoteImpact()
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

    public void PlayLocalContact(Vector3 position, float strength, int hands)
    {
        PlayContact(position, strength);
        VRCPlayerApi player = Networking.LocalPlayer;
        if (player == null || !player.IsUserInVR()) return;
        if ((hands & 1) != 0) player.PlayHapticEventInHand(VRC_Pickup.PickupHand.Left, hapticDuration, hapticAmplitude, hapticFrequency);
        if ((hands & 2) != 0) player.PlayHapticEventInHand(VRC_Pickup.PickupHand.Right, hapticDuration, hapticAmplitude, hapticFrequency);
    }

    public void PlayRemoteContact()
    {
        PlayContact(remoteContactPosition, remoteContactStrength);
    }

    private void PlayContact(Vector3 position, float strength)
    {
        if (contactAudio == null) return;
        LoadConfig();
        if (contactClip == null) return;
        strength = Mathf.Clamp01(strength);
        // Contact Audio is a Bat-root child (does not follow Body); place it once at the contact point.
        contactAudio.transform.position = position;
        contactAudio.clip = contactClip;
        contactAudio.volume = ContactVolume(strength);
        contactAudio.pitch = ContactPitch(strength);
        contactAudio.Play();
    }


    private float ContactVolume(float strength)
    {
        return Mathf.Lerp(contactMinVolume, contactMaxVolume, strength);
    }

    private float ContactPitch(float strength)
    {
        return Mathf.Lerp(contactMinPitch, contactMaxPitch, strength);
    }

    public void OnCollisionEnter(Collision collision)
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
