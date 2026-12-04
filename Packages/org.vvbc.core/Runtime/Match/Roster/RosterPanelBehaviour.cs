using TMPro;
using Tsukimi;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.Udon;

// Local UI of one team's roster (RosterPanel prefab): the field with ten position buttons and
// their TP buttons, and the 1-9 batting order with up/down buttons on each row. It also moves
// the local player to the team's dugout after a respawn.
//
// Nothing here is synced. Presses become RosterManagerBehaviour submissions; the display is
// rebuilt only from the manager's tables when it reports a change. The manager keeps the local
// player's one outstanding request, so a pressed button shows Pending (and every button of both
// panels waits) until the Owner's decision shows in the roster, a rejection arrives or the
// request times out. Changes by other players do not end it.
//
// Batting order: a player gets a row automatically with their role. Tapping an empty row moves
// their own row there; their own row cannot be released on its own.
//
// The Roster page of the VVBC Main Menu uses one panel for both teams: its AWAY / HOME tabs
// (teamToggles) switch the team shown, the points come from the per-team arrays, the menu
// closes after a teleport, and the team respawn follows the local player's own team. The menu
// tells it when the page is hidden (no drawing) or shown (drawn once); the respawn does not
// depend on that, and the panel's object stays active.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class RosterPanelBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md). T# cannot share a helper type across
    // module folders, so every profiled Behaviour carries this same block; keep the copies identical.
    // _vvbcNames: component, sync mode, then the events by VvbcBegin index. _vvbcStats: [0] period start,
    // [1] next flush, [2] requests, [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes,
    // then calls, samples, summed seconds and max seconds per event.
    private string[] _vvbcNames = { "RosterPanelBehaviour", "none", "Start", "OnEnable", "_OnTeamToggle", "_OnRosterChanged", "_Role0", "_Role1", "_Role2", "_Role3", "_Role4", "_Role5", "_Role6", "_Role7", "_Role8", "_Role9", "_Tp0", "_Tp1", "_Tp2", "_Tp3", "_Tp4", "_Tp5", "_Tp6", "_Tp7", "_Tp8", "_Tp9", "_Order0", "_Order1", "_Order2", "_Order3", "_Order4", "_Order5", "_Order6", "_Order7", "_Order8", "_Up0", "_Up1", "_Up2", "_Up3", "_Up4", "_Up5", "_Up6", "_Up7", "_Up8", "_Down0", "_Down1", "_Down2", "_Down3", "_Down4", "_Down5", "_Down6", "_Down7", "_Down8", "OnPlayerRespawn", "_RespawnToTeam" };
    private double[] _vvbcStats = new double[8 + 4 * 53];
    // Counts the call; returns the start time when it is timed (sampled events: one call in 16), else -1.
    private double VvbcBegin(int index, bool sampled)
    {
        int k = 8 + 4 * index;
        double calls = _vvbcStats[k] + 1.0;
        _vvbcStats[k] = calls;
        if (sampled && ((int)calls & 15) != 1) return -1.0;
        return Time.realtimeSinceStartupAsDouble;
    }
    private void VvbcEnd(int index, double start)
    {
        if (start < 0.0) return;
        double now = Time.realtimeSinceStartupAsDouble;
        double elapsed = now - start;
        int k = 8 + 4 * index;
        _vvbcStats[k + 1] += 1.0;
        _vvbcStats[k + 2] += elapsed;
        if (elapsed > _vvbcStats[k + 3]) _vvbcStats[k + 3] = elapsed;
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
    // Writes one CPU line per event called in the period (and one NET line), then starts the next period.
    public void _VvbcFlush()
    {
        double now = Time.realtimeSinceStartupAsDouble;
        string head = " t0=" + VvbcFixed(_vvbcStats[0], 3) + " t1=" + VvbcFixed(now, 3) + " component=" + _vvbcNames[0]
            + " obj=" + gameObject.name.Replace(' ', '_') + " id=" + gameObject.GetInstanceID();
        for (int k = 8, i = 2; k < _vvbcStats.Length; k += 4, i++)
        {
            double calls = _vvbcStats[k];
            if (calls <= 0.0) continue;
            double samples = _vvbcStats[k + 1];
            Debug.Log("[VVBC-PROF] type=CPU" + head + " event=" + _vvbcNames[i] + " calls=" + (int)calls
                + " samples=" + (int)samples
                + " avg_us=" + (samples > 0.0 ? VvbcFixed(_vvbcStats[k + 2] / samples * 1000000.0, 1) : "0.0")
                + " max_us=" + VvbcFixed(_vvbcStats[k + 3] * 1000000.0, 1));
            _vvbcStats[k] = 0.0; _vvbcStats[k + 1] = 0.0; _vvbcStats[k + 2] = 0.0; _vvbcStats[k + 3] = 0.0;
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

    public RosterManagerBehaviour manager;
    [Tooltip("0 = Away (bats first), 1 = Home.")]
    public int team = RosterRules.TeamAway;

    [Header("Teleport")]
    [Tooltip("Where each position's TP button sends the local player, by role: P, C, 1B, 2B, 3B, SS, LF, CF, RF, DH.")]
    public Transform[] positionTeleportPoints = new Transform[RosterRules.RoleCount];
    [Tooltip("Dugout spawn of this team. Registered players are moved here after they respawn. Leave empty to keep the VRChat spawn.")]
    public Transform respawnPoint;
    [Tooltip("Both teams' position points (team * 10 + role). When set, they replace positionTeleportPoints for the team shown.")]
    public Transform[] teamTeleportPoints = new Transform[0];
    [Tooltip("Both teams' dugout spawns (by team). When set, the local player is moved to their own team's after a respawn, whichever team is shown.")]
    public Transform[] teamRespawnPoints = new Transform[0];
    [Tooltip("Sent _Close after a teleport (the VVBC Main Menu). Optional.")]
    public UdonBehaviour closeAfterTeleport;

    [Header("Team tabs (menu page)")]
    [Tooltip("AWAY and HOME tabs (by team), toggles in one ToggleGroup sending _OnTeamToggle. Optional.")]
    public Toggle[] teamToggles = new Toggle[0];

    [Header("Header")]
    public TextMeshProUGUI teamNameText;
    public TextMeshProUGUI teamIndicatorText;
    public Image teamIndicatorImage;
    public string awayName = "AWAY";
    public string homeName = "HOME";
    public string awayIndicator = "BATS FIRST";
    public string homeIndicator = "BATS SECOND";
    public Color awayColor = new Color(0.86f, 0.33f, 0.27f, 1f);
    public Color homeColor = new Color(0.2f, 0.45f, 0.85f, 1f);

    [Header("Positions (by role)")]
    public Button[] roleButtons = new Button[0];
    public Image[] roleButtonImages = new Image[0];
    public TextMeshProUGUI[] roleNameTexts = new TextMeshProUGUI[0];

    [Header("Batting order (rows 1-9)")]
    public Button[] orderButtons = new Button[0];
    public Image[] orderButtonImages = new Image[0];
    public TextMeshProUGUI[] orderNameTexts = new TextMeshProUGUI[0];
    public TextMeshProUGUI[] orderRoleTexts = new TextMeshProUGUI[0];
    public Button[] orderUpButtons = new Button[0];
    public Button[] orderDownButtons = new Button[0];

    [Header("Footer")]
    public TextMeshProUGUI statusText;

    [Header("Look")]
    public string entryText = "Entry";
    public string pendingText = "Pending…";
    public string syncingText = "Syncing…";
    [Tooltip("Longest name shown before it is cut with an ellipsis; TMP auto-size shrinks it further.")]
    public int nameLimit = 18;
    public Color emptyColor = new Color(0.97f, 0.97f, 0.93f, 1f);
    public Color mineColor = new Color(1f, 0.82f, 0.25f, 1f);
    public Color otherColor = new Color(0.78f, 0.82f, 0.8f, 1f);
    public Color operableColor = new Color(1f, 0.6f, 0.45f, 1f);
    public Color pendingColor = new Color(0.65f, 0.85f, 1f, 1f);
    public Color syncingColor = new Color(0.6f, 0.6f, 0.6f, 1f);
    public Color rowColor = new Color(0.97f, 0.97f, 0.93f, 1f);
    public Color rowAltColor = new Color(0.9f, 0.92f, 0.88f, 1f);

    private bool _registered;
    private bool _visible = true;
    private bool _applyingTeam;

    public bool IsVisible() { return _visible; }

#if VVBC_PROFILING
    void Start()
    {
        double vvbcStart = VvbcBegin(0, false);
        VvbcBody_Start();
        VvbcEnd(0, vvbcStart);
    }
    private void VvbcBody_Start()
#else
    void Start()
#endif
    {
        RegisterWithManager();
        ApplyHeader();
        Refresh();
    }

#if VVBC_PROFILING
    void OnEnable()
    {
        double vvbcStart = VvbcBegin(1, false);
        VvbcBody_OnEnable();
        VvbcEnd(1, vvbcStart);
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

    // ---- Menu page ----

    public void _OnPageShown()
    {
        _visible = true;
        ApplyHeader();
        Refresh();
    }

    public void _OnPageHidden()
    {
        _visible = false;
    }

    // The team shown (AWAY / HOME tab). Local display only.
    public void SetTeam(int shownTeam)
    {
        if (shownTeam != RosterRules.TeamAway && shownTeam != RosterRules.TeamHome) return;
        team = shownTeam;
        ApplyHeader();
        Refresh();
    }

    public void _ShowAway() { SetTeam(RosterRules.TeamAway); }
    public void _ShowHome() { SetTeam(RosterRules.TeamHome); }

#if VVBC_PROFILING
    public void _OnTeamToggle()
    {
        double vvbcStart = VvbcBegin(2, false);
        VvbcBodyU_OnTeamToggle();
        VvbcEnd(2, vvbcStart);
    }
    private void VvbcBodyU_OnTeamToggle()
#else
    public void _OnTeamToggle()
#endif
    {
        if (_applyingTeam) return;
        for (int t = 0; t < teamToggles.Length && t < RosterRules.TeamCount; t++)
            if (teamToggles[t] != null && teamToggles[t].isOn && t != team) { SetTeam(t); return; }
        ApplyHeader();
    }

    // ---- Manager notification ----

#if VVBC_PROFILING
    public void _OnRosterChanged()
    {
        double vvbcStart = VvbcBegin(3, false);
        VvbcBodyU_OnRosterChanged();
        VvbcEnd(3, vvbcStart);
    }
    private void VvbcBodyU_OnRosterChanged()
#else
    public void _OnRosterChanged()
#endif
    {
        Refresh();
    }

    // ---- Buttons ----

#if VVBC_PROFILING
    public void _Role0() { double vvbcStart = VvbcBegin(4, false); VvbcBodyU_Role0(); VvbcEnd(4, vvbcStart); } private void VvbcBodyU_Role0() { PressRole(0); } public void _Role1() { double vvbcStart = VvbcBegin(5, false); VvbcBodyU_Role1(); VvbcEnd(5, vvbcStart); } private void VvbcBodyU_Role1() { PressRole(1); } public void _Role2() { double vvbcStart = VvbcBegin(6, false); VvbcBodyU_Role2(); VvbcEnd(6, vvbcStart); } private void VvbcBodyU_Role2() { PressRole(2); }
#else
    public void _Role0() { PressRole(0); } public void _Role1() { PressRole(1); } public void _Role2() { PressRole(2); }
#endif
#if VVBC_PROFILING
    public void _Role3() { double vvbcStart = VvbcBegin(7, false); VvbcBodyU_Role3(); VvbcEnd(7, vvbcStart); } private void VvbcBodyU_Role3() { PressRole(3); } public void _Role4() { double vvbcStart = VvbcBegin(8, false); VvbcBodyU_Role4(); VvbcEnd(8, vvbcStart); } private void VvbcBodyU_Role4() { PressRole(4); } public void _Role5() { double vvbcStart = VvbcBegin(9, false); VvbcBodyU_Role5(); VvbcEnd(9, vvbcStart); } private void VvbcBodyU_Role5() { PressRole(5); }
#else
    public void _Role3() { PressRole(3); } public void _Role4() { PressRole(4); } public void _Role5() { PressRole(5); }
#endif
#if VVBC_PROFILING
    public void _Role6() { double vvbcStart = VvbcBegin(10, false); VvbcBodyU_Role6(); VvbcEnd(10, vvbcStart); } private void VvbcBodyU_Role6() { PressRole(6); } public void _Role7() { double vvbcStart = VvbcBegin(11, false); VvbcBodyU_Role7(); VvbcEnd(11, vvbcStart); } private void VvbcBodyU_Role7() { PressRole(7); } public void _Role8() { double vvbcStart = VvbcBegin(12, false); VvbcBodyU_Role8(); VvbcEnd(12, vvbcStart); } private void VvbcBodyU_Role8() { PressRole(8); }
#else
    public void _Role6() { PressRole(6); } public void _Role7() { PressRole(7); } public void _Role8() { PressRole(8); }
#endif
#if VVBC_PROFILING
    public void _Role9() { double vvbcStart = VvbcBegin(13, false); VvbcBodyU_Role9(); VvbcEnd(13, vvbcStart); } private void VvbcBodyU_Role9() { PressRole(9); }
#else
    public void _Role9() { PressRole(9); }
#endif

#if VVBC_PROFILING
    public void _Tp0() { double vvbcStart = VvbcBegin(14, false); VvbcBodyU_Tp0(); VvbcEnd(14, vvbcStart); } private void VvbcBodyU_Tp0() { Teleport(0); } public void _Tp1() { double vvbcStart = VvbcBegin(15, false); VvbcBodyU_Tp1(); VvbcEnd(15, vvbcStart); } private void VvbcBodyU_Tp1() { Teleport(1); } public void _Tp2() { double vvbcStart = VvbcBegin(16, false); VvbcBodyU_Tp2(); VvbcEnd(16, vvbcStart); } private void VvbcBodyU_Tp2() { Teleport(2); }
#else
    public void _Tp0() { Teleport(0); } public void _Tp1() { Teleport(1); } public void _Tp2() { Teleport(2); }
#endif
#if VVBC_PROFILING
    public void _Tp3() { double vvbcStart = VvbcBegin(17, false); VvbcBodyU_Tp3(); VvbcEnd(17, vvbcStart); } private void VvbcBodyU_Tp3() { Teleport(3); } public void _Tp4() { double vvbcStart = VvbcBegin(18, false); VvbcBodyU_Tp4(); VvbcEnd(18, vvbcStart); } private void VvbcBodyU_Tp4() { Teleport(4); } public void _Tp5() { double vvbcStart = VvbcBegin(19, false); VvbcBodyU_Tp5(); VvbcEnd(19, vvbcStart); } private void VvbcBodyU_Tp5() { Teleport(5); }
#else
    public void _Tp3() { Teleport(3); } public void _Tp4() { Teleport(4); } public void _Tp5() { Teleport(5); }
#endif
#if VVBC_PROFILING
    public void _Tp6() { double vvbcStart = VvbcBegin(20, false); VvbcBodyU_Tp6(); VvbcEnd(20, vvbcStart); } private void VvbcBodyU_Tp6() { Teleport(6); } public void _Tp7() { double vvbcStart = VvbcBegin(21, false); VvbcBodyU_Tp7(); VvbcEnd(21, vvbcStart); } private void VvbcBodyU_Tp7() { Teleport(7); } public void _Tp8() { double vvbcStart = VvbcBegin(22, false); VvbcBodyU_Tp8(); VvbcEnd(22, vvbcStart); } private void VvbcBodyU_Tp8() { Teleport(8); }
#else
    public void _Tp6() { Teleport(6); } public void _Tp7() { Teleport(7); } public void _Tp8() { Teleport(8); }
#endif
#if VVBC_PROFILING
    public void _Tp9() { double vvbcStart = VvbcBegin(23, false); VvbcBodyU_Tp9(); VvbcEnd(23, vvbcStart); } private void VvbcBodyU_Tp9() { Teleport(9); }
#else
    public void _Tp9() { Teleport(9); }
#endif

#if VVBC_PROFILING
    public void _Order0() { double vvbcStart = VvbcBegin(24, false); VvbcBodyU_Order0(); VvbcEnd(24, vvbcStart); } private void VvbcBodyU_Order0() { PressOrder(0); } public void _Order1() { double vvbcStart = VvbcBegin(25, false); VvbcBodyU_Order1(); VvbcEnd(25, vvbcStart); } private void VvbcBodyU_Order1() { PressOrder(1); } public void _Order2() { double vvbcStart = VvbcBegin(26, false); VvbcBodyU_Order2(); VvbcEnd(26, vvbcStart); } private void VvbcBodyU_Order2() { PressOrder(2); }
#else
    public void _Order0() { PressOrder(0); } public void _Order1() { PressOrder(1); } public void _Order2() { PressOrder(2); }
#endif
#if VVBC_PROFILING
    public void _Order3() { double vvbcStart = VvbcBegin(27, false); VvbcBodyU_Order3(); VvbcEnd(27, vvbcStart); } private void VvbcBodyU_Order3() { PressOrder(3); } public void _Order4() { double vvbcStart = VvbcBegin(28, false); VvbcBodyU_Order4(); VvbcEnd(28, vvbcStart); } private void VvbcBodyU_Order4() { PressOrder(4); } public void _Order5() { double vvbcStart = VvbcBegin(29, false); VvbcBodyU_Order5(); VvbcEnd(29, vvbcStart); } private void VvbcBodyU_Order5() { PressOrder(5); }
#else
    public void _Order3() { PressOrder(3); } public void _Order4() { PressOrder(4); } public void _Order5() { PressOrder(5); }
#endif
#if VVBC_PROFILING
    public void _Order6() { double vvbcStart = VvbcBegin(30, false); VvbcBodyU_Order6(); VvbcEnd(30, vvbcStart); } private void VvbcBodyU_Order6() { PressOrder(6); } public void _Order7() { double vvbcStart = VvbcBegin(31, false); VvbcBodyU_Order7(); VvbcEnd(31, vvbcStart); } private void VvbcBodyU_Order7() { PressOrder(7); } public void _Order8() { double vvbcStart = VvbcBegin(32, false); VvbcBodyU_Order8(); VvbcEnd(32, vvbcStart); } private void VvbcBodyU_Order8() { PressOrder(8); }
#else
    public void _Order6() { PressOrder(6); } public void _Order7() { PressOrder(7); } public void _Order8() { PressOrder(8); }
#endif

#if VVBC_PROFILING
    public void _Up0() { double vvbcStart = VvbcBegin(33, false); VvbcBodyU_Up0(); VvbcEnd(33, vvbcStart); } private void VvbcBodyU_Up0() { PressMove(0, -1); } public void _Up1() { double vvbcStart = VvbcBegin(34, false); VvbcBodyU_Up1(); VvbcEnd(34, vvbcStart); } private void VvbcBodyU_Up1() { PressMove(1, -1); } public void _Up2() { double vvbcStart = VvbcBegin(35, false); VvbcBodyU_Up2(); VvbcEnd(35, vvbcStart); } private void VvbcBodyU_Up2() { PressMove(2, -1); }
#else
    public void _Up0() { PressMove(0, -1); } public void _Up1() { PressMove(1, -1); } public void _Up2() { PressMove(2, -1); }
#endif
#if VVBC_PROFILING
    public void _Up3() { double vvbcStart = VvbcBegin(36, false); VvbcBodyU_Up3(); VvbcEnd(36, vvbcStart); } private void VvbcBodyU_Up3() { PressMove(3, -1); } public void _Up4() { double vvbcStart = VvbcBegin(37, false); VvbcBodyU_Up4(); VvbcEnd(37, vvbcStart); } private void VvbcBodyU_Up4() { PressMove(4, -1); } public void _Up5() { double vvbcStart = VvbcBegin(38, false); VvbcBodyU_Up5(); VvbcEnd(38, vvbcStart); } private void VvbcBodyU_Up5() { PressMove(5, -1); }
#else
    public void _Up3() { PressMove(3, -1); } public void _Up4() { PressMove(4, -1); } public void _Up5() { PressMove(5, -1); }
#endif
#if VVBC_PROFILING
    public void _Up6() { double vvbcStart = VvbcBegin(39, false); VvbcBodyU_Up6(); VvbcEnd(39, vvbcStart); } private void VvbcBodyU_Up6() { PressMove(6, -1); } public void _Up7() { double vvbcStart = VvbcBegin(40, false); VvbcBodyU_Up7(); VvbcEnd(40, vvbcStart); } private void VvbcBodyU_Up7() { PressMove(7, -1); } public void _Up8() { double vvbcStart = VvbcBegin(41, false); VvbcBodyU_Up8(); VvbcEnd(41, vvbcStart); } private void VvbcBodyU_Up8() { PressMove(8, -1); }
#else
    public void _Up6() { PressMove(6, -1); } public void _Up7() { PressMove(7, -1); } public void _Up8() { PressMove(8, -1); }
#endif

#if VVBC_PROFILING
    public void _Down0() { double vvbcStart = VvbcBegin(42, false); VvbcBodyU_Down0(); VvbcEnd(42, vvbcStart); } private void VvbcBodyU_Down0() { PressMove(0, 1); } public void _Down1() { double vvbcStart = VvbcBegin(43, false); VvbcBodyU_Down1(); VvbcEnd(43, vvbcStart); } private void VvbcBodyU_Down1() { PressMove(1, 1); } public void _Down2() { double vvbcStart = VvbcBegin(44, false); VvbcBodyU_Down2(); VvbcEnd(44, vvbcStart); } private void VvbcBodyU_Down2() { PressMove(2, 1); }
#else
    public void _Down0() { PressMove(0, 1); } public void _Down1() { PressMove(1, 1); } public void _Down2() { PressMove(2, 1); }
#endif
#if VVBC_PROFILING
    public void _Down3() { double vvbcStart = VvbcBegin(45, false); VvbcBodyU_Down3(); VvbcEnd(45, vvbcStart); } private void VvbcBodyU_Down3() { PressMove(3, 1); } public void _Down4() { double vvbcStart = VvbcBegin(46, false); VvbcBodyU_Down4(); VvbcEnd(46, vvbcStart); } private void VvbcBodyU_Down4() { PressMove(4, 1); } public void _Down5() { double vvbcStart = VvbcBegin(47, false); VvbcBodyU_Down5(); VvbcEnd(47, vvbcStart); } private void VvbcBodyU_Down5() { PressMove(5, 1); }
#else
    public void _Down3() { PressMove(3, 1); } public void _Down4() { PressMove(4, 1); } public void _Down5() { PressMove(5, 1); }
#endif
#if VVBC_PROFILING
    public void _Down6() { double vvbcStart = VvbcBegin(48, false); VvbcBodyU_Down6(); VvbcEnd(48, vvbcStart); } private void VvbcBodyU_Down6() { PressMove(6, 1); } public void _Down7() { double vvbcStart = VvbcBegin(49, false); VvbcBodyU_Down7(); VvbcEnd(49, vvbcStart); } private void VvbcBodyU_Down7() { PressMove(7, 1); } public void _Down8() { double vvbcStart = VvbcBegin(50, false); VvbcBodyU_Down8(); VvbcEnd(50, vvbcStart); } private void VvbcBodyU_Down8() { PressMove(8, 1); }
#else
    public void _Down6() { PressMove(6, 1); } public void _Down7() { PressMove(7, 1); } public void _Down8() { PressMove(8, 1); }
#endif

    // The manager refuses a submission while another request of this client is outstanding,
    // and reports the change (Pending) to every panel itself.
    private void PressRole(int role)
    {
        if (manager == null || manager.HasPendingRequest() || manager.IsLiveLocked()) return;
        int state =RoleState(manager.GetPlayerAtRole(team, role), LocalId(), manager.IsLocalOperator(), manager.IsRosterReady(), false);
        if (state != StateEmpty && state != StateMine && state != StateOtherOperable) return;
        manager.SubmitRole(team, role);
    }

    private void PressOrder(int row)
    {
        if (manager == null || manager.HasPendingRequest()) return;
        int localKey = manager.GetBattingKeyOf(team, LocalId());
        if (!OrderPressAllowed(manager.GetBattingKeyAtOrder(team, row + RosterRules.FirstOrder), localKey, FindRow(localKey), manager.IsRosterReady())) return;
        manager.SubmitOrder(team, row + RosterRules.FirstOrder);
    }

    private void PressMove(int row, int direction)
    {
        if (manager == null || manager.HasPendingRequest() || !RosterRules.ValidRow(row + direction)) return;
        int order = row + RosterRules.FirstOrder;
        int rowKey = manager.GetBattingKeyAtOrder(team, order);
        int targetKey = manager.GetBattingKeyAtOrder(team, order + direction);
        if (!MoveAllowed(row, direction, rowKey, targetKey, manager.GetBattingKeyOf(team, LocalId()), manager.IsLocalOperator(), manager.IsRosterReady())) return;
        manager.SubmitOrderMove(team, order, direction);
    }

    private int FindRow(int key)
    {
        if (key == RosterRules.NoPlayer) return -1;
        for (int row = 0; row < RosterRules.OrderCount; row++)
            if (manager.GetBattingKeyAtOrder(team, row + RosterRules.FirstOrder) == key) return row;
        return -1;
    }

    // Moves the local player to the position's point. Registration and team are unchanged.
    private void Teleport(int role)
    {
        Transform point = TeleportPoint(role);
        VRCPlayerApi local = Networking.LocalPlayer;
        if (point == null || !Utilities.IsValid(local)) return;
        local.TeleportTo(point.position, point.rotation);
        if (closeAfterTeleport != null) closeAfterTeleport.SendCustomEvent("_Close");
    }

    // The team shown's point for a role: the per-team array when set, else the panel's own.
    public Transform TeleportPoint(int role)
    {
        if (role < 0 || role >= RosterRules.RoleCount) return null;
        int at = TeamPointIndex(team, role, teamTeleportPoints.Length);
        if (at >= 0) return teamTeleportPoints[at];
        return role < positionTeleportPoints.Length ? positionTeleportPoints[role] : null;
    }

    // Index into a per-team array (team * RoleCount + role), or -1 when the array does not cover it.
    public static int TeamPointIndex(int pointTeam, int role, int length)
    {
        if (pointTeam < 0 || pointTeam >= RosterRules.TeamCount || role < 0 || role >= RosterRules.RoleCount) return -1;
        int at = pointTeam * RosterRules.RoleCount + role;
        return at < length ? at : -1;
    }

    // Where a respawned player of `playerTeam` goes: their team's point from the per-team array,
    // else this panel's own point when it shows their team, else nowhere (the VRChat spawn).
    public Transform RespawnPointFor(int playerTeam)
    {
        if (playerTeam < 0 || playerTeam >= RosterRules.TeamCount) return null;
        if (teamRespawnPoints.Length >= RosterRules.TeamCount) return teamRespawnPoints[playerTeam];
        return playerTeam == team ? respawnPoint : null;
    }

    // ---- Team respawn ----

#if VVBC_PROFILING
    public override void OnPlayerRespawn(VRCPlayerApi player)
    {
        double vvbcStart = VvbcBegin(51, false);
        VvbcBody_OnPlayerRespawn(player);
        VvbcEnd(51, vvbcStart);
    }
    private void VvbcBody_OnPlayerRespawn(VRCPlayerApi player)
#else
    public override void OnPlayerRespawn(VRCPlayerApi player)
#endif
    {
        if (!Utilities.IsValid(player) || !player.isLocal || (respawnPoint == null && teamRespawnPoints.Length == 0)) return;
        // One frame later, so VRChat's own respawn placement has finished.
        SendCustomEventDelayedFrames(nameof(_RespawnToTeam), 1);
    }

#if VVBC_PROFILING
    public void _RespawnToTeam()
    {
        double vvbcStart = VvbcBegin(52, false);
        VvbcBodyU_RespawnToTeam();
        VvbcEnd(52, vvbcStart);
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
    }

    // ---- Pure display rules (tested) ----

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

    // ---- Display ----

    private void ApplyHeader()
    {
        bool away = team == RosterRules.TeamAway;
        _applyingTeam = true;
        for (int t = 0; t < teamToggles.Length && t < RosterRules.TeamCount; t++)
            if (teamToggles[t] != null && teamToggles[t].isOn != (t == team)) teamToggles[t].isOn = t == team;
        _applyingTeam = false;
        if (teamNameText != null) teamNameText.text = away ? awayName : homeName;
        if (teamIndicatorText != null) teamIndicatorText.text = away ? awayIndicator : homeIndicator;
        if (teamIndicatorImage != null) teamIndicatorImage.color = away ? awayColor : homeColor;
    }

    private void Refresh()
    {
        if (manager == null || !_visible) return;
        bool ready = manager.IsRosterReady();
        int local = LocalId();
        bool isOperator = manager.IsLocalOperator();
        // While live play locks the roster nothing can be pressed (the Owner refuses it as well).
        bool busy = manager.HasPendingRequest() || manager.IsLiveLocked();
        int pendingKind = busy && manager.GetPendingRequestTeam() == team ? manager.GetPendingRequestKind() : RosterRules.RequestNone;
        int pendingIndex = manager.GetPendingRequestIndex();
        for (int role = 0; role < RosterRules.RoleCount; role++)
            ShowRole(role, ready, local, isOperator, busy, pendingKind == RosterRules.RequestRoleKind && pendingIndex == role);
        int localKey = manager.GetBattingKeyOf(team, local);
        int localRow = FindRow(localKey);
        bool orderPending = pendingKind == RosterRules.RequestRowKind || pendingKind == RosterRules.RequestMoveKind;
        for (int row = 0; row < RosterRules.OrderCount; row++)
            ShowOrder(row, ready, localKey, localRow, isOperator, busy, orderPending && pendingIndex == row);
        ShowStatus(ready, local, isOperator, busy);
    }

    private void ShowRole(int role, bool ready, int local, bool isOperator, bool busy, bool pending)
    {
        int occupant = manager.GetPlayerAtRole(team, role);
        int state = RoleState(occupant, local, isOperator, ready, pending);
        string text;
        Color color;
        if (state == StateSyncing) { text = syncingText; color = syncingColor; }
        else if (state == StatePending) { text = pendingText; color = pendingColor; }
        else if (state == StateEmpty) { text = entryText; color = emptyColor; }
        else
        {
            text = RosterRules.ShortName(PlayerName(occupant), nameLimit);
            color = state == StateMine ? mineColor : state == StateOtherOperable ? operableColor : otherColor;
        }
        if (role < roleNameTexts.Length && roleNameTexts[role] != null) roleNameTexts[role].text = text;
        if (role < roleButtonImages.Length && roleButtonImages[role] != null) roleButtonImages[role].color = color;
        if (role < roleButtons.Length && roleButtons[role] != null)
            roleButtons[role].interactable = !busy && (state == StateEmpty || state == StateMine || state == StateOtherOperable);
    }

    private void ShowOrder(int row, bool ready, int localKey, int localRow, bool isOperator, bool busy, bool pending)
    {
        int order = row + RosterRules.FirstOrder;
        int key = manager.GetBattingKeyAtOrder(team, order);
        string name;
        string roleText = "";
        Color color = (row & 1) == 0 ? rowColor : rowAltColor;
        if (!ready) { name = syncingText; color = syncingColor; }
        else if (pending) { name = pendingText; color = pendingColor; }
        else if (key == RosterRules.NoPlayer) name = entryText;
        else
        {
            name = RosterRules.ShortName(PlayerName(manager.GetPlayerAtOrder(team, order)), nameLimit);
            int role = manager.GetRoleAtOrder(team, order);
            roleText = role >= 0 ? RosterRules.RoleName(role) : "";
            if (key == RosterRules.SharedPdhKey) roleText = role == RosterRules.RoleDH ? "DH" : "P";
            if (key == localKey) color = mineColor;
        }
        if (row < orderNameTexts.Length && orderNameTexts[row] != null) orderNameTexts[row].text = name;
        if (row < orderRoleTexts.Length && orderRoleTexts[row] != null) orderRoleTexts[row].text = roleText;
        if (row < orderButtonImages.Length && orderButtonImages[row] != null) orderButtonImages[row].color = color;
        int above = row > 0 ? manager.GetBattingKeyAtOrder(team, order - 1) : RosterRules.NoPlayer;
        int below = row < RosterRules.OrderCount - 1 ? manager.GetBattingKeyAtOrder(team, order + 1) : RosterRules.NoPlayer;
        if (row < orderButtons.Length && orderButtons[row] != null)
            orderButtons[row].interactable = !busy && OrderPressAllowed(key, localKey, localRow, ready);
        if (row < orderUpButtons.Length && orderUpButtons[row] != null)
            orderUpButtons[row].interactable = !busy && MoveAllowed(row, -1, key, above, localKey, isOperator, ready);
        if (row < orderDownButtons.Length && orderDownButtons[row] != null)
            orderDownButtons[row].interactable = !busy && MoveAllowed(row, 1, key, below, localKey, isOperator, ready);
    }

    private void ShowStatus(bool ready, int local, bool isOperator, bool busy)
    {
        if (statusText == null) return;
        string text;
        if (!ready) text = "Syncing roster…";
        else if (manager.IsLiveLocked()) text = "Live play: the roster is locked until Time.";
        else if (busy) text = "Waiting for the roster owner…";
        else
        {
            int myTeam = manager.GetTeamOfPlayer(local);
            if (myTeam == team)
            {
                int order = manager.GetOrderOfPlayer(local);
                text = "You: " + RosterRules.RoleName(manager.GetRoleOfPlayer(local))
                    + (order > 0 ? "  /  #" + order + "  -  tap an empty row to move" : "  /  the DH bats for you");
            }
            else if (myTeam >= 0) text = "You are on the other team. Tap Entry here to transfer.";
            else text = "Tap Entry on a position to join. Your batting order is assigned.";
        }
        if (manager.GetSerializationFailureStreak() > 0) text += "  (roster send retrying)";
        if (isOperator) text = "[Operator] " + text;
        statusText.text = text;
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
