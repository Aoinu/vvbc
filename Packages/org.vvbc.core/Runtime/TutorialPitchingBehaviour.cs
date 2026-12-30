using TMPro;
using Tsukimi;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

// The pitching place of the tutorial (docs/development/tutorial.md): the release plate, a 4-seam,
// changing a pitch slot in the menu, choosing type and location, a breaking ball. Runs its own lane
// (LocalLaneBehaviour) and reads its mound; writes no setting. Ticked by TutorialBehaviour while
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
    // On the mound, for putting the glove on: this near its centre, in metres.
    public const float MoundRadius = 1.6f;

    public TutorialPanelBehaviour panel;
    public LocalLaneBehaviour lane;
    public UdonBehaviour room;
    public TextMeshProUGUI chooseAsk;
    public TextMeshProUGUI breakingAsk;
    public TextMeshProUGUI doneAsk;
    [Tooltip("The type chosen and the location, on the pages of steps 4 and 5.")]
    public TextMeshProUGUI[] typeTexts = new TextMeshProUGUI[0];
    public TextMeshProUGUI[] placeTexts = new TextMeshProUGUI[0];
    [Tooltip("The nine cells of the zone as the pitcher sees it, per page.")]
    public GameObject[] zoneCells = new GameObject[0];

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
    private int _shownCell = -1;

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
        if (!_vr || lane == null || lane.mound == null) return;
        if (_ball == null && !FindBall()) return;
        if (!lane.IsPitching()) lane.RequestState(LocalLaneBehaviour.StatePitching);
        WearGloveOnMound();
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
        _adjusting = false;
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
        if (ended && mound.HasCalibratedRelease() && mound.CalibratedReleaseOffset() != _plateBefore) panel.Complete();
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
        ShowChoice(mound, 0, locked);
        panel.SetTodo(!chosen ? 0 : locked ? 2 : 1);
        if (chosen && locked) panel.Complete();
    }

    private void TickPitch()
    {
        ManualPitchBehaviour mound = lane.mound;
        if (panel.step == StepBreaking) ShowChoice(mound, 1, mound.state == ManualPitchBehaviour.StateLockedReady);
        if (_ball.releaseCount == _releases) return;
        _releases = _ball.releaseCount;
        int number = mound.releasePitchNumber;
        if (number != 0 && number != _pitch)
        {
            _pitch = number;
            Pitched(mound.releasePitchType, mound.releaseVelocity.magnitude * 3.6f);
        }
        else Rejected(mound.debugReason);
    }

    public void Pitched(int type, float kmh)
    {
        int asked = panel.step == StepBreaking ? TargetType() : PitchType.FourSeam;
        // Another type is no failure, and does not count.
        if (type != asked) return;
        _fails = 0;
        if (panel.Fill(Mathf.RoundToInt(kmh).ToString() + " km/h")) panel.Complete();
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

    private void WearGloveOnMound()
    {
        VRCPlayerApi local = Networking.LocalPlayer;
        if (!Utilities.IsValid(local)) return;
        Vector3 away = local.GetPosition() - lane.mound.ReleaseAnchorPosition();
        away.y = 0f;
        if (away.sqrMagnitude > MoundRadius * MoundRadius) return;
        if (_glove == null) _glove = TutorialPlayer.Glove();
        if (_glove != null && !_glove.equipped && !_glove.IsAutomaticEquipment()) _glove.SetEquipped(true);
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

    private void ShowChoice(ManualPitchBehaviour mound, int page, bool locked)
    {
        int type = mound.state == ManualPitchBehaviour.StateInactive ? -1 : mound.SelectedPitchType();
        if (type != _shownType)
        {
            _shownType = type;
            typeTexts[page].text = type < 0 ? "-" : TypeName(type);
        }
        int cell = 0;
        if (locked)
        {
            StrikeZoneBehaviour zone = lane.homePlate;
            Vector2 at = mound.LockedCoordinates();
            cell = ZoneCell(at.x, at.y, zone.width, zone.EffectiveBottom(), zone.EffectiveTop());
        }
        if (cell == _shownCell) return;
        _shownCell = cell;
        placeTexts[page].text = cell > 0 ? cell.ToString() : locked ? texts[TextOutside] : "-";
        for (int i = 0; i < 9; i++) panel.SetOn(zoneCells[page * 9 + i], i + 1 == cell);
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
    }
}
