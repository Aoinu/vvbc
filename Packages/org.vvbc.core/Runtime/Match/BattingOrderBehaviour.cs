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
    // Runtime profiling (docs/development/runtime-profiling.md). T# cannot share a helper type across
    // module folders, so every profiled Behaviour carries this same block; keep the copies identical.
    // _vvbcNames: component, sync mode, then the events by VvbcBegin index. _vvbcStats: [0] period start,
    // [1] next flush, [2] requests, [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes,
    // then calls, samples, summed seconds and max seconds per event.
    private string[] _vvbcNames = { "BattingOrderBehaviour", "none", "Start", "_OnRosterChanged", "OnPlayerJoined", "_OnMatchChanged" };
    private double[] _vvbcStats = new double[8 + 4 * 4];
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
        double vvbcStart = VvbcBegin(0, false);
        VvbcBody_Start();
        VvbcEnd(0, vvbcStart);
    }
    private void VvbcBody_Start()
#else
    void Start()
#endif
    {
        ApplyStyle();
        UdonBehaviour self = (UdonBehaviour)(Component)this;
        if (match != null) match.AddChangeListener(self);
        if (roster != null) roster.AddChangeListener(self);
        _OnRosterChanged();
    }

#if VVBC_PROFILING
    public void _OnRosterChanged()
    {
        double vvbcStart = VvbcBegin(1, false);
        VvbcBodyU_OnRosterChanged();
        VvbcEnd(1, vvbcStart);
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
        double vvbcStart = VvbcBegin(2, false);
        VvbcBody_OnPlayerJoined(player);
        VvbcEnd(2, vvbcStart);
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
        double vvbcStart = VvbcBegin(3, false);
        VvbcBodyU_OnMatchChanged();
        VvbcEnd(3, vvbcStart);
    }
    private void VvbcBodyU_OnMatchChanged()
#else
    public void _OnMatchChanged()
#endif
    {
        int row = -1;
        if (match != null && roster != null && match.IsMatchReady() && roster.IsRosterReady())
        {
            int batter = ActiveBatter(match.GetPhase(), match.GetOffenseTeam(), (int)team, match.GetBatterId());
            if (batter > 0)
            {
                for (int order = RosterRules.FirstOrder; order <= RosterRules.LastOrder; order++)
                {
                    if (roster.GetPlayerAtOrder((int)team, order) != batter) continue;
                    row = order - RosterRules.FirstOrder;
                    break;
                }
            }
        }
        ShowActiveRow(row);
    }

    public static int ActiveBatter(int phase, int offenseTeam, int displayTeam, int batterId)
    {
        return phase == MatchRules.PhaseInProgress && offenseTeam == displayTeam && batterId > 0 ? batterId : 0;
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
