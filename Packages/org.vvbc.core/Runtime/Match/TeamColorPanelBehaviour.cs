using TMPro;
using Tsukimi;
using UnityEngine;
using UnityEngine.UI;
using VRC.Udon;

// The team colours of the menu (docs/development/team-colors.md#the-umpires-controls): each team's swatches on
// the Umpire page and in the Match settings, and the list of patterns a press on one opens over the page.
// UmpireConsoleBehaviour passes the presses on after its own check of the umpire; FieldModeMenuBehaviour says
// whether this client is the umpire. The choice itself is a request to MatchTeamMetadataBehaviour, so
// everything shown here is the synced state.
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

    [Tooltip("The synced patterns (MatchTeamMetadataBehaviour on the MatchManager).")]
    public MatchTeamMetadataBehaviour teamNames;

    [Header("Set by the prefab")]
    [Tooltip("Away, Home, .. again: the team's colour on each page, and the stripe beside it (same order).")]
    public Image[] swatches = new Image[2];
    public Image[] stripes = new Image[0];
    [Tooltip("Away, Home: the button of the Match settings, its frame, and the name of its pattern.")]
    public Button[] rows = new Button[2];
    public Image[] rowFills = new Image[2];
    public TextMeshProUGUI[] rowTexts = new TextMeshProUGUI[2];
    [Tooltip("The list of each page, what it stands in the place of, and its title.")]
    public GameObject[] lists = new GameObject[0];
    public GameObject[] behind = new GameObject[0];
    public TextMeshProUGUI[] titles = new TextMeshProUGUI[0];
    [Tooltip("One per pattern (TeamColorRules) and list: its button, the ring of the one worn, the lock of one that cannot be chosen, its colours.")]
    public Button[] choices = new Button[0];
    public GameObject[] marks = new GameObject[0];
    public GameObject[] locks = new GameObject[0];
    public Image[] fills = new Image[0];
    public Image[] fillStripes = new Image[0];
    public Color rowColor = new Color(0.16f, 0.25f, 0.27f, 1f);
    public Color openColor = new Color(0.09f, 0.39f, 0.44f, 1f);

    // The team whose list is open.
    private int _team = ListClosed;
    private bool _listShown;
    private bool _umpire;

    void Start()
    {
        if (teamNames != null) teamNames.AddChangeListener((UdonBehaviour)(Component)this);
        Draw(_umpire);
    }

    public void _OnTeamNamesChanged() { Draw(_umpire); }
    public void _OnTextsChanged() { Draw(_umpire); }

    public int GetOpenTeam() { return _team; }

    // A team's swatch opens its list, or closes it.
    public void PressTeam(int team)
    {
        _team = team == _team || !RosterRules.ValidTeam(team) ? ListClosed : team;
        Draw(_umpire);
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

    // Can this pattern be chosen for the open list's team? Its own one is marked instead.
    public static bool CanChoose(int pattern, int own, int other) { return pattern != own && TeamColorRules.CanMeet(pattern, other); }

#if VVBC_PROFILING
    public void Draw(bool umpire)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_Draw(umpire);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_Draw(bool umpire)
#else
    public void Draw(bool umpire)
#endif
    {
        _umpire = umpire;
        if (!umpire) _team = ListClosed;
        bool open = _team != ListClosed;
        if (open != _listShown) _ShowList();
        for (int i = 0; i < rows.Length; i++) if (rows[i] != null) rows[i].interactable = umpire;
        if (teamNames == null) return;
        int away = teamNames.GetTeamColor(RosterRules.TeamAway);
        int home = teamNames.GetTeamColor(RosterRules.TeamHome);
        for (int i = 0; i < swatches.Length; i++) DrawSwatch(i, i % 2 == RosterRules.TeamHome ? home : away);
        for (int i = 0; i < rowTexts.Length; i++)
            if (rowTexts[i] != null) rowTexts[i].text = texts[TextColor + (i == RosterRules.TeamHome ? home : away)];
        for (int i = 0; i < rowFills.Length; i++) if (rowFills[i] != null) rowFills[i].color = i == _team ? openColor : rowColor;
        if (!open) return;
        string title = string.Format(texts[TextTitle], teamNames.GetTeamName(_team));
        for (int i = 0; i < titles.Length; i++) if (titles[i] != null) titles[i].text = title;
        int own = _team == RosterRules.TeamHome ? home : away;
        int other = _team == RosterRules.TeamHome ? away : home;
        for (int i = 0; i < choices.Length; i++)
        {
            int pattern = i % TeamColorRules.PatternCount;
            bool free = CanChoose(pattern, own, other) || pattern == own;
            if (choices[i] != null) choices[i].interactable = free;
            _ShowMark(i, pattern == own, !free);
        }
    }

    // SetActive in a method of its own (docs/development/tsharp-performance.md).
    public void _ShowMark(int i, bool worn, bool locked)
    {
        if (i < marks.Length && marks[i] != null && marks[i].activeSelf != worn) marks[i].SetActive(worn);
        if (i < locks.Length && locks[i] != null && locks[i].activeSelf != locked) locks[i].SetActive(locked);
    }

    // Opens or closes the lists in the place of what is behind them.
    public void _ShowList()
    {
        _listShown = !_listShown;
        for (int i = 0; i < behind.Length; i++) if (behind[i] != null) behind[i].SetActive(!_listShown);
        for (int i = 0; i < lists.Length; i++) if (lists[i] != null) lists[i].SetActive(_listShown);
    }

    private void DrawSwatch(int at, int pattern)
    {
        if (pattern >= fills.Length || fills[pattern] == null) return;
        if (swatches[at] != null) swatches[at].color = fills[pattern].color;
        if (at < stripes.Length && stripes[at] != null && pattern < fillStripes.Length) stripes[at].color = fillStripes[pattern].color;
    }
}
