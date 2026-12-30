using TMPro;
using Tsukimi;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.Udon;

// The Home page of the VVBC Main Menu (docs/development/menu.md, "Home"): cards that open the
// other pages. Which cards are large follows what the player can do now: practice, joining the
// match, or getting ready once they have a place in it. Shows only, nothing synced; drawn while the
// page is shown, once in the frame after any number of changes.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class HomePageBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "HomePageBehaviour", "none" };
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
    public const int LayoutPractice = 0;
    public const int LayoutMatch = 1;
    public const int LayoutReady = 2;
    // The positions a field shows: P, C, 1B, 2B, 3B, SS, LF, CF, RF (the DH has no place on it).
    public const int FieldRoles = 9;

    [Header("Match (wired by the menu's Connect)")]
    public MatchControllerBehaviour match;
    public RosterManagerBehaviour roster;
    public ProductionMatchOperatorAuthorityBehaviour authority;
    public GloveStylePageBehaviour gloveStyle;

    [Header("Layouts (practice, match, registered)")]
    public GameObject[] layouts = new GameObject[0];

    [Header("Joining a match")]
    [Tooltip("Places left, or the player's own place (the practice and match layouts).")]
    public TextMeshProUGUI[] openTexts = new TextMeshProUGUI[0];
    [Tooltip("The match layout's large card: grey while PLAY locks the roster.")]
    public Image joinFill, joinFrame, joinIcon;
    public TextMeshProUGUI joinTitle;
    [Tooltip("The lock and its line, in place of the places left.")]
    public GameObject joinLocked;
    [Tooltip("The player's place in the registered layout.")]
    public TextMeshProUGUI placeText;
    [Tooltip("Away then Home on the practice layout, the same on the match layout (team * 9 + position), then the player's team on the registered one.")]
    public Image[] dots = new Image[0];

    [Header("Values (one entry per card that shows them)")]
    public TextMeshProUGUI[] umpireTexts = new TextMeshProUGUI[0];
    public TextMeshProUGUI[] pitchCountTexts = new TextMeshProUGUI[0];
    public TextMeshProUGUI[] perkCostTexts = new TextMeshProUGUI[0];
    [Tooltip("The registered layout's Perk card: why the build is not in force.")]
    public TextMeshProUGUI perkStateText;
    [Tooltip("The registered layout's pitch card: the types that can be thrown.")]
    public TextMeshProUGUI pitchListText;
    public TextMeshProUGUI gloveText;

    [Header("Look")]
    public Color cardColor = new Color(0.145f, 0.165f, 0.188f, 1f);
    public Color lineColor = new Color(0.227f, 0.255f, 0.286f, 1f);
    public Color mainColor = new Color(0.067f, 0.318f, 0.361f, 1f);
    public Color accentColor = new Color(0.169f, 0.671f, 0.761f, 1f);
    public Color textColor = new Color(0.929f, 0.949f, 0.957f, 1f);
    public Color quietColor = new Color(0.663f, 0.718f, 0.749f, 1f);
    public Color offColor = new Color(0.498f, 0.549f, 0.580f, 1f);
    public Color badColor = new Color(1f, 0.561f, 0.518f, 1f);
    public Color openColor = Color.white;
    public Color takenColor = new Color(0.200f, 0.239f, 0.278f, 1f);
    public Color mineColor = new Color(1f, 0.827f, 0.427f, 1f);

    private PlayerPerkBehaviour _perks;
    private int _searches;
    private bool _shown, _drawDue;

    void Start()
    {
        UdonBehaviour self = (UdonBehaviour)(Component)this;
        if (match != null) match.AddChangeListener(self);
        if (roster != null) roster.AddChangeListener(self);
        if (authority != null) authority.AddChangeListener(self);
        FindPerks();
    }

    // The local PlayerObject can appear after the menu starts: retry once a second for a while.
    public void FindPerks()
    {
        if (_perks != null) return;
        _perks = PerkLookup.Local();
        if (_perks != null)
        {
            _perks.AddChangeListener((UdonBehaviour)(Component)this);
            ScheduleDraw();
            return;
        }
        if (_searches++ < 60) SendCustomEventDelayedSeconds(nameof(FindPerks), 1f);
    }

    // ---- Menu, and the changes it follows ----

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
        Refresh();
    }

#if VVBC_PROFILING
    public void _OnPageHidden() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnPageHidden(); VvbcEnd(vvbcStart); } private void VvbcBodyU_OnPageHidden() { _shown = false; }
#else
    public void _OnPageHidden() { _shown = false; }
#endif
    public bool IsShown() { return _shown; }

#if VVBC_PROFILING
    public void _OnTextsChanged() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnTextsChanged(); VvbcEnd(vvbcStart); } private void VvbcBodyU_OnTextsChanged() { Refresh(); }
#else
    public void _OnTextsChanged() { Refresh(); }
#endif
#if VVBC_PROFILING
    public void _OnMatchChanged() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnMatchChanged(); VvbcEnd(vvbcStart); } private void VvbcBodyU_OnMatchChanged() { ScheduleDraw(); }
#else
    public void _OnMatchChanged() { ScheduleDraw(); }
#endif
#if VVBC_PROFILING
    public void _OnRosterChanged() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnRosterChanged(); VvbcEnd(vvbcStart); } private void VvbcBodyU_OnRosterChanged() { ScheduleDraw(); }
#else
    public void _OnRosterChanged() { ScheduleDraw(); }
#endif
#if VVBC_PROFILING
    public void _OnAuthorityChanged() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnAuthorityChanged(); VvbcEnd(vvbcStart); } private void VvbcBodyU_OnAuthorityChanged() { ScheduleDraw(); }
#else
    public void _OnAuthorityChanged() { ScheduleDraw(); }
#endif
#if VVBC_PROFILING
    public void _OnPerksChanged() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnPerksChanged(); VvbcEnd(vvbcStart); } private void VvbcBodyU_OnPerksChanged() { ScheduleDraw(); }
#else
    public void _OnPerksChanged() { ScheduleDraw(); }
#endif
    public void _OnPerkStatsChanged() { }

    private void ScheduleDraw()
    {
        if (!_shown || _drawDue) return;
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

    // ---- Rules (tested) ----

    public static int LayoutFor(bool matchMode, bool hasPlace)
    {
        if (!matchMode) return LayoutPractice;
        return hasPlace ? LayoutReady : LayoutMatch;
    }

    // "Home P · 4": a pitcher the DH bats for has no order.
    public string PlaceName(int team, int role, int order)
    {
        string place = (team == RosterRules.TeamAway ? "Away " : "Home ") + RosterRules.RoleName(role);
        return order > 0 ? string.Format(texts[TextPlace], place, order) : place;
    }

    // ---- Drawing ----

    private void Refresh()
    {
        if (!_shown) return;
        VRCPlayerApi local = Networking.LocalPlayer;
        int localId = Utilities.IsValid(local) ? local.playerId : RosterRules.NoPlayer;
        bool matchMode = match != null && match.IsMatchReady() && match.GetFieldMode() == MatchRules.FieldMatch;
        bool ready = roster != null && roster.IsRosterReady();
        int team = ready ? roster.GetTeamOfPlayer(localId) : -1;
        bool hasPlace = RosterRules.ValidTeam(team);
        int layout = LayoutFor(matchMode, hasPlace);
        ShowLayout(layout);
        string place = hasPlace ? PlaceName(team, roster.GetRoleOfPlayer(localId), roster.GetOrderOfPlayer(localId)) : "";
        SetText(placeText, place);
        int open = 0;
        for (int t = 0; t < RosterRules.TeamCount; t++) open += DrawTeam(t, layout, ready, localId, team);
        string left = !ready ? "" : hasPlace ? place : string.Format(texts[TextOpen], open);
        for (int i = 0; i < openTexts.Length; i++) SetText(openTexts[i], left);
        DrawJoin(ready && roster.IsLiveLocked());
        DrawUmpire();
        DrawPerks();
        SetText(gloveText, gloveStyle != null ? gloveStyle.WornName() : "");
    }

    // The dots of a team on the layout shown. The team's places left, the DH's included.
    private int DrawTeam(int team, int layout, bool ready, int localId, int localTeam)
    {
        int open = 0;
        int first = layout == LayoutPractice ? team * FieldRoles : layout == LayoutMatch ? (RosterRules.TeamCount + team) * FieldRoles :
            team == localTeam ? 2 * RosterRules.TeamCount * FieldRoles : -1;
        for (int role = 0; role < RosterRules.RoleCount; role++)
        {
            int player = ready ? roster.GetPlayerAtRole(team, role) : RosterRules.NoPlayer;
            if (player == RosterRules.NoPlayer) open++;
            int at = first + role;
            if (first < 0 || role >= FieldRoles || at >= dots.Length || dots[at] == null) continue;
            bool mine = player != RosterRules.NoPlayer && player == localId;
            dots[at].transform.parent.localScale = mine ? Vector3.one * 1.4f : Vector3.one;
            dots[at].color = mine ? mineColor : player != RosterRules.NoPlayer ? takenColor : openColor;
        }
        return open;
    }

    private void DrawJoin(bool locked)
    {
        if (joinFill != null) joinFill.color = locked ? cardColor : mainColor;
        if (joinFrame != null) joinFrame.color = locked ? lineColor : accentColor;
        if (joinIcon != null) joinIcon.color = locked ? offColor : Color.white;
        if (joinTitle != null) joinTitle.color = locked ? offColor : Color.white;
        if (openTexts.Length > LayoutMatch && openTexts[LayoutMatch] != null) openTexts[LayoutMatch].color = locked ? Color.clear : textColor;
        ShowJoinLocked(locked);
    }

    private void DrawUmpire()
    {
        string name = "";
        if (authority != null && authority.IsReady())
        {
            VRCPlayerApi umpire = VRCPlayerApi.GetPlayerById(authority.GetUmpireId());
            name = Utilities.IsValid(umpire) ? umpire.displayName : "";
        }
        for (int i = 0; i < umpireTexts.Length; i++) SetText(umpireTexts[i], name);
    }

    private void DrawPerks()
    {
        if (_perks == null) return;
        int slots = _perks.GetPitchSlotCount(), usable = _perks.GetUsableRepertoireCount();
        for (int i = 0; i < pitchCountTexts.Length; i++) SetText(pitchCountTexts[i], usable + " / " + slots);
        string types = "";
        for (int i = 0; i < usable; i++) types += (i > 0 ? " \u30fb " : "") + PitchRepertoire.ShortName(_perks.GetRepertoireType(i));
        SetText(pitchListText, types);
        int spent = _perks.GetSpentPoints(), earned = _perks.GetEarnedPoints();
        bool valid = _perks.IsBuildValid();
        for (int i = 0; i < perkCostTexts.Length; i++)
        {
            SetText(perkCostTexts[i], spent + " / " + earned);
            if (perkCostTexts[i] != null) perkCostTexts[i].color = valid ? quietColor : badColor;
        }
        if (perkStateText == null) return;
        perkStateText.text = valid ? spent + " / " + earned : spent > earned ? string.Format(texts[TextOffShort], spent - earned) : texts[TextOff];
        perkStateText.color = valid ? quietColor : badColor;
    }

    // Small methods for the side effects: SetActive saves every local of the method that calls it.
    public void ShowLayout(int layout)
    {
        for (int i = 0; i < layouts.Length; i++)
            if (layouts[i] != null && layouts[i].activeSelf != (i == layout)) layouts[i].SetActive(i == layout);
    }

    public void ShowJoinLocked(bool on)
    {
        if (joinLocked != null && joinLocked.activeSelf != on) joinLocked.SetActive(on);
    }

    private static void SetText(TextMeshProUGUI text, string value)
    {
        if (text != null) text.text = value;
    }
}
