using TMPro;
using Tsukimi;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

// The Perk place of the tutorial (docs/development/tutorial.md): what weakening something gives, the
// perk suggested for a fielder and for a pitcher, and setting it in the menu. Reads the menu and
// the player's perks; changes neither. Ticked by TutorialBehaviour while the local player is there.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class TutorialPerksBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "TutorialPerksBehaviour", "none" };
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
    public const int StepHow = 0;
    public const int StepSuggest = 1;
    public const int StepSet = 2;

    public const int PageHow = 0;
    // Fielder, then pitcher.
    public const int PageSuggest = 1;
    public const int PageSet = 3;
    public const int PageDone = 5;

    // The example of the first step.
    public const int HowEarned = 4;
    public const int HowSpent = 3;

    public TutorialPanelBehaviour panel;
    public TextMeshProUGUI doneAsk;

    [Header("How it works")]
    public GameObject weakenOn;
    public GameObject strengthenOn;
    public TextMeshProUGUI leftText;

    [Header("Set it (fielder, pitcher)")]
    [Tooltip("The small menu while the suggested perk is not chosen, and while points are missing; per role.")]
    public GameObject[] chooseViews = new GameObject[0];
    public GameObject[] weakenViews = new GameObject[0];
    [Tooltip("Spent and earned points in the small menu, two per role.")]
    public TextMeshProUGUI[] pointTexts = new TextMeshProUGUI[0];
    [Tooltip("The suggested perk is banned by the umpire; per role.")]
    public GameObject[] bannedNotes = new GameObject[0];

    [Header("Look")]
    public Color goodColor = new Color(0.345f, 0.812f, 0.576f, 1f);
    public Color badColor = new Color(1f, 0.561f, 0.518f, 1f);

    [Header("Scene (wired by the menu's Connect)")]
    public VVBC.Menu.UnifiedMenuNavigationBehaviour menu;

    private PlayerPerkBehaviour _perks;
    private int _role;
    private bool _weaken;
    private bool _strengthen;
    private int _spent = -1;
    private int _earned = -1;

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
        DrawHow();
    }

    // ---- From the room ----

#if VVBC_PROFILING
    public void _Enter() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Enter(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Enter() { _OnStep(); }
#else
    public void _Enter() { _OnStep(); }
#endif
    public void _Leave() { }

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
        if (_perks == null)
        {
            _perks = PerkLookup.Local();
            if (_perks == null) return;
        }
        if (!panel.restored || !_perks.AreBuildsRestored() || panel.finished || panel.completing) return;
        if (panel.step == StepHow) return;
        bool banned = _perks.IsBanned(PerkOf(_role));
        panel.SetOn(bannedNotes[_role], banned);
        if (panel.step == StepSet) TickSet(banned);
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
        if (panel.finished)
        {
            ShowDone();
            return;
        }
        _spent = -1;
        panel.ShowPage(PageOf(panel.step, _role));
        if (panel.step == StepSet) ShowViews(false);
    }

    public static int PageOf(int step, int role)
    {
        if (step == StepHow) return PageHow;
        return (step == StepSuggest ? PageSuggest : PageSet) + role;
    }

    private void ShowDone()
    {
        bool set = _perks != null && _perks.IsEffective(PerkOf(_role));
        doneAsk.text = set ? string.Format(texts[TextDone], texts[_role == 0 ? TextHoming : TextControl]) : texts[TextOver];
        panel.ShowPage(PageDone);
    }

    public static int PerkOf(int role) { return role == 0 ? PerkCatalog.HomingIII : PerkCatalog.ControlIII; }

#if VVBC_PROFILING
    public void _Fielder() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Fielder(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Fielder() { PickRole(0); }
#else
    public void _Fielder() { PickRole(0); }
#endif
#if VVBC_PROFILING
    public void _Pitcher() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Pitcher(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Pitcher() { PickRole(1); }
#else
    public void _Pitcher() { PickRole(1); }
#endif

    private void PickRole(int role)
    {
        _role = role;
        _OnStep();
    }

    public int Role() { return _role; }

    private void TickSet(bool banned)
    {
        if (banned)
        {
            panel.SetHint(texts[TextBanned]);
            return;
        }
        panel.SetHint("");
        int perk = PerkOf(_role);
        if (_perks.IsEffective(perk))
        {
            panel.SetTodo(4);
            panel.Complete();
            return;
        }
        bool chosen = _perks.HasPerk(perk);
        ShowViews(chosen);
        ShowPoints(_perks.GetSpentPoints(), _perks.GetEarnedPoints());
        bool shown = menu != null && menu.MenuShown();
        panel.SetTodo(!shown ? 0 : menu.CurrentPage() != VVBC.Menu.UnifiedMenuNavigationBehaviour.PagePerks ? 1 : chosen ? 3 : 2);
    }

    // The small menu follows: the perk to choose, then the rows to weaken.
    private void ShowViews(bool chosen)
    {
        panel.SetOn(chooseViews[_role], !chosen);
        panel.SetOn(weakenViews[_role], chosen);
    }

    private void ShowPoints(int spent, int earned)
    {
        if (spent == _spent && earned == _earned) return;
        _spent = spent;
        _earned = earned;
        TextMeshProUGUI points = pointTexts[_role * 2];
        TextMeshProUGUI missing = pointTexts[_role * 2 + 1];
        points.text = spent + " / " + earned;
        points.color = spent > earned ? badColor : goodColor;
        missing.text = spent > earned ? string.Format(texts[TextShort], spent - earned) : "";
    }

    // ---- How it works: nothing of the player's changes ----

#if VVBC_PROFILING
    public void _HowWeaken()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_HowWeaken();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_HowWeaken()
#else
    public void _HowWeaken()
#endif
    {
        _weaken = !_weaken;
        DrawHow();
    }

#if VVBC_PROFILING
    public void _HowStrengthen()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_HowStrengthen();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_HowStrengthen()
#else
    public void _HowStrengthen()
#endif
    {
        _strengthen = !_strengthen;
        DrawHow();
    }

    public int HowLeft() { return (_weaken ? HowEarned : 0) - (_strengthen ? HowSpent : 0); }

    private void DrawHow()
    {
        panel.SetOn(weakenOn, _weaken);
        panel.SetOn(strengthenOn, _strengthen);
        int left = HowLeft();
        leftText.text = left < 0 ? string.Format(texts[TextShort], -left) : left.ToString();
        leftText.color = left < 0 ? badColor : goodColor;
    }

    // The main button of the first two steps.
#if VVBC_PROFILING
    public void _OnNext() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnNext(); VvbcEnd(vvbcStart); } private void VvbcBodyU_OnNext() { panel.CompleteNow(); }
#else
    public void _OnNext() { panel.CompleteNow(); }
#endif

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
        DrawHow();
        _spent = -1;
        if (panel.finished) ShowDone();
    }
}
