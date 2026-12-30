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
    [Tooltip("Optional display name. Blank uses the synced team name, or AWAY / HOME without one.")]
    public string teamName = "";
    [Tooltip("Synced team names (MatchTeamMetadataBehaviour on the MatchManager), shown while Team Name is blank.")]
    public MatchTeamMetadataBehaviour teamNames;
    [Tooltip("The team colours: the lit batter row and the pitcher's row. Unset = the colours below.")]
    public StadiumColorsBehaviour colors;

    [Header("Appearance")]
    public Color backgroundColor = new Color(10f / 255f, 19f / 255f, 27f / 255f);
    public Color rowColor = new Color(16f / 255f, 30f / 255f, 41f / 255f);
    public Color alternateRowColor = new Color(23f / 255f, 41f / 255f, 54f / 255f);
    public Color textColor = new Color(244f / 255f, 248f / 255f, 250f / 255f);
    public Color positionColor = new Color(175f / 255f, 193f / 255f, 205f / 255f);
    public Color numberColor = new Color(244f / 255f, 248f / 255f, 250f / 255f);
    [Tooltip("The indicator of the lit batter row: a bar, or a surface behind the row's texts where the scene sizes it so.")]
    public Color batterColor = new Color(1f, 211f / 255f, 110f / 255f);
    [Tooltip("The texts of the lit batter row.")]
    public Color batterTextColor = new Color(1f, 211f / 255f, 110f / 255f);
    [Tooltip("The indicator of the lit pitcher row.")]
    public Color pitcherColor = new Color(109f / 255f, 217f / 255f, 245f / 255f);
    [Tooltip("The label P, and the other texts of the lit pitcher row.")]
    public Color pitcherTextColor = new Color(109f / 255f, 217f / 255f, 245f / 255f);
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
    [Tooltip("Optional: a mark in the team's colour.")]
    public Image teamMark;
    public Image[] rowBackgrounds = new Image[RosterRules.OrderCount];
    public Image[] indicators = new Image[RosterRules.OrderCount];
    public TextMeshProUGUI[] orderNumbers = new TextMeshProUGUI[RosterRules.OrderCount];
    public TextMeshProUGUI[] playerNames = new TextMeshProUGUI[RosterRules.OrderCount];
    public TextMeshProUGUI[] positions = new TextMeshProUGUI[RosterRules.OrderCount];

    [Header("Pitcher row (the P bats in no row behind a DH)")]
    public Image pitcherBackground;
    public Image pitcherIndicator;
    public TextMeshProUGUI pitcherLabel;
    public TextMeshProUGUI pitcherName;
    [Tooltip("Pitches thrown this match.")]
    public TextMeshProUGUI pitcherPitches;

    private int _activeRow = -2;
    private int _pitcherId;
    private int _pitches = -2;          // shown now, -1 none
    private int _pitcherLit = -1;       // shown now, -1 not drawn yet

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
        ApplyStyle();
        if (match != null) match.AddDeferredChangeListener(self, true);
        if (roster != null) roster.AddChangeListener(self);
        if (teamNames != null) teamNames.AddChangeListener(self);
        _OnRosterChanged();
    }

    // The synced team names changed (the umpire console).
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

    // The team colours changed (StadiumColorsBehaviour).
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
        for (int row = 0; row < RosterRules.OrderCount; row++)
        {
            int order = row + RosterRules.FirstOrder;
            int playerId = ready ? roster.GetPlayerAtOrder((int)team, order) : RosterRules.NoPlayer;
            int role = playerId > 0 ? roster.GetRoleAtOrder((int)team, order) : RosterRules.NotRegistered;
            ShowRow(row, playerId > 0 ? PlayerName(playerId) : "", role);
        }
        int pitcher = ready ? roster.GetPlayerAtRole((int)team, RosterRules.RoleP) : RosterRules.NoPlayer;
        _pitcherId = pitcher > 0 ? pitcher : 0;
        SetText(pitcherName, _pitcherId > 0 ? PlayerName(_pitcherId) : "");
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
        int pitches = -1;
        bool inField = false;
        if (match != null && roster != null && match.IsMatchReady() && roster.IsRosterReady())
        {
            int displayTeam = (int)team;
            int offense = match.GetOffenseTeam();
            inField = PitcherInField(offense, displayTeam, _pitcherId);
            if (_pitcherId > 0) pitches = match.GetPitchCount(_pitcherId);
            int cursorRow = match.GetCursor(displayTeam);
            int cursorBatter = RosterRules.ValidRow(cursorRow) ? roster.GetPlayerAtOrder(displayTeam, cursorRow + RosterRules.FirstOrder) : RosterRules.NoPlayer;
            int batter = ActiveBatter(offense, displayTeam, match.GetShownBatterId(), cursorBatter);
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
        ShowPitcher(pitches, inField);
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

    // The P's row is lit while the team is in the field, live or not (as ActiveBatter).
    public static bool PitcherInField(int offenseTeam, int displayTeam, int pitcherId) { return pitcherId > 0 && offenseTeam != displayTeam; }

    // The title: the board's own name, then the synced one, then the side.
    public static string DisplayTeamName(BattingOrderTeam displayTeam, string name, string syncedName)
    {
        if (!string.IsNullOrEmpty(name)) return name;
        if (!string.IsNullOrEmpty(syncedName)) return syncedName;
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
            ShowTitle();
        }
        for (int row = 0; row < RosterRules.OrderCount; row++)
        {
            if (rowBackgrounds[row] != null) rowBackgrounds[row].color = row % 2 == 0 ? rowColor : alternateRowColor;
            if (orderNumbers[row] != null) orderNumbers[row].fontSize = numberFontSize;
            if (playerNames[row] != null) playerNames[row].fontSizeMax = playerFontSize;
            if (positions[row] != null) positions[row].fontSize = positionFontSize;
        }
        ApplyTeamColors();
        if (pitcherLabel != null)
        {
            pitcherLabel.color = pitcherTextColor;
            pitcherLabel.fontSize = numberFontSize;
        }
        if (pitcherName != null) pitcherName.fontSizeMax = playerFontSize;
        if (pitcherPitches != null) pitcherPitches.fontSize = positionFontSize;
    }

    private void ApplyTeamColors()
    {
        int at = (int)team * TeamColorRules.RoleCount;
        Color batter = colors != null ? colors.shown[at + TeamColorRules.RoleAccent] : batterColor;
        for (int row = 0; row < indicators.Length; row++) if (indicators[row] != null) indicators[row].color = batter;
        if (teamMark != null && colors != null) teamMark.color = colors.shown[at + TeamColorRules.RoleRow];
        if (pitcherBackground != null) pitcherBackground.color = colors != null ? colors.shown[at + TeamColorRules.RoleRowQuiet] : alternateRowColor;
        if (pitcherIndicator != null) pitcherIndicator.color = colors != null ? colors.shown[at + TeamColorRules.RoleRow] : pitcherColor;
    }

    private void ShowTitle()
    {
        SetText(teamLabel, DisplayTeamName(team, teamName, teamNames != null ? teamNames.GetTeamName((int)team) : ""));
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

    // pitches: thrown by the P this match, below zero without a P or a match.
    public void ShowPitcher(int pitches, bool inField)
    {
        if (pitches != _pitches)
        {
            _pitches = pitches;
            SetText(pitcherPitches, pitches >= 0 ? pitches.ToString() : "");
        }
        int lit = inField ? 1 : 0;
        if (lit == _pitcherLit) return;
        _pitcherLit = lit;
        SetColor(pitcherName, inField ? pitcherTextColor : textColor);
        SetColor(pitcherPitches, inField ? pitcherTextColor : positionColor);
        if (pitcherIndicator != null && pitcherIndicator.enabled != inField) pitcherIndicator.enabled = inField;
    }

    private void SetRowHighlight(int row, bool active)
    {
        SetColor(orderNumbers[row], active ? batterTextColor : numberColor);
        SetColor(playerNames[row], active ? batterTextColor : textColor);
        SetColor(positions[row], active ? batterTextColor : positionColor);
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
