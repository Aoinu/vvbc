using TMPro;
using Tsukimi;
using UnityEngine;
using UnityEngine.UI;
using VRC.Udon;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class CountDisplayBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "CountDisplayBehaviour", "none" };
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
        double vvbcStart = VvbcBegin(false);
        VvbcBody_Start();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_Start()
#else
    void Start()
#endif
    {
        ApplyStyle();
        if (match != null) match.AddDeferredChangeListener((UdonBehaviour)(Component)this, true);
        _OnMatchChanged();
    }

#if VVBC_PROFILING
    public void _OnMatchChanged()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnMatchChanged();
        VvbcEnd(vvbcStart);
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
