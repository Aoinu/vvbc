using Tsukimi;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Persistence;
using VRC.SDKBase;

// The local player's fielding settings (docs/development/fielding-system.md#player-settings): the
// throw target inversion, release with the trigger and the OUT / SAFE barrier. One per scene, on the
// menu's Logic object named VVBCFieldingSettings; local only, nothing synced. It is also the view of
// the Fielding page's Throwing and Feedback sections.
//
// The settings are kept in PlayerData. The two throw settings are written to the scene's ThrowAim
// whenever they change (the Ball reads the trigger one there); the barrier switch is read by the
// umpire's call effect, by name, when it shows a call.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class FieldingPlayerSettingsBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "FieldingPlayerSettingsBehaviour", "none" };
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
    // The object name the call effect finds this by (UmpireCallEffectBehaviour.FieldingSettingsName).
    public const string SettingsName = "VVBCFieldingSettings";
    public const bool DefaultInvertTarget = false;
    public const bool DefaultTriggerRelease = true;
    public const bool DefaultBarrier = true;

    private const string KeyInvertTarget = "vvbc.throw.invertTarget";
    private const string KeyTriggerRelease = "vvbc.throw.triggerRelease";
    private const string KeyBarrier = "vvbc.view.umpireBarrier";
    // Root of the ThrowAim prefab instance; it stays active while its Tracker is inactive.
    private const string ThrowAimRootName = "ThrowAim";

    [Tooltip("The scene's ThrowAim (its Tracker). Empty = the Tracker under the active object named ThrowAim, as the Ball finds it.")]
    public ThrowAimBehaviour throwAim;

    [Header("Menu pages (Pitch & throw, Display)")]
    [Tooltip("What the glove hand's grip aims at: teammates, bases (one ToggleGroup; both send _InvertTargetToggled).")]
    public Toggle[] targetToggles = new Toggle[0];
    [Tooltip("What lets the ball go: the grip only, the trigger (one ToggleGroup; both send _TriggerReleaseToggled).")]
    public Toggle[] releaseToggles = new Toggle[0];
    [Tooltip("OUT / SAFE barrier (sends _BarrierToggled). Optional.")]
    public Toggle barrierToggle;

    // Read by UmpireCallEffectBehaviour (GetProgramVariable, by name): the barrier is shown.
    [HideInInspector] public bool barrierShown = DefaultBarrier;

    private bool _invertTarget = DefaultInvertTarget;
    private bool _triggerRelease = DefaultTriggerRelease;
    private bool _restored;
    private bool _applying;
    private bool _throwAimSearched;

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
        PushThrowAim();
        Refresh();
    }

    public bool InvertTarget() { return _invertTarget; }
    public bool TriggerRelease() { return _triggerRelease; }
    public bool BarrierShown() { return barrierShown; }

    // ---- Settings ----

    // Before the stored values are read a change applies here only: the stored values replace it.
    public void SetInvertTarget(bool value)
    {
        if (value == _invertTarget) return;
        _invertTarget = value;
        if (_restored) PlayerData.SetBool(KeyInvertTarget, value);
        PushThrowAim();
        Refresh();
    }

    public void SetTriggerRelease(bool value)
    {
        if (value == _triggerRelease) return;
        _triggerRelease = value;
        if (_restored) PlayerData.SetBool(KeyTriggerRelease, value);
        PushThrowAim();
        Refresh();
    }

    public void SetBarrier(bool value)
    {
        if (value == barrierShown) return;
        barrierShown = value;
        if (_restored) PlayerData.SetBool(KeyBarrier, value);
        Refresh();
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
        if (PlayerData.TryGetBool(player, KeyInvertTarget, out bool invert)) _invertTarget = invert;
        if (PlayerData.TryGetBool(player, KeyTriggerRelease, out bool trigger)) _triggerRelease = trigger;
        if (PlayerData.TryGetBool(player, KeyBarrier, out bool barrier)) barrierShown = barrier;
        PushThrowAim();
        Refresh();
    }

    // ---- ThrowAim ----

    // An assigned throwAim is kept; otherwise it is searched once, at the first push.
    private void PushThrowAim()
    {
        if (throwAim == null && !_throwAimSearched)
        {
            _throwAimSearched = true;
            GameObject root = GameObject.Find(ThrowAimRootName);
            if (root != null) throwAim = root.GetComponentInChildren<ThrowAimBehaviour>(true);
        }
        if (throwAim == null) return;
        throwAim.invertTargetMode = _invertTarget;
        throwAim.triggerReleaseDisabled = !_triggerRelease;
    }

    // ---- Page ----

    public void _OnPageShown() { Refresh(); }
    public void _OnPageHidden() { }

#if VVBC_PROFILING
    public void _InvertTargetToggled()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_InvertTargetToggled();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_InvertTargetToggled()
#else
    public void _InvertTargetToggled()
#endif
    {
        if (!_applying && targetToggles.Length > 1) SetInvertTarget(targetToggles[1].isOn);
    }

#if VVBC_PROFILING
    public void _TriggerReleaseToggled()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_TriggerReleaseToggled();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_TriggerReleaseToggled()
#else
    public void _TriggerReleaseToggled()
#endif
    {
        if (!_applying && releaseToggles.Length > 1) SetTriggerRelease(releaseToggles[1].isOn);
    }

#if VVBC_PROFILING
    public void _BarrierToggled()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_BarrierToggled();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_BarrierToggled()
#else
    public void _BarrierToggled()
#endif
    {
        if (!_applying && barrierToggle != null) SetBarrier(barrierToggle.isOn);
    }

    // The switches show the saved settings.
    private void Refresh()
    {
        _applying = true;
        Choose(targetToggles, _invertTarget);
        Choose(releaseToggles, _triggerRelease);
        SetOn(barrierToggle, barrierShown);
        _applying = false;
    }

    // On first: the group keeps one on. The other is turned off here too, as the group of a hidden
    // page does nothing.
    private static void Choose(Toggle[] pair, bool second)
    {
        if (pair.Length < 2) return;
        SetOn(pair[second ? 1 : 0], true);
        SetOn(pair[second ? 0 : 1], false);
    }

    // Set with its notification, so the switch's own animation follows; _applying keeps the
    // notification from coming back here as a press.
    private static void SetOn(Toggle toggle, bool on)
    {
        if (toggle != null && toggle.isOn != on) toggle.isOn = on;
    }
}
