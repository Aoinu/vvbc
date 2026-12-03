using Tsukimi;
using UnityEngine;
using VRC.SDK3.UdonNetworkCalling;
using VRC.SDKBase;
using VRC.Udon;
using VRC.Udon.Common.Interfaces;

// Crowd effects the umpire fires from the console (docs/development/umpire-console.md#effects):
// cheer, groan, applause (2D sounds on one channel) and fireworks (an interface only).
//
// The umpire's press is sent to everyone as a network event; each client plays it when the
// sender is the umpire as that client knows it. One AudioSource, 2D (no distance fall-off, no
// direction): a new effect stops the one playing and starts its own clip. Umpire calls have their
// own source (UmpireCallBehaviour) and are never cut by an effect. Fireworks send
// "_OnFireworks" to fireworksReceivers (none = nothing happens); the world places and runs them.
// Nothing is synced: a player who joins later hears nothing of the past.
[UdonBehaviourSyncMode(BehaviourSyncMode.NoVariableSync)]
public partial class MatchPresentationBehaviour : TsukimiBehaviour
{
    public const int EffectNone = 0;
    public const int EffectCheer = 1;
    public const int EffectGroan = 2;
    public const int EffectApplause = 3;
    public const int EffectFireworks = 4;
    public const int EffectCount = 5;
    public const string FireworksEventName = "_OnFireworks";

    [Tooltip("Decides who is the umpire (ProductionMatchOperatorAuthorityBehaviour on the MatchManager).")]
    public MatchOperatorAuthorityBehaviour operatorAuthority;
    [Tooltip("The one channel the effects play on (set to 2D at Start).")]
    public AudioSource audioSource;
    public AudioClip cheerClip;
    public AudioClip groanClip;
    public AudioClip applauseClip;
    [Range(0f, 1f)] public float cheerVolume = 1f;
    [Range(0f, 1f)] public float groanVolume = 1f;
    [Range(0f, 1f)] public float applauseVolume = 1f;
    [Tooltip("Behaviours that receive _OnFireworks (the world's firework launchers). Empty = fireworks do nothing.")]
    public UdonBehaviour[] fireworksReceivers = new UdonBehaviour[0];

    private int _lastEffect;
    private int _played;
    private int _refused;

    public int GetLastEffect() { return _lastEffect; }
    public int GetPlayedCount() { return _played; }
    public int GetRefusedCount() { return _refused; }

    void Start()
    {
        if (audioSource != null)
        {
            audioSource.spatialBlend = 0f;
            audioSource.playOnAwake = false;
        }
    }

    public bool IsLocalUmpire()
    {
        VRCPlayerApi local = Networking.LocalPlayer;
        return Utilities.IsValid(local) && operatorAuthority != null && operatorAuthority.IsMatchOperator(local.playerId);
    }

    // The umpire's press: sent to everyone (the sender plays it at once as well).
    public bool SubmitEffect(int effect)
    {
        if (effect <= EffectNone || effect >= EffectCount || !IsLocalUmpire()) return false;
        SendCustomNetworkEvent(NetworkEventTarget.All, nameof(PlayEffect), effect);
        return true;
    }

    [NetworkCallable(maxEventsPerSecond: 5)]
    public void PlayEffect(int effect)
    {
        VRCPlayerApi caller = NetworkCalling.CallingPlayer;
        bool umpire = Utilities.IsValid(caller) && operatorAuthority != null && operatorAuthority.IsMatchOperator(caller.playerId);
        Fire(umpire, effect);
    }

    public bool Fire(bool fromUmpire, int effect)
    {
        if (!fromUmpire || effect <= EffectNone || effect >= EffectCount)
        {
            _refused++;
            return false;
        }
        _lastEffect = effect;
        _played++;
        if (effect == EffectFireworks)
        {
            for (int i = 0; i < fireworksReceivers.Length; i++)
                if (fireworksReceivers[i] != null) fireworksReceivers[i].SendCustomEvent(FireworksEventName);
            return true;
        }
        AudioClip clip = ClipFor(effect);
        if (audioSource == null) return true;
        // One channel: the new effect replaces whatever is playing.
        audioSource.Stop();
        if (clip == null) return true;
        audioSource.clip = clip;
        audioSource.volume = VolumeFor(effect);
        audioSource.Play();
        return true;
    }

    private AudioClip ClipFor(int effect)
    {
        if (effect == EffectCheer) return cheerClip;
        if (effect == EffectGroan) return groanClip;
        if (effect == EffectApplause) return applauseClip;
        return null;
    }

    private float VolumeFor(int effect)
    {
        if (effect == EffectCheer) return cheerVolume;
        if (effect == EffectGroan) return groanVolume;
        if (effect == EffectApplause) return applauseVolume;
        return 1f;
    }
}
