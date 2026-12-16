using TMPro;
using Tsukimi;
using UnityEngine;
using UnityEngine.UI;

// Broadcast graphics (docs/development/broadcast-camera.md#graphics): the score bug (teams, runs,
// inning, B-S-O, runners, the pitcher's pitch count, the speed of the last pitch for a few seconds),
// the batter caption (order, position, name) and the full form at game start, half-inning breaks
// and the game end. A world-space canvas in an isolated spot under the field, drawn into the
// program feed by the graphics camera only. Shown in a match only (never in practice).
//
// Drawn on match changes and on the director's mode changes, never every frame. Registers with the
// source at the first broadcast start; its handlers return at once while the broadcast is off.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class BroadcastGraphicsBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "BroadcastGraphicsBehaviour", "none" };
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
    public const float SpeedSeconds = 4f;
    private const float Early = 0.05f;
    private static readonly Color LitColor = new Color(1f, 0.82f, 0.25f, 1f);
    private static readonly Color BallColor = new Color(0.35f, 0.85f, 0.45f, 1f);
    private static readonly Color OutColor = new Color(0.94f, 0.30f, 0.26f, 1f);
    private static readonly Color UnlitColor = new Color(1f, 1f, 1f, 0.18f);

    public BroadcastSourceBehaviour source;

    [Header("Score bug")]
    public GameObject bug;
    public TextMeshProUGUI awayLabel;
    public TextMeshProUGUI awayRuns;
    public TextMeshProUGUI homeLabel;
    public TextMeshProUGUI homeRuns;
    public TextMeshProUGUI inningText;
    public Image[] ballDots = new Image[0];
    public Image[] strikeDots = new Image[0];
    public Image[] outDots = new Image[0];
    [Tooltip("1B, 2B, 3B.")]
    public Image[] bases = new Image[0];
    public TextMeshProUGUI pitchCountText;
    public TextMeshProUGUI speedText;

    [Header("Caption")]
    public GameObject caption;
    public TextMeshProUGUI captionText;

    [Header("Full form")]
    public GameObject full;
    public TextMeshProUGUI fullTitle;
    public TextMeshProUGUI fullScore;

    [HideInInspector] public bool running;
    [HideInInspector] public int mode;

    private bool _listening;
    private float _speedUntil;

#if VVBC_PROFILING
    private void Start() { double vvbcStart = VvbcBegin(false); VvbcBody_Start(); VvbcEnd(vvbcStart); }
    private void VvbcBody_Start()
#else
    private void Start()
#endif
    {
        Show(false, false, false);
    }

    public void Begin()
    {
        if (!_listening && source != null)
        {
            _listening = true;
            VRC.Udon.UdonBehaviour self = (VRC.Udon.UdonBehaviour)(Component)this;
            source.RegisterBallListener(self);
            source.RegisterMatchListener(self);
        }
        running = true;
        _speedUntil = 0f;
        if (speedText != null) speedText.text = "";
        Draw();
    }

    public void End()
    {
        running = false;
        Show(false, false, false);
    }

    // From the director: BroadcastDirectorBehaviour.GraphicsBug / GraphicsCaption / GraphicsFull.
    public void SetMode(int value)
    {
        mode = value;
        if (running) Draw();
    }

#if VVBC_PROFILING
    public void _OnBroadcastMatchChanged() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnBroadcastMatchChanged(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_OnBroadcastMatchChanged()
#else
    public void _OnBroadcastMatchChanged()
#endif
    {
        if (running) Draw();
    }

#if VVBC_PROFILING
    public void _OnBallPitchReleased() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnBallPitchReleased(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_OnBallPitchReleased()
#else
    public void _OnBallPitchReleased()
#endif
    {
        if (!running || source == null || !source.matchReady) return;
        int kmh = source.GetPitchKmh();
        if (kmh <= 0) return;
        _speedUntil = Time.time + SpeedSeconds;
        if (speedText != null) speedText.text = BroadcastRules.SpeedText(kmh);
        SendCustomEventDelayedSeconds(nameof(_HideSpeed), SpeedSeconds);
    }

#if VVBC_PROFILING
    public void _HideSpeed() { double vvbcStart = VvbcBegin(false); VvbcBodyU_HideSpeed(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_HideSpeed()
#else
    public void _HideSpeed()
#endif
    {
        if (Time.time < _speedUntil - Early) return;
        if (speedText != null) speedText.text = "";
    }

    public void Draw()
    {
        if (source == null || !source.matchReady || source.phase == BroadcastRules.MatchNotStarted)
        {
            Show(false, false, false);
            return;
        }
        string away = BroadcastRules.Abbreviation(source.awayName, "AWY");
        string home = BroadcastRules.Abbreviation(source.homeName, "HOM");
        int phase = source.phase;
        int inning = source.inning;
        int half = source.half;
        if (awayLabel != null) awayLabel.text = away;
        if (homeLabel != null) homeLabel.text = home;
        if (awayRuns != null) awayRuns.text = source.awayRuns.ToString();
        if (homeRuns != null) homeRuns.text = source.homeRuns.ToString();
        if (inningText != null) inningText.text = phase == BroadcastRules.MatchEnded ? "FINAL" : BroadcastRules.InningText(inning, half);
        Light(ballDots, source.balls, BallColor);
        Light(strikeDots, source.strikes, LitColor);
        Light(outDots, source.outs, OutColor);
        int runners = source.runnerMask;
        for (int i = 0; i < bases.Length; i++) if (bases[i] != null) bases[i].color = (runners & (1 << i)) != 0 ? LitColor : UnlitColor;
        if (pitchCountText != null) pitchCountText.text = BroadcastRules.PitchCountText(source.pitchCount);
        string name = source.batterName;
        bool showCaption = mode == BroadcastDirectorBehaviour.GraphicsCaption && name != null && name.Length > 0;
        if (showCaption && captionText != null) captionText.text = BroadcastRules.CaptionText(source.batterOrder, source.batterPosition, name);
        bool showFull = mode == BroadcastDirectorBehaviour.GraphicsFull;
        if (showFull)
        {
            if (fullTitle != null) fullTitle.text = BroadcastRules.FullTitle(phase, inning, half);
            if (fullScore != null) fullScore.text = away + "   " + source.awayRuns + "  -  " + source.homeRuns + "   " + home;
        }
        Show(true, showCaption, showFull);
    }

    private static void Light(Image[] dots, int count, Color color)
    {
        for (int i = 0; i < dots.Length; i++) if (dots[i] != null) dots[i].color = i < count ? color : UnlitColor;
    }

    // Kept out of Draw: SetActive can run other code.
    public void Show(bool showBug, bool showCaption, bool showFull)
    {
        if (bug != null && bug.activeSelf != showBug) bug.SetActive(showBug);
        if (caption != null && caption.activeSelf != showCaption) caption.SetActive(showCaption);
        if (full != null && full.activeSelf != showFull) full.SetActive(showFull);
    }
}
