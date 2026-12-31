using TMPro;
using Tsukimi;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

// The batting place of the tutorial (docs/development/tutorial.md): stepping in and taking a bat,
// locking and freeing the grip, hitting the pitcher. Runs its own lane (LocalLaneBehaviour) and
// reads the lane's result. Ticked by TutorialBehaviour while the local player is in the place.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class TutorialBattingBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "TutorialBattingBehaviour", "none" };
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
    public const int StepIn = 0;
    public const int StepGrip = 1;
    public const int StepHit = 2;

    public const int PageStepIn = 0;
    public const int PageGrip = 1;
    public const int PageHit = 2;
    public const int PageDone = 3;
    public const int PageDesktop = 4;

    // The slowest ball the machine throws, straight down the middle.
    public const float PitchKmh = 90f;
    public const float PitchRpm = 2000f;
    public const float ResetSeconds = 3f;
    public const int HintAfter = 3;

    public TutorialPanelBehaviour panel;
    public LocalLaneBehaviour lane;
    public TextMeshProUGUI doneAsk;
    public UdonBehaviour room;
    [Tooltip("The grip page's two cards: free, then locked. Lit while the bat is held so.")]
    public GameObject[] gripNow = new GameObject[0];
    public GameObject[] gripChecks = new GameObject[0];

    private BatBehaviour _bat;
    private UdonBehaviour _batUdon;
    private GloveBehaviour _glove;
    // Entered with the glove still to take off: once per visit, so that a player may put it on again.
    private bool _gloveDue;
    private BattingFeedbackBehaviour _feedback;
    private bool _here;
    private bool _vr;
    private bool _locked;
    private bool _freed;
    private int _contacts;
    private bool _hadResult;
    private int _misses;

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
        Machine(false);
        if (lane != null && lane.IsBatting()) lane.RequestState(LocalLaneBehaviour.StateBatting);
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
        if (_gloveDue) TakeGloveOff();
        if (lane == null || lane.pitcher == null) return;
        if (!lane.IsBatting()) lane.RequestState(LocalLaneBehaviour.StateBatting);
        if (!panel.restored || panel.finished || panel.completing) return;
        if (_bat == null)
        {
            _bat = TutorialPlayer.Bat();
            if (_bat == null) return;
            _batUdon = (UdonBehaviour)(Component)_bat;
        }
        // The bat's own synced state: 0 = nobody holds it.
        int grip = (int)_batUdon.GetProgramVariable("gripState");
        if (panel.step == StepIn) TickStepIn(grip, (bool)_batUdon.GetProgramVariable("isSpawned"));
        else if (panel.step == StepGrip) TickGrip(grip);
        else TickHit(grip);
    }

    private void TakeGloveOff()
    {
        if (_glove == null) _glove = TutorialPlayer.Glove();
        _gloveDue = !TutorialPlayer.SetGlove(_glove, false);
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
        _locked = false;
        _freed = false;
        _misses = 0;
        if (!TutorialPlayer.InVr())
        {
            panel.ShowPage(PageDesktop);
            return;
        }
        Machine(false);
        if (panel.finished) ShowDone();
        else panel.ShowPage(panel.step);
        ShowGrip(-1);
        if (_here) ReadContacts();
    }

    private void ShowDone()
    {
        doneAsk.text = texts[panel.IsDone(StepHit) ? TextDone : TextNext];
        panel.ShowPage(PageDone);
    }

    private void TickStepIn(int grip, bool spawned)
    {
        bool held = grip != BatGripConstants.GripIdle;
        panel.SetTodo(held ? 3 : !lane.IsLocalInBatterBox() ? 0 : spawned ? 2 : 1);
        if (held) panel.Complete();
    }

    private void TickGrip(int grip)
    {
        ShowGrip(grip);
        if (CountGrip(grip)) panel.Complete();
    }

    // Both ways of holding the bat, in either order.
    public bool CountGrip(int grip)
    {
        if (grip == BatGripConstants.GripLocked) _locked = true;
        else if (grip != BatGripConstants.GripIdle) _freed = true;
        return _locked && _freed;
    }

    private void ShowGrip(int grip)
    {
        if (gripNow.Length < 2) return;
        bool locked = grip == BatGripConstants.GripLocked;
        panel.SetOn(gripNow[0], grip > BatGripConstants.GripIdle && !locked);
        panel.SetOn(gripNow[1], locked);
        panel.SetOn(gripChecks[0], _freed);
        panel.SetOn(gripChecks[1], _locked);
    }

    // The pitcher throws only to a batter who is ready.
    private void TickHit(int grip)
    {
        Machine(grip != BatGripConstants.GripIdle && lane.IsLocalInBatterBox());
        if (_feedback == null)
        {
            ReadContacts();
            return;
        }
        BatContactBehaviour contact = _feedback.contact;
        if (contact != null && contact.contactSequence != _contacts)
        {
            _contacts = contact.contactSequence;
            _hadResult = true;
            Hit(contact.resultVelocity.magnitude * 3.6f);
            return;
        }
        bool result = _feedback.hasResult;
        bool missed = result && !_hadResult && !_feedback.resultIsContact;
        _hadResult = result;
        if (missed) Missed(_feedback.timingYaw);
    }

    public void Hit(float kmh)
    {
        _misses = 0;
        if (panel.Fill(Mathf.RoundToInt(kmh).ToString())) panel.Complete();
    }

    // earlyYaw: how far the bat was ahead of the ball (negative = behind).
    public void Missed(float earlyYaw)
    {
        _misses++;
        if (_misses >= HintAfter) panel.SetHint(texts[earlyYaw > 0f ? TextHintEarly : TextHintLate]);
    }

    private void ReadContacts()
    {
        if (lane == null || lane.feedback == null) return;
        if (_feedback == null) _feedback = lane.feedback.GetComponent<BattingFeedbackBehaviour>();
        if (_feedback == null) return;
        _hadResult = _feedback.hasResult;
        if (_feedback.contact != null) _contacts = _feedback.contact.contactSequence;
    }

    // ---- The pitcher ----

    private void Machine(bool on)
    {
        if (lane == null || lane.pitcher == null || !lane.IsBatting() || lane.pitcher.IsRunning() == on) return;
        if (on) SetUpMachine(lane.pitcher);
        lane.RequestMachineRunning(on);
    }

    private void SetUpMachine(BattingPitcherBehaviour pitcher)
    {
        pitcher.SubmitSettings(PitchKmh, PitchRpm, ResetSeconds, false);
        if (pitcher.PlaylistCount() == 0) pitcher.RequestSaveItem(0, PitchPlaylist.CenterMask, PitchPlaylist.DefaultBuild);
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
        if (room != null) room.SendCustomEvent("_ToPitching");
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
        if (_vr && panel.finished) ShowDone();
    }
}
