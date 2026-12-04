using TMPro;
using Tsukimi;
using UnityEngine;
using UnityEngine.UI;
using VRC.Udon;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class CountDisplayBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md). T# cannot share a helper type across
    // module folders, so every profiled Behaviour carries this same block; keep the copies identical.
    // _vvbcNames: component, sync mode, then the events by VvbcBegin index. _vvbcStats: [0] period start,
    // [1] next flush, [2] requests, [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes,
    // then calls, samples, summed seconds and max seconds per event.
    private string[] _vvbcNames = { "CountDisplayBehaviour", "none", "Start", "_OnMatchChanged" };
    private double[] _vvbcStats = new double[8 + 4 * 2];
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
    public MatchControllerBehaviour match;

    [Header("Appearance")]
    public Color backgroundColor = new Color(16f / 255f, 30f / 255f, 41f / 255f);
    public Color textColor = new Color(244f / 255f, 248f / 255f, 250f / 255f);
    public Color ballOn = new Color(85f / 255f, 216f / 255f, 122f / 255f);
    public Color strikeOn = new Color(245f / 255f, 204f / 255f, 85f / 255f);
    public Color outOn = new Color(240f / 255f, 109f / 255f, 101f / 255f);
    public Color lampOff = new Color(39f / 255f, 59f / 255f, 70f / 255f);
    [Min(1f)] public float labelFontSize = 62f;

    [Header("Elements")]
    public Image background;
    public TextMeshProUGUI[] labels = new TextMeshProUGUI[3];
    public Image[] ballLamps = new Image[3];
    public Image[] strikeLamps = new Image[2];
    public Image[] outLamps = new Image[2];

    private int _balls = -1, _strikes = -1, _outs = -1;
    private int _refreshes;

    public int GetRefreshCount() { return _refreshes; }
    public int GetShownBalls() { return _balls; }
    public int GetShownStrikes() { return _strikes; }
    public int GetShownOuts() { return _outs; }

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
        ApplyStyle();
        if (match != null) match.AddChangeListener((UdonBehaviour)(Component)this);
        _OnMatchChanged();
    }

#if VVBC_PROFILING
    public void _OnMatchChanged()
    {
        double vvbcStart = VvbcBegin(1, false);
        VvbcBodyU_OnMatchChanged();
        VvbcEnd(1, vvbcStart);
    }
    private void VvbcBodyU_OnMatchChanged()
#else
    public void _OnMatchChanged()
#endif
    {
        // The official count during a match, the practice count otherwise (main field practice umpire).
        bool active = match != null && match.IsMatchReady() && (match.GetPhase() == MatchRules.PhaseInProgress || match.IsPracticeActive());
        Show(active ? match.GetShownBalls() : 0, active ? match.GetShownStrikes() : 0, active ? match.GetShownOuts() : 0);
    }

    public void ApplyStyle()
    {
        if (background != null) background.color = backgroundColor;
        foreach (TextMeshProUGUI label in labels)
        {
            if (label == null) continue;
            label.color = textColor;
            label.fontSize = labelFontSize;
        }
    }

    public void Show(int balls, int strikes, int outs)
    {
        balls = Mathf.Clamp(balls, 0, 3);
        strikes = Mathf.Clamp(strikes, 0, 2);
        outs = Mathf.Clamp(outs, 0, 2);
        if (balls == _balls && strikes == _strikes && outs == _outs) return;
        if (balls != _balls) Light(ballLamps, balls, ballOn);
        if (strikes != _strikes) Light(strikeLamps, strikes, strikeOn);
        if (outs != _outs) Light(outLamps, outs, outOn);
        _balls = balls;
        _strikes = strikes;
        _outs = outs;
        _refreshes++;
    }

    private void Light(Image[] lamps, int lit, Color on)
    {
        for (int i = 0; i < lamps.Length; i++)
        {
            Image lamp = lamps[i];
            Color color = i < lit ? on : lampOff;
            if (lamp != null && lamp.color != color) lamp.color = color;
        }
    }
}
