using TMPro;
using Tsukimi;
using UnityEngine;
using UnityEngine.UI;
using VRC.Udon;

// The Build tab of the VVBC Main Menu's Perks category (docs/development/perk-build.md 11.5;
// docs/development/menu.md): the build number toggles (1 / 2 / 3, the one in use lit) with CLEAR
// (confirmation), then the build as icons: one row of four buff slots (dashed empty frames for the
// free ones), a row of the instance's grants in force, up to two rows of debuffs, and below them
// the points (earned / spent) and the abilities the build changes from the standard.
//
// Pressing an icon opens the Perks tab scrolled to that perk's section. It only shows and
// requests: PlayerPerkBehaviour loads (_ApplyBuild, one commit), clears and saves. The build
// toggles and CLEAR wait for the saved builds (AreBuildsRestored). Nothing is synced here, and the
// page draws only while it is shown (on _OnPageShown, a press and _OnPerksChanged).
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class PerkBuildPageBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "PerkBuildPageBehaviour", "none" };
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
    // Icon slots: four buffs (the slot limit), then grants, then two rows of six debuffs.
    public const int BuffFirst = 0;
    public const int BuffSlots = 4;
    public const int GrantFirst = 4;
    public const int GrantSlots = 8;
    public const int DebuffFirst = 12;
    public const int DebuffSlots = 12;
    public const int IconSlots = 24;
    public const string LoadingText = "Loading saved builds...";

    [Header("Builds")]
    [Tooltip("BUILD 1 / 2 / 3 (no ToggleGroup: the page keeps them exclusive).")]
    public Toggle[] buildToggles = new Toggle[0];
    public Button clearButton;
    [Tooltip("The Clear confirmation (vrcui ConfirmModal); shown by CLEAR.")]
    public GameObject confirmModal;

    [Header("Icons (IconSlots: buffs, grants, debuffs)")]
    public Image[] iconImages = new Image[0];
    public TextMeshProUGUI[] iconBadges = new TextMeshProUGUI[0];
    [Tooltip("Press of an icon (no ToggleGroup); the page turns it back off.")]
    public Toggle[] iconToggles = new Toggle[0];
    [Tooltip("The icon of each card (PerkCards.AllCards order).")]
    public Sprite[] cardSprites = new Sprite[0];
    [Tooltip("The dashed empty frame.")]
    public Sprite emptySprite;

    [Header("Page")]
    public TextMeshProUGUI headerText;
    [Tooltip("The points used / available (issue #51), green within the budget, red over it.")]
    public TextMeshProUGUI pointsText;
    public TextMeshProUGUI statusText;
    public TextMeshProUGUI infoText;
    [Tooltip("The menu's UnifiedMenuNavigationBehaviour (_SelectPerksTab).")]
    public UdonBehaviour navigation;
    [Tooltip("The Perks tab (ShowSection).")]
    public PerkPageBehaviour perksPage;
    public string debuffMark = "DOWN";

    [Header("Look")]
    public Color buffColor = new Color(0.45f, 0.88f, 0.52f, 1f);
    public Color debuffColor = new Color(1f, 0.45f, 0.40f, 1f);
    public Color emptyColor = new Color(1f, 1f, 1f, 0.35f);
    [Tooltip("A paid perk while the build is invalid (not in force).")]
    public Color invalidColor = new Color(0.55f, 0.58f, 0.60f, 1f);

    private PlayerPerkBehaviour _perks;
    private int[] _seriesCards;
    private int[] _effective = new int[PerkRules.MaxSelected];
    private int[] _paid = new int[PerkRules.MaxSelected];
    // Whether ShowIcon draws a paid perk dimmed (the build is invalid).
    private bool _dimPaid;
    private int[] _slotPerks = new int[IconSlots];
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
        if (_perks == null) { Refresh(); return; }
        int active = _perks.GetActiveBuild();
        for (int i = 0; i < buildToggles.Length; i++)
        {
            Toggle toggle = buildToggles[i];
            if (toggle == null || i == active || !toggle.isOn) continue;
            int result = _perks._ApplyBuild(i);
            _status = result == PerkRules.Ok ? "BUILD " + (i + 1) + " in use." : PerkRules.ResultText(result, 0, 0);
            break;
        }
        Refresh();
    }

    // An icon was pressed: open the Perks tab at that perk's section.
#if VVBC_PROFILING
    public void _OnIconToggle()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnIconToggle();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnIconToggle()
#else
    public void _OnIconToggle()
#endif
    {
        if (_applying) return;
        int pressed = 0;
        _applying = true;
        for (int i = 0; i < iconToggles.Length; i++)
        {
            Toggle toggle = iconToggles[i];
            if (toggle == null || !toggle.isOn) continue;
            toggle.isOn = false;
            if (pressed == 0 && i < IconSlots) pressed = _slotPerks[i];
        }
        _applying = false;
        if (pressed == 0) return;
        if (perksPage != null) perksPage.ShowSection(PerkCatalog.Category(pressed));
        if (navigation != null) navigation.SendCustomEvent("_SelectPerksTab");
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
        if (_perks == null || (_perks.GetSelectedCount() == 0 && _perks.GetOptOutCount() == 0)) return;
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
        _status = result == PerkRules.Ok ? "BUILD " + (_perks.GetActiveBuild() + 1) + " cleared." : PerkRules.ResultText(result, 0, 0);
        Refresh();
    }

    // ---- Display ----

    public void Refresh()
    {
        if (!_shown) return;
        if (_seriesCards == null)
        {
            int[] table = new int[PerkCards.PageCardMax * PerkCards.SlotCount];
            int cards = PerkCards.AllCards(table, null);
            _seriesCards = new int[PerkCards.SeriesMax];
            PerkCards.FillSeriesCards(table, cards, _seriesCards);
        }
        bool found = _perks != null;
        bool ready = found && _perks.CanEdit() && _perks.AreBuildsRestored();
        int active = found ? _perks.GetActiveBuild() : -1;
        // The paid selection as chosen (dimmed while the build is invalid, issue #52), and the
        // grants in force after the effective paid perks.
        int count = found ? _perks.CopyEffective(_effective) : 0;
        int grantsFrom = found ? _perks.GetEffectivePaidCount() : 0;
        if (grantsFrom > count) grantsFrom = count;
        int paid = found ? _perks.CopySelected(_paid) : 0;
        _dimPaid = found && !_perks.IsBuildValid();
        _applying = true;
        for (int i = 0; i < buildToggles.Length; i++)
        {
            Toggle toggle = buildToggles[i];
            if (toggle == null) continue;
            if (toggle.isOn != (i == active)) toggle.isOn = i == active;
            toggle.interactable = ready;
        }
        _applying = false;
        if (clearButton != null) clearButton.interactable = ready && (_perks.GetSelectedCount() > 0 || _perks.GetOptOutCount() > 0);
        // Buffs in selection order, grants, debuffs; empty buff slots show the frame, an empty
        // grant or debuff row one frame at its start.
        int buffs = 0;
        int debuffs = 0;
        for (int i = 0; i < paid; i++)
        {
            int id = _paid[i];
            if (PerkCatalog.IsDebuff(id))
            {
                if (debuffs < DebuffSlots) ShowIcon(DebuffFirst + debuffs, id, false);
                debuffs++;
            }
            else
            {
                if (buffs < BuffSlots) ShowIcon(BuffFirst + buffs, id, false);
                buffs++;
            }
        }
        for (int i = buffs; i < BuffSlots; i++) ShowIcon(BuffFirst + i, 0, true);
        int grants = count - grantsFrom;
        _dimPaid = false;
        for (int i = 0; i < GrantSlots; i++) ShowIcon(GrantFirst + i, i < grants ? _effective[grantsFrom + i] : 0, i == 0 && grants == 0);
        _dimPaid = found && !_perks.IsBuildValid();
        for (int i = debuffs; i < DebuffSlots; i++) ShowIcon(DebuffFirst + i, 0, i == 0);
        if (headerText != null) headerText.text = found ? HeaderText(active, _perks.GetBuffCount(), _perks.GetInvalidText()) : "WAITING FOR YOUR PLAYER OBJECT";
        if (pointsText != null)
        {
            int used = found ? _perks.GetSpentPoints() : 0;
            int available = found ? _perks.GetEarnedPoints() : 0;
            pointsText.text = found ? PerkCards.PointsText(used, available) : "";
            pointsText.color = PerkCards.WithinBudget(used, available) ? buffColor : debuffColor;
        }
        string note = found && !_perks.AreBuildsRestored() ? LoadingText : "";
        if (statusText != null) statusText.text = _status == "" ? note : note == "" ? _status : _status + "\n" + note;
        if (infoText != null) infoText.text = found ? InfoText(_perks) : "";
    }

    // One icon slot: a perk (green buff / red debuff with its stage badge), the dashed frame, or
    // nothing (transparent).
    private void ShowIcon(int slot, int id, bool frame)
    {
        if (slot < IconSlots) _slotPerks[slot] = id;
        if (slot < iconImages.Length && iconImages[slot] != null)
        {
            Image image = iconImages[slot];
            if (id != 0)
            {
                int series = PerkCatalog.Series(id);
                int card = series >= 0 && series < _seriesCards.Length ? _seriesCards[series] : -1;
                image.sprite = card >= 0 && card < cardSprites.Length ? cardSprites[card] : emptySprite;
                image.color = _dimPaid ? invalidColor : PerkCatalog.IsDebuff(id) ? debuffColor : buffColor;
            }
            else
            {
                image.sprite = emptySprite;
                image.color = frame ? emptyColor : Color.clear;
            }
        }
        if (slot < iconBadges.Length && iconBadges[slot] != null)
        {
            iconBadges[slot].text = PerkCards.BadgeText(id, debuffMark);
            iconBadges[slot].color = _dimPaid ? invalidColor : PerkCatalog.IsDebuff(id) ? debuffColor : buffColor;
        }
        if (slot < iconToggles.Length && iconToggles[slot] != null) iconToggles[slot].interactable = id != 0;
    }

    // ---- Pure helpers (tested) ----

    // "BUILD 2 IN USE   SLOTS 3 / 4", and on the next line the BUILD INVALID reason in red (the
    // points have a display of their own, issue #51).
    public static string HeaderText(int build, int buffs, string invalid)
    {
        string text = "BUILD " + (build + 1) + " IN USE   SLOTS " + buffs + " / " + PerkRules.SlotLimit;
        return invalid == "" ? text : text + "\n" + PerkCards.InvalidColorTag + invalid + "</color>";
    }

    // The abilities the build changes, in category order (perk-build.md 11.5): values of the
    // effective selection, applied values where reported. "Standard abilities" when none.
    public static string InfoText(PlayerPerkBehaviour perks)
    {
        string text = "";
        for (int i = 0; i < PerkCatalog.AbilityCount; i++)
        {
            string line = AbilityLine(perks, AbilityAt(i));
            if (line != "") text += (text == "" ? "" : "\n") + line;
        }
        return text == "" ? "Standard abilities" : text;
    }

    // The abilities in category order (Batting, Pitching, Running, Fielding, Visual Aids).
    public static int AbilityAt(int index)
    {
        switch (index)
        {
            case 0: return PerkCatalog.AbilityBunt;
            case 1: return PerkCatalog.AbilityHoming;
            case 2: return PerkCatalog.AbilityBattedBallSpeed;
            case 3: return PerkCatalog.AbilitySweetSpot;
            case 4: return PerkCatalog.AbilityContactRange;
            case 5: return PerkCatalog.AbilityTimingEarly;
            case 6: return PerkCatalog.AbilityTimingLate;
            case 7: return PerkCatalog.AbilityTimingWindow;
            case 8: return PerkCatalog.AbilityPitchSpeedCap;
            case 9: return PerkCatalog.AbilitySpin;
            case 10: return PerkCatalog.AbilityControl;
            case 11: return PerkCatalog.AbilityPitchSlots;
            case 12: return PerkCatalog.AbilityMaxSpeed;
            case 13: return PerkCatalog.AbilityAcceleration;
            case 14: return PerkCatalog.AbilityInitialSpeed;
            case 15: return PerkCatalog.AbilityInitialSpeedCap;
            case 16: return PerkCatalog.AbilityJumpHeight;
            case 17: return PerkCatalog.AbilityCatchRadius;
            case 18: return PerkCatalog.AbilityThrowSpeedCap;
            case 19: return PerkCatalog.AbilityPitchFade;
            case 20: return PerkCatalog.AbilityLandingIndicator;
        }
        return PerkCatalog.AbilityNone;
    }

    // "Max Speed 8.0 → 8.8 m/s" for a changed ability, "" for one at its standard.
    public static string AbilityLine(PlayerPerkBehaviour perks, int ability)
    {
        if (ability == PerkCatalog.AbilityPitchSlots)
        {
            int slots = perks.GetPitchSlotCount();
            return slots == PitchRepertoire.StandardSlots ? "" : "Pitch slots " + PitchRepertoire.StandardSlots + " → " + slots;
        }
        if (!perks.HasEffect(ability)) return "";
        string name = PerkCatalog.AbilityName(ability);
        int kind = PerkCatalog.AbilityKind(ability);
        if (kind == PerkCatalog.KindFlag || ability == PerkCatalog.AbilityPitchFade) return name + " On";
        if (ability == PerkCatalog.AbilityHoming) return name + " 0% → " + (perks.GetHomingRate() * 100f).ToString("F0") + "%";
        if (ability == PerkCatalog.AbilitySpin || ability == PerkCatalog.AbilityControl) return name + " STD → " + StageName(perks.GetStage(ability));
        float standard = PerkCatalog.Standard(ability);
        if (kind == PerkCatalog.KindPercent)
        {
            float baseValue = standard;
            float finalValue = standard * (1f + perks.GetModifier(ability));
            if (perks.GetStatState(ability) == PlayerPerkBehaviour.StatApplied)
            {
                float scale = ability == PerkCatalog.AbilityCatchRadius ? 100f : 1f;
                baseValue = perks.GetStatBase(ability) * scale;
                finalValue = perks.GetStatFinal(ability) * scale;
            }
            return ValueLine(name, baseValue, finalValue, ability);
        }
        return ValueLine(name, standard, perks.GetValueOrStandard(ability), ability);
    }

    public static string ValueLine(string name, float from, float to, int ability)
    {
        string format = Format(ability);
        string unit = Unit(ability);
        return name + " " + from.ToString(format) + " → " + to.ToString(format) + (unit == "" ? "" : " " + unit);
    }

    public static string StageName(int stage)
    {
        if (stage == -1) return "Debuff";
        if (stage == 1) return "I";
        if (stage == 2) return "II";
        if (stage == 3) return "III";
        return "STD";
    }

    public static string Format(int ability)
    {
        switch (ability)
        {
            case PerkCatalog.AbilityPitchSpeedCap: case PerkCatalog.AbilityThrowSpeedCap: case PerkCatalog.AbilityBattedBallSpeed:
            case PerkCatalog.AbilityTimingEarly: case PerkCatalog.AbilityTimingLate: case PerkCatalog.AbilityTimingWindow: return "F0";
            case PerkCatalog.AbilityJumpHeight: case PerkCatalog.AbilitySweetSpot: return "F2";
        }
        return "F1";
    }

    public static string Unit(int ability)
    {
        switch (ability)
        {
            case PerkCatalog.AbilityMaxSpeed: case PerkCatalog.AbilityInitialSpeed: case PerkCatalog.AbilityInitialSpeedCap: return "m/s";
            case PerkCatalog.AbilityAcceleration: return "m/s²";
            case PerkCatalog.AbilityJumpHeight: return "m";
            case PerkCatalog.AbilityCatchRadius: case PerkCatalog.AbilityContactRange: return "cm";
            case PerkCatalog.AbilityPitchSpeedCap: case PerkCatalog.AbilityThrowSpeedCap: case PerkCatalog.AbilityBattedBallSpeed: return "km/h";
            case PerkCatalog.AbilityTimingEarly: case PerkCatalog.AbilityTimingLate: return "deg";
            case PerkCatalog.AbilityTimingWindow: return "ms";
        }
        return "";
    }
}
