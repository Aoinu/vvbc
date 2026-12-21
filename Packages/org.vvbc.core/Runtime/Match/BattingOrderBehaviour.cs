using TMPro;
using Tsukimi;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.Udon;

public enum BattingOrderTeam
{
    Away = RosterRules.TeamAway,
    Home = RosterRules.TeamHome
}

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class BattingOrderBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "BattingOrderBehaviour", "none" };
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
    public MatchControllerBehaviour match;
    public RosterManagerBehaviour roster;
    [HideInInspector] public BattingOrderTeam team;
    [Tooltip("Optional display name. Blank uses AWAY or HOME for the selected team.")]
    public string teamName = "";

    [Header("Appearance")]
    public Color backgroundColor = new Color(10f / 255f, 19f / 255f, 27f / 255f);
    public Color rowColor = new Color(16f / 255f, 30f / 255f, 41f / 255f);
    public Color alternateRowColor = new Color(23f / 255f, 41f / 255f, 54f / 255f);
    public Color textColor = new Color(244f / 255f, 248f / 255f, 250f / 255f);
    public Color positionColor = new Color(175f / 255f, 193f / 255f, 205f / 255f);
    public Color batterColor = new Color(1f, 211f / 255f, 110f / 255f);
    public Color lineColor = new Color(54f / 255f, 79f / 255f, 94f / 255f);
    [Min(1f)] public float teamFontSize = 88f;
    [Min(1f)] public float numberFontSize = 36f;
    [Min(1f)] public float playerFontSize = 39f;
    [Min(1f)] public float positionFontSize = 34f;

    [Header("Elements")]
    public Image background;
    public Image headerBackground;
    public Image headerLine;
    public TextMeshProUGUI teamLabel;
    public Image[] rowBackgrounds = new Image[RosterRules.OrderCount];
    public Image[] indicators = new Image[RosterRules.OrderCount];
    public TextMeshProUGUI[] orderNumbers = new TextMeshProUGUI[RosterRules.OrderCount];
    public TextMeshProUGUI[] playerNames = new TextMeshProUGUI[RosterRules.OrderCount];
    public TextMeshProUGUI[] positions = new TextMeshProUGUI[RosterRules.OrderCount];

    private int _activeRow = -2;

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
        ApplyStyle();
        UdonBehaviour self = (UdonBehaviour)(Component)this;
        if (match != null) match.AddDeferredChangeListener(self, true);
        if (roster != null) roster.AddChangeListener(self);
        _OnRosterChanged();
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
        for (int row = 0; row < RosterRules.OrderCount; row++)
        {
            int order = row + RosterRules.FirstOrder;
            int playerId = ready ? roster.GetPlayerAtOrder((int)team, order) : RosterRules.NoPlayer;
            int role = playerId > 0 ? roster.GetRoleAtOrder((int)team, order) : RosterRules.NotRegistered;
            ShowRow(row, playerId > 0 ? PlayerName(playerId) : "", role);
        }
        _OnMatchChanged();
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

#if VVBC_PROFILING
    public void _OnMatchChanged()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnMatchChanged();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnMatchChanged()
#else
    public void _OnMatchChanged()
#endif
    {
        int row = -1;
        if (match != null && roster != null && match.IsMatchReady() && roster.IsRosterReady())
        {
            int displayTeam = (int)team;
            int cursorRow = match.GetCursor(displayTeam);
            int cursorBatter = RosterRules.ValidRow(cursorRow) ? roster.GetPlayerAtOrder(displayTeam, cursorRow + RosterRules.FirstOrder) : RosterRules.NoPlayer;
            int batter = ActiveBatter(match.GetOffenseTeam(), displayTeam, match.GetShownBatterId(), cursorBatter);
            if (batter > 0 && batter == cursorBatter) row = cursorRow;
            else if (batter > 0)
            {
                for (int order = RosterRules.FirstOrder; order <= RosterRules.LastOrder; order++)
                {
                    if (roster.GetPlayerAtOrder(displayTeam, order) != batter) continue;
                    row = order - RosterRules.FirstOrder;
                    break;
                }
            }
        }
        ShowActiveRow(row);
    }

    // The batter this team's board highlights, in every phase, live or not: the offense's shown
    // batter while a plate appearance is in progress, otherwise the player in the team's order
    // cursor row (the batter up or next up; the defense's leads off its next half-inning). An empty
    // cursor row highlights nothing, so the umpire sees that the order needs closing up.
    public static int ActiveBatter(int offenseTeam, int displayTeam, int shownBatterId, int cursorBatterId)
    {
        if (offenseTeam == displayTeam && shownBatterId > 0) return shownBatterId;
        return cursorBatterId > 0 ? cursorBatterId : 0;
    }

    public static string DisplayTeamName(BattingOrderTeam displayTeam, string name)
    {
        if (!string.IsNullOrEmpty(name)) return name;
        return displayTeam == BattingOrderTeam.Home ? "HOME" : "AWAY";
    }

    public void ApplyStyle()
    {
        if (background != null) background.color = backgroundColor;
        if (headerBackground != null) headerBackground.color = rowColor;
        if (headerLine != null) headerLine.color = lineColor;
        if (teamLabel != null)
        {
            teamLabel.color = textColor;
            teamLabel.fontSizeMax = teamFontSize;
            SetText(teamLabel, DisplayTeamName(team, teamName));
        }
        for (int row = 0; row < RosterRules.OrderCount; row++)
        {
            if (rowBackgrounds[row] != null) rowBackgrounds[row].color = row % 2 == 0 ? rowColor : alternateRowColor;
            if (indicators[row] != null) indicators[row].color = batterColor;
            if (orderNumbers[row] != null) orderNumbers[row].fontSize = numberFontSize;
            if (playerNames[row] != null) playerNames[row].fontSizeMax = playerFontSize;
            if (positions[row] != null) positions[row].fontSize = positionFontSize;
        }
    }

    public void ShowRow(int row, string playerName, int role)
    {
        SetText(playerNames[row], playerName);
        SetText(positions[row], RosterRules.RoleName(role));
    }

    public void ShowActiveRow(int row)
    {
        if (row == _activeRow) return;
        if (_activeRow == -2)
        {
            for (int i = 0; i < RosterRules.OrderCount; i++) SetRowHighlight(i, i == row);
        }
        else
        {
            if (_activeRow >= 0) SetRowHighlight(_activeRow, false);
            if (row >= 0) SetRowHighlight(row, true);
        }
        _activeRow = row;
    }

    private void SetRowHighlight(int row, bool active)
    {
        SetColor(orderNumbers[row], active ? batterColor : textColor);
        SetColor(playerNames[row], active ? batterColor : textColor);
        SetColor(positions[row], active ? batterColor : positionColor);
        Image indicator = indicators[row];
        if (indicator != null && indicator.enabled != active) indicator.enabled = active;
    }

    private void SetColor(TextMeshProUGUI label, Color color)
    {
        if (label != null && label.color != color) label.color = color;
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
