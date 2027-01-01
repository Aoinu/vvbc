using TMPro;
using Tsukimi;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.Udon;

// The pitching place of the tutorial (docs/development/tutorial.md): the release plate, a 4-seam,
// changing a pitch slot in the menu, choosing type and location, a breaking ball. Runs its own lane
// (LocalLaneBehaviour) and reads its mound; writes no setting. A breaking ball is told by its palm
// and its timing, as the mound judged them. Ticked by TutorialBehaviour while
// the local player is in the place.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class TutorialPitchingBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "TutorialPitchingBehaviour", "none" };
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
    public const int StepPlate = 0;
    public const int StepStraight = 1;
    public const int StepSlot = 2;
    public const int StepChoose = 3;
    public const int StepBreaking = 4;

    public const int PagePlate = 0;
    public const int PageStraight = 1;
    public const int PageSlot = 2;
    public const int PageChoose = 3;
    public const int PageBreaking = 4;
    public const int PageDone = 5;
    public const int PageDesktop = 6;

    public const int HintAfter = 3;
    // A ball left free this long comes back to the glove, in seconds.
    public const float ReturnSeconds = 3f;
    // The breaking ball is done with three good palms, or after this many of the type whatever they were.
    public const int GoodPitches = 3;
    public const int EnoughPitches = 8;
    // A good palm: inside the green lines of the mound's guide, where the pose costs nothing.
    public const float GoodPose = 0.999f;
    // The verdict stands this far above the release plate's centre, in metres.
    public const float VerdictHeight = 0.42f;

    // What to put right first after a pitch: the palm (it makes the break), then the timing (control only).
    public const int CauseNone = 0;
    public const int CausePalm = 1;
    public const int CausePalmUp = 2;
    public const int CauseEarly = 3;
    public const int CauseLate = 4;

    // What points at the thing to do in the first step: at the mound, or at the release plate on it.
    public const int MarkNone = 0;
    public const int MarkMound = 1;
    public const int MarkPlate = 2;

    public TutorialPanelBehaviour panel;
    public LocalLaneBehaviour lane;
    public UdonBehaviour room;
    public TextMeshProUGUI chooseAsk;
    public TextMeshProUGUI breakingAsk;
    public TextMeshProUGUI doneAsk;
    [Tooltip("The type chosen, on the pages of steps 4 and 5; the location on that of step 4.")]
    public TextMeshProUGUI[] typeTexts = new TextMeshProUGUI[0];
    public TextMeshProUGUI placeText;
    [Tooltip("The nine cells of the zone as the pitcher sees it.")]
    public GameObject[] zoneCells = new GameObject[0];

    [Header("The release plate: what points at it until it is grabbed (moved by their Animators)")]
    public GameObject moundMark;
    [Tooltip("The Behaviour puts it on the release plate.")]
    public GameObject plateMark;

    [Header("The breaking ball: how to hold the palm, and how it was")]
    public TextMeshProUGUI palmAsk;
    public TextMeshProUGUI palmText;
    public TextMeshProUGUI timingText;
    [Tooltip("The palm seen from above, the catcher at the top, for a right-hander; mirrored for the other hand.")]
    public RectTransform palmView;
    [Tooltip("The good range: a radial fill from the top, clockwise.")]
    public Image palmRange;
    public RectTransform palmIdeal;
    public Image palmThrown;
    [Tooltip("Shown while the training assist helps the control.")]
    public GameObject assistNote;
    [Tooltip("The short verdict at the release plate.")]
    public Transform verdict;
    public TextMeshProUGUI verdictText;
    public Color plainColor = Color.white;
    public Color goodColor = Color.green;
    public Color fixColor = Color.yellow;

    [Header("Scene (wired by the menu's Connect)")]
    public VVBC.Menu.UnifiedMenuNavigationBehaviour menu;

    private PlayerPerkBehaviour _perks;
    private GloveBehaviour _glove;
    private BallBehaviour _ball;
    private bool _here;
    private bool _vr;
    private bool _adjusting;
    private Vector3 _plateBefore;
    private int _releases;
    private int _pitch;
    private int _fails;
    private bool _ballFree;
    private float _freeSince;
    private int _shownType = -1;
    // Entered with the glove still to put on: once per visit, so that a player may take it off again.
    private bool _gloveDue;
    // The breaking balls of the step so far, and the good ones.
    private int _thrown;
    private int _good;
    private int _palmType = -1;
    private int _palmHand = -1;
    private int _shownCell = -1;
    private int _mark = MarkNone;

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
        _vr = TutorialPlayer.InVr();
        if (!_vr) panel.ShowPage(PageDesktop);
    }

    // ---- From the room ----

#if VVBC_PROFILING
    public void _Enter()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_Enter();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_Enter()
#else
    public void _Enter()
#endif
    {
        _here = true;
        _gloveDue = true;
        _OnStep();
    }

#if VVBC_PROFILING
    public void _Leave()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_Leave();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_Leave()
#else
    public void _Leave()
#endif
    {
        _here = false;
        HideVerdict();
        ShowMark(MarkNone);
        if (lane != null && lane.IsPitching()) lane.RequestState(LocalLaneBehaviour.StatePitching);
    }

#if VVBC_PROFILING
    public void _Tick()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_Tick();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_Tick()
#else
    public void _Tick()
#endif
    {
        if (!_vr) return;
        if (_gloveDue) PutGloveOn();
        if (lane == null || lane.mound == null) return;
        if (_ball == null && !FindBall()) return;
        if (!lane.IsPitching()) lane.RequestState(LocalLaneBehaviour.StatePitching);
        bool ready = lane.mound.state != ManualPitchBehaviour.StateInactive;
        if (ready) ReturnBall();
        if (!panel.restored || panel.finished || panel.completing) return;
        if (_perks == null)
        {
            _perks = PerkLookup.Local();
            if (_perks == null) return;
        }
        if (!_perks.IsRepertoireRestored()) return;
        if (panel.step == StepPlate) TickPlate();
        else if (panel.step == StepSlot) TickSlot(ready);
        else if (panel.step == StepChoose) TickChoose();
        else TickPitch();
    }

    private bool FindBall()
    {
        _ball = lane.GetComponentInChildren<BallBehaviour>(true);
        if (_ball == null) return false;
        ReadReleases();
        return true;
    }

    // ---- Steps ----

#if VVBC_PROFILING
    public void _OnStep()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnStep();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnStep()
#else
    public void _OnStep()
#endif
    {
        _fails = 0;
        _thrown = 0;
        _good = 0;
        _adjusting = false;
        HideVerdict();
        ShowMark(MarkNone);
        _shownType = -1;
        _shownCell = -1;
        if (!TutorialPlayer.InVr())
        {
            panel.ShowPage(PageDesktop);
            return;
        }
        if (panel.finished)
        {
            _OnTextsChanged();
            panel.ShowPage(PageDone);
            return;
        }
        _OnTextsChanged();
        panel.ShowPage(panel.step);
        if (_here) ReadReleases();
    }

    private void ReadReleases()
    {
        if (_ball == null) return;
        _releases = _ball.releaseCount;
        _pitch = lane.mound.releasePitchNumber;
    }

    // Moved and confirmed: the plate was let go of somewhere else than where it was.
    private void TickPlate()
    {
        ManualPitchBehaviour mound = lane.mound;
        bool adjusting = mound.Adjusting();
        if (adjusting && !_adjusting) _plateBefore = mound.CalibratedReleaseOffset();
        bool ended = _adjusting && !adjusting;
        _adjusting = adjusting;
        if (ended && mound.HasCalibratedRelease() && mound.CalibratedReleaseOffset() != _plateBefore)
        {
            panel.Complete();
            ShowMark(MarkNone);
            return;
        }
        int mark = MarkFor(mound.inMound, mound.gripShown, adjusting);
        if (mark == MarkPlate && plateMark != null) plateMark.transform.SetPositionAndRotation(mound.PoseOrigin(), mound.PlateFrame());
        ShowMark(mark);
    }

    // Nothing points at a plate in the hand, nor at one that cannot be grabbed now (the ball is in
    // the throwing hand, or the glove is off).
    public static int MarkFor(bool onMound, bool grip, bool held)
    {
        if (held) return MarkNone;
        if (!onMound) return MarkMound;
        return grip ? MarkPlate : MarkNone;
    }

    private void ShowMark(int mark)
    {
        if (mark == _mark) return;
        _mark = mark;
        _ApplyMark();
    }

    // Public, so that the calls do not save the locals of every method that changes the mark.
    public void _ApplyMark()
    {
        if (moundMark != null) moundMark.SetActive(_mark == MarkMound);
        if (plateMark != null) plateMark.SetActive(_mark == MarkPlate);
    }

    private void TickSlot(bool onMound)
    {
        if (_perks.HasPitchType(PitchType.Sweeper) || _perks.GetPitchSlotCount() < 2)
        {
            panel.SetTodo(4);
            panel.Complete();
            return;
        }
        bool shown = menu != null && menu.MenuShown();
        panel.SetTodo(onMound ? 0 : !shown ? 1 : menu.CurrentPage() == VVBC.Menu.UnifiedMenuNavigationBehaviour.PagePitchTypes ? 3 : 2);
    }

    private void TickChoose()
    {
        ManualPitchBehaviour mound = lane.mound;
        bool chosen = mound.state != ManualPitchBehaviour.StateInactive && mound.SelectedPitchType() == TargetType();
        bool locked = mound.state == ManualPitchBehaviour.StateLockedReady;
        ShowChoice(mound, locked);
        panel.SetTodo(!chosen ? 0 : locked ? 2 : 1);
        if (chosen && locked) panel.Complete();
    }

    private void TickPitch()
    {
        ManualPitchBehaviour mound = lane.mound;
        if (panel.step == StepBreaking)
        {
            ShowType(mound, 1);
            // The hand and the player's own types can be known after the step began.
            if (TargetType() != _palmType || Hand() != _palmHand) _OnTextsChanged();
        }
        if (_ball.releaseCount == _releases) return;
        _releases = _ball.releaseCount;
        int number = mound.releasePitchNumber;
        if (number != 0 && number != _pitch)
        {
            _pitch = number;
            float kmh = mound.releaseVelocity.magnitude * 3.6f;
            if (panel.step == StepBreaking) JudgeBreaking(mound, kmh);
            else Pitched(mound.releasePitchType, kmh);
        }
        else
        {
            HideVerdict();
            Rejected(mound.debugReason);
        }
    }

    public void Pitched(int type, float kmh)
    {
        // Another type is no failure, and does not count.
        if (type != PitchType.FourSeam) return;
        _fails = 0;
        if (panel.Fill(Mathf.RoundToInt(kmh).ToString() + " km/h")) panel.Complete();
    }

    // ---- The breaking ball: judged by what the mound judged the release by ----

    private void JudgeBreaking(ManualPitchBehaviour mound, float kmh)
    {
        HideVerdict();
        if (mound.releasePitchType != TargetType()) return;
        bool good = mound.debugPoseQuality >= GoodPose;
        float error = mound.ResultPoseError();
        int cause = Cause(good, mound.ResultSnapLimited(), mound.ResultTiming());
        bool done = CountBreaking(good);
        if (good) panel.Fill(Mathf.RoundToInt(kmh).ToString() + " km/h");
        else if (_fails >= HintAfter) panel.SetHint(texts[TextHintPalm]);
        ShowResult(cause, error, good, mound.ResultTiming());
        ShowVerdict(mound, cause, error);
        if (done) panel.Complete();
    }

    // True when the step is done: with three good ones, or with enough of them.
    public bool CountBreaking(bool good)
    {
        _thrown++;
        if (good)
        {
            _good++;
            _fails = 0;
        }
        else _fails++;
        return _good >= GoodPitches || _thrown >= EnoughPitches;
    }

    public static int Cause(bool goodPalm, bool tippedUp, int timing)
    {
        if (!goodPalm) return tippedUp ? CausePalmUp : CausePalm;
        return TimingCause(timing);
    }

    public static int TimingCause(int timing)
    {
        if (timing == ReleasePlateMath.TimingEarly) return CauseEarly;
        if (timing == ReleasePlateMath.TimingAuto || timing == ReleasePlateMath.TimingLate) return CauseLate;
        return CauseNone;
    }

    // Degrees as they are told: to the nearest five.
    public static int Told(float degrees)
    {
        return Mathf.RoundToInt(Mathf.Abs(degrees) / 5f) * 5;
    }

    // The side to turn the palm to, named by the body so that it is right for both hands:
    // positive (pronation) is the throwing arm's side, negative the glove's.
    public string SideName(float degrees)
    {
        return texts[degrees > 0f ? TextSideArm : TextSideGlove];
    }

    // How to hold the palm of a type before the throw.
    public string PalmAsk(bool judged, float idealTwist)
    {
        if (!judged) return texts[TextPalmAny];
        int degrees = Told(idealTwist);
        return degrees == 0 ? texts[TextPalmFront] : string.Format(texts[TextPalmTurn], degrees, SideName(idealTwist));
    }

    // How far the palm is to be turned, and where to: back against its error.
    public string PalmFix(int text, float error)
    {
        return string.Format(texts[text], Told(error), SideName(-error));
    }

    private void ShowResult(int cause, float error, bool good, int timing)
    {
        bool up = cause == CausePalmUp;
        palmText.text = good ? texts[TextGood] : up ? texts[TextPalmUp] : PalmFix(TextPalmFix, error);
        palmText.color = good ? goodColor : fixColor;
        int when = TimingCause(timing);
        timingText.text = texts[when == CauseEarly ? TextEarly : when == CauseLate ? TextLate : TextGood];
        timingText.color = when == CauseNone ? goodColor : fixColor;
        // On the drawing: as far off the ideal as it was judged. A palm tipped up is off another way.
        bool drawn = !up && _palmHand >= 0 && lane.mound.PoseEvaluated(_palmType);
        if (drawn)
        {
            ((Component)palmThrown).transform.localRotation = Quaternion.Euler(0f, 0f, -(lane.mound.IdealTwist(_palmType) + error));
            palmThrown.color = good ? goodColor : fixColor;
        }
        panel.SetOn(palmThrown.gameObject, drawn);
    }

    private void ShowVerdict(ManualPitchBehaviour mound, int cause, float error)
    {
        verdictText.text = cause == CausePalm ? PalmFix(TextVerdictPalm, error)
            : texts[cause == CausePalmUp ? TextVerdictUp : cause == CauseEarly ? TextVerdictEarly : cause == CauseLate ? TextVerdictLate : TextVerdictGood];
        verdictText.color = cause == CauseNone ? goodColor : fixColor;
        // A canvas is read from behind its forward: the pitcher looks towards the plate.
        verdict.SetPositionAndRotation(mound.PoseOrigin() + Vector3.up * VerdictHeight, mound.PlateFrame());
        panel.SetOn(verdict.gameObject, true);
    }

    private void HideVerdict()
    {
        if (verdict != null) panel.SetOn(verdict.gameObject, false);
    }

    // The throwing hand: the glove's setting, which the mound follows once it is stood on.
    private int Hand()
    {
        return _glove != null ? _glove.throwHand : lane.mound.ThrowingHand();
    }

    // What to do, before the first pitch of the step.
    private void ShowPalm()
    {
        ManualPitchBehaviour mound = lane != null ? lane.mound : null;
        if (mound == null || palmView == null) return;
        _palmType = TargetType();
        _palmHand = Hand();
        bool judged = mound.PoseEvaluated(_palmType);
        float ideal = mound.IdealTwist(_palmType);
        float range = Mathf.Clamp(mound.PoseGoodAngle(_palmType), 0f, 90f);
        palmAsk.text = PalmAsk(judged, ideal);
        // Twists grow to the throwing arm's side, clockwise from above for a right-hander.
        palmView.localScale = new Vector3(_palmHand == GloveBehaviour.HandLeft ? -1f : 1f, 1f, 1f);
        palmIdeal.localRotation = Quaternion.Euler(0f, 0f, judged ? -ideal : 0f);
        palmRange.fillAmount = judged ? range / 180f : 1f;
        ((Component)palmRange).transform.localRotation = Quaternion.Euler(0f, 0f, judged ? range - ideal : 0f);
        palmText.text = "-";
        palmText.color = plainColor;
        timingText.text = texts[TextRelease];
        timingText.color = plainColor;
        panel.SetOn(palmThrown.gameObject, false);
        panel.SetOn(assistNote, _perks != null && _perks.IsTrainingAssisted());
    }

    public void Rejected(string reason)
    {
        _fails++;
        if (_fails >= HintAfter) panel.SetHint(texts[reason.StartsWith("plate") ? TextHintPlate : TextHintArm]);
    }

    // The type steps 4 and 5 are done with: the sweeper, or for a player without one their own
    // second type (the first with one slot).
    public int TargetType()
    {
        if (_perks == null || _perks.HasPitchType(PitchType.Sweeper)) return PitchType.Sweeper;
        int type = _perks.GetRepertoireType(_perks.GetPitchSlotCount() > 1 && _perks.GetUsableRepertoireCount() > 1 ? 1 : 0);
        return type < 0 ? PitchType.FourSeam : type;
    }

    // ---- The mound ----

    // A pitch needs the glove on.
    private void PutGloveOn()
    {
        if (_glove == null) _glove = TutorialPlayer.Glove();
        _gloveDue = !TutorialPlayer.SetGlove(_glove, true);
    }

    // A pitched ball, or one that rolled away, comes back by itself.
    private void ReturnBall()
    {
        bool free = !_ball.IsHeld();
        if (free && !_ballFree) _freeSince = Time.time;
        _ballFree = free;
        if (!free || Time.time - _freeSince < ReturnSeconds) return;
        _ballFree = false;
        lane.mound.RecallBall();
    }

    // ---- What the pages show ----

    // "Slider SL" without its code.
    public string TypeName(int type)
    {
        string name = texts[TextTypes + PitchType.Safe(type)];
        int code = name.LastIndexOf(' ');
        return code > 0 ? name.Substring(0, code) : name;
    }

    private void ShowType(ManualPitchBehaviour mound, int page)
    {
        int type = mound.state == ManualPitchBehaviour.StateInactive ? -1 : mound.SelectedPitchType();
        if (type != _shownType)
        {
            _shownType = type;
            typeTexts[page].text = type < 0 ? "-" : TypeName(type);
        }
    }

    private void ShowChoice(ManualPitchBehaviour mound, bool locked)
    {
        ShowType(mound, 0);
        int cell = 0;
        if (locked)
        {
            StrikeZoneBehaviour zone = lane.homePlate;
            Vector2 at = mound.LockedCoordinates();
            cell = ZoneCell(at.x, at.y, zone.width, zone.EffectiveBottom(), zone.EffectiveTop());
        }
        if (cell == _shownCell) return;
        _shownCell = cell;
        placeText.text = cell > 0 ? cell.ToString() : locked ? texts[TextOutside] : "-";
        for (int i = 0; i < 9; i++) panel.SetOn(zoneCells[i], i + 1 == cell);
    }

    // 1 to 9 from the upper left as the pitcher sees the zone; 0 outside it. h is to the catcher's right.
    public static int ZoneCell(float h, float v, float width, float bottom, float top)
    {
        float column = (0.5f - h / width) * 3f;
        float row = (top - v) / (top - bottom) * 3f;
        if (column < 0f || column >= 3f || row < 0f || row >= 3f) return 0;
        return (int)row * 3 + (int)column + 1;
    }

#if VVBC_PROFILING
    public void _OnNext()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnNext();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnNext()
#else
    public void _OnNext()
#endif
    {
        if (room != null) room.SendCustomEvent("_ToPerks");
    }

#if VVBC_PROFILING
    public void _OnTextsChanged()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnTextsChanged();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnTextsChanged()
#else
    public void _OnTextsChanged()
#endif
    {
        string name = TypeName(TargetType());
        chooseAsk.text = string.Format(texts[TextChoose], name);
        breakingAsk.text = string.Format(texts[TextBreaking], name);
        doneAsk.text = panel.IsDone(StepBreaking) ? string.Format(texts[TextDone], name) : texts[TextNext];
        _shownType = -1;
        _shownCell = -1;
        // A change of language starts the page over: the next pitch is told in the new one.
        if (panel.step == StepBreaking && !panel.finished) ShowPalm();
        HideVerdict();
    }
}
