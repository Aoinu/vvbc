using TMPro;
using Tsukimi;
using UnityEngine;
using UnityEngine.UI;

// Broadcast graphics (docs/development/broadcast-camera.md#graphics): the score bug at the bottom right
// (teams, runs, inning, B-S-O, runners; above them the pitcher with the pitch count and the batter),
// the batter caption (order, position, name) and the full form at game start, half-inning breaks and
// the game end. The pitches of the plate appearance are BroadcastPitchPanelBehaviour's. A
// world-space canvas in an isolated spot under the field, drawn into the program feed by the
// graphics camera only. Shown in a match only (never in practice).
//
// The director tells the mode and the view of the shot on air (BroadcastRules.View*): a close-up
// hides the score bug, a play folds its two upper lines. Drawn on match changes and on these calls,
// never every frame; the Animator runs only during a motion. Registers with the source at the first
// broadcast start; its handlers return at once while the broadcast is off.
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
    // Longer than the longest motion (BroadcastGraphicsBuilder).
    public const float MotionSeconds = 0.6f;
    private const float Early = 0.05f;
    private const int BugHidden = 0, BugOpen = 1, BugFolded = 2;
    private static readonly Color Clear = new Color(1f, 1f, 1f, 0f);

    public BroadcastSourceBehaviour source;
    public BroadcastPitchPanelBehaviour pitchPanel;

    [Header("Score bug")]
    public GameObject bug;
    [Tooltip("States In, InFolded, Fold and Unfold.")] public Animator bugMotion;
    public Image core;
    [Tooltip("Top, bottom of the inning.")] public Sprite[] coreSprites = new Sprite[0];
    public Image strips;
    public Sprite[] stripsSprites = new Sprite[0];
    public TextMeshProUGUI awayLabel;
    public TextMeshProUGUI awayRuns;
    public TextMeshProUGUI homeLabel;
    public TextMeshProUGUI homeRuns;
    public TextMeshProUGUI inningText;
    [Tooltip("Lit lamps over the dark ones of the plate.")] public Image[] ballLamps = new Image[0];
    public Image[] strikeLamps = new Image[0];
    public Image[] outLamps = new Image[0];
    [Tooltip("1B, 2B, 3B, lit.")] public Image[] bases = new Image[0];
    public TextMeshProUGUI pitcherText;
    public TextMeshProUGUI pitchCountText;
    public TextMeshProUGUI pitchesLabel;
    public TextMeshProUGUI orderText;
    public TextMeshProUGUI batterText;
    public TextMeshProUGUI positionText;

    [Header("Caption")]
    public GameObject caption;
    public TextMeshProUGUI captionText;

    [Header("Full form")]
    public GameObject full;
    public TextMeshProUGUI fullTitle;
    public TextMeshProUGUI fullScore;

    [HideInInspector] public bool running;
    [HideInInspector] public int mode;
    [HideInInspector] public int view = BroadcastRules.ViewOther;

    private bool _listening;
    private int _bug;
    private float _motionUntil;

#if VVBC_PROFILING
    private void Start() { double vvbcStart = VvbcBegin(false); VvbcBody_Start(); VvbcEnd(vvbcStart); }
    private void VvbcBody_Start()
#else
    private void Start()
#endif
    {
        ShowBug(BugHidden);
        ShowForms(false, false);
    }

    public void Begin()
    {
        if (!_listening && source != null)
        {
            _listening = true;
            VRC.Udon.UdonBehaviour self = (VRC.Udon.UdonBehaviour)(Component)this;
            source.RegisterMatchListener(self);
        }
        running = true;
        if (pitchPanel != null) pitchPanel.Begin();
        Draw();
    }

    public void End()
    {
        running = false;
        if (pitchPanel != null) pitchPanel.End();
        ShowBug(BugHidden);
        ShowForms(false, false);
    }

    // From the director: BroadcastDirectorBehaviour.GraphicsBug / GraphicsCaption / GraphicsFull.
    public void SetMode(int value)
    {
        mode = value;
        if (running) Draw();
    }

    // From the director: what the shot on air allows (BroadcastRules.View*).
    public void SetView(int value)
    {
        view = value;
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

    public void Draw()
    {
        if (source == null || !source.matchReady || source.phase == BroadcastRules.MatchNotStarted)
        {
            Present(false, false, false);
            return;
        }
        DrawBug();
        string name = source.batterName;
        // The caption belongs to the batter's close-up, the full form replaces the score bug.
        bool showCaption = mode == BroadcastDirectorBehaviour.GraphicsCaption && view == BroadcastRules.ViewCloseUp
            && name != null && name.Length > 0;
        if (showCaption && captionText != null) captionText.text = BroadcastRules.CaptionText(source.batterOrder, source.batterPosition, name);
        bool showFull = mode == BroadcastDirectorBehaviour.GraphicsFull;
        if (showFull) DrawFull();
        Present(!showFull && view != BroadcastRules.ViewCloseUp, showCaption, showFull);
    }

    private void DrawBug()
    {
        int half = source.half == BroadcastRules.HalfTop ? 0 : 1;
        if (core != null) core.sprite = coreSprites[half];
        if (strips != null) strips.sprite = stripsSprites[half];
        Fit(awayLabel, source.awayName, 176f, 29f);
        Fit(homeLabel, source.homeName, 176f, 29f);
        Fit(awayRuns, source.awayRuns.ToString(), 66f, 50f);
        Fit(homeRuns, source.homeRuns.ToString(), 66f, 50f);
        Fit(inningText, source.inning.ToString(), 34f, 36f);
        Light(ballLamps, source.balls);
        Light(strikeLamps, source.strikes);
        Light(outLamps, source.outs);
        int runners = source.runnerMask;
        for (int i = 0; i < bases.Length; i++) if (bases[i] != null) bases[i].color = (runners & (1 << i)) != 0 ? Color.white : Clear;
        int count = source.pitchCount;
        Fit(pitcherText, source.pitcherName, 284f, 25f);
        if (pitchCountText != null) pitchCountText.text = count >= 0 ? BroadcastRules.Digits(count) : "";
        if (pitchesLabel != null) pitchesLabel.text = count >= 0 ? "PITCHES" : "";
        int order = source.batterOrder;
        if (orderText != null) orderText.text = order > 0 ? order.ToString() : "";
        Fit(batterText, source.batterName, 284f, 25f);
        if (positionText != null) positionText.text = source.batterPosition;
    }

    private void DrawFull()
    {
        int phase = source.phase;
        if (fullTitle != null) fullTitle.text = BroadcastRules.FullTitle(phase, source.inning, source.half);
        if (fullScore != null)
            fullScore.text = BroadcastRules.Abbreviation(source.awayName, "AWY") + "   " + source.awayRuns + "  -  " + source.homeRuns
                + "   " + BroadcastRules.Abbreviation(source.homeName, "HOM");
    }

    private static void Light(Image[] lamps, int count)
    {
        for (int i = 0; i < lamps.Length; i++) if (lamps[i] != null) lamps[i].color = i < count ? Color.white : Clear;
    }

    // One line in a box of `box` design pixels: condensed, then made smaller (BroadcastRules).
    private static void Fit(TextMeshProUGUI label, string line, float box, float size)
    {
        if (label == null || label.text == line) return;
        float needed = BroadcastRules.TextWidth(line) * size;
        label.fontSize = size * BroadcastRules.FitSize(needed, box);
        // Through Component: TextMeshPro's own rectTransform is another one to T# than to Unity (TUKI0309).
        ((Component)label).transform.localScale = new Vector3(BroadcastRules.FitScale(needed, box), 1f, 1f);
        label.text = line;
    }

    private void Present(bool showBug, bool showCaption, bool showFull)
    {
        ShowBug(!showBug ? BugHidden : view == BroadcastRules.ViewPlay ? BugFolded : BugOpen);
        ShowForms(showCaption, showFull);
        if (pitchPanel != null) pitchPanel.SetShown(showBug && view == BroadcastRules.ViewPitch);
    }

    // A hidden bug slides in; on air its two upper lines slide behind the score and back.
    public void ShowBug(int state)
    {
        if (state == _bug && state != BugHidden) return;
        int before = _bug;
        _bug = state;
        if (bug != null && bug.activeSelf != (state != BugHidden)) bug.SetActive(state != BugHidden);
        if (state == BugHidden || bugMotion == null) return;
        string motion = before == BugHidden ? (state == BugFolded ? "InFolded" : "In") : (state == BugFolded ? "Fold" : "Unfold");
        _motionUntil = Time.time + MotionSeconds;
        bugMotion.enabled = true;
        bugMotion.Play(motion, 0, 0f);
        // Its first frame now: this may run after the Animators of this frame.
        bugMotion.Update(0f);
        SendCustomEventDelayedSeconds(nameof(_Rest), MotionSeconds);
    }

#if VVBC_PROFILING
    public void _Rest() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Rest(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_Rest()
#else
    public void _Rest()
#endif
    {
        if (bugMotion != null && Time.time >= _motionUntil - Early) bugMotion.enabled = false;
    }

    // Kept out of Draw: SetActive can run other code.
    public void ShowForms(bool showCaption, bool showFull)
    {
        if (caption != null && caption.activeSelf != showCaption) caption.SetActive(showCaption);
        if (full != null && full.activeSelf != showFull) full.SetActive(showFull);
    }
}
