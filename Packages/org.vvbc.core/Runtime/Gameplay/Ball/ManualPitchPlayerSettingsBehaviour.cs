using Tsukimi;
using UnityEngine;
using VRC.SDK3.Persistence;
using VRC.SDKBase;
using VRC.Udon;

// The local player's pitching settings, the same on every mound of the scene
// (docs/development/manual-pitching.md#player-settings). One per scene; local only, nothing synced.
//
// Timing cap: the control score cap of a release outside the ideal timing, the player's own
// (0..100, step 5, default 60), kept in PlayerData. It is handed to every mound when it changes,
// so a release reads its mound's copy and never another Behaviour.
//
// Pitcher mode: whether it is on anywhere on the mound (off, the default) or only while a foot
// touches the pitcher's plate (rubberContact, for players with foot tracking), kept in PlayerData
// and handed to every mound in the same way, except the tutorial's (guided), where it is always off.
//
// Calibration: every mound restores the same PlayerData calibration when the player joins; a
// calibration saved on one mound is handed to every other mound at once.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class ManualPitchPlayerSettingsBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "ManualPitchPlayerSettingsBehaviour", "none" };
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
    public const float CapStep = 5f;
    public const float DefaultCap = 60f;
    private const string KeyTimingCap = "vvbc.pitching.timingCap";
    private const string KeyRubberContact = "vvbc.pitching.rubberContact";

    [Tooltip("Every mound of the scene (wired by the menu's Connect).")]
    public ManualPitchBehaviour[] mounds = new ManualPitchBehaviour[0];
    [Tooltip("Sent OnManualPitchChanged when a setting changes (the menu's Pitcher page). Optional.")]
    public UdonBehaviour changeListener;

    private float _timingCap = DefaultCap;
    // Pitcher mode only with a foot on the pitcher's plate. Read by the menu; written here only.
    [HideInInspector] public bool rubberContact;
    // The local player's PlayerData has been restored (this behaviour received OnPlayerRestored).
    // A mound instantiated after that event reads it at Start and restores its own calibration.
    [HideInInspector] public bool restored;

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
        PushTimingCap();
        PushRubberContact();
    }

    public float TimingCap() { return _timingCap; }

    // Sets the timing cap (snapped and clamped) and saves it. Before the stored value is read the
    // change applies here only: the stored value replaces it when it arrives.
    public void SetTimingCap(float cap)
    {
        float next = Snap(cap, 0f, 100f, CapStep, _timingCap);
        if (next == _timingCap) return;
        _timingCap = next;
        PushTimingCap();
        if (restored) PlayerData.SetFloat(KeyTimingCap, next);
        Notify();
    }

    // Sets where pitcher mode is on and saves it; before the stored value is read, as the cap.
    public void SetRubberContact(bool on)
    {
        if (on == rubberContact) return;
        rubberContact = on;
        PushRubberContact();
        if (restored) PlayerData.SetBool(KeyRubberContact, on);
        Notify();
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
        if (!Utilities.IsValid(player) || !player.isLocal || restored) return;
        restored = true;
        if (PlayerData.TryGetFloat(player, KeyTimingCap, out float stored))
        {
            _timingCap = Snap(stored, 0f, 100f, CapStep, DefaultCap);
            PushTimingCap();
            Notify();
        }
        if (PlayerData.TryGetBool(player, KeyRubberContact, out bool contact) && contact != rubberContact)
        {
            rubberContact = contact;
            PushRubberContact();
            Notify();
        }
    }

    // A mound saved a calibration: every other mound takes it as it is.
    public void ShareCalibration(ManualPitchBehaviour source)
    {
        if (source == null || !source.HasCalibration()) return;
        int hand = source.CalibratedHand();
        Vector3 position = source.CalibratedPosition();
        bool hasRelease = source.HasCalibratedRelease();
        Vector3 offset = source.CalibratedReleaseOffset();
        for (int i = 0; i < mounds.Length; i++)
            if (mounds[i] != null && mounds[i] != source) mounds[i].AdoptCalibration(hand, position, hasRelease, offset);
    }

    private void PushTimingCap()
    {
        for (int i = 0; i < mounds.Length; i++)
            if (mounds[i] != null) mounds[i].timingScoreCap = _timingCap;
    }

    private void PushRubberContact()
    {
        for (int i = 0; i < mounds.Length; i++)
            if (mounds[i] != null) mounds[i].rubberContact = rubberContact && !mounds[i].guided;
    }

    private void Notify()
    {
        if (changeListener != null) changeListener.SendCustomEvent("OnManualPitchChanged");
    }

    public string CapLabel() { return "Timing cap (not ideal)  " + Mathf.RoundToInt(_timingCap); }

    public static float Snap(float value, float min, float max, float step, float fallback)
    {
        if (!ManualPitchMath.Finite(value)) return fallback;
        float clamped = Mathf.Clamp(value, min, max);
        return step > 0f ? Mathf.Clamp(Mathf.Round(clamped / step) * step, min, max) : clamped;
    }
}
