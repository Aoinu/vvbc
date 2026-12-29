using TMPro;
using Tsukimi;
using UnityEngine;
using UnityEngine.UI;

// The team colours on the umpire page (docs/development/team-colors.md#the-umpires-controls): a button in
// each team's colour, one that swaps the two, and the list of the patterns a swatch opens. UmpireConsoleBehaviour
// passes the presses on after its own check of the umpire and tells when to draw; the choice itself is a request
// to MatchTeamMetadataBehaviour, so everything shown here is the synced state.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class TeamColorPanelBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "TeamColorPanelBehaviour", "none" };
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
    private const int ListClosed = -1;
    private const float RefusedAlpha = 0.04f;
    private const float RefusedNameAlpha = 0.25f;

    [Tooltip("The synced patterns (MatchTeamMetadataBehaviour on the MatchManager).")]
    public MatchTeamMetadataBehaviour teamNames;

    [Header("Set by the prefab")]
    [Tooltip("Away, Home: the team's colour on the button that opens the list.")]
    public Image[] swatches = new Image[2];
    public GameObject list;
    public TextMeshProUGUI title;
    [Tooltip("One per pattern (TeamColorRules).")]
    public Button[] choices = new Button[0];
    [Tooltip("One per pattern, in its colour.")]
    public Image[] fills = new Image[0];
    [Tooltip("One per pattern, its name.")]
    public TextMeshProUGUI[] names = new TextMeshProUGUI[0];

    // The team whose list is open.
    private int _team = ListClosed;

    public int GetOpenTeam() { return _team; }

    // A swatch opens its team's list, or closes it.
    public void PressTeam(int team)
    {
        _team = team == _team || !RosterRules.ValidTeam(team) ? ListClosed : team;
    }

    public void PressPattern(int pattern)
    {
        if (_team == ListClosed || teamNames == null) return;
        int away = teamNames.GetTeamColor(RosterRules.TeamAway);
        int home = teamNames.GetTeamColor(RosterRules.TeamHome);
        if (_team == RosterRules.TeamHome) home = pattern; else away = pattern;
        teamNames.SubmitColors(away, home);
    }

    public void PressSwap()
    {
        if (teamNames != null) teamNames.SubmitColors(teamNames.GetTeamColor(RosterRules.TeamHome), teamNames.GetTeamColor(RosterRules.TeamAway));
    }

    // Can this pattern be chosen for the open list's team? Its own one is shown in the title instead.
    public static bool CanChoose(int pattern, int own, int other) { return pattern != own && TeamColorRules.CanMeet(pattern, other); }

    public void Draw(bool umpire)
    {
        if (!umpire) _team = ListClosed;
        bool open = _team != ListClosed;
        if (list != null && list.activeSelf != open) list.SetActive(open);
        if (teamNames == null) return;
        int away = teamNames.GetTeamColor(RosterRules.TeamAway);
        int home = teamNames.GetTeamColor(RosterRules.TeamHome);
        DrawSwatch(RosterRules.TeamAway, away);
        DrawSwatch(RosterRules.TeamHome, home);
        if (!open) return;
        bool ofHome = _team == RosterRules.TeamHome;
        int own = ofHome ? home : away;
        int other = ofHome ? away : home;
        if (title != null) title.text = (ofHome ? "HOME COLOR: " : "AWAY COLOR: ") + TeamColorRules.PatternName(own);
        for (int i = 0; i < choices.Length; i++) DrawChoice(i, i == own, CanChoose(i, own, other));
    }

    private void DrawSwatch(int team, int pattern)
    {
        if (team >= swatches.Length || swatches[team] == null || pattern >= fills.Length || fills[pattern] == null) return;
        Color color = fills[pattern].color;
        color.a = 1f;
        swatches[team].color = color;
    }

    private void DrawChoice(int pattern, bool own, bool free)
    {
        if (choices[pattern] != null) choices[pattern].interactable = free;
        if (pattern >= fills.Length || fills[pattern] == null) return;
        Color color = fills[pattern].color;
        color.a = own || free ? 1f : RefusedAlpha;
        fills[pattern].color = color;
        if (pattern < names.Length && names[pattern] != null) names[pattern].alpha = own || free ? 1f : RefusedNameAlpha;
    }
}
