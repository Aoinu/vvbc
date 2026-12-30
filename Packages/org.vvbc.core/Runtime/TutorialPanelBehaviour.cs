using TMPro;
using Tsukimi;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Persistence;
using VRC.SDKBase;
using VRC.Udon;

// The control panel of one place of the tutorial (docs/development/tutorial.md): the steps, the
// ones already done (kept in PlayerData), and the page in sight with its three balls, its menu
// steps and its hint. The place's own Behaviour (station) decides which page a step shows and when
// the step is done. This client only; draws when something changes.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class TutorialPanelBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "TutorialPanelBehaviour", "none" };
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
    public const int SlotCount = 3;
    public const int TodoCount = 4;
    // Time a finished step stays in sight before the next one, in seconds.
    public const float DoneSeconds = 1.2f;

    [Tooltip("PlayerData key of the steps done (one bit per step).")]
    public string saveKey = "";
    public int stepCount = 1;
    [Tooltip("The step \"Again\" on the last page goes back to.")]
    public int againStep;
    [Tooltip("The place's Behaviour: receives _OnStep when the step in sight changed, _OnNext from the last page's main button.")]
    public UdonBehaviour station;
    [Tooltip("Told _OnTutorialFinished whenever the last page comes up (the clubhouse's guide, on the Perk panel). Optional.")]
    public UdonBehaviour finishListener;

    [Header("Head: one entry per step")]
    public GameObject[] stepButtons = new GameObject[0];
    public GameObject[] stepChosen = new GameObject[0];
    public GameObject[] stepChecks = new GameObject[0];
    public GameObject[] stepNumbers = new GameObject[0];

    [Header("Pages")]
    public GameObject[] pages = new GameObject[0];
    [Tooltip("Three per page (null on a page without them).")]
    public Image[] slotFills = new Image[0];
    public TextMeshProUGUI[] slotTexts = new TextMeshProUGUI[0];
    public GameObject[] slotChecks = new GameObject[0];
    [Tooltip("Four per page: the menu steps' marks and what is said under the one to do.")]
    public GameObject[] todoNow = new GameObject[0];
    public GameObject[] todoRings = new GameObject[0];
    public GameObject[] todoChecks = new GameObject[0];
    public GameObject[] todoNotes = new GameObject[0];
    [Tooltip("One per page: why it does not work (null on a page without one).")]
    public TextMeshProUGUI[] hints = new TextMeshProUGUI[0];

    [Tooltip("Texts that name a control: one for VR, one for the desktop.")]
    public GameObject[] vrTexts = new GameObject[0];
    public GameObject[] desktopTexts = new GameObject[0];

    [Header("Look")]
    public Color slotColor = new Color(0.067f, 0.318f, 0.361f, 1f);
    public Color emptyColor = new Color(0.145f, 0.165f, 0.188f, 1f);
    public Color slotInk = Color.white;
    public Color emptyInk = new Color(0.498f, 0.549f, 0.580f, 1f);

    // Read by the station: the step in sight, the last page, the steps done, and whether the saved
    // ones were read (nothing counts before).
    [HideInInspector] public int step;
    [HideInInspector] public bool finished;
    [HideInInspector] public int done;
    [HideInInspector] public bool restored;
    // The step in sight was just done and the next one follows.
    [HideInInspector] public bool completing;

    private int _page = -1;
    private int _filled;
    private readonly string[] _slots = new string[SlotCount];
    private int _todo;
    private string _hint = "";
    private float _advanceAt;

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
        bool vr = TutorialPlayer.InVr();
        for (int i = 0; i < vrTexts.Length; i++) SetOn(vrTexts[i], vr);
        for (int i = 0; i < desktopTexts.Length; i++) SetOn(desktopTexts[i], !vr);
        for (int i = 0; i < pages.Length; i++) if (pages[i] != null && i != _page) pages[i].SetActive(false);
        Pick(step);
    }

#if VVBC_PROFILING
    public override void OnPlayerRestored(VRCPlayerApi player)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_OnPlayerRestored(player);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_OnPlayerRestored(VRCPlayerApi player)
#else
    public override void OnPlayerRestored(VRCPlayerApi player)
#endif
    {
        if (!Utilities.IsValid(player) || !player.isLocal || restored) return;
        int saved = 0;
        if (saveKey != "" && PlayerData.TryGetInt(player, saveKey, out int value)) saved = value;
        Restore(saved);
    }

    // Goes on from the first step that is not done; with all done, from the last page.
    public void Restore(int saved)
    {
        restored = true;
        done = saved;
        if (IsAllDone()) Finish();
        else Pick(FirstOpen());
    }

    // done keeps the steps this player does not get here (a desktop player's fifth fielding step).
    public bool IsAllDone() { return (done | ~((1 << stepCount) - 1)) == -1; }
    public bool IsDone(int which) { return (done & (1 << which)) != 0; }

    public int FirstOpen()
    {
        for (int i = 0; i < stepCount; i++) if (!IsDone(i)) return i;
        return 0;
    }

    // Fewer steps for a player who cannot do them all; before the saved ones are read or after.
    public void SetStepCount(int count)
    {
        if (count == stepCount) return;
        stepCount = count;
        if (restored) Restore(done);
        else DrawHead();
    }

    // ---- Moving between the steps ----

    public void Pick(int which)
    {
        step = Mathf.Clamp(which, 0, stepCount - 1);
        finished = false;
        Changed();
    }

    public void Finish()
    {
        step = stepCount - 1;
        finished = true;
        Changed();
        if (finishListener != null) finishListener.SendCustomEvent("_OnTutorialFinished");
    }

    private void Changed()
    {
        completing = false;
        if (!finished) ClearSlots();
        _todo = 0;
        _hint = "";
        DrawHead();
        if (station != null) station.SendCustomEvent("_OnStep");
    }

    // The step in sight is done: it is kept, and the next one follows shortly.
    public void Complete()
    {
        if (completing || finished) return;
        completing = true;
        MarkDone();
        DrawHead();
        _advanceAt = Time.time + DoneSeconds;
        SendCustomEventDelayedSeconds(nameof(_Advance), DoneSeconds);
    }

    // Done by a button: the next step follows at once.
    public void CompleteNow()
    {
        if (finished) return;
        MarkDone();
        Next();
    }

    private void MarkDone()
    {
        if (IsDone(step)) return;
        done |= 1 << step;
        Save();
    }

    public void Save()
    {
        if (restored && saveKey != "") PlayerData.SetInt(saveKey, done);
    }

    // A step picked by hand in the meantime cancels it.
#if VVBC_PROFILING
    public void _Advance()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_Advance();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_Advance()
#else
    public void _Advance()
#endif
    {
        if (!completing || Time.time < _advanceAt - 0.05f) return;
        Next();
    }

    public void Next()
    {
        if (step + 1 < stepCount) Pick(step + 1);
        else Finish();
    }

#if VVBC_PROFILING
    public void _Step1() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Step1(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Step1() { Pick(0); }
#else
    public void _Step1() { Pick(0); }
#endif
#if VVBC_PROFILING
    public void _Step2() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Step2(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Step2() { Pick(1); }
#else
    public void _Step2() { Pick(1); }
#endif
#if VVBC_PROFILING
    public void _Step3() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Step3(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Step3() { Pick(2); }
#else
    public void _Step3() { Pick(2); }
#endif
#if VVBC_PROFILING
    public void _Step4() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Step4(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Step4() { Pick(3); }
#else
    public void _Step4() { Pick(3); }
#endif
#if VVBC_PROFILING
    public void _Step5() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Step5(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Step5() { Pick(4); }
#else
    public void _Step5() { Pick(4); }
#endif
#if VVBC_PROFILING
    public void _Skip() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Skip(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Skip() { Next(); }
#else
    public void _Skip() { Next(); }
#endif
    // "Use it as it is": the step is done without a change.
#if VVBC_PROFILING
    public void _Keep() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Keep(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Keep() { CompleteNow(); }
#else
    public void _Keep() { CompleteNow(); }
#endif
#if VVBC_PROFILING
    public void _Again() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Again(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Again() { Pick(againStep); }
#else
    public void _Again() { Pick(againStep); }
#endif
#if VVBC_PROFILING
    public void _Next() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Next(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Next() { if (station != null) station.SendCustomEvent("_OnNext"); }
#else
    public void _Next() { if (station != null) station.SendCustomEvent("_OnNext"); }
#endif

    // ---- What the page shows ----

    // Three balls again from none (a station whose step starts over).
    public void ResetSlots()
    {
        ClearSlots();
        DrawSlots();
    }

    public void ShowPage(int page)
    {
        if (page != _page)
        {
            if (_page >= 0 && _page < pages.Length && pages[_page] != null) pages[_page].SetActive(false);
            _page = page;
            if (page >= 0 && page < pages.Length && pages[page] != null) pages[page].SetActive(true);
        }
        DrawSlots();
        DrawTodo();
        DrawHint();
    }

    public int Page() { return _page; }
    public int Filled() { return _filled; }

    // The next ball: its text, or a check mark for an empty one. True with all three.
    public bool Fill(string text)
    {
        if (_filled < SlotCount)
        {
            _slots[_filled] = text;
            _filled++;
        }
        SetHint("");
        DrawSlots();
        return _filled >= SlotCount;
    }

    public void ClearSlots()
    {
        _filled = 0;
        for (int i = 0; i < SlotCount; i++) _slots[i] = "";
    }

    // How many of the page's menu steps are done.
    public void SetTodo(int count)
    {
        if (count == _todo) return;
        _todo = count;
        DrawTodo();
    }

    public int Todo() { return _todo; }

    public void SetHint(string text)
    {
        if (text == _hint) return;
        _hint = text;
        DrawHint();
    }

    public string Hint() { return _hint; }

    // ---- Drawing ----

    public void DrawHead()
    {
        for (int i = 0; i < stepButtons.Length; i++)
        {
            SetOn(stepButtons[i], i < stepCount);
            SetOn(stepChosen[i], i == step);
            SetOn(stepChecks[i], IsDone(i));
            SetOn(stepNumbers[i], !IsDone(i));
        }
    }

    public void DrawSlots()
    {
        int first = _page * SlotCount;
        if (_page < 0 || first + SlotCount > slotFills.Length || slotFills[first] == null) return;
        for (int i = 0; i < SlotCount; i++)
        {
            bool full = i < _filled;
            slotFills[first + i].color = full ? slotColor : emptyColor;
            TextMeshProUGUI text = slotTexts[first + i];
            text.text = full ? _slots[i] : (i + 1).ToString();
            text.color = full ? slotInk : emptyInk;
            SetOn(slotChecks[first + i], full && _slots[i] == "");
        }
    }

    public void DrawTodo()
    {
        int first = _page * TodoCount;
        if (_page < 0 || first + TodoCount > todoRings.Length) return;
        for (int i = 0; i < TodoCount; i++)
        {
            SetOn(todoNow[first + i], i == _todo);
            SetOn(todoRings[first + i], i >= _todo);
            SetOn(todoChecks[first + i], i < _todo);
            SetOn(todoNotes[first + i], i == _todo);
        }
    }

    private void DrawHint()
    {
        if (_page < 0 || _page >= hints.Length || hints[_page] == null) return;
        hints[_page].text = _hint;
    }

    public void SetOn(GameObject target, bool on)
    {
        if (target != null && target.activeSelf != on) target.SetActive(on);
    }
}
