using TMPro;
using Tsukimi;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.Udon;

// The Perk rules page of the VVBC Main Menu's Umpire category (docs/development/perk-build.md 6.2;
// docs/development/menu.md): what the instance bans and gives away, on the same rows as the Perks
// page. Ban turns a ban on or off per stage; Make free picks the one free stage of a series (pressed
// again: none; weaker and banned stages cannot be free). Back to defaults, pressed twice, takes
// the Inspector defaults.
//
// Everyone can look; only the umpire edits. The rules Behaviour sits on the umpire authority's
// GameObject, so its owner is the umpire (the same answer as MatchOperatorAuthority.IsMatchOperator,
// which this module cannot see). It only shows and requests: PerkInstanceRulesBehaviour checks and
// sends. Nothing is synced here, and the page draws only while it is shown (on _OnPageShown, a press
// and _OnPerkRulesChanged, which also comes when the umpire changes).
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class PerkRulesPageBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "PerkRulesPageBehaviour", "none" };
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
    public const int ModeBan = 0;
    public const int ModeGrant = 1;
    public const int SlotCount = PerkCards.SlotCount;
    // The name after the five stages (TextStage + SlotCount): an on/off perk's.
    private const int StageOn = PerkCards.SlotCount;
    // Seconds in which the second press of Back to defaults counts.
    private const float ResetSeconds = 4f;

    [Header("Rows (by card, every category in order: PerkCards.AllCards)")]
    [Tooltip("Stage toggles, card x SlotCount + slot (weaker, none, I, II, III); empty where the series has no such stage. No ToggleGroup: the page keeps them exclusive.")]
    public Toggle[] stageToggles = new Toggle[0];
    [Tooltip("The label and the fill of each stage toggle (same index).")]
    public TextMeshProUGUI[] stageLabels = new TextMeshProUGUI[0];
    public Image[] stageFills = new Image[0];

    [Header("Categories (Batting .. Visual Aids)")]
    public Toggle[] sectionToggles = new Toggle[0];
    public GameObject[] sections = new GameObject[0];

    [Header("Page")]
    [Tooltip("Ban, Make free (one ToggleGroup; both send _OnModeToggle).")]
    public Toggle[] modeToggles = new Toggle[0];
    [Tooltip("Why nothing can be pressed, or that the last press did nothing.")]
    public TextMeshProUGUI statusText;
    public Button resetButton;
    public Image resetFill;
    public TextMeshProUGUI resetText;

    [Header("Look")]
    public Color plainColor = new Color(0.16f, 0.25f, 0.27f, 1f);
    public Color bannedColor = new Color(0.46f, 0.20f, 0.22f, 1f);
    public Color freeColor = new Color(0.13f, 0.38f, 0.29f, 1f);
    public Color againColor = new Color(1f, 0.83f, 0.43f, 1f);
    public Color textColor = new Color(0.93f, 0.95f, 0.96f, 1f);
    public Color againTextColor = new Color(0.13f, 0.10f, 0.02f, 1f);

    private PerkInstanceRulesBehaviour _rules;
    private int[] _table;
    private int _cards;
    private int _mode;
    private int _section;
    private bool _shown;
    private bool _applying;
    private bool _refused;
    private bool _resetAsked;
    private int _resetAsks;
    private int _searches;

#if VVBC_PROFILING
    void Start()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_Start();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_Start()
#else
    void Start()
#endif
    {
        FindRules();
    }

    // The rules are found through the local player's perks (their `instanceRules`): the menu is
    // a prefab and cannot point at the scene's MatchManager. Retry once a second for a while.
#if VVBC_PROFILING
    public void FindRules()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_FindRules();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_FindRules()
#else
    public void FindRules()
#endif
    {
        if (_rules != null) return;
        PlayerPerkBehaviour perks = PerkLookup.Local();
        if (perks != null) _rules = perks.instanceRules;
        if (_rules != null)
        {
            _rules.AddChangeListener((UdonBehaviour)(Component)this);
            Refresh();
            return;
        }
        if (_searches++ < 60) SendCustomEventDelayedSeconds(nameof(FindRules), 1f);
    }

    // ---- Menu (UnifiedMenuNavigationBehaviour) ----

    public void _OnPageShown()
    {
        _shown = true;
        _refused = false;
        Refresh();
    }

    public void _OnPageHidden()
    {
        _shown = false;
        _resetAsked = false;
    }

    public void _OnTextsChanged() { Refresh(); }

    public bool IsShown() { return _shown; }

    // The rules changed, or a new umpire took them (PerkInstanceRulesBehaviour).
#if VVBC_PROFILING
    public void _OnPerkRulesChanged()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnPerkRulesChanged();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnPerkRulesChanged()
#else
    public void _OnPerkRulesChanged()
#endif
    {
        Refresh();
    }

    // ---- Categories ----

    public void _OnSectionToggle()
    {
        for (int i = 0; i < sectionToggles.Length; i++)
            if (sectionToggles[i] != null && sectionToggles[i].isOn) _section = i;
        ApplySections();
    }

    // Shows the chosen category's rows (a public event: only the loop counter is live around SetActive).
    public void ApplySections()
    {
        for (int i = 0; i < sections.Length; i++)
            if (sections[i] != null && sections[i].activeSelf != (i == _section)) sections[i].SetActive(i == _section);
    }

    // ---- Presses ----

    public void _OnModeToggle()
    {
        if (_applying) return;
        _mode = modeToggles.Length > ModeGrant && modeToggles[ModeGrant].isOn ? ModeGrant : ModeBan;
        _refused = false;
        Refresh();
    }

    // Every stage toggle sends its change here; the one that differs from the rules is the press.
#if VVBC_PROFILING
    public void _OnStageToggle()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnStageToggle();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnStageToggle()
#else
    public void _OnStageToggle()
#endif
    {
        if (_applying) return;
        _resetAsked = false;
        if (_rules == null) { Refresh(); return; }
        bool defaults = _rules.revision == 0;
        int[] bans = defaults ? _rules.defaultBannedPerks : _rules.banned;
        int[] grants = defaults ? _rules.defaultGrantedPerks : _rules.granted;
        int cards = Cards();
        for (int card = 0; card < cards; card++)
        {
            int series = CardSeries(card);
            int grant = PerkCards.GrantIn(grants, bans, series);
            for (int slot = 0; slot < SlotCount; slot++)
            {
                int index = card * SlotCount + slot;
                if (index >= stageToggles.Length) break;
                Toggle toggle = stageToggles[index];
                int id = _table[index];
                if (toggle == null || id == 0) continue;
                if (toggle.isOn == (_mode == ModeBan ? PerkRules.Contains(bans, id) : id == grant)) continue;
                // A press on the free stage takes it back (nothing free).
                int result = _mode == ModeBan ? _rules.TrySetBanned(id, toggle.isOn) : _rules.TrySetGrant(series, toggle.isOn ? id : 0);
                _refused = result != PerkRules.Ok && result != PerkRules.NothingChanged;
                Refresh();
                return;
            }
        }
        Refresh();
    }

    // Back to defaults: the first press asks for a second one.
#if VVBC_PROFILING
    public void _Reset()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_Reset();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_Reset()
#else
    public void _Reset()
#endif
    {
        if (_rules == null || !Networking.IsOwner(_rules.gameObject)) return;
        _refused = false;
        if (_resetAsked) _refused = _rules._ResetToDefaults() != PerkRules.Ok;
        else
        {
            _resetAsks++;
            SendCustomEventDelayedSeconds(nameof(_ResetForgotten), ResetSeconds);
        }
        _resetAsked = !_resetAsked;
        Refresh();
    }

    public void _ResetForgotten()
    {
        _resetAsks--;
        if (_resetAsks > 0 || !_resetAsked) return;
        _resetAsked = false;
        Refresh();
    }

    // ---- Display ----

    private int Cards()
    {
        if (_table == null)
        {
            _table = new int[PerkCards.PageCardMax * SlotCount];
            _cards = PerkCards.AllCards(_table, null);
        }
        return _cards;
    }

    private int CardSeries(int card)
    {
        for (int slot = 0; slot < SlotCount; slot++)
        {
            int id = _table[card * SlotCount + slot];
            if (id != 0) return PerkCatalog.Series(id);
        }
        return 0;
    }

    public void Refresh()
    {
        if (!_shown) return;
        bool found = _rules != null;
        int[] bans = null;
        int[] grants = null;
        bool editable = false;
        if (found)
        {
            bool defaults = _rules.revision == 0;
            bans = defaults ? _rules.defaultBannedPerks : _rules.banned;
            grants = defaults ? _rules.defaultGrantedPerks : _rules.granted;
            editable = Networking.IsOwner(_rules.gameObject);
        }
        int cards = Cards();
        _applying = true;
        for (int card = 0; card < cards; card++) ShowCard(card, bans, grants, editable);
        _applying = false;
        if (!editable) _resetAsked = false;
        if (statusText != null) statusText.text = !found ? texts[TextNotReady] : !editable ? texts[TextUmpireOnly] : _refused ? texts[TextRefused] : "";
        if (resetButton != null) resetButton.interactable = editable;
        if (resetFill != null) resetFill.color = _resetAsked ? againColor : plainColor;
        if (resetText != null)
        {
            resetText.text = texts[_resetAsked ? TextResetAgain : TextReset];
            resetText.color = _resetAsked ? againTextColor : textColor;
        }
    }

    private void ShowCard(int card, int[] bans, int[] grants, bool editable)
    {
        int grant = PerkCards.GrantIn(grants, bans, CardSeries(card));
        for (int slot = 0; slot < SlotCount; slot++)
        {
            int index = card * SlotCount + slot;
            if (index >= stageToggles.Length) return;
            Toggle toggle = stageToggles[index];
            int id = _table[index];
            if (toggle == null || id == 0) continue;
            bool banned = PerkRules.Contains(bans, id);
            bool on = _mode == ModeBan ? banned : id == grant;
            if (toggle.isOn != on) toggle.isOn = on;
            toggle.interactable = editable && (_mode == ModeBan || (!PerkCatalog.IsDebuff(id) && !banned));
            if (index < stageLabels.Length && stageLabels[index] != null) stageLabels[index].text = StageLabel(slot, id, banned, id == grant);
            if (index < stageFills.Length && stageFills[index] != null) stageFills[index].color = banned ? bannedColor : id == grant ? freeColor : plainColor;
        }
    }

    // The stage, over "banned" or "free" where the rules say so.
    public string StageLabel(int slot, int id, bool banned, bool granted)
    {
        string label = texts[TextStage + (PerkCatalog.Tier(id) == 0 && !PerkCatalog.IsDebuff(id) ? StageOn : slot)];
        return banned ? label + "\n<size=86%>" + texts[TextBanned] : granted ? label + "\n<size=86%>" + texts[TextFree] : label;
    }
}
