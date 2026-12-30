using TMPro;
using Tsukimi;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.Udon;

// Local UI of the roster (the Roster page of the VVBC Main Menu): both teams side by side, Away
// (bats first) on the left and Home on the right, under two tabs: POSITIONS (each team's field
// with ten position buttons and their TP buttons) and BATTING ORDER (each team's 1-9 order with
// up/down buttons on each row). It also moves the local player to their team's dugout after a
// respawn.
//
// Nothing here is synced. Presses become RosterManagerBehaviour submissions; the display is
// rebuilt only from the manager's tables when it reports a change. The manager keeps the local
// player's one outstanding request, so a pressed button shows Pending (and every button of both
// teams waits) until the Owner's decision shows in the roster, a rejection arrives or the
// request times out. Changes by other players do not end it.
//
// Batting order: a player gets a row automatically with their role. Tapping an empty row of their
// own team moves their own row there; their own row cannot be released on its own.
//
// Buttons and points are indexed by team then role (RosterRules.RoleSlot) or team then row
// (RosterRules.OrderSlot). The menu tells the panel when the page is hidden (no drawing) or shown
// (POSITIONS, drawn once); the tab shown is local. The respawn does not depend on that, and the
// panel's object stays active.
//
// With `fixedTeam` set it is a dugout's wall panel (docs/development/dugout-roster-panel.md): that
// team's positions and order together, without tabs, its buttons indexed by role or row alone. The
// Dugout Voice shows it while the local player is in that dugout. It stays shown for long, so it
// also follows the umpire, and draws once in the frame after any number of changes.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class RosterPanelBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "RosterPanelBehaviour", "none" };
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
    public const int StateSyncing = 0;
    public const int StateEmpty = 1;
    public const int StateMine = 2;
    public const int StateOther = 3;
    public const int StateOtherOperable = 4;
    public const int StatePending = 5;

    public const int TabPositions = 0;
    public const int TabOrder = 1;
    public const int TabCount = 2;

    public RosterManagerBehaviour manager;

    [Header("Wall panel")]
    [Tooltip("The only team this panel shows (0 Away, 1 Home), positions and order together: a dugout's wall panel. -1: both teams under tabs (the menu page).")]
    public int fixedTeam = -1;
    [Tooltip("Wall panel: its canvas, drawn only while the panel is shown.")]
    public Canvas panelCanvas;
    [Tooltip("Wall panel: the canvas's UI collider, enabled only while the panel is shown.")]
    public Collider panelCollider;
    [Tooltip("Wall panel: the match operator authority, whose changes redraw it. The menu page draws again each time it is shown, so it leaves this empty.")]
    public ProductionMatchOperatorAuthorityBehaviour authority;

    [Header("Teleport")]
    [Tooltip("Both teams' position points (team * 10 + role; P, C, 1B, 2B, 3B, SS, LF, CF, RF, DH): where a TP button sends the local player.")]
    public Transform[] teamTeleportPoints = new Transform[0];
    [Tooltip("Both teams' dugout spawns (by team). Registered players are moved to their own team's after a respawn. Leave empty to keep the VRChat spawn.")]
    public Transform[] teamRespawnPoints = new Transform[0];
    [Tooltip("Sent _Close after a teleport (the VVBC Main Menu). Optional.")]
    public UdonBehaviour closeAfterTeleport;
    [Tooltip("Sent _LocalTeleported after a teleport or a team respawn (the scene's Dugout Voice). Optional.")]
    public UdonBehaviour teleportListener;

    [Header("Tabs (menu page)")]
    [Tooltip("POSITIONS and BATTING ORDER tabs (by tab), toggles in one ToggleGroup sending _OnTabToggle. Optional.")]
    public Toggle[] tabToggles = new Toggle[0];
    [Tooltip("Each tab's content (by tab): only the tab shown is active.")]
    public GameObject[] tabRoots = new GameObject[0];

    [Header("Team headings (by team; a wall panel has one)")]
    public TextMeshProUGUI[] teamHeaderTexts = new TextMeshProUGUI[0];
    public Image[] teamHeaderImages = new Image[0];
    public string awayName = "AWAY";
    public string homeName = "HOME";
    public Color awayColor = new Color(0.86f, 0.33f, 0.27f, 1f);
    public Color homeColor = new Color(0.2f, 0.45f, 0.85f, 1f);

    [Header("Positions (team * 10 + role; a wall panel: role)")]
    public Button[] roleButtons = new Button[0];
    public Image[] roleButtonImages = new Image[0];
    public TextMeshProUGUI[] roleNameTexts = new TextMeshProUGUI[0];

    [Header("Batting order (team * 9 + row; a wall panel: row)")]
    public Button[] orderButtons = new Button[0];
    public Image[] orderButtonImages = new Image[0];
    public TextMeshProUGUI[] orderNameTexts = new TextMeshProUGUI[0];
    public TextMeshProUGUI[] orderRoleTexts = new TextMeshProUGUI[0];
    public Button[] orderUpButtons = new Button[0];
    public Button[] orderDownButtons = new Button[0];

    [Header("PLAY lock")]
    [Tooltip("Says that nothing can be changed during PLAY; shown while the roster is locked.")]
    public GameObject lockedBar;
    [Tooltip("The lock in place of an empty position's or row's button (same slots as the buttons).")]
    public Image[] roleLockIcons = new Image[0];
    public Image[] orderLockIcons = new Image[0];

    [Header("Footer")]
    public TextMeshProUGUI statusText;

    [Header("Look")]
    [Tooltip("Longest name shown before it is cut with an ellipsis; TMP auto-size shrinks it further.")]
    public int nameLimit = 18;
    public Color emptyColor = new Color(0.97f, 0.97f, 0.93f, 1f);
    public Color mineColor = new Color(1f, 0.82f, 0.25f, 1f);
    public Color otherColor = new Color(0.78f, 0.82f, 0.8f, 1f);
    public Color operableColor = new Color(1f, 0.6f, 0.45f, 1f);
    public Color pendingColor = new Color(0.65f, 0.85f, 1f, 1f);
    [Tooltip("While PLAY locks the roster: the names without a button's look, the player's own, and the locks.")]
    public Color lockedColor = new Color(0.086f, 0.102f, 0.129f, 0.72f);
    public Color lockedMineColor = new Color(0.62f, 0.47f, 0.10f, 0.80f);
    public Color lockIconColor = new Color(0.498f, 0.549f, 0.580f, 1f);
    public Color syncingColor = new Color(0.6f, 0.6f, 0.6f, 1f);
    public Color rowColor = new Color(0.97f, 0.97f, 0.93f, 1f);
    public Color rowAltColor = new Color(0.9f, 0.92f, 0.88f, 1f);

    private bool _registered;
    private bool _visible = true;
    private int _tab = TabPositions;
    private bool _applyingTab;
    // Wall panel: shown before Start ran, and a drawing already due in the next frame.
    private bool _shownEarly;
    // PLAY locks the roster: nothing on the panel is a button.
    private bool _locked;
    private bool _drawDue;

    public bool IsVisible() { return _visible; }
    public int GetTab() { return _tab; }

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
        RegisterWithManager();
        if (fixedTeam >= 0)
        {
            if (authority != null) authority.AddChangeListener((UdonBehaviour)(Component)this);
            _visible = _shownEarly;
            ApplyPanel();
        }
        ApplyHeaders();
        ApplyTab();
        Refresh();
    }

#if VVBC_PROFILING
    void OnEnable()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_OnEnable();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_OnEnable()
#else
    void OnEnable()
#endif
    {
        if (_registered) Refresh();
    }

    private void RegisterWithManager()
    {
        if (_registered || manager == null) return;
        _registered = true;
        manager.AddChangeListener((UdonBehaviour)(Component)this);
    }

    // ---- Menu page (UnifiedMenuNavigationBehaviour), or wall panel (DugoutVoiceBehaviour) ----

    // Every time the page is shown (the menu opened or summoned on it) it starts on POSITIONS.
    public void _OnPageShown()
    {
        _visible = true;
        _shownEarly = true;
        if (fixedTeam >= 0)
        {
            Refresh();
            ApplyPanel();
        }
        else ShowTab(TabPositions);
    }

    public void _OnPageHidden()
    {
        _visible = false;
        _shownEarly = false;
        if (fixedTeam >= 0) ApplyPanel();
    }

    public void _OnTextsChanged()
    {
        ApplyHeaders();
        Refresh();
    }

    // The wall panel's canvas and UI collider. Public so that it stays a small method of its own.
    public void ApplyPanel()
    {
        if (panelCanvas != null) panelCanvas.enabled = _visible;
        if (panelCollider != null) panelCollider.enabled = _visible;
    }

    // The tab shown (POSITIONS / BATTING ORDER). Local display only.
    public void ShowTab(int tab)
    {
        if (tab < 0 || tab >= TabCount) return;
        _tab = tab;
        ApplyTab();
        Refresh();
    }

#if VVBC_PROFILING
    public void _OnTabToggle()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnTabToggle();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnTabToggle()
#else
    public void _OnTabToggle()
#endif
    {
        if (_applyingTab) return;
        for (int t = 0; t < tabToggles.Length && t < TabCount; t++)
            if (tabToggles[t] != null && tabToggles[t].isOn && t != _tab) { ShowTab(t); return; }
        ApplyTab();
    }

    // The toggles and contents of the tab shown. Public so that it stays a small method of its own:
    // setting isOn and SetActive can run other code on the spot.
    public void ApplyTab()
    {
        _applyingTab = true;
        for (int t = 0; t < tabToggles.Length && t < TabCount; t++)
            if (tabToggles[t] != null && tabToggles[t].isOn != (t == _tab)) tabToggles[t].isOn = t == _tab;
        for (int t = 0; t < tabRoots.Length && t < TabCount; t++)
            if (tabRoots[t] != null && tabRoots[t].activeSelf != (t == _tab)) tabRoots[t].SetActive(t == _tab);
        _applyingTab = false;
    }

    // ---- Manager notification ----

#if VVBC_PROFILING
    public void _OnRosterChanged()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnRosterChanged();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnRosterChanged()
#else
    public void _OnRosterChanged()
#endif
    {
        if (fixedTeam >= 0) ScheduleDraw();
        else Refresh();
    }

    // Wall panel only: the umpire changed, and with them who may press other players' buttons.
#if VVBC_PROFILING
    public void _OnAuthorityChanged()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnAuthorityChanged();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnAuthorityChanged()
#else
    public void _OnAuthorityChanged()
#endif
    {
        ScheduleDraw();
    }

    // Any number of changes in a frame are one drawing in the next one.
    private void ScheduleDraw()
    {
        if (!_visible || _drawDue) return;
        _drawDue = true;
        SendCustomEventDelayedFrames(nameof(_DrawChanges), 1);
    }

#if VVBC_PROFILING
    public void _DrawChanges()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_DrawChanges();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_DrawChanges()
#else
    public void _DrawChanges()
#endif
    {
        _drawDue = false;
        Refresh();
    }

    // ---- Buttons (slot = team * 10 + role, or team * 9 + row; a wall panel's: role or row) ----

#if VVBC_PROFILING
    public void _Role0() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Role0(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Role0() { PressRole(0); } public void _Role1() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Role1(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Role1() { PressRole(1); } public void _Role2() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Role2(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Role2() { PressRole(2); }
#else
    public void _Role0() { PressRole(0); } public void _Role1() { PressRole(1); } public void _Role2() { PressRole(2); }
#endif
#if VVBC_PROFILING
    public void _Role3() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Role3(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Role3() { PressRole(3); } public void _Role4() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Role4(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Role4() { PressRole(4); } public void _Role5() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Role5(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Role5() { PressRole(5); }
#else
    public void _Role3() { PressRole(3); } public void _Role4() { PressRole(4); } public void _Role5() { PressRole(5); }
#endif
#if VVBC_PROFILING
    public void _Role6() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Role6(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Role6() { PressRole(6); } public void _Role7() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Role7(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Role7() { PressRole(7); } public void _Role8() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Role8(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Role8() { PressRole(8); }
#else
    public void _Role6() { PressRole(6); } public void _Role7() { PressRole(7); } public void _Role8() { PressRole(8); }
#endif
#if VVBC_PROFILING
    public void _Role9() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Role9(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Role9() { PressRole(9); } public void _Role10() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Role10(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Role10() { PressRole(10); } public void _Role11() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Role11(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Role11() { PressRole(11); }
#else
    public void _Role9() { PressRole(9); } public void _Role10() { PressRole(10); } public void _Role11() { PressRole(11); }
#endif
#if VVBC_PROFILING
    public void _Role12() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Role12(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Role12() { PressRole(12); } public void _Role13() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Role13(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Role13() { PressRole(13); } public void _Role14() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Role14(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Role14() { PressRole(14); }
#else
    public void _Role12() { PressRole(12); } public void _Role13() { PressRole(13); } public void _Role14() { PressRole(14); }
#endif
#if VVBC_PROFILING
    public void _Role15() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Role15(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Role15() { PressRole(15); } public void _Role16() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Role16(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Role16() { PressRole(16); } public void _Role17() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Role17(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Role17() { PressRole(17); }
#else
    public void _Role15() { PressRole(15); } public void _Role16() { PressRole(16); } public void _Role17() { PressRole(17); }
#endif
#if VVBC_PROFILING
    public void _Role18() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Role18(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Role18() { PressRole(18); } public void _Role19() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Role19(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Role19() { PressRole(19); }
#else
    public void _Role18() { PressRole(18); } public void _Role19() { PressRole(19); }
#endif

#if VVBC_PROFILING
    public void _Tp0() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Tp0(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Tp0() { Teleport(0); } public void _Tp1() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Tp1(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Tp1() { Teleport(1); } public void _Tp2() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Tp2(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Tp2() { Teleport(2); }
#else
    public void _Tp0() { Teleport(0); } public void _Tp1() { Teleport(1); } public void _Tp2() { Teleport(2); }
#endif
#if VVBC_PROFILING
    public void _Tp3() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Tp3(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Tp3() { Teleport(3); } public void _Tp4() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Tp4(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Tp4() { Teleport(4); } public void _Tp5() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Tp5(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Tp5() { Teleport(5); }
#else
    public void _Tp3() { Teleport(3); } public void _Tp4() { Teleport(4); } public void _Tp5() { Teleport(5); }
#endif
#if VVBC_PROFILING
    public void _Tp6() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Tp6(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Tp6() { Teleport(6); } public void _Tp7() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Tp7(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Tp7() { Teleport(7); } public void _Tp8() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Tp8(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Tp8() { Teleport(8); }
#else
    public void _Tp6() { Teleport(6); } public void _Tp7() { Teleport(7); } public void _Tp8() { Teleport(8); }
#endif
#if VVBC_PROFILING
    public void _Tp9() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Tp9(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Tp9() { Teleport(9); } public void _Tp10() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Tp10(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Tp10() { Teleport(10); } public void _Tp11() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Tp11(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Tp11() { Teleport(11); }
#else
    public void _Tp9() { Teleport(9); } public void _Tp10() { Teleport(10); } public void _Tp11() { Teleport(11); }
#endif
#if VVBC_PROFILING
    public void _Tp12() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Tp12(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Tp12() { Teleport(12); } public void _Tp13() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Tp13(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Tp13() { Teleport(13); } public void _Tp14() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Tp14(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Tp14() { Teleport(14); }
#else
    public void _Tp12() { Teleport(12); } public void _Tp13() { Teleport(13); } public void _Tp14() { Teleport(14); }
#endif
#if VVBC_PROFILING
    public void _Tp15() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Tp15(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Tp15() { Teleport(15); } public void _Tp16() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Tp16(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Tp16() { Teleport(16); } public void _Tp17() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Tp17(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Tp17() { Teleport(17); }
#else
    public void _Tp15() { Teleport(15); } public void _Tp16() { Teleport(16); } public void _Tp17() { Teleport(17); }
#endif
#if VVBC_PROFILING
    public void _Tp18() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Tp18(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Tp18() { Teleport(18); } public void _Tp19() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Tp19(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Tp19() { Teleport(19); }
#else
    public void _Tp18() { Teleport(18); } public void _Tp19() { Teleport(19); }
#endif

#if VVBC_PROFILING
    public void _Order0() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Order0(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Order0() { PressOrder(0); } public void _Order1() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Order1(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Order1() { PressOrder(1); } public void _Order2() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Order2(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Order2() { PressOrder(2); }
#else
    public void _Order0() { PressOrder(0); } public void _Order1() { PressOrder(1); } public void _Order2() { PressOrder(2); }
#endif
#if VVBC_PROFILING
    public void _Order3() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Order3(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Order3() { PressOrder(3); } public void _Order4() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Order4(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Order4() { PressOrder(4); } public void _Order5() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Order5(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Order5() { PressOrder(5); }
#else
    public void _Order3() { PressOrder(3); } public void _Order4() { PressOrder(4); } public void _Order5() { PressOrder(5); }
#endif
#if VVBC_PROFILING
    public void _Order6() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Order6(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Order6() { PressOrder(6); } public void _Order7() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Order7(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Order7() { PressOrder(7); } public void _Order8() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Order8(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Order8() { PressOrder(8); }
#else
    public void _Order6() { PressOrder(6); } public void _Order7() { PressOrder(7); } public void _Order8() { PressOrder(8); }
#endif
#if VVBC_PROFILING
    public void _Order9() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Order9(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Order9() { PressOrder(9); } public void _Order10() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Order10(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Order10() { PressOrder(10); } public void _Order11() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Order11(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Order11() { PressOrder(11); }
#else
    public void _Order9() { PressOrder(9); } public void _Order10() { PressOrder(10); } public void _Order11() { PressOrder(11); }
#endif
#if VVBC_PROFILING
    public void _Order12() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Order12(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Order12() { PressOrder(12); } public void _Order13() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Order13(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Order13() { PressOrder(13); } public void _Order14() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Order14(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Order14() { PressOrder(14); }
#else
    public void _Order12() { PressOrder(12); } public void _Order13() { PressOrder(13); } public void _Order14() { PressOrder(14); }
#endif
#if VVBC_PROFILING
    public void _Order15() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Order15(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Order15() { PressOrder(15); } public void _Order16() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Order16(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Order16() { PressOrder(16); } public void _Order17() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Order17(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Order17() { PressOrder(17); }
#else
    public void _Order15() { PressOrder(15); } public void _Order16() { PressOrder(16); } public void _Order17() { PressOrder(17); }
#endif

#if VVBC_PROFILING
    public void _Up0() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Up0(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Up0() { PressMove(0, -1); } public void _Up1() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Up1(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Up1() { PressMove(1, -1); } public void _Up2() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Up2(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Up2() { PressMove(2, -1); }
#else
    public void _Up0() { PressMove(0, -1); } public void _Up1() { PressMove(1, -1); } public void _Up2() { PressMove(2, -1); }
#endif
#if VVBC_PROFILING
    public void _Up3() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Up3(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Up3() { PressMove(3, -1); } public void _Up4() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Up4(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Up4() { PressMove(4, -1); } public void _Up5() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Up5(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Up5() { PressMove(5, -1); }
#else
    public void _Up3() { PressMove(3, -1); } public void _Up4() { PressMove(4, -1); } public void _Up5() { PressMove(5, -1); }
#endif
#if VVBC_PROFILING
    public void _Up6() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Up6(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Up6() { PressMove(6, -1); } public void _Up7() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Up7(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Up7() { PressMove(7, -1); } public void _Up8() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Up8(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Up8() { PressMove(8, -1); }
#else
    public void _Up6() { PressMove(6, -1); } public void _Up7() { PressMove(7, -1); } public void _Up8() { PressMove(8, -1); }
#endif
#if VVBC_PROFILING
    public void _Up9() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Up9(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Up9() { PressMove(9, -1); } public void _Up10() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Up10(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Up10() { PressMove(10, -1); } public void _Up11() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Up11(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Up11() { PressMove(11, -1); }
#else
    public void _Up9() { PressMove(9, -1); } public void _Up10() { PressMove(10, -1); } public void _Up11() { PressMove(11, -1); }
#endif
#if VVBC_PROFILING
    public void _Up12() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Up12(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Up12() { PressMove(12, -1); } public void _Up13() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Up13(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Up13() { PressMove(13, -1); } public void _Up14() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Up14(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Up14() { PressMove(14, -1); }
#else
    public void _Up12() { PressMove(12, -1); } public void _Up13() { PressMove(13, -1); } public void _Up14() { PressMove(14, -1); }
#endif
#if VVBC_PROFILING
    public void _Up15() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Up15(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Up15() { PressMove(15, -1); } public void _Up16() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Up16(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Up16() { PressMove(16, -1); } public void _Up17() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Up17(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Up17() { PressMove(17, -1); }
#else
    public void _Up15() { PressMove(15, -1); } public void _Up16() { PressMove(16, -1); } public void _Up17() { PressMove(17, -1); }
#endif

#if VVBC_PROFILING
    public void _Down0() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Down0(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Down0() { PressMove(0, 1); } public void _Down1() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Down1(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Down1() { PressMove(1, 1); } public void _Down2() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Down2(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Down2() { PressMove(2, 1); }
#else
    public void _Down0() { PressMove(0, 1); } public void _Down1() { PressMove(1, 1); } public void _Down2() { PressMove(2, 1); }
#endif
#if VVBC_PROFILING
    public void _Down3() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Down3(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Down3() { PressMove(3, 1); } public void _Down4() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Down4(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Down4() { PressMove(4, 1); } public void _Down5() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Down5(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Down5() { PressMove(5, 1); }
#else
    public void _Down3() { PressMove(3, 1); } public void _Down4() { PressMove(4, 1); } public void _Down5() { PressMove(5, 1); }
#endif
#if VVBC_PROFILING
    public void _Down6() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Down6(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Down6() { PressMove(6, 1); } public void _Down7() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Down7(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Down7() { PressMove(7, 1); } public void _Down8() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Down8(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Down8() { PressMove(8, 1); }
#else
    public void _Down6() { PressMove(6, 1); } public void _Down7() { PressMove(7, 1); } public void _Down8() { PressMove(8, 1); }
#endif
#if VVBC_PROFILING
    public void _Down9() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Down9(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Down9() { PressMove(9, 1); } public void _Down10() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Down10(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Down10() { PressMove(10, 1); } public void _Down11() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Down11(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Down11() { PressMove(11, 1); }
#else
    public void _Down9() { PressMove(9, 1); } public void _Down10() { PressMove(10, 1); } public void _Down11() { PressMove(11, 1); }
#endif
#if VVBC_PROFILING
    public void _Down12() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Down12(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Down12() { PressMove(12, 1); } public void _Down13() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Down13(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Down13() { PressMove(13, 1); } public void _Down14() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Down14(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Down14() { PressMove(14, 1); }
#else
    public void _Down12() { PressMove(12, 1); } public void _Down13() { PressMove(13, 1); } public void _Down14() { PressMove(14, 1); }
#endif
#if VVBC_PROFILING
    public void _Down15() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Down15(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Down15() { PressMove(15, 1); } public void _Down16() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Down16(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Down16() { PressMove(16, 1); } public void _Down17() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Down17(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Down17() { PressMove(17, 1); }
#else
    public void _Down15() { PressMove(15, 1); } public void _Down16() { PressMove(16, 1); } public void _Down17() { PressMove(17, 1); }
#endif

    // The manager refuses a submission while another request of this client is outstanding,
    // and reports the change (Pending) to every panel itself.
    private void PressRole(int slot)
    {
        if (manager == null || manager.HasPendingRequest() || manager.IsLiveLocked()) return;
        int team = TeamOfSlot(fixedTeam, slot, RosterRules.RoleCount);
        int role = slot % RosterRules.RoleCount;
        int state = RoleState(manager.GetPlayerAtRole(team, role), LocalId(), manager.IsLocalOperator(), manager.IsRosterReady(), false);
        if (state != StateEmpty && state != StateMine && state != StateOtherOperable) return;
        manager.SubmitRole(team, role);
    }

    private void PressOrder(int slot)
    {
        if (manager == null || manager.HasPendingRequest() || manager.IsLiveLocked()) return;
        int team = TeamOfSlot(fixedTeam, slot, RosterRules.OrderCount);
        int row = slot % RosterRules.OrderCount;
        int localKey = manager.GetBattingKeyOf(team, LocalId());
        if (!OrderPressAllowed(manager.GetBattingKeyAtOrder(team, row + RosterRules.FirstOrder), localKey, FindRow(team, localKey), manager.IsRosterReady())) return;
        manager.SubmitOrder(team, row + RosterRules.FirstOrder);
    }

    private void PressMove(int slot, int direction)
    {
        if (manager == null || manager.HasPendingRequest() || manager.IsLiveLocked()) return;
        int team = TeamOfSlot(fixedTeam, slot, RosterRules.OrderCount);
        int row = slot % RosterRules.OrderCount;
        if (!RosterRules.ValidRow(row + direction)) return;
        int order = row + RosterRules.FirstOrder;
        int rowKey = manager.GetBattingKeyAtOrder(team, order);
        int targetKey = manager.GetBattingKeyAtOrder(team, order + direction);
        if (!MoveAllowed(row, direction, rowKey, targetKey, manager.GetBattingKeyOf(team, LocalId()), manager.IsLocalOperator(), manager.IsRosterReady())) return;
        manager.SubmitOrderMove(team, order, direction);
    }

    private int FindRow(int team, int key)
    {
        if (key == RosterRules.NoPlayer) return -1;
        for (int row = 0; row < RosterRules.OrderCount; row++)
            if (manager.GetBattingKeyAtOrder(team, row + RosterRules.FirstOrder) == key) return row;
        return -1;
    }

    // Moves the local player to the position's point. Registration and team are unchanged.
    private void Teleport(int slot)
    {
        Transform point = TeleportPoint(TeamOfSlot(fixedTeam, slot, RosterRules.RoleCount), slot % RosterRules.RoleCount);
        VRCPlayerApi local = Networking.LocalPlayer;
        if (point == null || !Utilities.IsValid(local)) return;
        local.TeleportTo(point.position, point.rotation);
        if (teleportListener != null) teleportListener.SendCustomEvent("_LocalTeleported");
        if (closeAfterTeleport != null) closeAfterTeleport.SendCustomEvent("_Close");
    }

    // A team's point for a role, or null when the per-team array does not cover it.
    public Transform TeleportPoint(int pointTeam, int role)
    {
        int at = TeamPointIndex(pointTeam, role, teamTeleportPoints.Length);
        return at >= 0 ? teamTeleportPoints[at] : null;
    }

    // Index into a per-team array (team * RoleCount + role), or -1 when the array does not cover it.
    public static int TeamPointIndex(int pointTeam, int role, int length)
    {
        if (pointTeam < 0 || pointTeam >= RosterRules.TeamCount || role < 0 || role >= RosterRules.RoleCount) return -1;
        int at = RosterRules.RoleSlot(pointTeam, role);
        return at < length ? at : -1;
    }

    // Where a respawned player of `playerTeam` goes: their team's point from the per-team array,
    // else nowhere (the VRChat spawn).
    public Transform RespawnPointFor(int playerTeam)
    {
        if (playerTeam < 0 || playerTeam >= RosterRules.TeamCount) return null;
        return teamRespawnPoints.Length >= RosterRules.TeamCount ? teamRespawnPoints[playerTeam] : null;
    }

    // ---- Team respawn ----

#if VVBC_PROFILING
    public override void OnPlayerRespawn(VRCPlayerApi player)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_OnPlayerRespawn(player);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_OnPlayerRespawn(VRCPlayerApi player)
#else
    public override void OnPlayerRespawn(VRCPlayerApi player)
#endif
    {
        if (!Utilities.IsValid(player) || !player.isLocal || teamRespawnPoints.Length == 0) return;
        // One frame later, so VRChat's own respawn placement has finished.
        SendCustomEventDelayedFrames(nameof(_RespawnToTeam), 1);
    }

#if VVBC_PROFILING
    public void _RespawnToTeam()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_RespawnToTeam();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_RespawnToTeam()
#else
    public void _RespawnToTeam()
#endif
    {
        VRCPlayerApi local = Networking.LocalPlayer;
        if (manager == null || !Utilities.IsValid(local)) return;
        Transform point = RespawnPointFor(manager.GetTeamOfPlayer(local.playerId));
        if (point == null) return;
        local.TeleportTo(point.position, point.rotation);
        if (teleportListener != null) teleportListener.SendCustomEvent("_LocalTeleported");
    }

    // ---- Pure display rules (tested) ----

    // The team of a button: the wall panel's own (`only`), else the slot's half of the arrays.
    public static int TeamOfSlot(int only, int slot, int perTeam)
    {
        return only >= 0 ? only : slot / perTeam;
    }

    // The button of a team's role or row: a wall panel holds one team's only.
    public static int SlotOf(int only, int team, int index, int perTeam)
    {
        return only >= 0 ? index : team * perTeam + index;
    }

    public static int RoleState(int occupant, int localId, bool isOperator, bool ready, bool pending)
    {
        if (!ready) return StateSyncing;
        if (pending) return StatePending;
        if (occupant == RosterRules.NoPlayer) return StateEmpty;
        if (occupant == localId) return StateMine;
        return isOperator ? StateOtherOperable : StateOther;
    }

    // An empty row can be pressed by a player who bats on this team and has a row (every such
    // player has one): their row moves there. Their own row and other rows cannot be pressed.
    public static bool OrderPressAllowed(int rowKey, int localKey, int localRow, bool ready)
    {
        if (!ready || localKey == RosterRules.NoPlayer || localRow < 0) return false;
        return rowKey == RosterRules.NoPlayer;
    }

    // Swapping with the neighbour: the local player's own row, or any row for an operator.
    // Two empty rows have nothing to swap.
    public static bool MoveAllowed(int row, int direction, int rowKey, int targetKey, int localKey, bool isOperator, bool ready)
    {
        if (!ready || !RosterRules.ValidRow(row + direction) || rowKey == targetKey) return false;
        if (isOperator) return true;
        return localKey != RosterRules.NoPlayer && rowKey == localKey;
    }

    // A team's heading: its name and whether it bats first.
    public static string TeamHeading(string name, string indicator)
    {
        return string.IsNullOrEmpty(indicator) ? name : name + "  \u00b7  " + indicator;
    }

    // ---- Display ----

    private void ApplyHeaders()
    {
        for (int t = 0; t < RosterRules.TeamCount; t++)
        {
            if (fixedTeam >= 0 && t > 0) return;
            bool away = (fixedTeam >= 0 ? fixedTeam : t) == RosterRules.TeamAway;
            if (t < teamHeaderTexts.Length && teamHeaderTexts[t] != null)
                teamHeaderTexts[t].text = TeamHeading(away ? awayName : homeName, texts[away ? TextFirst : TextSecond]);
            if (t < teamHeaderImages.Length && teamHeaderImages[t] != null) teamHeaderImages[t].color = away ? awayColor : homeColor;
        }
    }

    // Draws the tab shown for both teams (a wall panel: everything of its team), and the footer.
    private void Refresh()
    {
        if (manager == null || !_visible) return;
        bool ready = manager.IsRosterReady();
        int local = LocalId();
        bool isOperator = manager.IsLocalOperator();
        // While live play locks the roster nothing can be pressed (the Owner refuses it as well).
        _locked = ready && manager.IsLiveLocked();
        bool busy = _locked || manager.HasPendingRequest();
        ApplyLock();
        int pendingTeam = busy ? manager.GetPendingRequestTeam() : -1;
        int pendingKind = busy ? manager.GetPendingRequestKind() : RosterRules.RequestNone;
        int pendingIndex = manager.GetPendingRequestIndex();
        bool wall = fixedTeam >= 0;
        bool positions = wall || _tab == TabPositions;
        bool orders = wall || _tab == TabOrder;
        for (int team = 0; team < RosterRules.TeamCount; team++)
        {
            if (wall && team != fixedTeam) continue;
            int teamKind = pendingTeam == team ? pendingKind : RosterRules.RequestNone;
            if (positions)
            {
                for (int role = 0; role < RosterRules.RoleCount; role++)
                    ShowRole(team, role, ready, local, isOperator, busy, teamKind == RosterRules.RequestRoleKind && pendingIndex == role);
            }
            if (!orders) continue;
            int localKey = manager.GetBattingKeyOf(team, local);
            int localRow = FindRow(team, localKey);
            bool orderPending = teamKind == RosterRules.RequestRowKind || teamKind == RosterRules.RequestMoveKind;
            for (int row = 0; row < RosterRules.OrderCount; row++)
                ShowOrder(team, row, ready, localKey, localRow, isOperator, busy, orderPending && pendingIndex == row);
        }
        ShowStatus(ready, local, busy);
    }

    private void ShowRole(int team, int role, bool ready, int local, bool isOperator, bool busy, bool pending)
    {
        int occupant = manager.GetPlayerAtRole(team, role);
        int state = RoleState(occupant, local, isOperator, ready, pending);
        string text;
        Color color;
        if (state == StateSyncing) { text = texts[TextSyncing]; color = syncingColor; }
        else if (state == StatePending) { text = texts[TextPending]; color = pendingColor; }
        else if (state == StateEmpty) { text = texts[TextEntry]; color = emptyColor; }
        else
        {
            text = RosterRules.ShortName(PlayerName(occupant), nameLimit);
            color = state == StateMine ? mineColor : state == StateOtherOperable ? operableColor : otherColor;
        }
        if (_locked)
        {
            if (state == StateEmpty) text = "";
            color = state == StateMine ? lockedMineColor : lockedColor;
        }
        int slot = SlotOf(fixedTeam, team, role, RosterRules.RoleCount);
        if (slot < roleNameTexts.Length && roleNameTexts[slot] != null) roleNameTexts[slot].text = text;
        if (slot < roleLockIcons.Length && roleLockIcons[slot] != null)
            roleLockIcons[slot].color = _locked && state == StateEmpty ? lockIconColor : Color.clear;
        if (slot < roleButtonImages.Length && roleButtonImages[slot] != null) roleButtonImages[slot].color = color;
        if (slot < roleButtons.Length && roleButtons[slot] != null)
            roleButtons[slot].interactable = !busy && (state == StateEmpty || state == StateMine || state == StateOtherOperable);
    }

    private void ShowOrder(int team, int row, bool ready, int localKey, int localRow, bool isOperator, bool busy, bool pending)
    {
        int order = row + RosterRules.FirstOrder;
        int key = manager.GetBattingKeyAtOrder(team, order);
        string name;
        string roleText = "";
        Color color = (row & 1) == 0 ? rowColor : rowAltColor;
        if (!ready) { name = texts[TextSyncing]; color = syncingColor; }
        else if (pending) { name = texts[TextPending]; color = pendingColor; }
        else if (key == RosterRules.NoPlayer) name = texts[TextOpen];
        else
        {
            name = RosterRules.ShortName(PlayerName(manager.GetPlayerAtOrder(team, order)), nameLimit);
            int role = manager.GetRoleAtOrder(team, order);
            roleText = role >= 0 ? RosterRules.RoleName(role) : "";
            if (key == RosterRules.SharedPdhKey) roleText = role == RosterRules.RoleDH ? "DH" : "P";
            if (key == localKey) color = mineColor;
        }
        if (_locked)
        {
            if (key == RosterRules.NoPlayer) name = "";
            color = key != RosterRules.NoPlayer && key == localKey ? lockedMineColor : lockedColor;
        }
        int slot = SlotOf(fixedTeam, team, row, RosterRules.OrderCount);
        if (slot < orderNameTexts.Length && orderNameTexts[slot] != null) orderNameTexts[slot].text = name;
        if (slot < orderLockIcons.Length && orderLockIcons[slot] != null)
            orderLockIcons[slot].color = _locked && key == RosterRules.NoPlayer ? lockIconColor : Color.clear;
        if (slot < orderRoleTexts.Length && orderRoleTexts[slot] != null) orderRoleTexts[slot].text = roleText;
        if (slot < orderButtonImages.Length && orderButtonImages[slot] != null) orderButtonImages[slot].color = color;
        int above = row > 0 ? manager.GetBattingKeyAtOrder(team, order - 1) : RosterRules.NoPlayer;
        int below = row < RosterRules.OrderCount - 1 ? manager.GetBattingKeyAtOrder(team, order + 1) : RosterRules.NoPlayer;
        if (slot < orderButtons.Length && orderButtons[slot] != null)
            orderButtons[slot].interactable = !busy && OrderPressAllowed(key, localKey, localRow, ready);
        if (slot < orderUpButtons.Length && orderUpButtons[slot] != null)
            orderUpButtons[slot].interactable = !busy && MoveAllowed(row, -1, key, above, localKey, isOperator, ready);
        if (slot < orderDownButtons.Length && orderDownButtons[slot] != null)
            orderDownButtons[slot].interactable = !busy && MoveAllowed(row, 1, key, below, localKey, isOperator, ready);
    }

    private void ShowStatus(bool ready, int local, bool busy)
    {
        if (statusText == null) return;
        string text = "";
        if (!ready) text = texts[TextSyncing];
        else if (_locked && lockedBar == null) text = texts[TextLocked];
        else if (busy && !_locked) text = texts[TextPending];
        else
        {
            int myTeam = manager.GetTeamOfPlayer(local);
            if (RosterRules.ValidTeam(myTeam))
            {
                int order = manager.GetOrderOfPlayer(local);
                text = string.Format(texts[order > 0 ? TextMine : TextMinePitcher], myTeam == RosterRules.TeamAway ? awayName : homeName,
                    RosterRules.RoleName(manager.GetRoleOfPlayer(local)), order);
            }
        }
        if (manager.GetSerializationFailureStreak() > 0) text = texts[TextRetrying];
        statusText.text = text;
    }

    // The bar that says why nothing can be pressed, and the move buttons, which are taken away.
    // Public so that it stays a small method of its own: SetActive saves its caller's locals.
    public void ApplyLock()
    {
        if (lockedBar != null && lockedBar.activeSelf != _locked) lockedBar.SetActive(_locked);
        for (int i = 0; i < orderUpButtons.Length; i++)
            if (orderUpButtons[i] != null && orderUpButtons[i].gameObject.activeSelf == _locked) orderUpButtons[i].gameObject.SetActive(!_locked);
        for (int i = 0; i < orderDownButtons.Length; i++)
            if (orderDownButtons[i] != null && orderDownButtons[i].gameObject.activeSelf == _locked) orderDownButtons[i].gameObject.SetActive(!_locked);
    }

    private int LocalId()
    {
        VRCPlayerApi local = Networking.LocalPlayer;
        return Utilities.IsValid(local) ? local.playerId : RosterRules.NoPlayer;
    }

    private string PlayerName(int playerId)
    {
        VRCPlayerApi player = VRCPlayerApi.GetPlayerById(playerId);
        return Utilities.IsValid(player) ? player.displayName : "#" + playerId;
    }
}
