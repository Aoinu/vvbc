using TMPro;
using Tsukimi;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.Udon;

// One team's ten positions on a picture of the field: the name of the player registered at each, nothing where
// the place is open (docs/development/clubhouse.md). It shows and never writes: nothing here is pressed or
// synced, and it is drawn only when the roster, the team's name or its colours change.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class FieldingBoardBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "FieldingBoardBehaviour", "none" };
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
    public RosterManagerBehaviour roster;
    [HideInInspector] public BattingOrderTeam team;
    [Tooltip("Synced team names (MatchTeamMetadataBehaviour on the MatchManager). AWAY / HOME without one.")]
    public MatchTeamMetadataBehaviour teamNames;
    [Tooltip("The team colours: the mark beside the title and the plates of the filled places. Unset = the colours in the scene.")]
    public StadiumColorsBehaviour colors;

    [Header("Elements")]
    public TextMeshProUGUI teamLabel;
    public Image teamMark;
    [Tooltip("By role (RosterRules): the plate behind a name, hidden while the place is open.")]
    public Image[] plates = new Image[RosterRules.RoleCount];
    [Tooltip("By role (RosterRules).")]
    public TextMeshProUGUI[] playerNames = new TextMeshProUGUI[RosterRules.RoleCount];

    private readonly int[] _players = new int[RosterRules.RoleTableLength];
    private readonly int[] _shown = new int[RosterRules.RoleCount];     // the player at each role now, 0 = open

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
        UdonBehaviour self = (UdonBehaviour)(Component)this;
        if (colors != null) colors.AddChangeListener(self);
        if (teamNames != null) teamNames.AddChangeListener(self);
        if (roster != null) roster.AddChangeListener(self);
        ShowTitle();
        ApplyTeamColors();
        _OnRosterChanged();
    }

#if VVBC_PROFILING
    public void _OnTeamNamesChanged()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnTeamNamesChanged();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnTeamNamesChanged()
#else
    public void _OnTeamNamesChanged()
#endif
    {
        ShowTitle();
    }

#if VVBC_PROFILING
    public void _OnTeamColorsChanged()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnTeamColorsChanged();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnTeamColorsChanged()
#else
    public void _OnTeamColorsChanged()
#endif
    {
        ApplyTeamColors();
    }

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
        bool ready = roster != null && roster.IsRosterReady();
        if (ready) roster.CopyRolePlayers(_players);
        for (int role = 0; role < RosterRules.RoleCount; role++)
            ShowRole(role, ready ? _players[RosterRules.RoleSlot((int)team, role)] : RosterRules.NoPlayer);
    }

#if VVBC_PROFILING
    public override void OnPlayerJoined(VRCPlayerApi player)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_OnPlayerJoined(player);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_OnPlayerJoined(VRCPlayerApi player)
#else
    public override void OnPlayerJoined(VRCPlayerApi player)
#endif
    {
        // The roster snapshot and the local player directory can arrive in either order.
        if (roster != null && roster.IsRosterReady() && roster.GetTeamOfPlayer(player.playerId) == (int)team)
            _OnRosterChanged();
    }

    // The title: the synced name, then the side.
    public static string TeamTitle(int shownTeam, string syncedName)
    {
        if (!string.IsNullOrEmpty(syncedName)) return syncedName;
        return shownTeam == RosterRules.TeamHome ? "HOME" : "AWAY";
    }

    private void ShowTitle()
    {
        SetText(teamLabel, TeamTitle((int)team, teamNames != null ? teamNames.GetTeamName((int)team) : ""));
    }

    private void ApplyTeamColors()
    {
        if (colors == null) return;
        int at = (int)team * TeamColorRules.RoleCount;
        if (teamMark != null) teamMark.color = colors.shown[at + TeamColorRules.RoleRow];
        for (int role = 0; role < plates.Length; role++)
            if (plates[role] != null) plates[role].color = colors.shown[at + TeamColorRules.RoleRowQuiet];
    }

    private void ShowRole(int role, int playerId)
    {
        bool filled = playerId > 0;
        _shown[role] = filled ? playerId : 0;
        SetText(playerNames[role], filled ? PlayerName(playerId) : "");
        Image plate = plates[role];
        if (plate != null && plate.enabled != filled) plate.enabled = filled;
    }

    private void SetText(TextMeshProUGUI label, string value)
    {
        if (label != null && label.text != value) label.text = value;
    }

    private string PlayerName(int playerId)
    {
        VRCPlayerApi player = VRCPlayerApi.GetPlayerById(playerId);
        return Utilities.IsValid(player) ? player.displayName : "#" + playerId;
    }
}
