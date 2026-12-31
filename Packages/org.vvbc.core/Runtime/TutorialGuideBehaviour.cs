using Tsukimi;
using UnityEngine;
using VRC.SDK3.Persistence;
using VRC.SDKBase;
using VRC.Udon;

// The guide in the clubhouse (docs/development/clubhouse.md, "Guide to the tutorial"): a board that
// closes the way to the field for a player who has not been through the tutorial, with arrows on the
// floor to its door. Gone for good (PlayerData) with SKIP or once the Perk lesson's last page came up.
// This client only, event driven. Until the saved data is read the way is open.
// Its three language buttons set the menu's own choice (MenuLanguageBehaviour) and show it.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class TutorialGuideBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "TutorialGuideBehaviour", "none" };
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
    [Tooltip("The board with its collider, and the arrows on the floor.")]
    public GameObject guide;
    [Tooltip("PlayerData key: 1 once the guide is not needed any more.")]
    public string saveKey = "vvbc.tutorial.guide";
    [Tooltip("PlayerData key of the steps done in the Perk lesson, and how many it has: done before the guide existed.")]
    public string perksKey = "vvbc.tutorial.done4";
    public int perksSteps = 3;

    [Tooltip("The mark of the language in use, on each button: Japanese, English, Korean (the order of the menu's flags).")]
    public GameObject[] languageMarks = new GameObject[0];

    private VVBC.Menu.MenuLanguageBehaviour _language;
    private int _shownFlag = -1;
    private bool _restored;
    private bool _over;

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
        Show();
        FindLanguage();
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
        if (!Utilities.IsValid(player) || !player.isLocal || _restored) return;
        int saved = 0;
        int steps = 0;
        if (PlayerData.TryGetInt(player, saveKey, out int over)) saved = over;
        if (PlayerData.TryGetInt(player, perksKey, out int done)) steps = done;
        Restore(saved, steps);
    }

    public void Restore(int saved, int steps)
    {
        _restored = true;
        int all = (1 << perksSteps) - 1;
        if (saved != 0 || (steps & all) == all) _over = true;
        Show();
    }

    // The board's button.
#if VVBC_PROFILING
    public void _Skip() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Skip(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Skip() { End(); }
#else
    public void _Skip() { End(); }
#endif

    // The Perk panel's last page.
#if VVBC_PROFILING
    public void _OnTutorialFinished() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnTutorialFinished(); VvbcEnd(vvbcStart); } private void VvbcBodyU_OnTutorialFinished() { End(); }
#else
    public void _OnTutorialFinished() { End(); }
#endif

    public bool IsShown() { return _restored && !_over; }

    private void End()
    {
        if (Close()) PlayerData.SetInt(saveKey, 1);
    }

    // False when it was over already.
    public bool Close()
    {
        if (_over) return false;
        _over = true;
        Show();
        return true;
    }

    // ---- The language (the menu's own setting) ----

    private void FindLanguage()
    {
        GameObject found = GameObject.Find(VVBC.Menu.MenuLanguageBehaviour.SettingsName);
        if (found == null) return;
        _language = found.GetComponent<VVBC.Menu.MenuLanguageBehaviour>();
        if (_language == null) return;
        _language.registering = (UdonBehaviour)(Component)this;
        _language._Register();
        _OnLanguageSet();
    }

    // The buttons.
#if VVBC_PROFILING
    public void _Japanese()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_Japanese();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_Japanese()
#else
    public void _Japanese()
#endif
    {
        Choose(VVBC.Menu.MenuLanguageBehaviour.ChoiceJapanese);
    }

#if VVBC_PROFILING
    public void _English()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_English();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_English()
#else
    public void _English()
#endif
    {
        Choose(VVBC.Menu.MenuLanguageBehaviour.ChoiceEnglish);
    }

#if VVBC_PROFILING
    public void _Korean()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_Korean();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_Korean()
#else
    public void _Korean()
#endif
    {
        Choose(VVBC.Menu.MenuLanguageBehaviour.ChoiceKorean);
    }

    private void Choose(int choice)
    {
        if (_language != null) _language.SetChoice(choice);
    }

    // From MenuLanguageBehaviour, also for a change made in the menu.
#if VVBC_PROFILING
    public void _OnLanguageSet()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnLanguageSet();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnLanguageSet()
#else
    public void _OnLanguageSet()
#endif
    {
        if (_language != null) ShowLanguage(_language.language);
    }

    public void ShowLanguage(int language)
    {
        // As MenuLanguageBehaviour.FlagOf: a static method of another Behaviour cannot be called.
        _shownFlag = language == VVBC.Menu.MenuLanguageBehaviour.Japanese ? 0 : language == VVBC.Menu.MenuLanguageBehaviour.Korean ? 2 : 1;
        for (int i = 0; i < languageMarks.Length; i++)
            if (languageMarks[i] != null && languageMarks[i].activeSelf != (i == _shownFlag)) languageMarks[i].SetActive(i == _shownFlag);
    }

    public int ShownFlag() { return _shownFlag; }

    private void Show()
    {
        bool on = IsShown();
        if (guide != null && guide.activeSelf != on) guide.SetActive(on);
    }
}
