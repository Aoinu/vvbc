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

    [Tooltip("3 OUT over the inning, the count and the bases.")] public GameObject threeOuts;

    [Header("Cards and boards")]
    public BroadcastLowerThirdBehaviour lowerThird;
    public BroadcastBoardsBehaviour boards;

    [HideInInspector] public bool running;
    [HideInInspector] public int mode;
    [HideInInspector] public int view = BroadcastRules.ViewOther;

    // Set by the director before the mode that shows them: the team and the runs of the score display,
    // the batter of the home-run card.
    [HideInInspector] public bool scoredHome;
    [HideInInspector] public int scoredRuns;
    [HideInInspector] public int homeRunBatter;

    // 3 OUT stays this long after the half inning was over in the match state.
    public const float ThreeOutsSeconds = 2f;

    private bool _listening;
    private int _bug;
    private int _half;
    private float _threeOutsUntil;
    private float _motionUntil;

#if VVBC_PROFILING
    private void Start() { double vvbcStart = VvbcBegin(false); VvbcBody_Start(); VvbcEnd(vvbcStart); }
    private void VvbcBody_Start()
#else
    private void Start()
#endif
    {
        ShowBug(BugHidden);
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
        _half = 0;
        _threeOutsUntil = 0f;
        if (lowerThird != null) lowerThird.Begin();
        if (pitchPanel != null) pitchPanel.Begin();
        Draw();
    }

    public void End()
    {
        running = false;
        if (pitchPanel != null) pitchPanel.End();
        ShowBug(BugHidden);
        if (lowerThird != null) lowerThird.Hide();
        if (boards != null) boards.Hide();
    }

    // From the director: BroadcastDirectorBehaviour.Graphics*.
    public void SetMode(int value)
    {
        mode = value;
        if (!running) return;
        if (value == BroadcastDirectorBehaviour.GraphicsScore && boards != null && InMatch()) boards.ShowScore(scoredHome, scoredRuns);
        Draw();
    }

    // The stadium's name over the picture; false when it cannot be shown (the cut is then made at once).
    public bool StartWipe()
    {
        if (!running || boards == null || !InMatch()) return false;
        boards.StartWipe();
        return true;
    }

    public void StopWipe()
    {
        if (boards != null) boards.StopWipe();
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

    private bool InMatch() { return source != null && source.matchReady && source.phase != BroadcastRules.MatchNotStarted; }

    public void Draw()
    {
        if (!InMatch())
        {
            Present(false, BroadcastBoardsBehaviour.None, BroadcastDirectorBehaviour.GraphicsBug, 0);
            return;
        }
        // A board takes the place of the score bug; it stands on the home-run band.
        int board = BroadcastRules.BoardOf(mode);
        bool showBug = (board == BroadcastBoardsBehaviour.None || board == BroadcastBoardsBehaviour.HomeRun) && view != BroadcastRules.ViewCloseUp;
        if (showBug) DrawBug();
        Present(showBug, board, BroadcastRules.CardOf(mode, view), mode == BroadcastDirectorBehaviour.GraphicsHomeRunCard ? homeRunBatter
            : mode == BroadcastDirectorBehaviour.GraphicsOut ? source.outBatterId
            : mode == BroadcastDirectorBehaviour.GraphicsPitcher ? source.pitcherId : source.batterId);
    }

    private void DrawBug()
    {
        int half = source.half == BroadcastRules.HalfTop ? 0 : 1;
        if (core != null) core.sprite = coreSprites[half];
        if (strips != null) strips.sprite = stripsSprites[half];
        BroadcastText.Fit(awayLabel, source.awayName, 176f, 29f);
        BroadcastText.Fit(homeLabel, source.homeName, 176f, 29f);
        BroadcastText.Fit(awayRuns, source.awayRuns.ToString(), 66f, 50f);
        BroadcastText.Fit(homeRuns, source.homeRuns.ToString(), 66f, 50f);
        BroadcastText.Fit(inningText, source.inning.ToString(), 34f, 36f);
        Light(ballLamps, source.balls);
        Light(strikeLamps, source.strikes);
        Light(outLamps, source.outs);
        int runners = source.runnerMask;
        for (int i = 0; i < bases.Length; i++) if (bases[i] != null) bases[i].color = (runners & (1 << i)) != 0 ? Color.white : Clear;
        int count = source.pitchCount;
        BroadcastText.Fit(pitcherText, source.pitcherName, 284f, 25f);
        if (pitchCountText != null) pitchCountText.text = count >= 0 ? BroadcastRules.Digits(count) : "";
        if (pitchesLabel != null) pitchesLabel.text = count >= 0 ? "PITCHES" : "";
        int order = source.batterOrder;
        if (orderText != null) orderText.text = order > 0 ? order.ToString() : "";
        BroadcastText.Fit(batterText, source.batterName, 284f, 25f);
        if (positionText != null) positionText.text = source.batterPosition;
        DrawThreeOuts(source.inning * 2 + source.half, source.outs, Time.time);
    }

    // The third out, until the match state is in the next half inning and a moment longer.
    private void DrawThreeOuts(int halfNow, int outs, float now)
    {
        if (outs >= 3) _threeOutsUntil = now + ThreeOutsSeconds;
        else if (halfNow > _half && _half > 0) _threeOutsUntil = now + ThreeOutsSeconds;
        _half = halfNow;
        bool shown = now < _threeOutsUntil - Early;
        ShowThreeOuts(shown);
        if (shown) SendCustomEventDelayedSeconds(nameof(_ThreeOutsOver), ThreeOutsSeconds);
    }

    public void ShowThreeOuts(bool shown)
    {
        if (threeOuts != null && threeOuts.activeSelf != shown) threeOuts.SetActive(shown);
    }

#if VVBC_PROFILING
    public void _ThreeOutsOver() { double vvbcStart = VvbcBegin(false); VvbcBodyU_ThreeOutsOver(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_ThreeOutsOver()
#else
    public void _ThreeOutsOver()
#endif
    {
        if (Time.time >= _threeOutsUntil - Early) ShowThreeOuts(running && source != null && source.outs >= 3 && source.matchReady);
    }

    private static void Light(Image[] lamps, int count)
    {
        for (int i = 0; i < lamps.Length; i++) if (lamps[i] != null) lamps[i].color = i < count ? Color.white : Clear;
    }

    private void Present(bool showBug, int board, int card, int person)
    {
        ShowBug(!showBug ? BugHidden : view == BroadcastRules.ViewPlay ? BugFolded : BugOpen);
        if (boards != null) boards.Show(board);
        if (lowerThird != null)
        {
            lowerThird.Show(card, person);
            lowerThird.ShowSteal(showBug);
        }
        // The pitcher's card stands where the pitches are.
        if (pitchPanel != null) pitchPanel.SetShown(showBug && view == BroadcastRules.ViewPitch && card == BroadcastDirectorBehaviour.GraphicsBug);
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
}
