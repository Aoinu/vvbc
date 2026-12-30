using TMPro;
using Tsukimi;
using UnityEngine;
using UnityEngine.UI;

// The broadcast's lower third (docs/development/broadcast-camera.md#cards): one card at the bottom left
// for the batter coming up (his day so far), the batter who is out, the home run and the pitcher, and
// the steal tag over the score bug. BroadcastGraphicsBehaviour tells which one; the content is read
// once as it comes on. The Animators run only during a motion.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class BroadcastLowerThirdBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "BroadcastLowerThirdBehaviour", "none" };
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
    public const float MotionSeconds = 1.3f;
    public const float TagSeconds = 4f;
    // Heights in design pixels: the team's tab, the name's line, and the part under it of each card.
    public const float TabHeight = 36f;
    public const float MainHeight = 92f;
    public const float SubHeight = 62f;
    public const float FlightHeight = 42f;
    public const float PitcherHeight = 84f;
    // The career's line at the lower end of a batter's or pitcher's card, and the width of a card without a picture.
    public const float CareerHeight = 42f;
    public const float Width = 980f;
    public const float Bottom = 1044f;
    private const float Early = 0.02f;

    public BroadcastSourceBehaviour source;
    public BroadcastStatsSourceBehaviour stats;
    [Tooltip("Type and speed of the pitch the batter struck out on.")] public BroadcastPitchSourceBehaviour pitches;

    [Header("Card")]
    public RectTransform card;
    public Animator cardMotion;
    [Tooltip("The shadow's box, as high as the card without the tab.")] public RectTransform shadow;
    [Tooltip("Away, home.")] public Sprite[] tabSprites = new Sprite[0];
    public Sprite[] chipSprites = new Sprite[0];
    public Image tab;
    public Image tabEnd;
    public Image chip;
    public TextMeshProUGUI teamText;
    public TextMeshProUGUI chipText;
    public TextMeshProUGUI nameText;
    public TextMeshProUGUI positionText;
    [Tooltip("Right end of the name's line: the day in numbers, or a line of text.")] public GameObject day;
    public TextMeshProUGUI averageText;
    public TextMeshProUGUI firstTotalText;
    public TextMeshProUGUI secondTotalText;
    public TextMeshProUGUI noteText;

    [Header("Under the name")]
    public GameObject batterPart;
    public Image[] tilePlates = new Image[0];
    public TextMeshProUGUI[] tileNumbers = new TextMeshProUGUI[0];
    public TextMeshProUGUI[] tileTexts = new TextMeshProUGUI[0];
    public Sprite goldSprite;
    public Sprite plainSprite;
    public TextMeshProUGUI firstAtBatText;
    public GameObject outPart;
    public TextMeshProUGUI outText;
    public TextMeshProUGUI outPitchText;
    public GameObject homeRunPart;
    public TextMeshProUGUI homeRunText;
    [Tooltip("Distance, exit speed, launch angle.")] public TextMeshProUGUI[] flightTexts = new TextMeshProUGUI[0];
    public GameObject pitcherPart;
    [Tooltip("Pitches, strikeouts, walks, hits, runs.")] public TextMeshProUGUI[] pitcherTexts = new TextMeshProUGUI[0];
    public TextMeshProUGUI topSpeedText;

    [Header("Picture and career")]
    [Tooltip("The name's line and the part under it: a picture moves them to the right.")] public RectTransform[] sides = new RectTransform[0];
    public GameObject picturePart;
    [Tooltip("The team's colour behind the picture.")] public Image picturePlate;
    public RawImage picture;
    [Tooltip("The gold line over the picture and over the name, two parts of one.")] public RectTransform[] goldLines = new RectTransform[0];
    public GameObject careerPart;
    public TextMeshProUGUI[] careerCaptions = new TextMeshProUGUI[0];
    public TextMeshProUGUI[] careerValues = new TextMeshProUGUI[0];

    [Header("Steal tag")]
    public GameObject tag;
    public Animator tagMotion;
    public Image tagPlate;
    [Tooltip("Stolen, put out.")] public Sprite[] tagSprites = new Sprite[0];
    public TextMeshProUGUI tagTitle;
    public TextMeshProUGUI tagName;
    public TextMeshProUGUI tagRight;

    private int _form;
    private int _person;
    private float _cardUntil;
    private int _stealSerial;
    private float _tagUntil;
    private float _tagRestAt;

#if VVBC_PROFILING
    private void Start() { double vvbcStart = VvbcBegin(false); VvbcBody_Start(); VvbcEnd(vvbcStart); }
    private void VvbcBody_Start()
#else
    private void Start()
#endif
    {
        Hide();
    }

    public void Begin()
    {
        if (stats != null) _stealSerial = stats.stealSerial;
    }

    public void Hide()
    {
        _form = BroadcastDirectorBehaviour.GraphicsBug;
        ShowCard(false);
        ShowTag(false);
    }

    // The card of a graphics mode (BroadcastDirectorBehaviour.Graphics*), GraphicsBug = none. `person`
    // is who it is about: another one is a new card.
    public void Show(int form, int person)
    {
        if (form == _form && person == _person) return;
        _form = form;
        _person = person;
        if (form == BroadcastDirectorBehaviour.GraphicsBug || !Fill(form, person))
        {
            ShowCard(false);
            return;
        }
        ShowCard(true);
        _cardUntil = Time.time + MotionSeconds;
        PlayMotion(cardMotion, "In");
        SendCustomEventDelayedSeconds(nameof(_Rest), MotionSeconds);
    }

    // False when there is nobody to show.
    private bool Fill(int form, int person)
    {
        if (stats == null || source == null) return false;
        if (form == BroadcastDirectorBehaviour.GraphicsPitcher) return FillPitcher();
        if (form == BroadcastDirectorBehaviour.GraphicsOut) stats.PrepareOut();
        else if (form == BroadcastDirectorBehaviour.GraphicsHomeRunCard) stats.PrepareHomeRun(person);
        else stats.PrepareBatter();
        const int at = BroadcastStatsSourceBehaviour.CardBatter;
        string name = stats.cardName[at];
        if (name.Length == 0) return false;
        int order = stats.cardOrder[at];
        string average = stats.cardAverage[at];
        bool batting = form == BroadcastDirectorBehaviour.GraphicsBatter;
        // His day belongs to the batter coming up; it is known when the match was followed from its start.
        bool known = batting && stats.complete;
        bool counted = known && average.Length > 0;
        FillName(stats.cardTeam[at], order > 0 ? order.ToString() : "", name, 380f);
        BroadcastText.Fit(positionText, BroadcastRules.PositionName(stats.cardPosition[at]), counted ? 180f : 330f, 28f);
        // Without the numbers the position moves to the card's right end.
        MovePosition(counted ? PositionInside : PositionOutside);
        BroadcastText.Fit(noteText, "", 300f, 30f);
        if (counted)
        {
            BroadcastText.Fit(averageText, average, 100f, 54f);
            BroadcastText.Fit(firstTotalText, stats.cardFirstTotal[at], 134f, 32f);
            BroadcastText.Fit(secondTotalText, stats.cardSecondTotal[at], 134f, 32f);
        }
        if (known)
        {
            BroadcastText.Tiles(stats, at, tilePlates, tileNumbers, tileTexts, 0, 25f, 948f, goldSprite, plainSprite);
            if (firstAtBatText != null) firstAtBatText.text = stats.cardTileCount[at] == 0 ? "FIRST AT-BAT" : "";
        }
        else if (form == BroadcastDirectorBehaviour.GraphicsOut) FillOut();
        else if (form == BroadcastDirectorBehaviour.GraphicsHomeRunCard) FillHomeRun();
        float sub = batting ? (known ? SubHeight : 0f) : form == BroadcastDirectorBehaviour.GraphicsOut ? SubHeight : SubHeight + FlightHeight;
        Finish(batting ? at : -1, stats.cardTeam[at], sub);
        ShowParts(counted, known, form == BroadcastDirectorBehaviour.GraphicsOut, form == BroadcastDirectorBehaviour.GraphicsHomeRunCard, false);
        return true;
    }

    public const float PositionInside = 680f;
    public const float PositionOutside = 956f;

    private void MovePosition(float right)
    {
        if (positionText == null) return;
        RectTransform box = (RectTransform)((Component)positionText).transform;
        box.anchoredPosition = new Vector2(right, box.anchoredPosition.y);
    }

    private void FillName(int team, string number, string name, float room)
    {
        int side = team == 1 ? 1 : 0;
        if (tab != null) tab.sprite = tabSprites[side];
        if (tabEnd != null) tabEnd.sprite = tabSprites[side + 2];
        if (chip != null) chip.sprite = chipSprites[side];
        BroadcastText.Fit(teamText, side == 1 ? source.homeName : source.awayName, 248f, 24f);
        BroadcastText.Fit(chipText, number, 84f, 72f);
        BroadcastText.Fit(nameText, name, room, 54f);
    }

    private void FillOut()
    {
        int result = stats.cardResult;
        string text = BroadcastRules.ResultText(result);
        SetSlanted(outText, text.Length > 0 && !BroadcastRules.IsHit(result) ? text : "OUT");
        string pitch = "";
        if (result == BroadcastRules.ResultStrikeout && pitches != null && pitches.kmh > 0)
        {
            string type = BroadcastRules.PitchName(pitches.type);
            pitch = (type.Length > 0 ? type + "   " : "") + pitches.kmh + " km/h";
        }
        BroadcastText.Fit(outPitchText, pitch, 460f, 30f);
    }

    private void FillHomeRun()
    {
        SetSlanted(homeRunText, BroadcastRules.HomeRunText(stats.cardRuns));
        SetFlight(0, stats.homeRunMetres, " m");
        SetFlight(1, stats.homeRunKmh, " km/h");
        SetFlight(2, stats.homeRunDegrees, "\u00B0");
    }

    private void SetFlight(int i, int value, string unit)
    {
        if (i < flightTexts.Length && flightTexts[i] != null) flightTexts[i].text = value > 0 ? value + unit : "-";
    }

    // The design's 8 degrees, as TextMeshPro counts them (its rich text; no names go in here).
    private static void SetSlanted(TextMeshProUGUI label, string text)
    {
        if (label != null) label.text = "<i angle=14>" + text + "</i>";
    }

    private bool FillPitcher()
    {
        stats.PreparePitcher();
        string name = stats.pitcherName;
        if (name.Length == 0) return false;
        int team = source.half == BroadcastRules.HalfTop ? 1 : 0;
        FillName(team, "P", name, 520f);
        BroadcastText.Fit(positionText, "", 180f, 28f);
        BroadcastText.Fit(noteText, BroadcastRules.Ordinal(source.inning) + " INNING", 296f, 30f);
        bool known = stats.complete;
        SetNumber(0, source.pitchCount);
        SetNumber(1, known ? stats.pitcherStrikeouts : -1);
        SetNumber(2, known ? stats.pitcherWalks : -1);
        SetNumber(3, known ? stats.pitcherHits : -1);
        SetNumber(4, known ? stats.pitcherRuns : -1);
        if (topSpeedText != null) topSpeedText.text = stats.pitcherTopKmh > 0 ? stats.pitcherTopKmh.ToString() : "-";
        Finish(BroadcastStatsSourceBehaviour.CardPitcher, team, PitcherHeight);
        ShowParts(false, false, false, false, true);
        return true;
    }

    // What Finish found; ShowParts shows it.
    private bool _withPicture, _withCareer;

    // Picture, career and size of the card. `at` = its place in the stats, -1 = a card without either; `sub` = height
    // of the part under the name.
    private void Finish(int at, int team, float sub)
    {
        Texture shown = at >= 0 ? stats.cardPicture[at] : null;
        int count = at >= 0 ? Mathf.Min(stats.cardCareerCount[at], careerValues.Length) : 0;
        if (count > 0)
        {
            FillCareer(at, count);
            RectTransform row = (RectTransform)careerPart.transform;
            row.anchoredPosition = new Vector2(0f, -sub);
            sub += CareerHeight;
        }
        // A square as high as the card without the tab.
        float side = shown != null ? MainHeight + sub : 0f;
        if (shown != null)
        {
            picture.texture = shown;
            picturePlate.sprite = tabSprites[team == 1 ? 1 : 0];
            Vector2 square = new Vector2(side, side);
            ((RectTransform)((Component)picture).transform).sizeDelta = square;
            ((RectTransform)((Component)picturePlate).transform).sizeDelta = square;
        }
        for (int i = 0; i < sides.Length; i++) sides[i].anchoredPosition = new Vector2(side, sides[i].anchoredPosition.y);
        for (int i = 0; i < goldLines.Length; i++)
        {
            goldLines[i].sizeDelta = new Vector2(Width + side, goldLines[i].sizeDelta.y);
            goldLines[i].anchoredPosition = new Vector2(i == 0 ? 0f : -side, 0f);
        }
        SetSize(side, sub);
        _withPicture = shown != null;
        _withCareer = count > 0;
    }

    public const float CareerLeft = 140f;
    public const float CareerStep = 200f;

    private void FillCareer(int at, int count)
    {
        at *= BroadcastStatsSourceBehaviour.CareerValues;
        for (int i = 0; i < careerValues.Length; i++)
        {
            string caption = i < count ? stats.cardCareerCaptions[at + i] : "";
            float width = Mathf.Min(BroadcastRules.TextWidth(caption) * 20f, 90f);
            BroadcastText.Fit(careerCaptions[i], caption, 90f, 20f);
            BroadcastText.Fit(careerValues[i], i < count ? stats.cardCareerValues[at + i] : "", CareerStep - width - 20f, 28f);
            RectTransform box = (RectTransform)((Component)careerValues[i]).transform;
            box.anchoredPosition = new Vector2(CareerLeft + CareerStep * i + width + 10f, box.anchoredPosition.y);
        }
    }

    private void SetNumber(int i, int value)
    {
        if (i < pitcherTexts.Length && pitcherTexts[i] != null) pitcherTexts[i].text = value >= 0 ? value.ToString() : "-";
    }

    // The card stands on the design's bottom line, whatever is under the name.
    private void SetSize(float side, float sub)
    {
        if (card != null) card.anchoredPosition = new Vector2(card.anchoredPosition.x, -(Bottom - TabHeight - MainHeight - sub));
        if (shadow != null) shadow.sizeDelta = new Vector2(Width + side, MainHeight + sub);
    }

    // Kept out of Fill: SetActive can run other code.
    public void ShowParts(bool showDay, bool batter, bool putOut, bool homeRun, bool pitcher)
    {
        SetShown(day, showDay);
        SetShown(batterPart, batter);
        SetShown(outPart, putOut);
        SetShown(homeRunPart, homeRun);
        SetShown(pitcherPart, pitcher);
        SetShown(picturePart, _withPicture);
        SetShown(careerPart, _withCareer);
    }

    public void ShowCard(bool shown)
    {
        if (card != null) SetShown(card.gameObject, shown);
    }

    public void ShowTag(bool shown) { SetShown(tag, shown); }

    private static void SetShown(GameObject part, bool shown)
    {
        if (part != null && part.activeSelf != shown) part.SetActive(shown);
    }

    // On every match change: a new steal is shown over the score bug for TagSeconds. `room` = the bug
    // is on air.
    public void ShowSteal(bool room)
    {
        if (stats == null) return;
        bool fresh = stats.stealSerial != _stealSerial;
        _stealSerial = stats.stealSerial;
        if (fresh && room)
        {
            FillTag(stats.stealKind, stats.stealBase, stats.stealTotal);
            float now = Time.time;
            _tagUntil = now + TagSeconds;
            _tagRestAt = now + MotionSeconds;
            ShowTag(true);
            PlayMotion(tagMotion, "In");
            SendCustomEventDelayedSeconds(nameof(_Rest), MotionSeconds);
            SendCustomEventDelayedSeconds(nameof(_TagOver), TagSeconds);
        }
        else if (!room)
        {
            _tagUntil = 0f;
            ShowTag(false);
        }
    }

    private void FillTag(int kind, int at, int total)
    {
        bool stolen = kind == BroadcastRules.StealStolen;
        if (tagPlate != null) tagPlate.sprite = tagSprites[stolen ? 0 : 1];
        if (tagTitle != null) tagTitle.color = stolen ? BroadcastText.Ink : BroadcastText.Text;
        SetSlanted(tagTitle, BroadcastRules.StealTitle(kind));
        BroadcastText.Fit(tagName, stats.stealName, 280f, 32f);
        BroadcastText.Fit(tagRight, stolen ? (total > 0 ? "TODAY " + total : "") : BroadcastRules.BaseText(at), 150f, 28f);
    }

    private static void PlayMotion(Animator motion, string state)
    {
        if (motion == null) return;
        motion.enabled = true;
        motion.Play(state, 0, 0f);
        // Its first frame now: this may run after the Animators of this frame.
        motion.Update(0f);
    }

#if VVBC_PROFILING
    public void _Rest() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Rest(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_Rest()
#else
    public void _Rest()
#endif
    {
        float now = Time.time + Early;
        if (cardMotion != null && now >= _cardUntil) cardMotion.enabled = false;
        if (tagMotion != null && now >= _tagRestAt) tagMotion.enabled = false;
    }

#if VVBC_PROFILING
    public void _TagOver() { double vvbcStart = VvbcBegin(false); VvbcBodyU_TagOver(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_TagOver()
#else
    public void _TagOver()
#endif
    {
        if (Time.time >= _tagUntil - Early) ShowTag(false);
    }
}
