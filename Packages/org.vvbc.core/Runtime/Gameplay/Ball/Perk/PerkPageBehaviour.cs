using TMPro;
using Tsukimi;
using UnityEngine;
using UnityEngine.UI;
using VRC.Udon;

// One Perks page of the VVBC Main Menu (docs/development/player-perks.md, "Menu pages";
// docs/development/menu.md): the perks of one category as ability cards. A card is one series
// (its buff stages and its debuff): the icon, the name, the selected stage's effect, the
// description and a stage selector (DEBUFF / STD / I / II / III, only the stages the series has),
// or a switch for an on/off perk. The right side shows the category's abilities as they are used.
//
// It only shows and requests: every rule and rejection reason comes from the local player's
// PlayerPerkBehaviour. A stage change is one TryReplacePerk (one commit, one sync). The menu has
// one of these per perk category, all on the menu's always-active Logic object; nothing is synced
// here, and a page draws only while it is shown (on _OnPageShown, a press and _OnPerksChanged).
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class PerkPageBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "PerkPageBehaviour", "none" };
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
    // Cards per page (Batting has the most: six series) and stage slots per card.
    public const int CardMax = 6;
    public const int SlotCount = 5;
    public const int SlotDebuff = 0;
    public const int SlotStandard = 1;
    public const int SlotI = 2;
    public const int SlotII = 3;
    public const int SlotIII = 4;

    // What a stage press asks of the selection.
    public const int ActionNone = 0;
    public const int ActionAdd = 1;
    public const int ActionRemove = 2;
    public const int ActionReplace = 3;

    [Tooltip("PerkCatalog category shown on this page (Batting 0 .. Visual Aids 4).")]
    public int category;

    [Header("Cards (by card; the builder makes CardCount(category) of them)")]
    public Image[] cardIcons = new Image[0];
    public TextMeshProUGUI[] cardBadges = new TextMeshProUGUI[0];
    public TextMeshProUGUI[] cardEffects = new TextMeshProUGUI[0];
    public TextMeshProUGUI[] cardDescriptions = new TextMeshProUGUI[0];
    [Tooltip("The switch of an on/off card; empty for a card with stages.")]
    public Toggle[] cardSwitches = new Toggle[0];
    [Tooltip("Stage toggles, card x SlotCount + slot (Debuff, Std, I, II, III); empty where the series has no such stage.")]
    public Toggle[] stageToggles = new Toggle[0];

    [Header("Page")]
    public TextMeshProUGUI headerText;
    public TextMeshProUGUI statusText;
    public TextMeshProUGUI statsText;
    public Button clearButton;
    [Tooltip("The Clear All confirmation (vrcui ConfirmModal); shown by CLEAR ALL.")]
    public GameObject confirmModal;
    [Tooltip("Badge of a selected debuff on its icon.")]
    public string debuffMark = "DOWN";

    [Header("Look")]
    public Color standardColor = new Color(0.93f, 0.95f, 0.96f, 1f);
    public Color buffColor = new Color(1f, 0.83f, 0.43f, 1f);
    public Color debuffColor = new Color(1f, 0.45f, 0.40f, 1f);

    private PlayerPerkBehaviour _perks;
    // This page's cards (FillCardPerks), worked out once on first use.
    private int[] _table;
    private int _cards;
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
        FindPerks();
    }

    // The local PlayerObject can appear after the menu starts: retry once a second for a while.
#if VVBC_PROFILING
    public void FindPerks()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_FindPerks();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_FindPerks()
#else
    public void FindPerks()
#endif
    {
        if (_perks != null) return;
        _perks = PerkLookup.Local();
        if (_perks != null)
        {
            _perks.AddChangeListener((UdonBehaviour)(Component)this);
            Refresh();
            return;
        }
        if (_searches++ < 60) SendCustomEventDelayedSeconds(nameof(FindPerks), 1f);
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

    // ---- Perks (PlayerPerkBehaviour) ----

#if VVBC_PROFILING
    public void _OnPerksChanged()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnPerksChanged();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnPerksChanged()
#else
    public void _OnPerksChanged()
#endif
    {
        Refresh();
    }

    // The applied values changed without a selection change (a system became ready).
#if VVBC_PROFILING
    public void _OnPerkStatsChanged()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnPerkStatsChanged();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnPerkStatsChanged()
#else
    public void _OnPerkStatsChanged()
#endif
    {
        Refresh();
    }

    // ---- Presses ----

    // Every stage toggle and card switch sends its change here; the one that differs from the
    // selection is the press (a ToggleGroup also turns the old stage off, which finds the same).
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
        if (_perks == null) { Refresh(); return; }
        int cards = Cards();
        for (int card = 0; card < cards; card++)
        {
            int current = SelectedPerk(card);
            Toggle toggle = card < cardSwitches.Length ? cardSwitches[card] : null;
            if (toggle != null)
            {
                if (toggle.isOn != (current != 0)) { Request(current, toggle.isOn ? _table[card * SlotCount + SlotI] : 0); return; }
                continue;
            }
            int currentSlot = current == 0 ? SlotStandard : SlotOf(current);
            for (int slot = 0; slot < SlotCount; slot++)
            {
                int index = card * SlotCount + slot;
                if (slot == currentSlot || index >= stageToggles.Length) continue;
                toggle = stageToggles[index];
                if (toggle != null && toggle.isOn) { Request(current, _table[index]); return; }
            }
        }
        // Nothing new is on (a toggle turned off alone): draw the selection back.
        Refresh();
    }

    // Changes one card from `current` to `target` (0: standard / off).
    public void Request(int current, int target)
    {
        if (_perks == null) return;
        int action = StageAction(current, target);
        int result = PerkRules.Ok;
        if (action == ActionAdd) result = _perks.TryAddPerk(target);
        else if (action == ActionRemove) result = _perks.TryRemovePerk(current);
        else if (action == ActionReplace) result = _perks.TryReplacePerk(current, target);
        int other = result == PerkRules.SeriesConflict || result == PerkRules.BuffDebuffConflict ? _perks.ConflictingPerk(target) : 0;
        _status = StatusText(action, result, current, target, other) + TrimmedText(result == PerkRules.Ok && action != ActionNone ? _perks.GetLastTrimmed() : "");
        Refresh();
    }

#if VVBC_PROFILING
    public void _Clear()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_Clear();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_Clear()
#else
    public void _Clear()
#endif
    {
        if (_perks == null || _perks.GetSelectedCount() == 0) return;
        if (confirmModal != null) confirmModal.SetActive(true);
        else ClearAll();
    }

#if VVBC_PROFILING
    public void _ClearConfirmed()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_ClearConfirmed();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_ClearConfirmed()
#else
    public void _ClearConfirmed()
#endif
    {
        if (confirmModal != null) confirmModal.SetActive(false);
        ClearAll();
    }

    public void _ClearCancelled()
    {
        if (confirmModal != null) confirmModal.SetActive(false);
    }

    private void ClearAll()
    {
        if (_perks == null) return;
        int result = _perks._ClearPerks();
        _status = result == PerkRules.Ok ? "All perks removed." + TrimmedText(_perks.GetLastTrimmed()) : PerkRules.ResultText(result, 0, 0);
        Refresh();
    }

    // ---- Display ----

    private int Cards()
    {
        if (_table == null)
        {
            _table = new int[CardMax * SlotCount];
            _cards = FillCardPerks(category, _table);
        }
        return _cards;
    }

    // The selected perk of a card, 0 for none (at most one: series and buff/debuff rules).
    public int SelectedPerk(int card)
    {
        if (_perks == null) return 0;
        Cards();
        for (int slot = 0; slot < SlotCount; slot++)
        {
            int id = _table[card * SlotCount + slot];
            if (id != 0 && _perks.HasPerk(id)) return id;
        }
        return 0;
    }

    public void Refresh()
    {
        if (!_shown) return;
        bool editable = _perks != null && _perks.CanEdit();
        int cards = Cards();
        _applying = true;
        for (int card = 0; card < cards; card++) ShowCard(card, SelectedPerk(card), editable);
        _applying = false;
        int count = _perks == null ? 0 : _perks.GetSelectedCount();
        if (headerText != null) headerText.text = HeaderText(_perks != null, count);
        if (statusText != null) statusText.text = _status;
        if (statsText != null) statsText.text = _perks == null ? "" : StatsText(_perks, category);
        if (clearButton != null) clearButton.interactable = editable && count > 0;
    }

    private void ShowCard(int card, int current, bool editable)
    {
        Color color = current == 0 ? standardColor : PerkCatalog.IsDebuff(current) ? debuffColor : buffColor;
        if (card < cardIcons.Length && cardIcons[card] != null) cardIcons[card].color = color;
        if (card < cardBadges.Length && cardBadges[card] != null)
        {
            cardBadges[card].text = BadgeText(current, debuffMark);
            cardBadges[card].color = color;
        }
        if (card < cardEffects.Length && cardEffects[card] != null)
        {
            cardEffects[card].text = EffectLine(current, cardSwitches.Length > card && cardSwitches[card] != null);
            cardEffects[card].color = color;
        }
        if (card < cardDescriptions.Length && cardDescriptions[card] != null)
        {
            int described = _table[card * SlotCount + SlotI];
            if (described == 0) described = _table[card * SlotCount + SlotDebuff];
            cardDescriptions[card].text = PerkCatalog.Description(current != 0 ? current : described);
        }
        Toggle toggle = card < cardSwitches.Length ? cardSwitches[card] : null;
        if (toggle != null)
        {
            SetOn(toggle, current != 0);
            toggle.interactable = editable;
        }
        int currentSlot = current == 0 ? SlotStandard : SlotOf(current);
        for (int slot = 0; slot < SlotCount; slot++)
        {
            int index = card * SlotCount + slot;
            if (index >= stageToggles.Length) break;
            toggle = stageToggles[index];
            if (toggle == null) continue;
            SetOn(toggle, slot == currentSlot);
            toggle.interactable = editable;
        }
    }

    // Set with its notification, so a switch's own animation follows; _applying ignores it.
    private static void SetOn(Toggle toggle, bool on)
    {
        if (toggle.isOn != on) toggle.isOn = on;
    }

    // ---- Pure helpers (tested) ----

    // Cards are the series of a category in PerkCatalog's listing order (a series' perks are
    // listed together, debuff first).
    public static int CardCount(int category)
    {
        int cards = 0;
        string last = "";
        for (int i = 0; i < PerkCatalog.PerkCount; i++)
        {
            int id = PerkCatalog.IdAt(i);
            if (PerkCatalog.Category(id) != category) continue;
            string series = PerkCatalog.SeriesName(id);
            if (series == last) continue;
            last = series;
            cards++;
        }
        return cards;
    }

    // Every card's perks in one pass: table[card x SlotCount + slot] = the perk of that stage, 0
    // where the series has none (always 0 for Std; an on/off perk sits in SlotI). Returns the card
    // count; cards past CardMax are left out.
    public static int FillCardPerks(int category, int[] table)
    {
        for (int i = 0; i < table.Length; i++) table[i] = 0;
        int cards = 0;
        string last = "";
        for (int i = 0; i < PerkCatalog.PerkCount; i++)
        {
            int id = PerkCatalog.IdAt(i);
            if (PerkCatalog.Category(id) != category) continue;
            string series = PerkCatalog.SeriesName(id);
            if (series != last)
            {
                last = series;
                cards++;
            }
            int index = (cards - 1) * SlotCount + SlotOf(id);
            if (index < table.Length) table[index] = id;
        }
        return cards;
    }

    // One stage of one card (FillCardPerks; for the builder and tests).
    public static int CardPerk(int category, int card, int slot)
    {
        if (card < 0 || slot < 0 || slot >= SlotCount) return 0;
        int[] table = new int[(card + 1) * SlotCount];
        FillCardPerks(category, table);
        return table[card * SlotCount + slot];
    }

    // Stage slot of a perk: the debuff, I-III, or SlotI for a single-stage perk.
    public static int SlotOf(int id)
    {
        if (PerkCatalog.IsDebuff(id)) return SlotDebuff;
        int tier = PerkCatalog.Tier(id);
        if (tier == 2) return SlotII;
        if (tier == 3) return SlotIII;
        return SlotI;
    }

    // An on/off card (Bunt, Landing Indicator): its one perk is a flag, shown as a switch.
    public static bool CardIsFlag(int category, int card)
    {
        int id = CardPerk(category, card, SlotI);
        return id != 0 && PerkCatalog.AbilityKind(PerkCatalog.EffectAbility(id, 0)) == PerkCatalog.KindFlag;
    }

    // The perk whose name and description stand for the card while none is selected.
    public static int DescribedPerk(int category, int card)
    {
        int id = CardPerk(category, card, SlotI);
        return id != 0 ? id : CardPerk(category, card, SlotDebuff);
    }

    public static string CardTitle(int category, int card)
    {
        return PerkCatalog.SeriesName(DescribedPerk(category, card));
    }

    // The icon asset of a card: the series name without spaces (Runtime/Textures/PerkIcons/<name>.svg).
    public static string IconName(int id)
    {
        return PerkCatalog.SeriesName(id).Replace(" ", "");
    }

    public static string StageLabel(int slot)
    {
        if (slot == SlotDebuff) return "DEBUFF";
        if (slot == SlotStandard) return "STD";
        if (slot == SlotI) return "I";
        if (slot == SlotII) return "II";
        if (slot == SlotIII) return "III";
        return "";
    }

    public static int StageAction(int current, int target)
    {
        if (current == target) return ActionNone;
        if (target == 0) return ActionRemove;
        if (current == 0) return ActionAdd;
        return ActionReplace;
    }

    // "Homing II: 50%", or the standard while nothing of the card is selected.
    public static string EffectLine(int current, bool flag)
    {
        if (current != 0) return PerkCatalog.Name(current) + ": " + PerkCatalog.EffectText(current);
        return flag ? "Off" : "Standard (no perk)";
    }

    public static string BadgeText(int current, string debuffMark)
    {
        if (current == 0) return "";
        if (PerkCatalog.IsDebuff(current)) return debuffMark;
        int tier = PerkCatalog.Tier(current);
        return tier == 0 ? "" : PerkCatalog.StageText(current);
    }

    public static string HeaderText(bool found, int count)
    {
        if (!found) return "WAITING FOR YOUR PLAYER OBJECT";
        return count == 1 ? "1 PERK SELECTED (ALL CATEGORIES)" : count + " PERKS SELECTED (ALL CATEGORIES)";
    }

    public static string StatusText(int action, int result, int current, int target, int other)
    {
        if (action == ActionNone) return "";
        if (result != PerkRules.Ok) return PerkRules.ResultText(result, action == ActionRemove ? current : target, other);
        if (action == ActionAdd) return PerkCatalog.Name(target) + " selected.";
        if (action == ActionRemove) return PerkCatalog.Name(current) + " removed.";
        return PerkCatalog.Name(target) + " selected (was " + PerkCatalog.Name(current) + ").";
    }

    // " Removed from the repertoire: Curve, Split." after a change that lowered the pitch slots.
    public static string TrimmedText(string trimmed)
    {
        return trimmed == "" ? "" : " Removed from the repertoire: " + trimmed + ".";
    }

    // The category's abilities as they are used now (applied values where a system reports them).
    public static string StatsText(PlayerPerkBehaviour perks, int category)
    {
        string text = PerkCatalog.CategoryName(category).ToUpper() + " ABILITIES (base -> final)";
        if (category == PerkCatalog.CategoryBatting) return text + BattingLines(perks);
        if (category == PerkCatalog.CategoryPitching) return text + PitchingLines(perks);
        if (category == PerkCatalog.CategoryRunning) return text + RunningLines(perks);
        if (category == PerkCatalog.CategoryFielding)
            return text + "\n" + PercentLine("Catch Radius", perks.GetStatBase(PerkCatalog.AbilityCatchRadius) * 100f, perks.GetStatFinal(PerkCatalog.AbilityCatchRadius) * 100f,
                perks.GetModifier(PerkCatalog.AbilityCatchRadius), "cm", "F1", perks.GetStatState(PerkCatalog.AbilityCatchRadius));
        int fade = perks.GetFadeLevel();
        return text + "\nPitch Fade: " + (fade == 0 ? "Off" : fade == 1 ? "Fade I (2 rings)" : "Fade II (4 rings)")
            + "\nLanding Indicator: " + (perks.IsFlagOn(PerkCatalog.AbilityLandingIndicator) ? "On" : "Off");
    }

    // "Name: base -> final unit (+x%)" for a percent ability; the state says whether it is applied.
    public static string PercentLine(string name, float baseValue, float finalValue, float modifier, string unit, string format, int state)
    {
        if (state == PlayerPerkBehaviour.StatNotReported) return name + ": not reported (no PerkEffects for this player)";
        if (state == PlayerPerkBehaviour.StatUnavailable && !(baseValue > 0f)) return name + ": not available (system not connected)";
        string line = name + ": " + baseValue.ToString(format) + " -> " + finalValue.ToString(format) + " " + unit + " (" + SignedPercent(modifier) + ")";
        return state == PlayerPerkBehaviour.StatUnavailable ? line + " - not applied" : line;
    }

    public static string SignedPercent(float modifier)
    {
        float percent = modifier * 100f;
        if (percent > -0.05f && percent < 0.05f) return "+0.0%";
        return (percent > 0f ? "+" : "") + percent.ToString("F1") + "%";
    }

    private static string RunningLines(PlayerPerkBehaviour perks)
    {
        string text = "\n" + AppliedLine(perks, "Max Speed", PerkCatalog.AbilityMaxSpeed, "m/s");
        text += "\n" + AppliedLine(perks, "Acceleration", PerkCatalog.AbilityAcceleration, "m/s²");
        text += "\n" + AppliedLine(perks, "Initial Speed", PerkCatalog.AbilityInitialSpeed, "m/s");
        text += "\n" + PercentLine("Jump Height", perks.GetStatBase(PerkCatalog.AbilityJumpHeight), perks.GetStatFinal(PerkCatalog.AbilityJumpHeight),
            perks.GetModifier(PerkCatalog.AbilityJumpHeight), "m", "F2", perks.GetStatState(PerkCatalog.AbilityJumpHeight));
        text += "\nFence jump zones: " + (perks.HasEffect(PerkCatalog.AbilityJumpHeight)
            ? PerkCatalog.JumpFenceHeight.ToString("F2") + " m" : "normal jump (no Jump perk)");
        return text;
    }

    private static string BattingLines(PlayerPerkBehaviour perks)
    {
        string text = "\nHoming: " + (perks.GetHomingRate() * 100f).ToString("F0") + "%   Bunt: " + (perks.IsFlagOn(PerkCatalog.AbilityBunt) ? "On" : "Off");
        text += "\n" + BattedSpeedLine(perks.GetValueOrStandard(PerkCatalog.AbilityBattedBallSpeed));
        text += "\nSweet Spot: gamma 1.00 -> " + perks.GetValueOrStandard(PerkCatalog.AbilitySweetSpot).ToString("F2") + " (exit speed uses quality^gamma)";
        float offset = perks.GetValueOrStandard(PerkCatalog.AbilityContactRange);
        text += "\nContact Range: half width " + (offset > 0f ? "+" : "") + offset.ToString("F1") + " cm" + (offset > 0f ? " (outer band: weak contact)" : "");
        int early = perks.GetStatState(PerkCatalog.AbilityTimingEarly);
        text += "\nTiming yaw: early " + YawText(perks, PerkCatalog.AbilityTimingEarly) + ", late " + YawText(perks, PerkCatalog.AbilityTimingLate)
            + (early == PlayerPerkBehaviour.StatApplied ? "" : " - not reported (no Bat)");
        return text;
    }

    public static string BattedSpeedLine(float value)
    {
        float standard = PerkCatalog.Standard(PerkCatalog.AbilityBattedBallSpeed);
        if (value > standard) return "Batted Ball Speed: up to " + value.ToString("F0") + " km/h (std " + standard.ToString("F0") + "; bonus from Power 0.85 and quality 0.90)";
        if (value < standard) return "Batted Ball Speed: capped at " + value.ToString("F0") + " km/h (std " + standard.ToString("F0") + ")";
        return "Batted Ball Speed: " + standard.ToString("F0") + " km/h top (std)";
    }

    private static string YawText(PlayerPerkBehaviour perks, int ability)
    {
        float baseValue = perks.GetStatBase(ability);
        float finalValue = perks.GetStatFinal(ability);
        if (perks.GetStatState(ability) != PlayerPerkBehaviour.StatApplied)
            return perks.GetValueOrStandard(ability).ToString("F0") + " deg";
        return baseValue.ToString("F0") + " -> " + finalValue.ToString("F0") + " deg";
    }

    private static string PitchingLines(PlayerPerkBehaviour perks)
    {
        string text = "\nPitch Speed Cap (4-Seam): " + perks.GetValueOrStandard(PerkCatalog.AbilityPitchSpeedCap).ToString("F0") + " km/h"
            + MoundNote(perks, PerkCatalog.AbilityPitchSpeedCap, "mound setting", "F0", " km/h");
        text += "\nThrow Speed Cap: " + perks.GetValueOrStandard(PerkCatalog.AbilityThrowSpeedCap).ToString("F0") + " km/h";
        int spin = perks.GetStage(PerkCatalog.AbilitySpin);
        text += "\n" + SpinLine(spin);
        int control = perks.GetStage(PerkCatalog.AbilityControl);
        float sigma = perks.GetControlSigmaAtZero();
        text += "\nControl: target " + PerkCatalog.ControlTargetText(control) + "; sigma at score 85 "
            + (sigma * 0.15f * 100f).ToString("F1") + " cm (at 0: " + (sigma * 100f).ToString("F0") + " cm)";
        int state = perks.GetStatState(PerkCatalog.AbilityControl);
        if (state == PlayerPerkBehaviour.StatApplied) text += "\n  last mound: applied";
        else text += "\n  not used on a mound yet";
        return text + "\n" + PitchSlotsLine(perks);
    }

    // "Pitch slots: 2 -> 4 (4-Seam, Slider; choose on the Pitch page)".
    public static string PitchSlotsLine(PlayerPerkBehaviour perks)
    {
        int count = perks.GetRepertoireCount();
        string types = "";
        for (int i = 0; i < count; i++) types += (i == 0 ? "" : ", ") + PitchRepertoire.TypeName(perks.GetRepertoireType(i));
        return "Pitch slots: " + PitchRepertoire.StandardSlots + " -> " + perks.GetPitchSlotCount() + " (" + types + "; choose on the Pitch page)";
    }

    public static string SpinLine(int stage)
    {
        return "Spin: 4S " + PerkCatalog.SpinFourSeamRpm(stage).ToString("F0") + " rpm, breaking x" + PerkCatalog.SpinBreakingMultiplier(stage).ToString("F2")
            + ", Split " + PerkCatalog.SpinSplitRpm(stage).ToString("F0") + ", Change " + PerkCatalog.SpinChangeRpm(stage).ToString("F0")
            + " rpm, Knuckle SSW " + PerkCatalog.SpinKnuckleSsw(stage).ToString("F3");
    }

    // " (mound setting 140 km/h not used)" once a mound reported its own value.
    private static string MoundNote(PlayerPerkBehaviour perks, int ability, string what, string format, string unit)
    {
        if (perks.GetStatState(ability) == PlayerPerkBehaviour.StatNotReported) return "";
        return " (" + what + " " + perks.GetStatBase(ability).ToString(format) + unit + " not used)";
    }

    // A running value as Locomotion uses it; the percentage is final / base - 1, because Max
    // Speed also scales the acceleration and the Max Speed Debuff caps the initial speed.
    private static string AppliedLine(PlayerPerkBehaviour perks, string name, int ability, string unit)
    {
        float baseValue = perks.GetStatBase(ability);
        float finalValue = perks.GetStatFinal(ability);
        return PercentLine(name, baseValue, finalValue, RatioModifier(baseValue, finalValue), unit, "F2", perks.GetStatState(ability));
    }

    public static float RatioModifier(float baseValue, float finalValue)
    {
        if (!(baseValue > 0f) || !PerkStats.Finite(finalValue)) return 0f;
        return finalValue / baseValue - 1f;
    }
}
