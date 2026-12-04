using Tsukimi;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;

// Timing cap of one mound, shared by everyone in the instance: the control score cap of a
// release outside the ideal timing. The size of the control error is the pitcher's own (the
// Control perk and the release's score), never a mound setting. Its own Manual-sync object,
// apart from the Ball's pitch state: a slider edit takes Ownership, sets the value and requests a
// serialization; others and late joiners receive the owner's value in OnDeserialization. The
// mound reads it once at each release on the pitcher's client, so a change never reaches a pitch
// in flight and receivers never use it. See docs/development/manual-pitching.md.
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public partial class ManualPitchControlSettingsBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md). T# cannot share a helper type across
    // module folders, so every profiled Behaviour carries this same block; keep the copies identical.
    // _vvbcNames: component, sync mode, then the events by VvbcBegin index. _vvbcStats: [0] period start,
    // [1] next flush, [2] requests, [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes,
    // then calls, samples, summed seconds and max seconds per event.
    private string[] _vvbcNames = { "ManualPitchControlSettingsBehaviour", "manual", "Start", "_CapChanged", "OnDeserialization" };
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
    private void VvbcSerialized(bool success, int bytes)
    {
        _vvbcStats[3] += 1.0;
        if (success) _vvbcStats[4] += 1.0; else _vvbcStats[5] += 1.0;
        _vvbcStats[6] += bytes;
        if (bytes > _vvbcStats[7]) _vvbcStats[7] = bytes;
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
        if (_vvbcStats[2] > 0.0 || _vvbcStats[3] > 0.0)
        {
            Debug.Log("[VVBC-PROF] type=NET" + head + " sync=" + _vvbcNames[1] + " requests=" + (int)_vvbcStats[2]
                + " serializations=" + (int)_vvbcStats[3] + " successes=" + (int)_vvbcStats[4]
                + " failures=" + (int)_vvbcStats[5] + " bytes=" + (int)_vvbcStats[6]
                + " avg_bytes=" + (_vvbcStats[3] > 0.0 ? VvbcFixed(_vvbcStats[6] / _vvbcStats[3], 1) : "0.0")
                + " max_bytes=" + (int)_vvbcStats[7]);
            for (int k = 2; k < 8; k++) _vvbcStats[k] = 0.0;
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
    private new void RequestSerialization()
    {
        _vvbcStats[2] += 1.0;
        base.RequestSerialization();
    }
    public override void OnPostSerialization(VRC.Udon.Common.SerializationResult result)
    {
        VvbcSerialized(result.success, result.byteCount);
    }
#endif
    public const float CapStep = 5f;

    [Tooltip("Score cap of every release outside the ideal timing (early, auto, late), 0..100. Default 60.")]
    [UdonSynced] public float timingCap = 60f;

    [Header("UI (optional)")]
    public Slider capSlider;
    public Text capText;
    [Tooltip("Sent OnManualPitchChanged when the value shown changes (the VVBC Main Menu's Manual Pitch page). Optional.")]
    public VRC.Udon.UdonBehaviour changeListener;

#if VVBC_PROFILING
    private void Start()
    {
        double vvbcStart = VvbcBegin(0, false);
        VvbcBody_Start();
        VvbcEnd(0, vvbcStart);
    }
    private void VvbcBody_Start()
#else
    private void Start()
#endif
    {
        FindControls();
        ConfigureSliders();
        ShowValues();
    }

    // Scene instances store their own variable tables: unset controls are this object's
    // children of the same names.
    private void FindControls()
    {
        if (capSlider == null)
        {
            Transform child = transform.Find("CapSlider");
            if (child != null) capSlider = child.GetComponent<Slider>();
        }
        if (capText == null)
        {
            Transform child = transform.Find("CapLabel");
            if (child != null) capText = child.GetComponent<Text>();
        }
    }

    private void ConfigureSliders()
    {
        if (capSlider != null) { capSlider.minValue = 0f; capSlider.maxValue = 100f; capSlider.wholeNumbers = false; }
    }

    // Slider callback (On Value Changed). Values shown by ShowValues never call back.
#if VVBC_PROFILING
    public void _CapChanged() { double vvbcStart = VvbcBegin(1, false); VvbcBodyU_CapChanged(); VvbcEnd(1, vvbcStart); } private void VvbcBodyU_CapChanged() { if (capSlider != null) Submit(capSlider.value); }
#else
    public void _CapChanged() { if (capSlider != null) Submit(capSlider.value); }
#endif

    // Takes Ownership when needed and publishes the snapped, clamped value.
    public void Submit(float cap)
    {
        VRCPlayerApi local = Networking.LocalPlayer;
        if (!Utilities.IsValid(local)) return;
        if (!Networking.IsOwner(local, gameObject)) Networking.SetOwner(local, gameObject);
        timingCap = Snap(cap, 0f, 100f, CapStep, timingCap);
        RequestSerialization();
        ShowValues();
    }

#if VVBC_PROFILING
    public override void OnDeserialization()
    {
        double vvbcStart = VvbcBegin(2, false);
        VvbcBody_OnDeserialization();
        VvbcEnd(2, vvbcStart);
    }
    private void VvbcBody_OnDeserialization()
#else
    public override void OnDeserialization()
#endif
    {
        // A value from the network is clamped like a local edit; a non-finite one falls back to 60.
        timingCap = Snap(timingCap, 0f, 100f, CapStep, 60f);
        ShowValues();
    }

    public static float Snap(float value, float min, float max, float step, float fallback)
    {
        if (!ManualPitchMath.Finite(value)) return fallback;
        float clamped = Mathf.Clamp(value, min, max);
        return step > 0f ? Mathf.Clamp(Mathf.Round(clamped / step) * step, min, max) : clamped;
    }

    private void ShowValues()
    {
        if (capSlider != null) capSlider.SetValueWithoutNotify(timingCap);
        if (capText != null) capText.text = CapLabel();
        if (changeListener != null) changeListener.SendCustomEvent("OnManualPitchChanged");
    }

    public string CapLabel() { return "Timing cap (not ideal)  " + Mathf.RoundToInt(timingCap); }
}
