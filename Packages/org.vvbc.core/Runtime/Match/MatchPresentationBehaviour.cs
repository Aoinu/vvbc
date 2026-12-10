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
// The home run effect (crowd.homeRun clip, "_OnHomeRun" to homeRunReceivers) is also played by
// every client by itself when the calls meet a home run award (_PlayHomeRun). Nothing is synced: a player who joins later hears nothing of the past. The clips and volumes
// come from the scene's VVBCConfigRoot (crowd.*), read on the first effect
// (docs/development/config-system.md).
//
// Review beep (docs/development/automatic-umpire.md#review-items-manual-rulings-and-corrections):
// every client beeps once, on this channel as a one-shot, when the umpire engine raises a review
// item. It listens to the engine and compares the synced review total with the one it last saw;
// the review must also be recent, so a late joiner's first state (old reviews) never beeps.
[UdonBehaviourSyncMode(BehaviourSyncMode.NoVariableSync)]
public partial class MatchPresentationBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "MatchPresentationBehaviour", "novariablesync" };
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
    public const int EffectNone = 0;
    public const int EffectCheer = 1;
    public const int EffectGroan = 2;
    public const int EffectApplause = 3;
    public const int EffectFireworks = 4;
    public const int EffectHomeRun = 5;
    public const int EffectCount = 6;
    public const string FireworksEventName = "_OnFireworks";
    public const string HomeRunEventName = "_OnHomeRun";

    [Tooltip("Decides who is the umpire (ProductionMatchOperatorAuthorityBehaviour on the MatchManager).")]
    public MatchOperatorAuthorityBehaviour operatorAuthority;
    [Tooltip("The one channel the effects play on (set to 2D at Start).")]
    public AudioSource audioSource;
    [Tooltip("Behaviours that receive _OnFireworks (the world's firework launchers). Empty = fireworks do nothing.")]
    public UdonBehaviour[] fireworksReceivers = new UdonBehaviour[0];
    [Tooltip("Behaviours that receive _OnHomeRun at a home run (the world's own celebration). Empty = the crowd sound only.")]
    public UdonBehaviour[] homeRunReceivers = new UdonBehaviour[0];
    [Tooltip("The umpire engine whose new review items beep. Empty = the one above this object (MatchManager).")]
    public UmpireEngineBehaviour umpireEngine;

    // A review raised longer ago than this (server seconds) when it arrives does not beep.
    public const double ReviewBeepMaxAgeSeconds = 5.0;

    private int _lastEffect;
    private int _played;
    private int _refused;

    // From VVBCConfigRoot.
    private bool _configLoaded;
    private AudioClip cheerClip;
    private AudioClip groanClip;
    private AudioClip applauseClip;
    private AudioClip homeRunClip;
    private float cheerVolume = 1f;
    private float groanVolume = 1f;
    private float applauseVolume = 1f;
    private float homeRunVolume = 1f;
    private AudioClip reviewClip;
    private float reviewVolume = 1f;

    // The engine's review total when it last changed here; -1 before the first.
    private int _reviewTotalSeen = -1;
    private int _reviewBeeps;

    public int GetLastEffect() { return _lastEffect; }
    public int GetPlayedCount() { return _played; }
    public int GetRefusedCount() { return _refused; }
    public int GetReviewBeepCount() { return _reviewBeeps; }

#if VVBC_PROFILING
    void Start()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_Start();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_Start()
#else
    void Start()
#endif
    {
        if (audioSource != null)
        {
            audioSource.spatialBlend = 0f;
            audioSource.playOnAwake = false;
        }
        if (umpireEngine == null) umpireEngine = GetComponentInParent<UmpireEngineBehaviour>();
        if (umpireEngine != null)
        {
            _reviewTotalSeen = umpireEngine.GetReviewTotal();
            umpireEngine.AddChangeListener((UdonBehaviour)(Component)this);
        }
    }

    // The engine's review list changed (any client).
#if VVBC_PROFILING
    public void _OnUmpireChanged()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnUmpireChanged();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnUmpireChanged()
#else
    public void _OnUmpireChanged()
#endif
    {
        if (umpireEngine == null) return;
        int total = umpireEngine.GetReviewTotal();
        double age = umpireEngine.GetReviewCount() > 0
            ? Networking.CalculateServerDeltaTime(Networking.GetServerTimeInSeconds(), umpireEngine.GetReviewTime(0))
            : double.MaxValue;
        if (ReviewRaised(total, age)) PlayReviewBeep();
    }

    // True when the total grew past the one last seen and the newest review is recent. The first
    // total seen, and one that went down (a new engine Owner), only set what was seen.
    public bool ReviewRaised(int total, double newestAge)
    {
        bool raised = _reviewTotalSeen >= 0 && total > _reviewTotalSeen && newestAge <= ReviewBeepMaxAgeSeconds;
        _reviewTotalSeen = total;
        return raised;
    }

    // A one-shot on the effects' channel: a crowd effect playing is not stopped by it.
    private void PlayReviewBeep()
    {
        _reviewBeeps++;
        if (audioSource == null) return;
        LoadConfig();
        if (reviewClip != null) audioSource.PlayOneShot(reviewClip, reviewVolume);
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
#if VVBC_PROFILING
    public void PlayEffect(int effect)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_PlayEffect(effect);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_PlayEffect(int effect)
#else
    public void PlayEffect(int effect)
#endif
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
        Present(effect);
        return true;
    }

    // A home run award reached this client through the applied rulings (UmpireCallBehaviour):
    // played here only, with no umpire's press and nothing sent.
    public void _PlayHomeRun() { Present(EffectHomeRun); }

    private void Present(int effect)
    {
        _lastEffect = effect;
        _played++;
        if (effect == EffectHomeRun)
        {
            for (int i = 0; i < homeRunReceivers.Length; i++)
                if (homeRunReceivers[i] != null) homeRunReceivers[i].SendCustomEvent(HomeRunEventName);
        }
        if (effect == EffectFireworks)
        {
            for (int i = 0; i < fireworksReceivers.Length; i++)
                if (fireworksReceivers[i] != null) fireworksReceivers[i].SendCustomEvent(FireworksEventName);
            return;
        }
        if (audioSource == null) return;
        LoadConfig();
        AudioClip clip = ClipFor(effect);
        // One channel: the new effect replaces whatever is playing.
        audioSource.Stop();
        if (clip == null) return;
        audioSource.clip = clip;
        audioSource.volume = VolumeFor(effect);
        audioSource.Play();
    }

    // Once, before the first effect sound. The root sits outside this folder, so its values are
    // read by name; a value the root does not hold keeps the default.
    private void LoadConfig()
    {
        if (_configLoaded) return;
        _configLoaded = true;
        GameObject rootObject = GameObject.Find(ConfigRootName);
        if (rootObject == null) return;
        UdonBehaviour config = (UdonBehaviour)rootObject.GetComponent(typeof(UdonBehaviour));
        if (config == null) return;
        cheerClip = (AudioClip)config.GetProgramVariable("crowdCheerClip");
        groanClip = (AudioClip)config.GetProgramVariable("crowdGroanClip");
        applauseClip = (AudioClip)config.GetProgramVariable("crowdApplauseClip");
        homeRunClip = (AudioClip)config.GetProgramVariable("crowdHomeRunClip");
        cheerVolume = ConfigFloat(config, "crowdCheerVolume", cheerVolume);
        groanVolume = ConfigFloat(config, "crowdGroanVolume", groanVolume);
        applauseVolume = ConfigFloat(config, "crowdApplauseVolume", applauseVolume);
        homeRunVolume = ConfigFloat(config, "crowdHomeRunVolume", homeRunVolume);
        reviewClip = (AudioClip)config.GetProgramVariable("umpireReviewClip");
        reviewVolume = ConfigFloat(config, "umpireReviewVolume", reviewVolume);
    }

    private const string ConfigRootName = "VVBCConfigRoot";

    private static float ConfigFloat(UdonBehaviour config, string name, float fallback)
    {
        object value = config.GetProgramVariable(name);
        return value != null ? (float)value : fallback;
    }

    private AudioClip ClipFor(int effect)
    {
        if (effect == EffectCheer) return cheerClip;
        if (effect == EffectGroan) return groanClip;
        if (effect == EffectApplause) return applauseClip;
        if (effect == EffectHomeRun) return homeRunClip;
        return null;
    }

    private float VolumeFor(int effect)
    {
        if (effect == EffectCheer) return cheerVolume;
        if (effect == EffectGroan) return groanVolume;
        if (effect == EffectApplause) return applauseVolume;
        if (effect == EffectHomeRun) return homeRunVolume;
        return 1f;
    }
}
