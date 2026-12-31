using TMPro;
using Tsukimi;
using UnityEngine;
using UnityEngine.UI;
using VRC.Udon;

// The Perks page of the VVBC Main Menu (docs/development/perk-build.md 6.1; docs/development/menu.md):
// the build choices and the points above, the perks of one category as rows on the left (Batting ..
// Visual Aids, one row per series with a button per stage: weaker, normal, I, II, III, only the
// stages the series has, each with its points, "banned" or "free"; an on/off perk has normal and
// ON), and every chosen perk with what it changes on the right, under the upgrade slots used of the
// limit and over the button that clears the build.
//
// It only shows and requests: every rule comes from the local player's PlayerPerkBehaviour. A stage
// change is one TryReplacePerk (one commit, one sync). A row whose series is granted by the instance
// shows the grant while nothing of it is paid; its normal stage then opts out of the grant and the
// granted stage opts back in (perk-build.md 5.2). Banned stages cannot be pressed. It sits on the
// menu's always-active Logic object; nothing is synced here, and the page draws only while it is
// shown (on _OnPageShown, a press and _OnPerksChanged).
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
    public const int PageCardMax = PerkCards.PageCardMax;
    public const int SlotCount = PerkCards.SlotCount;
    public const int SlotDebuff = PerkCards.SlotDebuff;
    public const int SlotStandard = PerkCards.SlotStandard;
    public const int SlotI = PerkCards.SlotI;
    public const int SlotII = PerkCards.SlotII;
    public const int SlotIII = PerkCards.SlotIII;
    // The names after the five stages (TextStage + SlotCount): an on/off perk's.
    private const int StageOn = PerkCards.SlotCount;
    // Seconds in which the second press of Clear counts.
    private const float ClearSeconds = 4f;

    // What a stage press asks of the selection.
    public const int ActionNone = 0;
    public const int ActionAdd = 1;
    public const int ActionRemove = 2;
    public const int ActionReplace = 3;

    [Header("Rows (by card, every category in order; PerkCards.AllCards)")]
    [Tooltip("Stage toggles, card x SlotCount + slot (weaker, normal, I, II, III); empty where the series has no such stage.")]
    public Toggle[] stageToggles = new Toggle[0];
    [Tooltip("The label of each stage toggle (same index): the stage and its points, \"banned\" or \"free\".")]
    public TextMeshProUGUI[] stageLabels = new TextMeshProUGUI[0];

    [Header("Categories (Batting .. Visual Aids)")]
    public Toggle[] sectionToggles = new Toggle[0];
    public GameObject[] sections = new GameObject[0];

    [Header("Build")]
    public Toggle[] buildToggles = new Toggle[0];
    public Button clearButton;
    public Image clearFill;
    public TextMeshProUGUI clearText;

    [Header("Page")]
    [Tooltip("The points used / available (issue #51).")]
    public TextMeshProUGUI pointsText;
    [Tooltip("How many points are short, while the build is over its points.")]
    public TextMeshProUGUI shortText;
    [Tooltip("The last refused press, else why the build is not in force.")]
    public TextMeshProUGUI statusText;

    [Header("Upgrade slots (PerkRules.SlotLimit; not the pitch slots)")]
    [Tooltip("One mark per slot, filled from the left.")]
    public Image[] slotMarks = new Image[0];
    [Tooltip("The slots used / the limit.")]
    public TextMeshProUGUI slotsText;

    [Header("Chosen perks (a scroll list)")]
    public GameObject[] chosenRows = new GameObject[0];
    [Tooltip("The mark of a perk that uses a slot, clear on the others.")]
    public Image[] chosenSlotMarks = new Image[0];
    public Image[] chosenIcons = new Image[0];
    public TextMeshProUGUI[] chosenStages = new TextMeshProUGUI[0];
    public TextMeshProUGUI[] chosenNames = new TextMeshProUGUI[0];
    public TextMeshProUGUI[] chosenEffects = new TextMeshProUGUI[0];
    public TextMeshProUGUI[] chosenPoints = new TextMeshProUGUI[0];
    public RectTransform chosenContent;
    public float chosenPitch = 64f;
    [Tooltip("The icon of each perk card (PerkCards.AllCards order).")]
    public Sprite[] cardSprites = new Sprite[0];

    [Header("Look")]
    public Color buffColor = new Color(0.35f, 0.81f, 0.58f, 1f);
    public Color debuffColor = new Color(1f, 0.83f, 0.43f, 1f);
    public Color badColor = new Color(1f, 0.56f, 0.52f, 1f);
    [Tooltip("The slot marks and their number while every slot is used.")]
    public Color slotsFullColor = new Color(1f, 0.83f, 0.43f, 1f);
    public Color slotFreeColor = new Color(0.30f, 0.35f, 0.38f, 1f);
    [Tooltip("A paid perk while the build is not in force.")]
    public Color offColor = new Color(0.50f, 0.55f, 0.58f, 1f);
    public Color clearColor = new Color(0.64f, 0.20f, 0.20f, 1f);
    public Color clearAgainColor = new Color(1f, 0.83f, 0.43f, 1f);
    public Color clearTextColor = new Color(0.93f, 0.95f, 0.96f, 1f);
    public Color clearAgainTextColor = new Color(0.13f, 0.10f, 0.02f, 1f);

    private PlayerPerkBehaviour _perks;
    // The page's cards (AllCards) and the card of each series, worked out once on first use.
    private int[] _table;
    private int[] _seriesCards;
    private int _cards;
    private int[] _chosen = new int[PerkRules.MaxSelected];
    private int[] _ordered = new int[PerkRules.MaxSelected];
    private bool _shown;
    private bool _applying;
    // The last press's result (PerkRules), Ok when there is nothing to say.
    private int _result = PerkRules.Ok;
    private int _searches;
    private int _section;
    private int _rowsShown;
    private bool _clearAsked;
    private int _clearAsks;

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

#if VVBC_PROFILING
    public void _OnPageShown()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnPageShown();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnPageShown()
#else
    public void _OnPageShown()
#endif
    {
        _shown = true;
        _result = PerkRules.Ok;
        Refresh();
    }

    public void _OnPageHidden()
    {
        _shown = false;
        _clearAsked = false;
    }

    public void _OnTextsChanged() { Refresh(); }

    public bool IsShown() { return _shown; }

    // ---- Categories ----

    public void _OnSectionToggle()
    {
        if (_applying) return;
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

    // The applied values changed; the page shows the perks' own.
    public void _OnPerkStatsChanged() { }

    // ---- Presses ----

    // A build toggle changed: the one turned on that is not in use is loaded.
#if VVBC_PROFILING
    public void _OnBuildToggle()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnBuildToggle();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnBuildToggle()
#else
    public void _OnBuildToggle()
#endif
    {
        if (_applying) return;
        _clearAsked = false;
        _result = PerkRules.Ok;
        int active = _perks != null ? _perks.GetActiveBuild() : -1;
        for (int i = 0; i < buildToggles.Length && _perks != null; i++)
        {
            if (buildToggles[i] == null || i == active || !buildToggles[i].isOn) continue;
            _result = _perks._ApplyBuild(i);
            break;
        }
        Refresh();
    }

    // Clear: the first press asks for a second one.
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
        if (_perks == null) return;
        _result = PerkRules.Ok;
        if (_clearAsked) _result = _perks._ClearPerks();
        else
        {
            _clearAsks++;
            SendCustomEventDelayedSeconds(nameof(_ClearForgotten), ClearSeconds);
        }
        _clearAsked = !_clearAsked;
        Refresh();
    }

    public void _ClearForgotten()
    {
        _clearAsks--;
        if (_clearAsks > 0 || !_clearAsked) return;
        _clearAsked = false;
        Refresh();
    }

    // Every stage toggle sends its change here; the one that differs from the selection is the
    // press (its ToggleGroup also turns the old stage off, which finds the same).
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
        _clearAsked = false;
        if (_perks == null) { Refresh(); return; }
        int cards = Cards();
        for (int card = 0; card < cards; card++)
        {
            int current = ShownPerk(card);
            int currentSlot = current == 0 ? SlotStandard : PerkCards.SlotOf(current);
            for (int slot = 0; slot < SlotCount; slot++)
            {
                int index = card * SlotCount + slot;
                if (slot == currentSlot || index >= stageToggles.Length) continue;
                Toggle toggle = stageToggles[index];
                if (toggle != null && toggle.isOn) { Request(current, _table[index]); return; }
            }
        }
        // Nothing new is on (a toggle turned off alone): draw the selection back.
        Refresh();
    }

    // Changes one card from `current` (the shown perk: paid, or a grant in force) to `target`
    // (0: normal). On a granted series (issue #52) the granted stage is idempotent: it ends up
    // selected, free (a paid stage or debuff of the series is dropped, a declined grant taken
    // back), and is never bought; the normal stage on the shown grant declines it.
    public void Request(int current, int target)
    {
        if (_perks == null) return;
        int series = PerkCatalog.Series(current != 0 ? current : target);
        bool granted = current != 0 && _perks.IsGranted(current);
        int grantAction = GrantAction(granted, _perks.GrantOf(series), target);
        if (grantAction == GrantDecline) _result = _perks.TrySetOptOut(series, true);
        else if (grantAction == GrantTake) _result = _perks.TryTakeGrant(series);
        else
        {
            if (granted) current = 0;
            int action = StageAction(current, target);
            _result = PerkRules.Ok;
            if (action == ActionAdd) _result = _perks.TryAddPerk(target);
            else if (action == ActionRemove) _result = _perks.TryRemovePerk(current);
            else if (action == ActionReplace) _result = _perks.TryReplacePerk(current, target);
        }
        Refresh();
    }

    // What a press does to a series' grant: nothing (a normal stage change), decline it (the
    // normal stage on the grant shown), or take it (its own stage, from any state).
    public const int GrantNone = 0;
    public const int GrantDecline = 1;
    public const int GrantTake = 2;

    public static int GrantAction(bool shownGranted, int grant, int target)
    {
        if (shownGranted && target == 0) return GrantDecline;
        if (grant != 0 && target == grant) return GrantTake;
        return GrantNone;
    }

    // ---- Display ----

    private int Cards()
    {
        if (_table == null)
        {
            _table = new int[PageCardMax * SlotCount];
            _cards = PerkCards.AllCards(_table, null);
            _seriesCards = new int[PerkCards.SeriesMax];
            PerkCards.FillSeriesCards(_table, _cards, _seriesCards);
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

    // The perk a card shows: the paid one, else the grant in force for its series; 0 for none.
    public int ShownPerk(int card)
    {
        int paid = SelectedPerk(card);
        if (paid != 0 || _perks == null) return paid;
        for (int slot = 0; slot < SlotCount; slot++)
        {
            int id = _table[card * SlotCount + slot];
            if (id != 0 && _perks.IsGranted(id)) return id;
        }
        return 0;
    }

    public void Refresh()
    {
        if (!_shown) return;
        bool found = _perks != null;
        // Edits wait for the saved builds (perk-build.md 11.4).
        bool restored = found && _perks.AreBuildsRestored();
        bool editable = restored && _perks.CanEdit();
        int cards = Cards();
        _applying = true;
        for (int card = 0; card < cards; card++) ShowCard(card, ShownPerk(card), editable);
        int active = found ? _perks.GetActiveBuild() : -1;
        for (int i = 0; i < buildToggles.Length; i++)
        {
            Toggle toggle = buildToggles[i];
            if (toggle == null) continue;
            if (toggle.isOn != (i == active)) toggle.isOn = i == active;
            toggle.interactable = editable;
        }
        _applying = false;
        int used = found ? _perks.GetSpentPoints() : 0;
        int available = found ? _perks.GetEarnedPoints() : 0;
        if (pointsText != null)
        {
            pointsText.text = used + " / " + available;
            pointsText.color = used > available ? badColor : buffColor;
        }
        if (shortText != null) shortText.text = used > available ? string.Format(texts[TextShort], used - available) : "";
        ShowSlots(found ? _perks.GetBuffCount() : 0);
        if (statusText != null)
            statusText.text = StatusText(_result, restored, found ? _perks.GetValidity() : PerkRules.Ok, found ? _perks.GetInvalidPerk() : 0);
        bool some = editable && (_perks.GetSelectedCount() > 0 || _perks.GetOptOutCount() > 0);
        if (!some) _clearAsked = false;
        if (clearButton != null) clearButton.interactable = some;
        if (clearFill != null) clearFill.color = _clearAsked ? clearAgainColor : clearColor;
        if (clearText != null)
        {
            clearText.text = texts[_clearAsked ? TextClearAgain : TextClear];
            clearText.color = _clearAsked ? clearAgainTextColor : clearTextColor;
        }
        ShowChosen();
        ApplySections();
    }

    private void ShowCard(int card, int current, bool editable)
    {
        int currentSlot = current == 0 ? SlotStandard : PerkCards.SlotOf(current);
        int first = card * SlotCount;
        int any = _table[first + SlotI] != 0 ? _table[first + SlotI] : _table[first + SlotDebuff];
        int grant = _perks != null ? _perks.GrantOf(PerkCatalog.Series(any)) : 0;
        for (int slot = 0; slot < SlotCount; slot++)
        {
            int index = first + slot;
            if (index >= stageToggles.Length) break;
            Toggle toggle = stageToggles[index];
            if (toggle == null) continue;
            if (toggle.isOn != (slot == currentSlot)) toggle.isOn = slot == currentSlot;
            int id = _table[index];
            bool banned = id != 0 && _perks != null && _perks.IsBanned(id);
            toggle.interactable = editable && (id == 0 || slot == currentSlot || !banned);
            if (index < stageLabels.Length && stageLabels[index] != null)
                stageLabels[index].text = StageLabel(slot, id, banned, id != 0 && id == grant);
        }
    }

    // The upgrade slots used (weaker and free perks use none), like the points above.
    private void ShowSlots(int used)
    {
        Color color = SlotsColor(used);
        for (int i = 0; i < slotMarks.Length; i++)
            if (slotMarks[i] != null) slotMarks[i].color = i < used ? color : slotFreeColor;
        if (slotsText == null) return;
        slotsText.text = used + " / " + PerkRules.SlotLimit;
        slotsText.color = color;
    }

    // A saved build can hold more than the limit (perk-build.md 11.3).
    public Color SlotsColor(int used)
    {
        return used > PerkRules.SlotLimit ? badColor : used == PerkRules.SlotLimit ? slotsFullColor : buffColor;
    }

    // The paid upgrades (each uses a slot), the paid weaker perks, then the grants in force.
    private void ShowChosen()
    {
        int rows = 0;
        if (_perks != null)
        {
            bool valid = _perks.IsBuildValid();
            int paid = _perks.CopySelected(_chosen);
            UpgradesFirst(_chosen, paid, _ordered);
            for (int i = 0; i < paid; i++) ShowChosenRow(rows++, _ordered[i], valid, false);
            int count = _perks.CopyEffective(_chosen);
            for (int i = _perks.GetEffectivePaidCount(); i < count; i++) ShowChosenRow(rows++, _chosen[i], true, true);
        }
        _rowsShown = rows < chosenRows.Length ? rows : chosenRows.Length;
        if (chosenContent != null) chosenContent.sizeDelta = new Vector2(chosenContent.sizeDelta.x, _rowsShown * chosenPitch);
        ApplyRows();
    }

    private void ShowChosenRow(int row, int id, bool inForce, bool free)
    {
        if (row >= chosenRows.Length) return;
        chosenNames[row].text = NameOf(id);
        Color color = !inForce ? offColor : PerkCatalog.IsDebuff(id) ? debuffColor : buffColor;
        int card = CardOf(id);
        if (card >= 0 && card < cardSprites.Length) chosenIcons[row].sprite = cardSprites[card];
        chosenIcons[row].color = color;
        if (row < chosenSlotMarks.Length) chosenSlotMarks[row].color = UsesSlot(id, free) ? color : Color.clear;
        chosenStages[row].text = StageName(id);
        chosenStages[row].color = color;
        chosenEffects[row].text = EffectText(id);
        chosenEffects[row].color = color;
        chosenPoints[row].text = free ? texts[TextFree] : Points(id);
    }

    // Shows the chosen perks' rows (a public event: only the loop counter is live around SetActive).
    public void ApplyRows()
    {
        for (int i = 0; i < chosenRows.Length; i++)
        {
            GameObject row = chosenRows[i];
            if (row != null && row.activeSelf != i < _rowsShown) row.SetActive(i < _rowsShown);
        }
    }

    // ---- Texts ----

    public string NameOf(int id)
    {
        int card = CardOf(id);
        return card < 0 ? PerkCatalog.SeriesName(id) : texts[TextPerk + card];
    }

    private int CardOf(int id)
    {
        Cards();
        int series = PerkCatalog.Series(id);
        return series >= 0 && series < _seriesCards.Length ? _seriesCards[series] : -1;
    }

    // "▼", "II", or "ON" for a perk without stages.
    public string StageName(int id)
    {
        return texts[TextStage + (PerkCatalog.Tier(id) == 0 && !PerkCatalog.IsDebuff(id) ? StageOn : PerkCards.SlotOf(id))];
    }

    // "II" over its points: "−6", "+4", "banned" or "free".
    public string StageLabel(int slot, int id, bool banned, bool granted)
    {
        if (id == 0) return texts[TextStage + slot];
        return StageName(id) + "\n<size=86%>" + (banned ? texts[TextBanned] : granted ? texts[TextFree] : Points(id));
    }

    private static string Points(int id)
    {
        int points = PerkCatalog.Points(id);
        return points > 0 ? "+" + points : "−" + (-points);
    }

    // The last refused press, else what the page waits for, else why the build is not in force
    // (too few points are shown beside the points).
    public string StatusText(int result, bool restored, int validity, int invalidPerk)
    {
        if (result == PerkRules.SlotsFull) return string.Format(texts[TextSlotsFull], PerkRules.SlotLimit);
        if (result != PerkRules.Ok && result != PerkRules.NothingChanged) return texts[TextRefused];
        if (!restored) return texts[TextLoading];
        if (validity == PerkRules.SlotsFull) return string.Format(texts[TextSlotsFull], PerkRules.SlotLimit);
        if (validity == PerkRules.Banned) return string.Format(texts[TextHasBanned], NameOf(invalidPerk));
        return "";
    }

    // What a perk changes: "8.0 → 9.4 m/s", or nothing where the numbers say nothing by themselves.
    public string EffectText(int id)
    {
        // Timing: the window, the last of its three effects.
        int effect = PerkCatalog.EffectAbility(id, 0) == PerkCatalog.AbilityTimingEarly ? 2 : 0;
        int ability = PerkCatalog.EffectAbility(id, effect);
        float value = PerkCatalog.EffectValue(id, effect);
        switch (ability)
        {
            case PerkCatalog.AbilityBunt: case PerkCatalog.AbilityPitchFade: case PerkCatalog.AbilityLandingIndicator:
            case PerkCatalog.AbilitySpin: case PerkCatalog.AbilityControl: case PerkCatalog.AbilitySweetSpot:
                return "";
            case PerkCatalog.AbilityHoming: return "0 → " + (value * 100f).ToString("F0") + " %";
            case PerkCatalog.AbilityPitchSlots: return PitchRepertoire.StandardSlots + " → " + value.ToString("F0");
        }
        return ValueText(PerkCatalog.Standard(ability), value, ability);
    }

    public static string ValueText(float from, float to, int ability)
    {
        string format = "F0";
        string unit = "km/h";
        switch (ability)
        {
            case PerkCatalog.AbilityMaxSpeed: case PerkCatalog.AbilityInitialSpeed: case PerkCatalog.AbilityInitialSpeedCap: format = "F1"; unit = "m/s"; break;
            case PerkCatalog.AbilityAcceleration: format = "F1"; unit = "m/s²"; break;
            case PerkCatalog.AbilityJumpHeight: format = "F2"; unit = "m"; break;
            case PerkCatalog.AbilityContactRange: format = "F1"; unit = "cm"; break;
            case PerkCatalog.AbilityCatchRadius: unit = "cm"; break;
            case PerkCatalog.AbilityTimingWindow: unit = "ms"; break;
        }
        return from.ToString(format) + " → " + to.ToString(format) + " " + unit;
    }

    // ---- Pure helpers (tested) ----

    // The icon asset and text key of a card: the series name without spaces.
    public static string IconName(int id)
    {
        return PerkCatalog.SeriesName(id).Replace(" ", "");
    }

    public static bool UsesSlot(int id, bool free) { return !free && !PerkCatalog.IsDebuff(id); }

    // The upgrades, then the weaker perks, each in the order they were chosen.
    public static void UpgradesFirst(int[] ids, int count, int[] into)
    {
        int at = 0;
        for (int i = 0; i < count; i++)
            if (!PerkCatalog.IsDebuff(ids[i])) into[at++] = ids[i];
        for (int i = 0; i < count; i++)
            if (PerkCatalog.IsDebuff(ids[i])) into[at++] = ids[i];
    }

    public static int StageAction(int current, int target)
    {
        if (current == target) return ActionNone;
        if (target == 0) return ActionRemove;
        if (current == 0) return ActionAdd;
        return ActionReplace;
    }
}
