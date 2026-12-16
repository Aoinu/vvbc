using TMPro;
using Tsukimi;
using UnityEngine;
using UnityEngine.UI;
using VRC.Udon;

// The Repertoire page of the VVBC Main Menu's Pitch category (docs/development/player-perks.md,
// "Pitch page"; docs/development/menu.md): the local player's pitch type slots on the left (one
// row per slot of the Pitch Repertoire stage, the 4-Seam fixed in slot 1, REMOVE on the others)
// and the ten types as toggles on the right (on: in the repertoire).
//
// It only shows and requests: every rule and rejection reason comes from the local player's
// PlayerPerkBehaviour (TryAddPitchType / TryRemovePitchType, one commit and one sync each).
// Nothing is synced here, and the page draws only while it is shown (on _OnPageShown, a press
// and _OnPerksChanged).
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

    // One row per slot (the builder wires a REMOVE on every row but the first).
    public const int RowCount = PitchRepertoire.MaxSlots;

    [Header("Slots (by slot: 1..6, all shown; issue #53)")]
    [Tooltip("Each slot's row (shown once the local PlayerObject is found).")]
    public GameObject[] slotRows = new GameObject[0];
    [Tooltip("Each slot's SLOT n label (greyed while the slot is locked).")]
    public TextMeshProUGUI[] slotNumberTexts = new TextMeshProUGUI[0];
    [Tooltip("Each slot's type name (\"Empty\", or \"Locked\" for an empty locked slot).")]
    public TextMeshProUGUI[] slotTypeTexts = new TextMeshProUGUI[0];
    [Tooltip("Each slot's lock icon (black.kit.launchpadicons Lock), drawn while the slot is locked.")]
    public Image[] slotLockIcons = new Image[0];
    [Tooltip("Each slot's REMOVE button (none on slot 1: the 4-Seam is fixed).")]
    public Button[] slotRemoveButtons = new Button[0];

    [Header("Types (by PitchType id: 4-Seam .. Knuckle)")]
    public Toggle[] typeToggles = new Toggle[0];
    [Tooltip("Each type toggle's lock icon, drawn while the type is held in a locked slot.")]
    public Image[] typeLockIcons = new Image[0];

    [Header("Page")]
    public TextMeshProUGUI headerText;
    public TextMeshProUGUI statusText;

    [Header("Look")]
    public Color textColor = new Color(0.93f, 0.95f, 0.96f, 1f);
    public Color mutedColor = new Color(0.62f, 0.68f, 0.72f, 1f);
    [Tooltip("A locked slot's texts and lock icons.")]
    public Color lockedColor = new Color(0.45f, 0.48f, 0.50f, 1f);

    private PlayerPerkBehaviour _perks;
    private bool _shown;
    private bool _applying;
    private string _status = "";
    private int _searches;
    // What ApplyRows shows (computed by Refresh first).
    private int _rowsShown;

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

    public void _OnPageShown()
    {
        _shown = true;
        Refresh();
    }

    public void _OnPageHidden()
    {
        _shown = false;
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

    // Sent with the perks' applied values; nothing of them is shown here.
    public void _OnPerkStatsChanged() { }

    // ---- Presses ----

    // Every type toggle sends its change here; the one that differs from the repertoire is the
    // press: on adds it to the first empty slot, off removes it.
#if VVBC_PROFILING
    public void _OnTypeToggle()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnTypeToggle();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnTypeToggle()
#else
    public void _OnTypeToggle()
#endif
    {
        if (_applying) return;
        if (_perks == null) { Refresh(); return; }
        int count = typeToggles.Length < PitchRepertoire.TypeCount ? typeToggles.Length : PitchRepertoire.TypeCount;
        for (int type = 0; type < count; type++)
        {
            Toggle toggle = typeToggles[type];
            if (toggle == null || toggle.isOn == _perks.HasPitchType(type)) continue;
            RequestType(type, toggle.isOn);
            return;
        }
        Refresh();
    }

    // Adds (on) or removes a type through the perks, and shows the result.
    public void RequestType(int type, bool add)
    {
        if (_perks == null) return;
        int result = add ? _perks.TryAddPitchType(type) : _perks.TryRemovePitchType(type);
        _status = StatusText(add, result, type);
        Refresh();
    }

    public void _RemoveSlot2() { RemoveSlot(1); }
    public void _RemoveSlot3() { RemoveSlot(2); }
    public void _RemoveSlot4() { RemoveSlot(3); }
    public void _RemoveSlot5() { RemoveSlot(4); }
    public void _RemoveSlot6() { RemoveSlot(5); }

    // The REMOVE of a slot row (index from 0; slot 1 has none).
    public void RemoveSlot(int index)
    {
        if (_perks == null) return;
        int type = _perks.GetRepertoireType(index);
        if (type < 0) { Refresh(); return; }
        RequestType(type, false);
    }

    // ---- Display ----

    // Every slot is drawn (issue #53): the usable ones as before, the ones past the slot count
    // locked (grey, a lock icon) with the type they keep. Locked types can be removed, not added.
    public void Refresh()
    {
        if (!_shown) return;
        bool found = _perks != null;
        bool restored = found && _perks.IsRepertoireRestored();
        bool editable = found && _perks.CanEdit() && restored;
        int slots = found ? _perks.GetPitchSlotCount() : PitchRepertoire.StandardSlots;
        int count = found ? _perks.GetRepertoireCount() : 0;
        int usable = count < slots ? count : slots;
        if (headerText != null) headerText.text = found ? HeaderText(usable, slots, count - usable, StageName(_perks)) : "Waiting for your PlayerObject";
        string note = found && _perks.CanEdit() && !restored ? LoadingText : "";
        if (statusText != null) statusText.text = _status == "" ? note : note == "" ? _status : _status + "\n" + note;
        for (int i = 0; i < RowCount; i++)
        {
            bool locked = i >= slots;
            if (i < slotTypeTexts.Length && slotTypeTexts[i] != null)
            {
                slotTypeTexts[i].text = found ? SlotText(i, _perks.GetRepertoireType(i), locked) : "";
                slotTypeTexts[i].color = locked ? lockedColor : textColor;
            }
            if (i < slotNumberTexts.Length && slotNumberTexts[i] != null) slotNumberTexts[i].color = locked ? lockedColor : mutedColor;
            if (i < slotLockIcons.Length && slotLockIcons[i] != null) slotLockIcons[i].color = locked ? lockedColor : Color.clear;
            if (i < slotRemoveButtons.Length && slotRemoveButtons[i] != null) slotRemoveButtons[i].interactable = editable && i > 0 && i < count;
        }
        _applying = true;
        int types = typeToggles.Length < PitchRepertoire.TypeCount ? typeToggles.Length : PitchRepertoire.TypeCount;
        for (int type = 0; type < types; type++)
        {
            Toggle toggle = typeToggles[type];
            if (toggle == null) continue;
            int index = found ? _perks.IndexOfPitchType(type) : -1;
            bool held = index >= 0;
            if (toggle.isOn != held) toggle.isOn = held;
            toggle.interactable = editable && type != PitchRepertoire.FourSeam && (held || count < slots);
            if (type < typeLockIcons.Length && typeLockIcons[type] != null) typeLockIcons[type].color = held && index >= slots ? lockedColor : Color.clear;
        }
        _applying = false;
        _rowsShown = found ? RowCount : 0;
        ApplyRows();
    }

    public const string LoadingText = "Loading saved data...";

    // Shows the slot rows (a public event: only the loop counter is live around SetActive).
    public void ApplyRows()
    {
        for (int i = 0; i < slotRows.Length; i++)
        {
            GameObject row = slotRows[i];
            if (row != null && row.activeSelf != i < _rowsShown) row.SetActive(i < _rowsShown);
        }
    }

    // ---- Pure helpers (tested) ----

    // "Slots 3 / 4 (+2 locked) (Pitch Repertoire: II)": the usable types held, the usable slots,
    // and the types kept in locked slots.
    public static string HeaderText(int usable, int slots, int locked, string stage)
    {
        return "Slots " + usable + " / " + slots + (locked > 0 ? " (+" + locked + " locked)" : "") + " (Pitch Repertoire: " + stage + ")";
    }

    // The Pitch Repertoire stage in force: Debuff, I, II, III, or Standard without one (also while
    // the build is invalid).
    public static string StageName(PlayerPerkBehaviour perks)
    {
        if (perks.IsEffective(PerkCatalog.PitchRepertoireDebuff)) return "Debuff";
        if (perks.IsEffective(PerkCatalog.PitchRepertoireI)) return "I";
        if (perks.IsEffective(PerkCatalog.PitchRepertoireII)) return "II";
        if (perks.IsEffective(PerkCatalog.PitchRepertoireIII)) return "III";
        return "Standard";
    }

    // "4-Seam (fixed)" in slot 1, the type name, or "Empty" ("Locked" for an empty locked slot).
    public static string SlotText(int index, int type, bool locked)
    {
        if (type < 0) return locked ? "Locked" : "Empty";
        string name = PitchRepertoire.TypeName(type);
        return index == 0 ? name + " (fixed)" : name;
    }

    public static string StatusText(bool add, int result, int type)
    {
        if (result != PerkRules.Ok) return PerkRules.ResultText(result, type, 0);
        return PitchRepertoire.TypeName(type) + (add ? " added." : " removed.");
    }
}
