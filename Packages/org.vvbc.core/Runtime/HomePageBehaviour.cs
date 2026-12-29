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

    public void _OnPageShown()
    {
        _shown = true;
        Refresh();
    }

    public void _OnPageHidden() { _shown = false; }
    public bool IsShown() { return _shown; }

    public void _OnTextsChanged() { Refresh(); }
    public void _OnMatchChanged() { ScheduleDraw(); }
    public void _OnRosterChanged() { ScheduleDraw(); }
    public void _OnAuthorityChanged() { ScheduleDraw(); }
    public void _OnPerksChanged() { ScheduleDraw(); }
    public void _OnPerkStatsChanged() { }

    private void ScheduleDraw()
    {
        if (!_shown || _drawDue) return;
        _drawDue = true;
        SendCustomEventDelayedFrames(nameof(_DrawChanges), 1);
    }

    public void _DrawChanges()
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
