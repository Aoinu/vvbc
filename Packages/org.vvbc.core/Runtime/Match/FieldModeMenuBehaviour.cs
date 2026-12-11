using TMPro;
using Tsukimi;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.Udon;

// The main menu's field-mode controls (docs/development/menu.md#practice): the Practice
// category's Settings tab (PRACTICE / MATCH, the current umpire, CLAIM / RELEASE and why a switch
// is not possible) and the overlays that cover the pages of the other mode (the Umpire page in
// practice mode, the batting pitcher and knock tabs in match mode). Local only: every switch and
// claim goes through the Umpire Console (UmpireConsoleBehaviour.RequestFieldMode, the authority
// press), which the field mode's rules stay with. Drawn on match and authority changes only,
// one frame later, so the console has taken the same change first.
//
// It is also the menu's mode route: on _UpdateMenuRoute it sets menuRouteKind (the kinds of
// VVBC.Menu.MenuMath) from the field mode, and in match mode shows the roster tab of the local
// player's team (else of the team that bats first) before the menu opens the Roster page.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class FieldModeMenuBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "FieldModeMenuBehaviour", "none" };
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
    // Route kinds (VVBC.Menu.MenuMath; that folder is not visible from here).
    public const int RoutePractice = 3;
    public const int RouteUmpire = 4;
    public const int RouteRoster = 5;

    [Header("Match (wired by the menu builder)")]
    public MatchControllerBehaviour match;
    public ProductionMatchOperatorAuthorityBehaviour authority;
    public UmpireConsoleBehaviour console;
    public RosterManagerBehaviour roster;
    public RosterPanelBehaviour rosterPanel;

    [Header("Settings tab")]
    public Button practiceButton;
    public Image practiceImage;
    public Button matchButton;
    public Image matchImage;
    public TextMeshProUGUI umpireText;
    public Button claimButton;
    public TextMeshProUGUI claimText;
    public TextMeshProUGUI reasonText;

    [Header("Overlays (one entry per overlay)")]
    public GameObject[] overlays = new GameObject[0];
    [Tooltip("The field mode each overlay covers its page in (MatchRules.FieldPractice / FieldMatch).")]
    public int[] overlayModes = new int[0];
    public Button[] overlaySwitchButtons = new Button[0];
    public Button[] overlayClaimButtons = new Button[0];
    public TextMeshProUGUI[] overlayClaimTexts = new TextMeshProUGUI[0];
    public TextMeshProUGUI[] overlayReasonTexts = new TextMeshProUGUI[0];

    [Header("AI fielders (team * 8 + role - 1: Away C .. RF, then Home)")]
    public Button[] aiButtons = new Button[0];
    public TextMeshProUGUI[] aiTexts = new TextMeshProUGUI[0];
    public Image[] aiImages = new Image[0];
    public Color aiEmptyColor = new Color(0.1f, 0.38f, 0.3f, 1f);
    public const int AiRoles = 8;

    public Color normalColor = new Color(0.16f, 0.22f, 0.28f, 1f);
    public Color selectedColor = new Color(0.12f, 0.55f, 0.85f, 1f);

    [Header("Menu route (read by the menu)")]
    public int menuRouteKind;

    private bool _registered, _refreshScheduled;

#if VVBC_PROFILING
    private void Start()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_Start();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_Start()
#else
    private void Start()
#endif
    {
        Register();
        Refresh();
    }

    private void Register()
    {
        if (_registered) return;
        _registered = true;
        UdonBehaviour self = (UdonBehaviour)(Component)this;
        if (match != null) match.AddChangeListener(self);
        if (authority != null) authority.AddChangeListener(self);
    }

#if VVBC_PROFILING
    public void _OnMatchChanged() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnMatchChanged(); VvbcEnd(vvbcStart); } private void VvbcBodyU_OnMatchChanged() { ScheduleRefresh(); }
#else
    public void _OnMatchChanged() { ScheduleRefresh(); }
#endif
#if VVBC_PROFILING
    public void _OnAuthorityChanged() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnAuthorityChanged(); VvbcEnd(vvbcStart); } private void VvbcBodyU_OnAuthorityChanged() { OnAuthorityChange(); }
#else
    public void _OnAuthorityChanged() { OnAuthorityChange(); }
#endif

    // Draw now, and again when the console's change notice (UMPIRE: new ← old) ends.
    private void OnAuthorityChange()
    {
        ScheduleRefresh();
        if (console != null) SendCustomEventDelayedSeconds(nameof(_Refresh), console.UmpireNoticeSeconds() + 0.1f);
    }

    // The Settings tab became visible: draw at once.
    public void _OnPageShown() { Refresh(); }
    public void _OnPageHidden() { }

    private void ScheduleRefresh()
    {
        if (_refreshScheduled) return;
        _refreshScheduled = true;
        SendCustomEventDelayedFrames(nameof(_Refresh), 1);
    }

#if VVBC_PROFILING
    public void _Refresh()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_Refresh();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_Refresh()
#else
    public void _Refresh()
#endif
    {
        _refreshScheduled = false;
        Refresh();
    }

    // ---- Presses ----

#if VVBC_PROFILING
    public void _SetPractice() { double vvbcStart = VvbcBegin(false); VvbcBodyU_SetPractice(); VvbcEnd(vvbcStart); } private void VvbcBodyU_SetPractice() { SetMode(MatchRules.FieldPractice); }
#else
    public void _SetPractice() { SetMode(MatchRules.FieldPractice); }
#endif
#if VVBC_PROFILING
    public void _SetMatch() { double vvbcStart = VvbcBegin(false); VvbcBodyU_SetMatch(); VvbcEnd(vvbcStart); } private void VvbcBodyU_SetMatch() { SetMode(MatchRules.FieldMatch); }
#else
    public void _SetMatch() { SetMode(MatchRules.FieldMatch); }
#endif

    // An overlay's switch: to the mode its page belongs to.
#if VVBC_PROFILING
    public void _SwitchMode()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_SwitchMode();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_SwitchMode()
#else
    public void _SwitchMode()
#endif
    {
        if (match == null || !match.IsMatchReady()) return;
        SetMode(match.GetFieldMode() == MatchRules.FieldMatch ? MatchRules.FieldPractice : MatchRules.FieldMatch);
    }

    private void SetMode(int mode)
    {
        if (console != null) console.RequestFieldMode(mode);
        Refresh();
    }

    // CLAIM (two presses), as the console's own authority button.
#if VVBC_PROFILING
    public void _Claim()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_Claim();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_Claim()
#else
    public void _Claim()
#endif
    {
        if (console == null) return;
        console.Press(UmpireConsoleBehaviour.ActAuthority, 0);
        // The console disarms or clears a claim after its timeout: draw that too.
        if (console.IsClaimPending()) SendCustomEventDelayedSeconds(nameof(_Refresh), console.ClaimTimeoutSeconds() + 0.1f);
        Refresh();
    }

    // ---- Menu route ----

#if VVBC_PROFILING
    public void _UpdateMenuRoute()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_UpdateMenuRoute();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_UpdateMenuRoute()
#else
    public void _UpdateMenuRoute()
#endif
    {
        menuRouteKind = RoutePractice;
        if (match == null || !match.IsMatchReady() || match.GetFieldMode() != MatchRules.FieldMatch) return;
        if (match.IsLocalUmpire())
        {
            menuRouteKind = RouteUmpire;
            return;
        }
        menuRouteKind = RouteRoster;
        VRCPlayerApi local = Networking.LocalPlayer;
        int team = roster != null && Utilities.IsValid(local) ? roster.GetTeamOfPlayer(local.playerId) : RosterRules.NotRegistered;
        if (rosterPanel != null) rosterPanel.SetTeam(RosterTeam(team));
    }

    // The roster tab shown in match mode: the player's team, else the team that bats first.
    public static int RosterTeam(int registeredTeam)
    {
        if (registeredTeam == RosterRules.TeamAway || registeredTeam == RosterRules.TeamHome) return registeredTeam;
        return RosterRules.TeamAway;
    }

    // ---- Display ----

    private void Refresh()
    {
        bool known = match != null && match.IsMatchReady();
        int mode = known ? match.GetFieldMode() : -1;
        string claim = console != null ? console.ClaimLabel() : "-";
        bool claimable = console != null && console.IsClaimable();
        string rejection = console != null ? console.LastRejectionText() : "";

        bool toPractice = console != null && console.CanSetFieldMode(MatchRules.FieldPractice);
        bool toMatch = console != null && console.CanSetFieldMode(MatchRules.FieldMatch);
        bool live = known && match.IsLive();
        bool inProgress = known && match.GetPhase() == MatchRules.PhaseInProgress;
        bool umpire = known && match.IsLocalUmpire();

        SetInteractable(practiceButton, toPractice);
        SetInteractable(matchButton, toMatch);
        SetColor(practiceImage, mode == MatchRules.FieldPractice ? selectedColor : normalColor);
        SetColor(matchImage, mode == MatchRules.FieldMatch ? selectedColor : normalColor);
        SetText(umpireText, console != null ? console.UmpireText() : "UMPIRE: -");
        SetInteractable(claimButton, claimable);
        SetText(claimText, claim);
        string reason = ReasonText(known, umpire, live, inProgress && mode == MatchRules.FieldMatch, rejection);
        SetText(reasonText, reason);

        bool canAi = console != null && console.CanSetAiField();
        int cells = aiTexts.Length;
        for (int team = 0; team * AiRoles < cells; team++)
        {
            int word = known ? match.GetAiFieldWord(team) : -1;
            for (int c = 0; c < AiRoles && team * AiRoles + c < cells; c++)
            {
                int i = team * AiRoles + c;
                int ai = word < 0 ? -1 : (word >> ((RosterRules.RoleC + c) * 2)) & 3;
                if (i < aiButtons.Length) SetInteractable(aiButtons[i], canAi);
                SetText(aiTexts[i], AiFieldLabel(ai));
                if (i < aiImages.Length)
                    SetColor(aiImages[i], ai == AiActorRules.FieldAlways ? selectedColor : ai == AiActorRules.FieldIfEmpty ? aiEmptyColor : normalColor);
            }
        }

        for (int i = 0; i < overlays.Length; i++)
        {
            int covers = i < overlayModes.Length ? overlayModes[i] : -1;
            bool show = known && mode == covers;
            if (overlays[i] != null && overlays[i].activeSelf != show) overlays[i].SetActive(show);
            if (!show) continue;
            bool canSwitch = covers == MatchRules.FieldMatch ? toPractice : toMatch;
            if (i < overlaySwitchButtons.Length) SetInteractable(overlaySwitchButtons[i], canSwitch);
            if (i < overlayClaimButtons.Length) SetInteractable(overlayClaimButtons[i], claimable);
            if (i < overlayClaimTexts.Length) SetText(overlayClaimTexts[i], claim);
            if (i < overlayReasonTexts.Length) SetText(overlayReasonTexts[i], reason);
        }
    }

    // A slot's AI field duty as its cell shows it.
    public static string AiFieldLabel(int mode)
    {
        if (mode == AiActorRules.FieldIfEmpty) return "IF EMPTY";
        if (mode == AiActorRules.FieldAlways) return "ALWAYS";
        if (mode == AiActorRules.FieldOff) return "OFF";
        return "-";
    }

    // Why the field mode cannot be switched now (empty when it can, or the last refusal).
    public static string ReasonText(bool known, bool umpire, bool live, bool matchInProgress, string rejection)
    {
        if (!known) return "SYNCING...";
        if (!umpire) return "UMPIRE AUTHORITY REQUIRED";
        if (live) return "BALL IS LIVE: CALL TIME FIRST";
        if (matchInProgress) return "MATCH IN PROGRESS: PRACTICE UNAVAILABLE";
        return rejection;
    }

    private static void SetInteractable(Button button, bool on)
    {
        if (button != null && button.interactable != on) button.interactable = on;
    }

    private static void SetColor(Image image, Color color)
    {
        if (image != null) image.color = color;
    }

    private static void SetText(TextMeshProUGUI text, string value)
    {
        if (text != null && text.text != value) text.text = value;
    }
}
