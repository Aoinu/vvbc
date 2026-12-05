using Tsukimi;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Persistence;
using VRC.SDKBase;
using VRC.Udon;

// The local player's ball visibility settings (docs/development/ball-visibility.md): the flight
// path, the distance enlargement and the marker. One per scene, on the menu's Logic object named
// BallBehaviour.VisibilitySettingsName; local only, nothing synced. It is also the view of the
// menu's Config / Ball page.
//
// The settings are kept in PlayerData. Whether they apply is the eligibility: during a match the
// local player's duty (handed in by RosterGloveEquipmentBehaviour), otherwise the local glove.
// Every ball registers at its first flight and is pushed the effective values (setting and
// eligibility) whenever either changes.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class BallVisibilitySettingsBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "BallVisibilitySettingsBehaviour", "none" };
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
    // Duties, the same values as RosterGloveEquipmentBehaviour.Duty*.
    public const int DutyNone = -1;          // no duty handed in yet (no match controller): the glove decides
    public const int DutyUnknown = 0;        // the match state is not known: the previous answer is kept
    public const int DutyManual = 1;         // no match in progress: the glove decides
    public const int DutyDefense = 2;
    public const int DutyOffense = 3;
    public const int DutyDesignatedHitter = 4;
    public const int DutyNotRegistered = 5;

    public const bool DefaultPath = false;
    public const bool DefaultEnlarge = false;
    public const bool DefaultMarker = true;
    private const string KeyPath = "vvbc.view.ballPath";
    private const string KeyEnlarge = "vvbc.view.ballEnlarge";
    private const string KeyMarker = "vvbc.view.ballMarker";

    [Header("Page (Config / Ball)")]
    [Tooltip("Flight path switch (sends _PathToggled).")]
    public Toggle pathToggle;
    [Tooltip("Distance enlargement switch (sends _EnlargeToggled).")]
    public Toggle enlargeToggle;
    [Tooltip("Marker switch (sends _MarkerToggled).")]
    public Toggle markerToggle;
    [Tooltip("Retries, one second apart, while the local PlayerObject's glove is not available yet. Default 30.")]
    public int gloveSearchRetries = 30;

    private bool _path = DefaultPath;
    private bool _enlarge = DefaultEnlarge;
    private bool _marker = DefaultMarker;
    private bool _restored;
    private int _duty = DutyNone;
    private bool _eligible;
    private bool _gloveEquipped;
    private BallBehaviour[] _balls = new BallBehaviour[8];
    private int _ballCount;
    private GloveBehaviour _glove;
    private int _retriesLeft;
    private bool _retryScheduled;
    private bool _applying;

#if VVBC_PROFILING
    private void Start()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_Start();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_Start()
#else
    private void Start()
#endif
    {
        _retriesLeft = gloveSearchRetries;
        FindGlove();
        Refresh();
    }

    public bool PathEnabled() { return _path; }
    public bool EnlargeEnabled() { return _enlarge; }
    public bool MarkerEnabled() { return _marker; }
    public bool IsEligible() { return _eligible; }
    public int MatchDuty() { return _duty; }

    // ---- Settings ----

    // Before the stored values are read a change applies here only: the stored values replace it.
    public void SetPath(bool value)
    {
        if (value == _path) return;
        _path = value;
        if (_restored) PlayerData.SetBool(KeyPath, value);
        Changed();
    }

    public void SetEnlarge(bool value)
    {
        if (value == _enlarge) return;
        _enlarge = value;
        if (_restored) PlayerData.SetBool(KeyEnlarge, value);
        Changed();
    }

    public void SetMarker(bool value)
    {
        if (value == _marker) return;
        _marker = value;
        if (_restored) PlayerData.SetBool(KeyMarker, value);
        Changed();
    }

#if VVBC_PROFILING
    public override void OnPlayerRestored(VRCPlayerApi player)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_OnPlayerRestored(player);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_OnPlayerRestored(VRCPlayerApi player)
#else
    public override void OnPlayerRestored(VRCPlayerApi player)
#endif
    {
        if (!Utilities.IsValid(player) || !player.isLocal || _restored) return;
        _restored = true;
        if (PlayerData.TryGetBool(player, KeyPath, out bool path)) _path = path;
        if (PlayerData.TryGetBool(player, KeyEnlarge, out bool enlarge)) _enlarge = enlarge;
        if (PlayerData.TryGetBool(player, KeyMarker, out bool marker)) _marker = marker;
        Changed();
    }

    // ---- Eligibility ----

    // The local player's match duty (RosterGloveEquipmentBehaviour, on every match or roster change).
    public void SetMatchDuty(int duty)
    {
        if (duty == _duty) return;
        _duty = duty;
        UpdateEligibility();
    }

#if VVBC_PROFILING
    public void _OnGloveEquipChanged()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnGloveEquipChanged();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnGloveEquipChanged()
#else
    public void _OnGloveEquipChanged()
#endif
    {
        UpdateEligibility();
    }

    // The rule, with every answer passed in (tests call this).
    public static bool EligibleAt(int duty, bool gloveEquipped, bool previous)
    {
        switch (duty)
        {
            case DutyUnknown: return previous;
            case DutyDefense: return true;
            case DutyNotRegistered: return true;
            case DutyOffense: return false;
            case DutyDesignatedHitter: return false;
        }
        return gloveEquipped;
    }

    private void UpdateEligibility()
    {
        _gloveEquipped = _glove != null && _glove.equipped;
        bool next = EligibleAt(_duty, _gloveEquipped, _eligible);
        if (next == _eligible) return;
        _eligible = next;
        PushAll();
    }

    // Exactly one locally owned GloveBehaviour among the local player's PlayerObjects; it tells
    // this store when its equipped state changes.
    private void FindGlove()
    {
        if (_glove == null)
        {
            VRCPlayerApi local = Networking.LocalPlayer;
            if (!Utilities.IsValid(local)) return;
            _glove = LocalGloveOf(local);
            if (_glove != null) _glove.SetEquipListener((UdonBehaviour)(Component)this);
            else if (!_retryScheduled && _retriesLeft-- > 0)
            {
                _retryScheduled = true;
                SendCustomEventDelayedSeconds(nameof(_RetryGlove), 1f);
            }
        }
        UpdateEligibility();
    }

#if VVBC_PROFILING
    public void _RetryGlove()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_RetryGlove();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_RetryGlove()
#else
    public void _RetryGlove()
#endif
    {
        _retryScheduled = false;
        FindGlove();
    }

    private static GloveBehaviour LocalGloveOf(VRCPlayerApi local)
    {
        GameObject[] objects = Networking.GetPlayerObjects(local);
        if (objects == null) return null;
        GloveBehaviour found = null;
        for (int i = 0; i < objects.Length; i++)
        {
            if (objects[i] == null) continue;
            GloveBehaviour candidate = objects[i].GetComponentInChildren<GloveBehaviour>(true);
            if (candidate == null) continue;
            if (found != null) return null;
            found = candidate;
        }
        if (found == null || !found.IsLocalOwner()) return null;
        return found;
    }

    // ---- Balls ----

    public bool EffectivePath() { return _eligible && _path; }
    public bool EffectiveEnlarge() { return _eligible && _enlarge; }
    public bool EffectiveMarker() { return _eligible && _marker; }

    // A ball registers once, at its first flight, and gets the current values at once. Entries of
    // destroyed balls (an ended LocalRig) are reused.
    public void RegisterBall(BallBehaviour ball)
    {
        if (ball == null) return;
        int free = -1;
        for (int i = 0; i < _ballCount; i++)
        {
            if (_balls[i] == ball) { Push(ball); return; }
            if (free < 0 && _balls[i] == null) free = i;
        }
        if (free < 0)
        {
            if (_ballCount == _balls.Length)
            {
                BallBehaviour[] grown = new BallBehaviour[_balls.Length * 2];
                for (int i = 0; i < _ballCount; i++) grown[i] = _balls[i];
                _balls = grown;
            }
            free = _ballCount;
            _ballCount++;
        }
        _balls[free] = ball;
        Push(ball);
    }

    public int RegisteredBallCount() { return _ballCount; }

    private void Changed()
    {
        PushAll();
        Refresh();
    }

    private void PushAll()
    {
        for (int i = 0; i < _ballCount; i++)
            if (_balls[i] != null) Push(_balls[i]);
    }

    private void Push(BallBehaviour ball)
    {
        ball.ApplyVisibility(EffectivePath(), EffectiveEnlarge(), EffectiveMarker());
    }

    // ---- Page ----

    public void _OnPageShown() { Refresh(); }
    public void _OnPageHidden() { }

#if VVBC_PROFILING
    public void _PathToggled()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_PathToggled();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_PathToggled()
#else
    public void _PathToggled()
#endif
    {
        if (!_applying && pathToggle != null) SetPath(pathToggle.isOn);
    }

#if VVBC_PROFILING
    public void _EnlargeToggled()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_EnlargeToggled();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_EnlargeToggled()
#else
    public void _EnlargeToggled()
#endif
    {
        if (!_applying && enlargeToggle != null) SetEnlarge(enlargeToggle.isOn);
    }

#if VVBC_PROFILING
    public void _MarkerToggled()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_MarkerToggled();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_MarkerToggled()
#else
    public void _MarkerToggled()
#endif
    {
        if (!_applying && markerToggle != null) SetMarker(markerToggle.isOn);
    }

    // The switches show the saved settings, whether or not they apply now.
    private void Refresh()
    {
        _applying = true;
        SetOn(pathToggle, _path);
        SetOn(enlargeToggle, _enlarge);
        SetOn(markerToggle, _marker);
        _applying = false;
    }

    // Set with its notification, so the switch's own animation follows; _applying keeps the
    // notification from coming back here as a press.
    private static void SetOn(Toggle toggle, bool on)
    {
        if (toggle != null && toggle.isOn != on) toggle.isOn = on;
    }
}
