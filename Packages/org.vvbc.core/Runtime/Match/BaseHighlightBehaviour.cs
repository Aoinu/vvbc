using Tsukimi;
using UnityEngine;

// Shows which bases are being touched (docs/development/player-event-collector.md). Every client
// combines the current contact bits of every PlayerObject's collector: the local player's at once,
// the others' as they arrive. A base stays lit while anyone still touches it. A late joiner sees
// the current contact from the collectors' synced state; past touch events are not replayed.
// A physical contact only: it says nothing about who holds the base by the rules. Local; no sync.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class BaseHighlightBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md). T# cannot share a helper type across
    // module folders, so every profiled Behaviour carries this same block; keep the copies identical.
    // _vvbcNames: component, sync mode, then the events by VvbcBegin index. _vvbcStats: [0] period start,
    // [1] next flush, [2] requests, [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes,
    // then calls, samples, summed seconds and max seconds per event.
    private string[] _vvbcNames = { "BaseHighlightBehaviour", "none", "Start" };
    private double[] _vvbcStats = new double[8 + 4 * 1];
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
    public const int MaxCollectors = 96;

    [Tooltip("Highlight object of Home, 1B, 2B, 3B (the base's Highlight child). Shown while touched.")]
    public GameObject[] highlights = new GameObject[ContactRules.BaseCount];

    private readonly PlayerEventCollectorBehaviour[] _collectors = new PlayerEventCollectorBehaviour[MaxCollectors];
    private int _collectorCount;
    private readonly int[] _touching = new int[ContactRules.BaseCount];
    private int _shownMask = -1;

#if VVBC_PROFILING
    void Start()
    {
        double vvbcStart = VvbcBegin(0, false);
        VvbcBody_Start();
        VvbcEnd(0, vvbcStart);
    }
    private void VvbcBody_Start()
#else
    void Start()
#endif
    {
        Apply(0);
    }

    public void RegisterCollector(PlayerEventCollectorBehaviour collector)
    {
        if (collector == null) return;
        int free = -1;
        for (int i = 0; i < _collectorCount; i++)
        {
            if (_collectors[i] == collector) return;
            if (free < 0 && _collectors[i] == null) free = i;
        }
        if (free >= 0) _collectors[free] = collector;
        else if (_collectorCount < MaxCollectors) _collectors[_collectorCount++] = collector;
        Refresh();
    }

    // Recomputed from every collector's current bits (cheap: only on a change).
    public void Refresh()
    {
        for (int b = 0; b < ContactRules.BaseCount; b++) _touching[b] = 0;
        for (int i = 0; i < _collectorCount; i++)
        {
            PlayerEventCollectorBehaviour c = _collectors[i];
            if (c == null) continue;
            AddMask(c.GetTouchMask());
        }
        Apply(MaskOfCounts());
    }

    // A PlayerObject leaving with its player (its collector's OnDisable) stops counting at once.
    public void RemoveCollector(PlayerEventCollectorBehaviour collector)
    {
        for (int i = 0; i < _collectorCount; i++) if (_collectors[i] == collector) _collectors[i] = null;
        Refresh();
    }

    public void AddMask(int mask)
    {
        for (int b = 0; b < ContactRules.BaseCount; b++) if ((mask & (1 << b)) != 0) _touching[b]++;
    }

    public int GetTouchingCount(int baseIndex) { return ContactRules.ValidBase(baseIndex) ? _touching[baseIndex] : 0; }

    public int MaskOfCounts()
    {
        int mask = 0;
        for (int b = 0; b < ContactRules.BaseCount; b++) if (_touching[b] > 0) mask |= 1 << b;
        return mask;
    }

    public void ClearCounts()
    {
        for (int b = 0; b < ContactRules.BaseCount; b++) _touching[b] = 0;
    }

    public int GetShownMask() { return _shownMask; }

    public void Apply(int mask)
    {
        if (mask == _shownMask) return;
        _shownMask = mask;
        if (highlights == null) return;
        for (int b = 0; b < ContactRules.BaseCount && b < highlights.Length; b++)
        {
            GameObject h = highlights[b];
            bool on = (mask & (1 << b)) != 0;
            if (h != null && h.activeSelf != on) h.SetActive(on);
        }
    }
}
