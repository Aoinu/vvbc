using TMPro;
using Tsukimi;
using UnityEngine;
using UnityEngine.UI;

// The broadcast's wide displays (docs/development/broadcast-camera.md#boards): the home-run band, the
// score after runs, the two pages of a break (line score, batters due up), the line-ups before the game
// and the final score, one at a time, and the stadium's name that wipes over the picture.
// BroadcastGraphicsBehaviour tells which one; the content is read once as it comes on, and the
// Animators run only during a motion.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class BroadcastBoardsBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "BroadcastBoardsBehaviour", "none" };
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
    // The boards in the order of the arrays below.
    public const int None = -1;
    public const int HomeRun = 0;
    public const int Score = 1;
    public const int Break = 2;
    public const int DueUp = 3;
    public const int Lineups = 4;
    public const int Final = 5;
    public const int Count = 6;

    // The old score stands this long before the runs are added.
    public const float CountDelaySeconds = 1.2f;
    public const float CountSeconds = 0.6f;
    public const float WipeSeconds = 0.95f;
    private const float Early = 0.02f;
    private const int Innings = BroadcastStatsSourceBehaviour.LineInnings;

    public BroadcastSourceBehaviour source;
    public BroadcastStatsSourceBehaviour stats;

    [Tooltip("In the order of the constants: home run, score, break, due up, line-ups, final.")]
    public GameObject[] boards = new GameObject[0];
    public Animator[] motions = new Animator[0];
    [Tooltip("Length of each board's motion.")] public float[] motionSeconds = new float[0];

    [Header("Home run")]
    public Image homeRunBand;
    [Tooltip("Away, home.")] public Sprite[] homeRunSprites = new Sprite[0];

    [Header("Score")]
    [Tooltip("Away, home.")] public Image[] scoreSides = new Image[0];
    [Tooltip("Away scored, away, home scored, home.")] public Sprite[] scoreSprites = new Sprite[0];
    public TextMeshProUGUI[] scoreNames = new TextMeshProUGUI[0];
    public TextMeshProUGUI[] scoreRuns = new TextMeshProUGUI[0];
    [Tooltip("The runs added, on the away and on the home side.")] public GameObject[] plusPlates = new GameObject[0];
    public TextMeshProUGUI[] plusTexts = new TextMeshProUGUI[0];
    [Tooltip("Top, bottom of the inning.")] public GameObject[] scoreHalves = new GameObject[0];
    public TextMeshProUGUI scoreInning;

    [Header("Line score, of the break and of the final score")]
    public TextMeshProUGUI[] lineNames = new TextMeshProUGUI[0];
    public TextMeshProUGUI[] lineHeads = new TextMeshProUGUI[0];
    public TextMeshProUGUI[] lineCells = new TextMeshProUGUI[0];
    [Tooltip("Runs, hits, errors: away, then home.")] public TextMeshProUGUI[] lineTotals = new TextMeshProUGUI[0];
    [Tooltip("The column of the inning that ended.")] public RectTransform[] lineCurrent = new RectTransform[0];
    public float lineNameWidth = 440f;
    public float lineColumnWidth = 125f;

    [Header("Break")]
    public Image breakTitlePlate;
    public Image breakTitleEnd;
    [Tooltip("Away, home.")] public Sprite[] titleSprites = new Sprite[0];
    [Tooltip("Away, home: the title's slanted end.")] public Sprite[] titleEndSprites = new Sprite[0];
    public TextMeshProUGUI breakTitle;
    [Tooltip("Runs, hits, left on base of the half inning.")] public GameObject[] summaryPlates = new GameObject[0];
    public TextMeshProUGUI[] summaryTexts = new TextMeshProUGUI[0];

    [Header("Due up")]
    public Image dueTitlePlate;
    public Image dueTitleEnd;
    public TextMeshProUGUI dueSubtitle;
    public GameObject[] dueCards = new GameObject[0];
    public Image[] dueChips = new Image[0];
    [Tooltip("Away, home.")] public Sprite[] chipSprites = new Sprite[0];
    public TextMeshProUGUI[] dueOrders = new TextMeshProUGUI[0];
    public TextMeshProUGUI[] dueNames = new TextMeshProUGUI[0];
    public TextMeshProUGUI[] duePositions = new TextMeshProUGUI[0];
    public TextMeshProUGUI[] dueAverages = new TextMeshProUGUI[0];
    public TextMeshProUGUI[] dueTotals = new TextMeshProUGUI[0];
    public TextMeshProUGUI[] dueLabels = new TextMeshProUGUI[0];
    public TextMeshProUGUI[] dueFirsts = new TextMeshProUGUI[0];
    public RawImage[] duePictures = new RawImage[0];
    public TextMeshProUGUI[] dueCareerLabels = new TextMeshProUGUI[0];
    public TextMeshProUGUI[] dueCareers = new TextMeshProUGUI[0];
    public Image[] tilePlates = new Image[0];
    public TextMeshProUGUI[] tileNumbers = new TextMeshProUGUI[0];
    public TextMeshProUGUI[] tileTexts = new TextMeshProUGUI[0];
    public Sprite goldSprite;
    public Sprite plainSprite;

    [Header("Line-ups")]
    [Tooltip("Away, home.")] public TextMeshProUGUI[] lineupTeams = new TextMeshProUGUI[0];
    [Tooltip("Away 1-9, home 1-9, away and home pitcher.")] public TextMeshProUGUI[] lineupNames = new TextMeshProUGUI[0];
    public TextMeshProUGUI[] lineupPositions = new TextMeshProUGUI[0];
    public RawImage[] lineupPictures = new RawImage[0];
    public TextMeshProUGUI[] lineupCareers = new TextMeshProUGUI[0];

    [Header("Final score")]
    [Tooltip("Away, home.")] public Image[] finalSides = new Image[0];
    [Tooltip("Away won, away, home won, home.")] public Sprite[] finalSprites = new Sprite[0];
    public TextMeshProUGUI[] finalNames = new TextMeshProUGUI[0];
    public TextMeshProUGUI[] finalRuns = new TextMeshProUGUI[0];
    public GameObject[] winPlates = new GameObject[0];

    [Header("Wipe")]
    public GameObject wipe;
    public Animator wipeMotion;

    private int _shown = None;
    private float _restAt;
    private bool _scoredHome;
    private int _plus;
    private float _countAt = -1f;
    private float _wipeUntil = -1f;

#if VVBC_PROFILING
    private void Start() { double vvbcStart = VvbcBegin(false); VvbcBody_Start(); VvbcEnd(vvbcStart); }
    private void VvbcBody_Start()
#else
    private void Start()
#endif
    {
        Hide();
    }

    public void Hide()
    {
        for (int i = 0; i < boards.Length; i++) SetShown(boards[i], false);
        _shown = None;
        _countAt = -1f;
        StopWipe();
    }

    public void Show(int board)
    {
        if (board == _shown) return;
        if (_shown != None) Switch(_shown, false);
        _shown = board;
        _countAt = -1f;
        if (board == None) return;
        if (board == HomeRun) FillHomeRun();
        else if (board == Break) FillBreak();
        else if (board == DueUp) FillDueUp();
        else if (board == Lineups) FillLineups();
        else if (board == Final) FillFinal();
        Enter(board);
    }

    // The runs of one team (`plus` of them new); once more while it is shown: further runs.
    public void ShowScore(bool home, int plus)
    {
        if (_shown != None && _shown != Score) Switch(_shown, false);
        _shown = Score;
        _scoredHome = home;
        _plus = plus;
        FillScore();
        Enter(Score);
        _countAt = Time.time + CountDelaySeconds;
        SendCustomEventDelayedSeconds(nameof(_Count), CountDelaySeconds);
    }

    // Kept out of the callers: SetActive can run other code.
    public void Enter(int board)
    {
        Switch(board, true);
        PlayMotion(board, "In", motionSeconds[board]);
    }

    public void Switch(int board, bool shown) { SetShown(boards[board], shown); }

    private static void SetShown(GameObject part, bool shown)
    {
        if (part != null && part.activeSelf != shown) part.SetActive(shown);
    }

    private void PlayMotion(int board, string state, float seconds)
    {
        Animator motion = motions[board];
        if (motion == null) return;
        _restAt = Time.time + seconds;
        motion.enabled = true;
        motion.Play(state, 0, 0f);
        // Its first frame now: this may run after the Animators of this frame.
        motion.Update(0f);
        SendCustomEventDelayedSeconds(nameof(_Rest), seconds);
    }

#if VVBC_PROFILING
    public void _Rest() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Rest(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_Rest()
#else
    public void _Rest()
#endif
    {
        if (_shown != None && motions[_shown] != null && Time.time >= _restAt - Early) motions[_shown].enabled = false;
    }

    // ---- Home run, score ----

    private void FillHomeRun()
    {
        if (homeRunBand != null) homeRunBand.sprite = homeRunSprites[source.half == BroadcastRules.HalfTop ? 0 : 1];
    }

    private void FillScore()
    {
        int scored = _scoredHome ? 1 : 0;
        for (int side = 0; side < 2; side++)
        {
            bool on = side == scored;
            if (scoreSides[side] != null) scoreSides[side].sprite = scoreSprites[side * 2 + (on ? 0 : 1)];
            BroadcastText.Fit(scoreNames[side], TeamName(side), 534f, 64f);
            int runs = TeamRuns(side);
            SetRuns(side, on ? Mathf.Max(0, runs - _plus) : runs, false);
            SetShown(plusPlates[side], false);
        }
        SetShown(scoreHalves[0], source.half == BroadcastRules.HalfTop);
        SetShown(scoreHalves[1], source.half != BroadcastRules.HalfTop);
        BroadcastText.Fit(scoreInning, source.inning.ToString(), 60f, 46f);
    }

    private string TeamName(int side) { return side == 1 ? source.homeName : source.awayName; }

    private int TeamRuns(int side) { return side == 1 ? source.homeRuns : source.awayRuns; }

    private void SetRuns(int side, int runs, bool gold)
    {
        BroadcastText.Fit(scoreRuns[side], runs.ToString(), 190f, 170f);
        scoreRuns[side].color = gold ? BroadcastText.Gold : BroadcastText.Text;
    }

    // The new score falls into place, with the runs added.
#if VVBC_PROFILING
    public void _Count() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Count(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_Count()
#else
    public void _Count()
#endif
    {
        if (_countAt < 0f || Time.time < _countAt - Early) return;
        _countAt = -1f;
        int side = _scoredHome ? 1 : 0;
        SetRuns(side, TeamRuns(side), true);
        if (plusTexts[side] != null) plusTexts[side].text = "+" + _plus;
        SetShown(plusPlates[side], true);
        PlayMotion(Score, side == 1 ? "CountHome" : "CountAway", CountSeconds);
    }

    // ---- Break ----

    private void FillBreak()
    {
        stats.PrepareLineScore(false);
        FillLineScore(0);
        int side = stats.breakHalf == BroadcastRules.HalfTop ? 0 : 1;
        SetTitle(breakTitlePlate, breakTitleEnd, side);
        BroadcastText.Fit(breakTitle, BroadcastRules.BreakTitle(Mathf.Max(1, stats.breakInning), stats.breakHalf), 480f, 42f);
        SetSummary(0, stats.breakRuns);
        SetSummary(1, stats.breakHits);
        SetSummary(2, stats.breakLeft);
    }

    private void SetTitle(Image plate, Image end, int side)
    {
        if (plate != null) plate.sprite = titleSprites[side];
        if (end != null) end.sprite = titleEndSprites[side];
    }

    private void SetSummary(int i, int value)
    {
        SetShown(summaryPlates[i], value >= 0);
        if (value >= 0) BroadcastText.Fit(summaryTexts[i], value.ToString(), 60f, 50f);
    }

    // `which`: 0 = the break's, 1 = the final score's.
    private void FillLineScore(int which)
    {
        int[] runs = stats.lineRuns;
        int first = stats.lineFirst;
        int current = stats.lineCurrent;
        for (int i = 0; i < Innings; i++)
        {
            TextMeshProUGUI head = lineHeads[which * Innings + i];
            BroadcastText.Fit(head, (first + i).ToString(), 80f, 25f);
            head.color = i == current ? CurrentInning : BroadcastText.Mute;
            for (int side = 0; side < 2; side++)
            {
                int value = runs[side * Innings + i];
                TextMeshProUGUI cell = lineCells[(which * 2 + side) * Innings + i];
                BroadcastText.Fit(cell, value == BroadcastStatsSourceBehaviour.LineBlank ? "" : value == BroadcastStatsSourceBehaviour.LineUnneeded ? "X" : value.ToString(), 90f, 42f);
                cell.color = value > 0 ? BroadcastText.Gold : value < 0 ? BroadcastText.Mute : BroadcastText.Text;
            }
        }
        RectTransform column = lineCurrent[which];
        if (column != null)
        {
            // Out of the board's mask when no inning is marked.
            column.anchoredPosition = new Vector2(current >= 0 ? lineNameWidth + lineColumnWidth * current : -2000f, column.anchoredPosition.y);
        }
        for (int side = 0; side < 2; side++)
        {
            int at = (which * 2 + side) * 3;
            BroadcastText.Fit(lineNames[which * 2 + side], TeamName(side), lineNameWidth - 40f, 34f);
            BroadcastText.Fit(lineTotals[at], TeamRuns(side).ToString(), 76f, 50f);
            BroadcastText.Fit(lineTotals[at + 1], stats.lineHits[side].ToString(), 76f, 42f);
            BroadcastText.Fit(lineTotals[at + 2], stats.lineErrors[side].ToString(), 76f, 42f);
        }
    }

    private static Color CurrentInning { get { return new Color32(0x8F, 0xE4, 0xFA, 0xFF); } }

    private void FillDueUp()
    {
        stats.PrepareDueUp();
        int side = source.half == BroadcastRules.HalfTop ? 0 : 1;
        SetTitle(dueTitlePlate, dueTitleEnd, side);
        BroadcastText.Fit(dueSubtitle, BroadcastRules.InningText(source.inning, source.half) + "   " + TeamName(side), 540f, 28f);
        for (int i = 0; i < BroadcastStatsSourceBehaviour.DueUpCount; i++) FillDueCard(i, side);
    }

    private void FillDueCard(int i, int side)
    {
        int card = BroadcastStatsSourceBehaviour.CardDueUp + i;
        string name = stats.cardName[card];
        bool used = name.Length > 0;
        SetShown(dueCards[i], used);
        if (!used) return;
        if (dueChips[i] != null) dueChips[i].sprite = chipSprites[side];
        bool pictured = LayDueCard(i, stats.cardPicture[card]);
        BroadcastText.Fit(dueOrders[i], stats.cardOrder[card].ToString(), pictured ? 66f : 88f, pictured ? 72f : 88f);
        BroadcastText.Fit(dueNames[i], name, pictured ? 224f : 330f, 48f);
        BroadcastText.Fit(duePositions[i], BroadcastRules.PositionName(stats.cardPosition[card]), 250f, 28f);
        BroadcastText.Fit(dueAverages[i], stats.cardAverage[card], 130f, 60f);
        string totals = stats.cardFirstTotal[card];
        if (stats.cardSecondTotal[card].Length > 0) totals += "   " + stats.cardSecondTotal[card];
        BroadcastText.Fit(dueTotals[i], totals, 210f, 26f);
        BroadcastText.Tiles(stats, card, tilePlates, tileNumbers, tileTexts, i * BroadcastStatsSourceBehaviour.MaxTiles, 25f, 568f, goldSprite, plainSprite);
        BroadcastText.Fit(dueLabels[i], stats.complete ? "TODAY" : "", 100f, 20f);
        BroadcastText.Fit(dueFirsts[i], stats.complete && stats.cardTileCount[card] == 0 ? "FIRST AT-BAT" : "", 400f, 28f);
        int career = card * BroadcastStatsSourceBehaviour.CareerValues;
        string line = "";
        for (int k = 0; k < stats.cardCareerCount[card] && k < 2; k++)
            line += (k > 0 ? "   " : "") + stats.cardCareerCaptions[career + k] + " " + stats.cardCareerValues[career + k];
        BroadcastText.Fit(dueCareerLabels[i], line.Length > 0 ? "CAREER" : "", 80f, 20f);
        BroadcastText.Fit(dueCareers[i], line, 210f, 26f);
    }

    public const float DuePicture = 132f;
    public const float DueChip = 96f;
    public const float DueChipPictured = 72f;

    // The chip is the team's colour behind the picture too. True with a picture.
    private bool LayDueCard(int i, Texture shown)
    {
        RawImage image = duePictures[i];
        bool pictured = shown != null;
        // Its number and name are set anew: they have other sizes.
        if (image.enabled != pictured)
        {
            dueOrders[i].text = "";
            dueNames[i].text = "";
        }
        image.texture = shown;
        image.enabled = pictured;
        float left = pictured ? DuePicture : 0f;
        float chip = pictured ? DueChipPictured : DueChip;
        RectTransform plate = (RectTransform)((Component)dueChips[i]).transform;
        plate.sizeDelta = new Vector2(left + chip, plate.sizeDelta.y);
        MoveTo(dueOrders[i], left + chip * 0.5f);
        MoveTo(dueNames[i], left + chip + 20f);
        MoveTo(duePositions[i], left + chip + 20f);
        return pictured;
    }

    private static void MoveTo(TextMeshProUGUI label, float x)
    {
        RectTransform box = (RectTransform)((Component)label).transform;
        box.anchoredPosition = new Vector2(x, box.anchoredPosition.y);
    }

    // ---- Line-ups, final score ----

    private void FillLineups()
    {
        stats.PrepareLineups();
        for (int side = 0; side < 2; side++) BroadcastText.Fit(lineupTeams[side], TeamName(side), 640f, 56f);
        for (int i = 0; i < lineupNames.Length; i++)
        {
            string career = stats.lineupCareerValues[i];
            bool pitcher = i >= BroadcastStatsSourceBehaviour.LineupPitcher;
            float left = pitcher ? 196f : 284f;
            BroadcastText.Fit(lineupNames[i], stats.lineupNames[i], (career.Length > 0 ? 714f : 864f) - left, pitcher ? 46f : 42f);
            BroadcastText.Fit(lineupCareers[i], career, 134f, 38f);
            Texture picture = stats.lineupPictures[i];
            lineupPictures[i].texture = picture;
            lineupPictures[i].enabled = picture != null;
        }
        for (int i = 0; i < lineupPositions.Length; i++) BroadcastText.Fit(lineupPositions[i], stats.lineupPositions[i], 90f, 34f);
    }

    private void FillFinal()
    {
        stats.PrepareLineScore(true);
        FillLineScore(1);
        int winner = stats.winner;
        for (int side = 0; side < 2; side++)
        {
            bool won = side == winner;
            if (finalSides[side] != null) finalSides[side].sprite = finalSprites[side * 2 + (won ? 0 : 1)];
            BroadcastText.Fit(finalNames[side], TeamName(side), 572f, 66f);
            BroadcastText.Fit(finalRuns[side], TeamRuns(side).ToString(), 200f, 190f);
            finalRuns[side].color = won ? BroadcastText.Gold : BroadcastText.Text;
            SetShown(winPlates[side], won);
        }
    }

    // ---- Wipe ----

    // The stadium's name passes over the picture; it covers all of it from
    // BroadcastDirectorBehaviour.WipeCoverSeconds on for a moment.
    public void StartWipe()
    {
        _wipeUntil = Time.time + WipeSeconds;
        SetShown(wipe, true);
        if (wipeMotion != null)
        {
            wipeMotion.enabled = true;
            wipeMotion.Play("In", 0, 0f);
            wipeMotion.Update(0f);
        }
        SendCustomEventDelayedSeconds(nameof(_WipeOver), WipeSeconds);
    }

    public void StopWipe()
    {
        _wipeUntil = -1f;
        SetShown(wipe, false);
    }

#if VVBC_PROFILING
    public void _WipeOver() { double vvbcStart = VvbcBegin(false); VvbcBodyU_WipeOver(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_WipeOver()
#else
    public void _WipeOver()
#endif
    {
        if (_wipeUntil >= 0f && Time.time >= _wipeUntil - Early) StopWipe();
    }
}
