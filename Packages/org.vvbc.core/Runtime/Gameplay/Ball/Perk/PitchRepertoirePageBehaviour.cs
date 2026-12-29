using TMPro;
using Tsukimi;
using UnityEngine;
using UnityEngine.UI;
using VRC.Udon;

// The Pitch types page of the VVBC Main Menu (docs/development/player-perks.md, "Pitch page";
// docs/development/menu.md): the ten types as rows that are switched on and off. A type that is on
// shows the number of its slot; the 4-Seam is fixed in slot 1. The Pitch Repertoire perk sets how
// many slots can be used: a type kept past them shows its number dimmed and can only be taken out.
//
// It only shows and requests: every rule comes from the local player's PlayerPerkBehaviour
// (TryAddPitchType / TryRemovePitchType, one commit and one sync each). Nothing is synced here,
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
    [Header("Types (by PitchType id: 4-Seam .. Knuckle)")]
    public Toggle[] typeToggles = new Toggle[0];
    [Tooltip("The round behind each type's slot number.")]
    public Image[] typeBadges = new Image[0];
    public TextMeshProUGUI[] typeNumbers = new TextMeshProUGUI[0];

    [Header("Page")]
    [Tooltip("The types in use and the slots: \"2 / 2\".")]
    public TextMeshProUGUI countText;
    public TextMeshProUGUI statusText;

    [Header("Look")]
    public Color usedColor = new Color(0.17f, 0.67f, 0.76f, 1f);
    [Tooltip("A type kept past the usable slots.")]
    public Color lockedColor = new Color(0.50f, 0.55f, 0.58f, 1f);

    private PlayerPerkBehaviour _perks;
    private bool _shown;
    private bool _applying;
    // The last press's result (PerkRules), Ok when there is nothing to say.
    private int _result = PerkRules.Ok;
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
        _result = add ? _perks.TryAddPitchType(type) : _perks.TryRemovePitchType(type);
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
        int usable = count < slots ? count : slots;
        if (countText != null) countText.text = usable + " / " + slots;
        if (statusText != null) statusText.text = StatusText(_result, restored, slots, count - usable);
        _applying = true;
        int types = typeToggles.Length < PitchRepertoire.TypeCount ? typeToggles.Length : PitchRepertoire.TypeCount;
        for (int type = 0; type < types; type++)
        {
            int index = found ? _perks.IndexOfPitchType(type) : -1;
            if (type < typeBadges.Length && typeBadges[type] != null)
                typeBadges[type].color = index < 0 ? Color.clear : index < slots ? usedColor : lockedColor;
            if (type < typeNumbers.Length && typeNumbers[type] != null) typeNumbers[type].text = index < 0 ? "" : (index + 1).ToString();
            Toggle toggle = typeToggles[type];
            if (toggle == null) continue;
            if (toggle.isOn != index >= 0) toggle.isOn = index >= 0;
            // A full repertoire does not dim the rows: the press says why.
            toggle.interactable = editable && type != PitchRepertoire.FourSeam;
        }
        _applying = false;
    }

    // The last refused press, else what the page waits for, else the types kept past the slots.
    public string StatusText(int result, bool restored, int slots, int locked)
    {
        if (result == PerkRules.PitchSlotsFull) return string.Format(texts[TextFull], slots);
        if (result != PerkRules.Ok && result != PerkRules.NothingChanged) return texts[TextRefused];
        if (!restored) return texts[TextLoading];
        return locked > 0 ? string.Format(texts[TextLocked], locked) : "";
    }
}
