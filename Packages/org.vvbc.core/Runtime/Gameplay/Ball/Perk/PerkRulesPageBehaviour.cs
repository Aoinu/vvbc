using TMPro;
using Tsukimi;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.Udon;

// The Perk Rules page of the VVBC Main Menu's Match category (docs/development/perk-build.md 6.2;
// docs/development/menu.md): the instance's BAN and grant rules on the same cards as the Perks tab
// (every series, DEBUFF / STD / I / II / III). BAN mode turns a ban on or off per stage; GRANT mode
// picks the one free stage of a series (STD: none; debuffs and banned stages cannot be granted).
// RESET TO DEFAULTS (with a confirmation) goes back to the Inspector defaults.
//
// Everyone can look; only the umpire edits. The rules Behaviour sits on the umpire authority's
// GameObject, so its owner is the umpire (the same answer as MatchOperatorAuthority.IsMatchOperator,
// which this module cannot see); the page shows the umpire's name to everyone else. It only shows
// and requests: PerkInstanceRulesBehaviour checks and sends. Nothing is synced here, and the page
// draws only while it is shown (on _OnPageShown, a press and _OnPerkRulesChanged, which also comes
// when the umpire changes).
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

    [Header("Cards (by card, every category in order: PerkCards.AllCards)")]
    [Tooltip("Stage toggles, card x SlotCount + slot (Debuff, Std, I, II, III); empty where the series has no such stage. No ToggleGroup: the page keeps them exclusive.")]
    public Toggle[] stageToggles = new Toggle[0];
    [Tooltip("The label of each stage toggle (same index).")]
    public TextMeshProUGUI[] stageLabels = new TextMeshProUGUI[0];
    [Tooltip("One line per card: what is banned and granted of the series.")]
    public TextMeshProUGUI[] cardSummaries = new TextMeshProUGUI[0];

    [Header("Page")]
    public Toggle banModeToggle;
    public Toggle grantModeToggle;
    public TextMeshProUGUI umpireText;
    public TextMeshProUGUI statusText;
    public Button resetButton;
    [Tooltip("The Reset To Defaults confirmation (vrcui ConfirmModal).")]
    public GameObject confirmModal;

    private PerkInstanceRulesBehaviour _rules;
    private int[] _table;
    private int _cards;
    private int _mode;
    private bool _shown;
    private bool _applying;
    private string _status = "";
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
        if (confirmModal != null) confirmModal.SetActive(false);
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
        Refresh();
    }

    public void _OnPageHidden()
    {
        _shown = false;
        if (confirmModal != null && confirmModal.activeSelf) confirmModal.SetActive(false);
    }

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

    // ---- Presses ----

    public void _OnModeToggle()
    {
        if (_applying) return;
        int mode = grantModeToggle != null && grantModeToggle.isOn ? ModeGrant : ModeBan;
        if (mode != _mode)
        {
            _mode = mode;
            _status = "";
        }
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
        if (_rules == null) { Refresh(); return; }
        bool defaults = _rules.revision == 0;
        int[] bans = defaults ? _rules.defaultBannedPerks : _rules.banned;
        int[] grants = defaults ? _rules.defaultGrantedPerks : _rules.granted;
        int cards = Cards();
        for (int card = 0; card < cards; card++)
        {
            int series = CardSeries(card);
            int grantSlot = SlotOfGrant(PerkCards.GrantIn(grants, bans, series));
            for (int slot = 0; slot < SlotCount; slot++)
            {
                int index = card * SlotCount + slot;
                if (index >= stageToggles.Length) break;
                Toggle toggle = stageToggles[index];
                if (toggle == null) continue;
                int id = _table[index];
                bool expected = _mode == ModeBan ? id != 0 && PerkRules.Contains(bans, id) : slot == grantSlot;
                if (toggle.isOn == expected) continue;
                Press(series, slot, id, toggle.isOn);
                return;
            }
        }
        Refresh();
    }

    private void Press(int series, int slot, int id, bool on)
    {
        int result;
        int shown = id;
        if (_mode == ModeBan)
        {
            if (id == 0) { Refresh(); return; }
            result = _rules.TrySetBanned(id, on);
        }
        else
        {
            // A press on the granted stage takes it back to STD (nothing granted).
            int target = on && slot != PerkCards.SlotStandard ? id : 0;
            if (!on && slot == PerkCards.SlotStandard) { Refresh(); return; }
            result = _rules.TrySetGrant(series, target);
            shown = target;
        }
        _status = PressText(_mode, result, shown, series, on);
        Refresh();
    }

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
        if (confirmModal != null) confirmModal.SetActive(true);
        else ResetRules();
    }

#if VVBC_PROFILING
    public void _ResetConfirmed()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_ResetConfirmed();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_ResetConfirmed()
#else
    public void _ResetConfirmed()
#endif
    {
        if (confirmModal != null) confirmModal.SetActive(false);
        ResetRules();
    }

    public void _ResetCancelled()
    {
        if (confirmModal != null) confirmModal.SetActive(false);
    }

    private void ResetRules()
    {
        if (_rules == null) return;
        int result = _rules._ResetToDefaults();
        _status = result == PerkRules.Ok ? "Perk rules reset to the defaults." : PerkRules.ResultText(result, 0, 0);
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
        string umpire = "";
        if (found)
        {
            bool defaults = _rules.revision == 0;
            bans = defaults ? _rules.defaultBannedPerks : _rules.banned;
            grants = defaults ? _rules.defaultGrantedPerks : _rules.granted;
            editable = Networking.IsOwner(_rules.gameObject);
            VRCPlayerApi owner = Networking.GetOwner(_rules.gameObject);
            if (Utilities.IsValid(owner)) umpire = owner.displayName;
        }
        int cards = Cards();
        _applying = true;
        for (int card = 0; card < cards; card++) ShowCard(card, bans, grants, editable);
        if (banModeToggle != null && banModeToggle.isOn != (_mode == ModeBan)) banModeToggle.isOn = _mode == ModeBan;
        if (grantModeToggle != null && grantModeToggle.isOn != (_mode == ModeGrant)) grantModeToggle.isOn = _mode == ModeGrant;
        _applying = false;
        if (umpireText != null) umpireText.text = UmpireText(found, editable, umpire);
        if (statusText != null) statusText.text = _status;
        if (resetButton != null) resetButton.interactable = editable;
    }

    private void ShowCard(int card, int[] bans, int[] grants, bool editable)
    {
        int series = CardSeries(card);
        int grant = PerkCards.GrantIn(grants, bans, series);
        int grantSlot = SlotOfGrant(grant);
        string banned = "";
        for (int slot = 0; slot < SlotCount; slot++)
        {
            int index = card * SlotCount + slot;
            int id = _table[index];
            bool isBanned = id != 0 && PerkRules.Contains(bans, id);
            if (isBanned) banned += (banned == "" ? "" : ", ") + PerkCards.StageLabel(slot);
            if (index >= stageToggles.Length) continue;
            Toggle toggle = stageToggles[index];
            if (toggle == null) continue;
            bool on;
            bool pressable;
            if (_mode == ModeBan)
            {
                on = isBanned;
                pressable = id != 0;
            }
            else
            {
                on = slot == grantSlot;
                pressable = slot == PerkCards.SlotStandard || (id != 0 && !PerkCatalog.IsDebuff(id) && !isBanned);
            }
            if (toggle.isOn != on) toggle.isOn = on;
            toggle.interactable = editable && pressable;
            if (index < stageLabels.Length && stageLabels[index] != null)
                stageLabels[index].text = RuleStageText(slot, id, isBanned, id != 0 && id == grant);
        }
        if (card < cardSummaries.Length && cardSummaries[card] != null) cardSummaries[card].text = SummaryText(banned, grant);
    }

    // ---- Pure helpers (tested) ----

    public static int SlotOfGrant(int grant)
    {
        return grant == 0 ? PerkCards.SlotStandard : PerkCards.SlotOf(grant);
    }

    // A stage on this page: the stage, and BAN or FREE where the rules say so (no points).
    public static string RuleStageText(int slot, int id, bool banned, bool granted)
    {
        string label = PerkCards.StageLabel(slot);
        if (banned) return label + "\nBAN";
        if (granted) return label + "\nFREE";
        return label;
    }

    // "Banned: II, III   Free: Homing I", or "No rules" for a series the rules leave alone.
    public static string SummaryText(string banned, int grant)
    {
        string text = banned == "" ? "" : "Banned: " + banned;
        if (grant != 0) text += (text == "" ? "" : "   ") + "Free: " + PerkCatalog.Name(grant);
        return text == "" ? "No rules" : text;
    }

    public static string UmpireText(bool found, bool editable, string umpire)
    {
        if (!found) return "Perk rules are not set up in this world.";
        if (editable) return "You are the umpire: changes apply to everyone in the instance.";
        return "Umpire only. Umpire: " + (umpire == "" ? "none" : umpire);
    }

    public static string PressText(int mode, int result, int id, int series, bool on)
    {
        if (result == PerkRules.NothingChanged) return "";
        if (result != PerkRules.Ok) return PerkRules.ResultText(result, id, 0);
        if (mode == ModeBan) return PerkCatalog.Name(id) + (on ? " banned." : " allowed again.");
        if (id == 0) return "No free perk for " + SeriesTitle(series) + ".";
        return PerkCatalog.Name(id) + " is free for everyone.";
    }

    // The name of a series from its id (the first perk of the catalog in it).
    public static string SeriesTitle(int series)
    {
        for (int i = 0; i < PerkCatalog.PerkCount; i++)
        {
            int id = PerkCatalog.IdAt(i);
            if (PerkCatalog.Series(id) == series) return PerkCatalog.SeriesName(id);
        }
        return "";
    }
}
