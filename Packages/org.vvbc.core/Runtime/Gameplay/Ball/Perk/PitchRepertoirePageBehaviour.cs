using TMPro;
using Tsukimi;
using UnityEngine;
using UnityEngine.UI;
using VRC.Udon;

// The Pitch types page of the VVBC Main Menu (docs/development/player-perks.md, "Pitch page";
// docs/development/menu.md): the six slots at the left, the ten types at the right. A type pressed
// goes into the chosen slot, in place of the one there; one held in another slot changes places
// with it. The 4-Seam is fixed in slot 1. The Pitch Repertoire perk sets how many slots can be
// thrown from; the slots past them show a lock and can still be filled.
//
// It only shows and requests: every rule comes from the local player's PlayerPerkBehaviour
// (TrySetPitchSlot / TryRemovePitchType, one commit and one sync each). Nothing is synced here,
// and the page draws only while it is shown (on _OnPageShown, a press and _OnPerksChanged).
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class PitchRepertoirePageBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "PitchRepertoirePageBehaviour", "none" };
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
    [Header("Slots (slot 1 first)")]
    public Button[] slotButtons = new Button[0];
    public Image[] slotFills = new Image[0], slotFrames = new Image[0];
    public TextMeshProUGUI[] slotNumbers = new TextMeshProUGUI[0], slotNames = new TextMeshProUGUI[0];
    public GameObject[] slotLocks = new GameObject[0];
    [Tooltip("The remove button of each slot (none for slot 1).")]
    public GameObject[] removeButtons = new GameObject[0];

    [Header("Types (by PitchType id: 4-Seam .. Knuckle)")]
    public Button[] typeButtons = new Button[0];
    public Image[] typeFills = new Image[0], typeFrames = new Image[0];
    [Tooltip("The round behind each type's slot number, and its middle, filled for a locked slot.")]
    public Image[] typeBadges = new Image[0], typeBadgeHoles = new Image[0];
    public TextMeshProUGUI[] typeNumbers = new TextMeshProUGUI[0];

    [Header("Page")]
    [Tooltip("The types in use and the slots: \"2 / 2\".")]
    public TextMeshProUGUI countText;
    public TextMeshProUGUI statusText;

    [Header("Look")]
    public Color cardColor = new Color(0.145f, 0.165f, 0.188f, 1f);
    public Color lineColor = new Color(0.227f, 0.255f, 0.286f, 1f);
    public Color buttonColor = new Color(0.157f, 0.251f, 0.271f, 1f);
    public Color chosenColor = new Color(0.090f, 0.388f, 0.435f, 1f);
    public Color accentColor = new Color(0.169f, 0.671f, 0.761f, 1f);
    public Color numberColor = new Color(1f, 0.827f, 0.427f, 1f);
    public Color textColor = new Color(0.929f, 0.949f, 0.957f, 1f);
    public Color lockedColor = new Color(0.663f, 0.718f, 0.749f, 1f);
    public Color emptyColor = new Color(0.498f, 0.549f, 0.580f, 1f);
    [Tooltip("The slot number on a filled round.")]
    public Color onAccentColor = new Color(0.031f, 0.094f, 0.110f, 1f);

    private PlayerPerkBehaviour _perks;
    private bool _shown;
    // The slot a pressed type goes into (1 .. MaxSlots - 1).
    private int _slot = 1;
    // The last press's result (PerkRules), Ok when there is nothing to say.
    private int _result = PerkRules.Ok;
    private int _searches;

    void Start()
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
        // The first empty slot that can be thrown from, else the one after the 4-Seam.
        _slot = 1;
        if (_perks != null && _perks.GetRepertoireCount() < _perks.GetPitchSlotCount()) _slot = _perks.GetRepertoireCount();
        Refresh();
    }

    public void _OnPageHidden()
    {
        _shown = false;
    }

    public void _OnTextsChanged() { Refresh(); }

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

    // Sent with the perks' applied values; nothing of them is shown here.
    public void _OnPerkStatsChanged() { }

    // ---- Presses ----

#if VVBC_PROFILING
    public void _Slot2() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Slot2(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Slot2() { Choose(1); }
#else
    public void _Slot2() { Choose(1); }
#endif
#if VVBC_PROFILING
    public void _Slot3() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Slot3(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Slot3() { Choose(2); }
#else
    public void _Slot3() { Choose(2); }
#endif
#if VVBC_PROFILING
    public void _Slot4() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Slot4(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Slot4() { Choose(3); }
#else
    public void _Slot4() { Choose(3); }
#endif
#if VVBC_PROFILING
    public void _Slot5() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Slot5(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Slot5() { Choose(4); }
#else
    public void _Slot5() { Choose(4); }
#endif
#if VVBC_PROFILING
    public void _Slot6() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Slot6(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Slot6() { Choose(5); }
#else
    public void _Slot6() { Choose(5); }
#endif

#if VVBC_PROFILING
    public void _Remove2() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Remove2(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Remove2() { Remove(1); }
#else
    public void _Remove2() { Remove(1); }
#endif
#if VVBC_PROFILING
    public void _Remove3() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Remove3(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Remove3() { Remove(2); }
#else
    public void _Remove3() { Remove(2); }
#endif
#if VVBC_PROFILING
    public void _Remove4() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Remove4(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Remove4() { Remove(3); }
#else
    public void _Remove4() { Remove(3); }
#endif
#if VVBC_PROFILING
    public void _Remove5() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Remove5(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Remove5() { Remove(4); }
#else
    public void _Remove5() { Remove(4); }
#endif
#if VVBC_PROFILING
    public void _Remove6() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Remove6(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Remove6() { Remove(5); }
#else
    public void _Remove6() { Remove(5); }
#endif

#if VVBC_PROFILING
    public void _Type0() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Type0(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Type0() { Press(0); }
#else
    public void _Type0() { Press(0); }
#endif
#if VVBC_PROFILING
    public void _Type1() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Type1(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Type1() { Press(1); }
#else
    public void _Type1() { Press(1); }
#endif
#if VVBC_PROFILING
    public void _Type2() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Type2(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Type2() { Press(2); }
#else
    public void _Type2() { Press(2); }
#endif
#if VVBC_PROFILING
    public void _Type3() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Type3(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Type3() { Press(3); }
#else
    public void _Type3() { Press(3); }
#endif
#if VVBC_PROFILING
    public void _Type4() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Type4(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Type4() { Press(4); }
#else
    public void _Type4() { Press(4); }
#endif
#if VVBC_PROFILING
    public void _Type5() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Type5(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Type5() { Press(5); }
#else
    public void _Type5() { Press(5); }
#endif
#if VVBC_PROFILING
    public void _Type6() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Type6(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Type6() { Press(6); }
#else
    public void _Type6() { Press(6); }
#endif
#if VVBC_PROFILING
    public void _Type7() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Type7(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Type7() { Press(7); }
#else
    public void _Type7() { Press(7); }
#endif
#if VVBC_PROFILING
    public void _Type8() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Type8(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Type8() { Press(8); }
#else
    public void _Type8() { Press(8); }
#endif
#if VVBC_PROFILING
    public void _Type9() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Type9(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Type9() { Press(9); }
#else
    public void _Type9() { Press(9); }
#endif

    public int ChosenSlot() { return _slot; }

    private void Choose(int slot)
    {
        _slot = slot;
        _result = PerkRules.Ok;
        Refresh();
    }

    private void Remove(int slot)
    {
        if (_perks == null) return;
        _slot = slot;
        _result = _perks.TryRemovePitchType(_perks.GetRepertoireType(slot));
        Refresh();
    }

    private void Press(int type)
    {
        if (_perks == null) return;
        _result = _perks.TrySetPitchSlot(_slot, type);
        // The slots are filled from the top: the choice follows the type into its slot.
        if (_result == PerkRules.Ok) _slot = _perks.IndexOfPitchType(type);
        // A type that is already in a slot: that slot is chosen.
        else if (_result == PerkRules.PitchTypeDuplicate) { _slot = _perks.IndexOfPitchType(type); _result = PerkRules.Ok; }
        Refresh();
    }

    // ---- Display ----

    public void Refresh()
    {
        if (!_shown) return;
        bool found = _perks != null;
        bool restored = found && _perks.IsRepertoireRestored();
        bool editable = found && _perks.CanEdit() && restored;
        int slots = found ? _perks.GetPitchSlotCount() : PitchRepertoire.StandardSlots;
        int count = found ? _perks.GetRepertoireCount() : 0;
        if (countText != null) countText.text = (count < slots ? count : slots) + " / " + slots;
        if (statusText != null) statusText.text = StatusText(_result, restored);
        for (int i = 0; i < slotNames.Length && i < PitchRepertoire.MaxSlots; i++)
        {
            int type = found ? _perks.GetRepertoireType(i) : -1;
            bool locked = i >= slots;
            slotFills[i].color = i == _slot ? chosenColor : cardColor;
            slotFrames[i].color = i == _slot ? accentColor : lineColor;
            slotNumbers[i].color = locked ? lockedColor : numberColor;
            slotNames[i].text = type >= 0 ? texts[TextPitch + type] : texts[TextEmpty];
            slotNames[i].color = type < 0 ? emptyColor : locked ? lockedColor : textColor;
            slotButtons[i].interactable = editable && i > 0;
            slotLocks[i].SetActive(locked);
            if (removeButtons[i] != null) removeButtons[i].SetActive(editable && type >= 0);
        }
        int chosen = found ? _perks.GetRepertoireType(_slot) : -1;
        for (int type = 0; type < typeFills.Length && type < PitchRepertoire.TypeCount; type++)
        {
            int index = found ? _perks.IndexOfPitchType(type) : -1;
            typeFills[type].color = type == chosen ? chosenColor : buttonColor;
            typeFrames[type].color = type == chosen ? accentColor : buttonColor;
            typeBadges[type].color = index < 0 ? Color.clear : index < slots ? accentColor : lockedColor;
            typeBadgeHoles[type].color = index < slots ? Color.clear : type == chosen ? chosenColor : buttonColor;
            typeNumbers[type].text = index < 0 ? "" : (index + 1).ToString();
            typeNumbers[type].color = index < slots ? onAccentColor : textColor;
            typeButtons[type].interactable = editable;
        }
    }

    // Why the last press did nothing, else what the page waits for. The 4-Seam's fixed place and a
    // press without a change need no words.
    public string StatusText(int result, bool restored)
    {
        if (result != PerkRules.Ok && result != PerkRules.NothingChanged && result != PerkRules.PitchTypeFixed) return texts[TextRefused];
        return restored ? "" : texts[TextLoading];
    }
}
