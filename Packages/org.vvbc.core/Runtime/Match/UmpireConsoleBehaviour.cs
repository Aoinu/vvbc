using TMPro;
using Tsukimi;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.Udon;

// The umpire console (docs/development/umpire-console.md): the Umpire page of the VVBC Main Menu, one screen for
// the umpire — the inning score with per-cell corrections, H / E / BB, both batting orders with
// the pitchers' counts, PLAY / TIME, the ball to the pitcher, the count lamps, the umpire
// authority, crowd effects, and the event log of the current play.
//
// Display and requests only: it owns no match data and syncs nothing. Every press sends one
// request at once (no edit buffer); the Owner of the MatchManager decides it (umpire, authority
// generation, revision, dead ball, ranges, duplicates). Requests wait in a small local queue and
// go one at a time, each based on the revision the previous answer produced, so fast presses
// are never lost to a stale revision; while one is on its way the status shows it, and a refused
// one shows the confirmed value again. Everything is redrawn from the components' events,
// never per frame.
//
// The menu tells it when the page is shown or hidden (_OnPageShown / _OnPageHidden): while
// hidden it draws nothing, but requests, answers, timeouts and the claim go on exactly as while
// shown; showing the page draws the current state once.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class UmpireConsoleBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "UmpireConsoleBehaviour", "none" };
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
    // Actions of UmpireConsoleButtonBehaviour (index meaning in brackets).
    public const int ActRunsPlus = 1;      // team * Innings + column
    public const int ActRunsMinus = 2;
    public const int ActSelectCell = 3;    // team * Innings + column: that inning, that team batting
    public const int ActStatPlus = 4;      // team * 3 + stat (H, E, BB)
    public const int ActStatMinus = 5;
    public const int ActTeamName = 6;      // team (input field)
    public const int ActOrderNumber = 7;   // team * 9 + row: the batter up / next up
    public const int ActOrderUp = 8;       // team * 9 + row
    public const int ActOrderDown = 9;
    public const int ActRowBase = 10;      // (team * 9 + row) * 3 + base - 1
    public const int ActPitchPlus = 11;    // team
    public const int ActPitchMinus = 12;
    public const int ActPlayTime = 13;
    public const int ActBallToPitcher = 14;
    public const int ActCountLamp = 15;    // 0..2 balls, 3..4 strikes, 5..6 outs
    public const int ActAuthority = 16;
    public const int ActEffect = 17;       // MatchPresentationBehaviour.Effect*
    public const int ActBaseIcon = 18;     // base 1..3
    public const int ActResetMatch = 19;
    public const int ActAiField = 20;      // team * 10 + role: the slot's AI field duty, to its next mode

    public const int Innings = 12;         // inning columns shown (the data keeps MatchRules.MaxInnings)
    public const int Rows = 9;
    public const int Lamps = 7;
    private const int MaxQueue = 8;

    [Header("References")]
    public MatchControllerBehaviour match;
    public ProductionMatchOperatorAuthorityBehaviour authority;
    public RosterManagerBehaviour roster;
    public MatchTeamMetadataBehaviour teamNames;
    public PlayEventLogSyncBehaviour eventLog;
    public MatchPresentationBehaviour presentation;
    [Tooltip("The umpire engine (its reviews of the play join the event log).")]
    public UmpireEngineBehaviour engine;

    [Header("Behaviour")]
    public int nameLimit = 16;
    [Tooltip("Seconds before a request without an answer is given up and the next one goes. Default 3.")]
    public float editTimeoutSeconds = 3f;
    [Tooltip("Seconds CONFIRM CLAIM waits for the second press, and CLAIMING… for the Ownership. Default 5.")]
    public float claimTimeoutSeconds = 5f;
    [Tooltip("Seconds the umpire line shows a change (UMPIRE: new ← old). Default 5.")]
    public float umpireNoticeSeconds = 5f;
    [Tooltip("Seconds the reset button stays armed for the confirming second press. Default 3.")]
    public float resetConfirmSeconds = 3f;

    [Header("Colors")]
    public Color lampBallColor = new Color(0.20f, 0.85f, 0.35f, 1f);
    public Color lampStrikeColor = new Color(1f, 0.80f, 0.15f, 1f);
    public Color lampOutColor = new Color(0.95f, 0.25f, 0.20f, 1f);
    public Color lampOffColor = new Color(0.18f, 0.22f, 0.26f, 1f);
    public Color baseOnColor = new Color(1f, 0.83f, 0.43f, 1f);
    public Color baseVirtualColor = new Color(0.60f, 0.75f, 1f, 1f);
    public Color baseOffColor = new Color(0.25f, 0.30f, 0.35f, 1f);
    public Color cellColor = new Color(0.08f, 0.12f, 0.16f, 1f);
    public Color currentCellColor = new Color(0.15f, 0.31f, 0.38f, 1f);
    public Color currentRowColor = new Color(0.15f, 0.31f, 0.38f, 1f);
    public Color rowColor = new Color(0.08f, 0.12f, 0.16f, 1f);
    public Color playColor = new Color(0.15f, 0.55f, 0.25f, 1f);
    public Color timeColor = new Color(0.70f, 0.15f, 0.15f, 1f);
    public Color touchColor = new Color(0.45f, 0.90f, 0.45f, 1f);
    public Color releaseColor = new Color(1f, 0.80f, 0.30f, 1f);
    public Color tagColor = new Color(1f, 0.45f, 0.40f, 1f);
    public Color catchColor = new Color(0.45f, 0.75f, 1f, 1f);
    public Color rulingColor = new Color(0.95f, 0.95f, 0.95f, 1f);
    public Color reviewColor = new Color(0.95f, 0.45f, 0.95f, 1f);
    public Color warningColor = new Color(1f, 0.25f, 0.25f, 1f);

    [Header("Scoreboard (set by the prefab)")]
    public TextMeshProUGUI[] inningHeaders = new TextMeshProUGUI[Innings];
    [Tooltip("team * Innings + column")]
    public TextMeshProUGUI[] cellTexts = new TextMeshProUGUI[2 * Innings];
    public Image[] cellImages = new Image[2 * Innings];
    [Tooltip("Optional (the menu): one column per inning (header, both cells, the ± group), laid out by the current inning.")]
    public RectTransform[] inningColumns = new RectTransform[0];
    [Tooltip("team * Innings + column: the cells inside inningColumns, sized to what the ± group leaves.")]
    public RectTransform[] inningCellRects = new RectTransform[0];
    [Tooltip("column: the run ± buttons of that column, shown only in the current inning's column.")]
    public GameObject[] inningRunButtons = new GameObject[0];
    public float inningColumnsLeft;
    [Tooltip("Width shared by the shown inning columns (9, more in extra innings, at most 12).")]
    public float inningAreaWidth = 618f;
    public float currentInningColumnWidth = 120f;
    public float inningRunButtonsWidth = 44f;
    public TextMeshProUGUI[] runsTotals = new TextMeshProUGUI[2];
    [Tooltip("team * 3 + stat (H, E, BB)")]
    public TextMeshProUGUI[] statTexts = new TextMeshProUGUI[6];
    public TMP_InputField[] teamNameInputs = new TMP_InputField[2];
    public Image[] baseIcons = new Image[3];
    public TextMeshProUGUI statusText;
    public Button resetButton;
    public TextMeshProUGUI resetLabel;

    [Header("Orders (set by the prefab)")]
    public TextMeshProUGUI[] headerTeamTexts = new TextMeshProUGUI[2];
    public TextMeshProUGUI[] pitcherTexts = new TextMeshProUGUI[2];
    public TextMeshProUGUI[] pitchCountTexts = new TextMeshProUGUI[2];
    [Tooltip("team * 9 + row")]
    public TextMeshProUGUI[] orderNumberTexts = new TextMeshProUGUI[2 * Rows];
    public Image[] orderRowImages = new Image[2 * Rows];
    public TextMeshProUGUI[] orderNameTexts = new TextMeshProUGUI[2 * Rows];
    [Tooltip("(team * 9 + row) * 3 + base - 1")]
    public Image[] rowBaseImages = new Image[2 * Rows * 3];

    [Header("Centre (set by the prefab)")]
    public TextMeshProUGUI playTimeText;
    public Image playTimeImage;
    [Tooltip("0..2 balls, 3..4 strikes, 5..6 outs")]
    public Image[] lampImages = new Image[Lamps];
    public TextMeshProUGUI umpireNameText;
    public TextMeshProUGUI authorityText;

    [Header("Event log (set by the prefab; one entry per row)")]
    public TextMeshProUGUI[] logTimes = new TextMeshProUGUI[0];
    public TextMeshProUGUI[] logEvents = new TextMeshProUGUI[0];
    public TextMeshProUGUI[] logActors = new TextMeshProUGUI[0];
    public TextMeshProUGUI[] logTargets = new TextMeshProUGUI[0];

    [Header("Buttons by rule (set by the prefab)")]
    [Tooltip("Corrections: the umpire, the ball dead.")]
    public Button[] deadButtons = new Button[0];
    [Tooltip("Batting order moves: the umpire, the roster not locked.")]
    public Button[] orderMoveButtons = new Button[0];
    [Tooltip("Effects: the umpire, live or dead.")]
    public Button[] umpireButtons = new Button[0];
    public Button playTimeButton;
    public Button authorityButton;

    // ---- Local state ----
    private bool _registered;
    private readonly int[] _view = new int[MatchRules.Length];
    private readonly int[] _batters = new int[RosterRules.OrderTableLength];
    private readonly int[] _qOp = new int[MaxQueue];
    private readonly int[] _qA = new int[MaxQueue];
    private readonly int[] _qB = new int[MaxQueue];
    private readonly int[] _qC = new int[MaxQueue];
    private int _qHead;
    private int _qCount;
    private int _outstanding;
    private int _outstandingSerial;
    private int _answeredRevision;
    private int _lastRejection;
    private int _sendSerial;
    private bool _claimArmed;
    private float _claimArmedAt;
    private bool _claimPending;
    private float _claimSince;
    private int _noticeCount;
    // Notices still showing: each change adds one, its _NoticeEnd removes it (no clock read to draw).
    private int _noticesShown;
    private bool _resetArmed;
    private float _resetArmedAt;
    private int _pressCount;
    private int _sentCount;

    public int GetQueuedCount() { return _qCount; }
    public int GetOutstandingSequence() { return _outstanding; }
    public int GetLastRejection() { return _lastRejection; }
    public int GetSentCount() { return _sentCount; }
    // Armed for the confirming press, or claimed and waiting for the Ownership.
    public bool IsClaimPending() { return _claimArmed || _claimPending; }
    public bool IsClaimArmed() { return _claimArmed; }
    public bool IsVisible() { return _visible; }
    public int GetDrawCount() { return _drawCount; }

    // Drawn only while visible (the menu page shown).
    private bool _visible = true;
    private int _drawCount;

    public void _OnPageShown()
    {
        _visible = true;
        Refresh();
    }

    public void _OnPageHidden()
    {
        _visible = false;
    }

    // ---- Redraw requests ----

    // A change told by a listener event is drawn on the next frame, once: one ruling changes the
    // match, the event log, the roster and the engine, each with its own event, and a full draw
    // costs milliseconds of Udon time on every client that shows the page. A press draws at once.
    private const int DirtyNames = 1;
    private const int DirtyLog = 2;
    private const int DirtyAll = 4;
    private int _dirty;
    private bool _redrawQueued;

    private void RequestRedraw(int what)
    {
        if (!_visible) return;
        _dirty |= what;
        if (_redrawQueued) return;
        _redrawQueued = true;
        SendCustomEventDelayedFrames(nameof(_Redraw), 1);
    }

#if VVBC_PROFILING
    public void _Redraw()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_Redraw();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_Redraw()
#else
    public void _Redraw()
#endif
    {
        _redrawQueued = false;
        int dirty = _dirty;
        _dirty = 0;
        if ((dirty & DirtyAll) != 0) { Refresh(); return; }
        if ((dirty & DirtyNames) != 0) RefreshNames();
        if ((dirty & DirtyLog) != 0) RefreshLog();
    }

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
        Register();
        if (eventLog != null) eventLog.SetCapacity(Mathf.Max(1, logTimes.Length));
        Refresh();
    }

    private void Register()
    {
        if (_registered) return;
        _registered = true;
        UdonBehaviour self = (UdonBehaviour)(Component)this;
        if (match != null) match.AddChangeListener(self);
        if (authority != null) authority.AddChangeListener(self);
        if (roster != null) roster.AddChangeListener(self);
        if (teamNames != null) teamNames.AddChangeListener(self);
        if (eventLog != null) eventLog.AddChangeListener(self);
        if (engine != null) engine.AddChangeListener(self);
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
        TakeAnswer();
        RequestRedraw(DirtyAll);
    }

#if VVBC_PROFILING
    public void _OnAuthorityChanged()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnAuthorityChanged();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnAuthorityChanged()
#else
    public void _OnAuthorityChanged()
#endif
    {
        if (authority != null)
        {
            if (_claimPending && authority.IsLocalUmpire()) _claimPending = false;
            int changes = authority.GetChangeCount();
            if (changes != _noticeCount)
            {
                // The first umpire seen is no change for the people here.
                bool notice = _noticeCount > 0 || authority.GetPreviousUmpireName().Length > 0;
                _noticeCount = changes;
                if (notice)
                {
                    _noticesShown++;
                    SendCustomEventDelayedSeconds(nameof(_NoticeEnd), Mathf.Max(0.5f, umpireNoticeSeconds) + 0.05f);
                }
            }
        }
        RequestRedraw(DirtyAll);
    }

#if VVBC_PROFILING
    public void _OnRosterChanged() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnRosterChanged(); VvbcEnd(vvbcStart); } private void VvbcBodyU_OnRosterChanged() { RequestRedraw(DirtyAll); }
#else
    public void _OnRosterChanged() { RequestRedraw(DirtyAll); }
#endif
#if VVBC_PROFILING
    public void _OnTeamNamesChanged() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnTeamNamesChanged(); VvbcEnd(vvbcStart); } private void VvbcBodyU_OnTeamNamesChanged() { RequestRedraw(DirtyNames); }
#else
    public void _OnTeamNamesChanged() { RequestRedraw(DirtyNames); }
#endif
#if VVBC_PROFILING
    public void _OnEventLogChanged() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnEventLogChanged(); VvbcEnd(vvbcStart); } private void VvbcBodyU_OnEventLogChanged() { RequestRedraw(DirtyLog); }
#else
    public void _OnEventLogChanged() { RequestRedraw(DirtyLog); }
#endif
#if VVBC_PROFILING
    public void _OnUmpireChanged() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnUmpireChanged(); VvbcEnd(vvbcStart); } private void VvbcBodyU_OnUmpireChanged() { RequestRedraw(DirtyLog); }
#else
    public void _OnUmpireChanged() { RequestRedraw(DirtyLog); }
#endif

    // The main field's batter box (MatchBatterBoxBehaviour, every client): the wrong batter in the
    // box, or "" when there is none. Shown on the status line; nothing is refused for it.
    private string _batterWarning = "";

    public void SetBatterWarning(string text)
    {
        string next = text != null ? text : "";
        if (next == _batterWarning) return;
        _batterWarning = next;
        Refresh();
    }

    // ---- Presses ----

    public void Press(int action, int index)
    {
        _pressCount++;
        if (action == ActAuthority) { PressAuthority(); return; }
        if (!UmpireReady()) return;
        switch (action)
        {
            case ActRunsPlus: Queue(MatchEditRules.OpAddRuns, index / Innings, index % Innings + 1, 1); break;
            case ActRunsMinus: Queue(MatchEditRules.OpAddRuns, index / Innings, index % Innings + 1, -1); break;
            case ActSelectCell:
                Queue(MatchEditRules.OpSelectHalf, index % Innings + 1, index / Innings == RosterRules.TeamAway ? MatchRules.HalfTop : MatchRules.HalfBottom, 0);
                break;
            case ActStatPlus: Queue(MatchEditRules.OpAddStat, index % 3, index / 3, 1); break;
            case ActStatMinus: Queue(MatchEditRules.OpAddStat, index % 3, index / 3, -1); break;
            case ActOrderNumber: Queue(MatchEditRules.OpSetCursor, index / Rows, index % Rows, 0); break;
            case ActOrderUp: MoveOrder(index, -1); break;
            case ActOrderDown: MoveOrder(index, 1); break;
            case ActRowBase: PressRowBase(index / 3, index % 3 + 1); break;
            case ActPitchPlus: Queue(MatchEditRules.OpPitchCount, index, 1, 0); break;
            case ActPitchMinus: Queue(MatchEditRules.OpPitchCount, index, -1, 0); break;
            case ActPlayTime: PressPlayTime(); break;
            case ActBallToPitcher: Queue(MatchEditRules.OpBallToPitcher, match.GetDefenseTeam(), 0, 0); break;
            case ActCountLamp: PressLamp(index); break;
            case ActEffect: if (presentation != null) presentation.SubmitEffect(index); break;
            case ActBaseIcon: PressBaseIcon(index); break;
            case ActResetMatch: PressReset(); break;
            case ActAiField: PressAiField(index / RosterRules.RoleCount, index % RosterRules.RoleCount); break;
        }
        Refresh();
    }

    // ---- AI fielders (the menu's Practice Settings tab, docs/development/ai-fielders.md#settings) ----

    // A press steps a slot's AI field duty: IF EMPTY -> ALWAYS -> OFF -> IF EMPTY.
    public static int NextAiFieldMode(int mode)
    {
        return mode == AiActorRules.FieldIfEmpty ? AiActorRules.FieldAlways : mode == AiActorRules.FieldAlways ? AiActorRules.FieldOff : AiActorRules.FieldIfEmpty;
    }

    // The umpire changes the duties while the ball is dead, in match and practice mode alike.
    public bool CanSetAiField()
    {
        return UmpireReady() && !match.IsLive();
    }

    private void PressAiField(int team, int role)
    {
        if (match.IsLive() || !RosterRules.ValidTeam(team) || !AiActorRules.CanField(role)) return;
        Queue(MatchEditRules.OpSetAiDuty, team, role, AiActorRules.DutyField * 4 + NextAiFieldMode(match.GetAiFieldMode(team, role)));
    }

    // ---- Field mode (the menu's Practice Settings tab and overlays, docs/development/menu.md) ----

    // The umpire switches the field mode while the ball is dead; back to practice only while no
    // match is in progress. Asking for the mode the field is in already is not a switch.
    public bool CanSetFieldMode(int mode)
    {
        if (mode != MatchRules.FieldPractice && mode != MatchRules.FieldMatch) return false;
        if (!UmpireReady() || match.IsLive() || match.GetFieldMode() == mode) return false;
        return mode == MatchRules.FieldMatch || match.GetPhase() != MatchRules.PhaseInProgress;
    }

    // Sends the switch through the console's edit queue (its refusal is GetLastRejection).
    public bool RequestFieldMode(int mode)
    {
        _pressCount++;
        if (!CanSetFieldMode(mode)) return false;
        Queue(MatchEditRules.OpSetFieldMode, mode, 0, 0);
        Refresh();
        return true;
    }

    public string LastRejectionText() { return RejectionText(_lastRejection); }

    // The authority button's label as the console shows it (CLAIM / CONFIRM CLAIM / CLAIMING… /
    // TAKING OVER… / UMPIRE (YOU)).
    public string ClaimLabel()
    {
        bool ready = authority != null && authority.IsReady();
        bool local = ready && authority.IsLocalUmpire();
        return AuthorityLabel(ready, local, local && authority.IsHandoverPending(), _claimArmed, _claimPending);
    }

    // The authority button can be pressed: anyone but the umpire, unless a claim is on its way.
    public bool IsClaimable()
    {
        return authority != null && authority.IsReady() && !authority.IsLocalUmpire() && !_claimPending;
    }

    // The umpire line as the console shows it, with the change for a few seconds after it.
    public string UmpireText()
    {
        bool ready = authority != null && authority.IsReady();
        bool notice = _noticesShown > 0 && authority != null;
        return UmpireLabel(ready, ready ? Name(authority.GetUmpireId()) : "", notice ? authority.GetPreviousUmpireName() : "");
    }
    public float ClaimTimeoutSeconds() { return Mathf.Max(0.5f, claimTimeoutSeconds); }
    public float UmpireNoticeSeconds() { return Mathf.Max(0.5f, umpireNoticeSeconds); }

    public void SubmitText(int action, int index, string text)
    {
        if (action != ActTeamName || teamNames == null || !UmpireReady()) { RefreshNames(); return; }
        if (!teamNames.SubmitName(index, text)) RefreshNames();
    }

    private bool UmpireReady()
    {
        return match != null && match.IsMatchReady() && match.IsLocalUmpire();
    }

    private void PressAuthority()
    {
        // Two presses: CLAIM arms, CONFIRM CLAIM within claimTimeoutSeconds takes the Ownership.
        // There is no release: someone always holds the authority.
        if (!IsClaimable()) return;
        float timeout = Mathf.Max(0.5f, claimTimeoutSeconds);
        if (!_claimArmed || Time.time - _claimArmedAt > timeout)
        {
            _claimArmed = true;
            _claimArmedAt = Time.time;
            SendCustomEventDelayedSeconds(nameof(_ClaimTimeout), timeout);
            Refresh();
            return;
        }
        _claimArmed = false;
        if (!authority._SubmitClaim()) { Refresh(); return; }
        _claimPending = !authority.IsLocalUmpire();
        _claimSince = Time.time;
        if (_claimPending) SendCustomEventDelayedSeconds(nameof(_ClaimTimeout), timeout);
        Refresh();
    }

#if VVBC_PROFILING
    public void _ClaimTimeout()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_ClaimTimeout();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_ClaimTimeout()
#else
    public void _ClaimTimeout()
#endif
    {
        float timeout = Mathf.Max(0.5f, claimTimeoutSeconds) - 0.05f;
        if (_claimArmed && Time.time - _claimArmedAt >= timeout) _claimArmed = false;
        if (_claimPending && Time.time - _claimSince >= timeout) _claimPending = false;
        Refresh();
    }

#if VVBC_PROFILING
    public void _NoticeEnd()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_NoticeEnd();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_NoticeEnd()
#else
    public void _NoticeEnd()
#endif
    {
        if (_noticesShown > 0) _noticesShown--;
        Refresh();
    }

    private void PressPlayTime()
    {
        if (match.IsLive()) Queue(MatchEditRules.OpTime, 0, 0, 0);
        else Queue(MatchEditRules.OpStartLive, 1, 0, 0);
    }

    private void PressLamp(int lamp)
    {
        int count = lamp < 3 ? MatchEditRules.CountBalls : lamp < 5 ? MatchEditRules.CountStrikes : MatchEditRules.CountOuts;
        int first = count == MatchEditRules.CountBalls ? 0 : count == MatchEditRules.CountStrikes ? 3 : 5;
        int current = count == MatchEditRules.CountBalls ? match.GetShownBalls() : count == MatchEditRules.CountStrikes ? match.GetShownStrikes() : match.GetShownOuts();
        Queue(MatchEditRules.OpSetCount, count, MatchEditRules.LampTarget(current, lamp - first), 0);
    }

    private void MoveOrder(int index, int direction)
    {
        if (roster == null) return;
        roster.SubmitOrderMove(index / Rows, index % Rows + RosterRules.FirstOrder, direction);
    }

    // The diamond of an order row: put this player on the base, or (their own base again) off.
    private void PressRowBase(int slot, int baseIndex)
    {
        if (roster == null) return;
        int team = slot / Rows;
        int player = roster.GetPlayerAtOrder(team, slot % Rows + RosterRules.FirstOrder);
        if (player <= 0 || (team != match.GetOffenseTeam() && !match.IsPracticeActive())) return;
        if (match.GetShownRunnerOnBase(baseIndex) == player) Queue(MatchEditRules.OpClearPlayerBases, player, 0, 0);
        else Queue(MatchEditRules.OpSetRunner, baseIndex, player, 0);
    }

    // The scoreboard's base: an occupied base is cleared; an empty one gets the most likely runner
    // of the last play, or a virtual runner.
    private void PressBaseIcon(int baseIndex)
    {
        if (baseIndex < 1 || baseIndex > 3) return;
        if (match.GetShownRunnerOnBase(baseIndex) != 0)
        {
            Queue(MatchEditRules.OpSetRunner, baseIndex, 0, 0);
            return;
        }
        Queue(MatchEditRules.OpSetRunner, baseIndex, EstimateRunner(baseIndex), 0);
    }

    private int EstimateRunner(int baseIndex)
    {
        if (!match.CopyEffectiveState(_view)) return MatchRules.VirtualRunner;
        ReadBatters();
        int offense = MatchRules.OffenseTeam(_view);
        int[] outs = new int[Rows];
        for (int row = 0; row < Rows; row++)
        {
            int player = _batters[RosterRules.OrderSlot(offense, row)];
            if (player > 0 && match.WasOutInLastPlay(player)) outs[row] = player;
        }
        int count = LogCountForView();
        int[] kinds = new int[Mathf.Max(1, count)];
        int[] actors = new int[Mathf.Max(1, count)];
        int[] bases = new int[Mathf.Max(1, count)];
        double[] times = new double[Mathf.Max(1, count)];
        for (int i = 0; i < count; i++)
        {
            kinds[i] = eventLog.GetKind(i);
            actors[i] = eventLog.GetActor(i);
            bases[i] = eventLog.GetBase(i);
            times[i] = eventLog.GetTime(i);
        }
        return MatchEditRules.EstimateRunner(_view, baseIndex, _batters, outs, kinds, actors, bases, times, count, PlayEventLogSyncBehaviour.KindTouch);
    }

    private void PressReset()
    {
        if (!_resetArmed || Time.time - _resetArmedAt > resetConfirmSeconds)
        {
            _resetArmed = true;
            _resetArmedAt = Time.time;
            SendCustomEventDelayedSeconds(nameof(_ResetDisarm), Mathf.Max(0.5f, resetConfirmSeconds));
            return;
        }
        _resetArmed = false;
        Queue(MatchEditRules.OpResetMatch, 0, 0, 0);
    }

#if VVBC_PROFILING
    public void _ResetDisarm()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_ResetDisarm();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_ResetDisarm()
#else
    public void _ResetDisarm()
#endif
    {
        if (_resetArmed)
        {
            // Fired early (or left over from an earlier arming): the armed state must still end.
            float remaining = resetConfirmSeconds - (Time.time - _resetArmedAt);
            if (remaining > 0.05f)
            {
                SendCustomEventDelayedSeconds(nameof(_ResetDisarm), remaining);
                return;
            }
            _resetArmed = false;
        }
        Refresh();
    }

    private void ReadBatters()
    {
        for (int team = 0; team < RosterRules.TeamCount; team++)
            for (int row = 0; row < Rows; row++)
                _batters[RosterRules.OrderSlot(team, row)] = roster != null ? roster.GetPlayerAtOrder(team, row + RosterRules.FirstOrder) : 0;
    }

    // ---- Request queue: one on its way at a time ----

    // Adds a request; false when the queue is full (the press is dropped and the status says so).
    public bool Queue(int op, int a, int b, int c)
    {
        if (_qCount >= MaxQueue)
        {
            _lastRejection = MatchControllerBehaviour.RejectedInvalid;
            return false;
        }
        int at = (_qHead + _qCount) % MaxQueue;
        _qOp[at] = op;
        _qA[at] = a;
        _qB[at] = b;
        _qC[at] = c;
        _qCount++;
        SendNext();
        return true;
    }

    // The revision the next request is based on: the state's, or the one the last answer produced
    // when that answer came before the state.
    public int BaseRevision() { return Mathf.Max(match != null ? match.GetMatchRevision() : 0, _answeredRevision); }

    // Sends while nothing is on its way. The request is marked as on its way before it is sent: on
    // the Owner's own client the network event runs at once and its answer arrives inside
    // SubmitEdit; that answer only clears the mark (a send in progress is not entered again), and
    // this loop sends the next one.
    private void SendNext()
    {
        if (_sending) return;
        _sending = true;
        while (_outstanding == 0 && _qCount > 0 && match != null)
        {
            int at = _qHead;
            _qHead = (_qHead + 1) % MaxQueue;
            _qCount--;
            _sentCount++;
            _sendSerial++;
            _outstandingSerial = _sendSerial;
            _outstanding = NextSequence();
            _timeoutsPending++;
            SendCustomEventDelayedSeconds(nameof(_EditTimeout), Mathf.Max(0.5f, editTimeoutSeconds));
            SendEdit(_qOp[at], _qA[at], _qB[at], _qC[at], BaseRevision());
        }
        _sending = false;
    }

    private bool _sending;
    // Timers of the sends so far; only the last one (the request on its way) acts.
    private int _timeoutsPending;

    // Tests stand in for the network (a network event with several values is not modelled there);
    // _answerAtOnceForTest answers inside the send, as the Owner's own client does.
    private bool _sendForTest;
    private bool _answerAtOnceForTest;
    private int _sentSequenceForTest;

    private int NextSequence() { return _sendForTest ? _sentSequenceForTest + 1 : match.GetNextEditSequence(); }

    private void SendEdit(int op, int a, int b, int c, int revision)
    {
        if (!_sendForTest)
        {
            match.SubmitEdit(op, a, b, c, revision);
            return;
        }
        ++_sentSequenceForTest;
        if (_answerAtOnceForTest) SendCustomEvent(nameof(_AnswerForTest));
    }

    // Tests only (_answerAtOnceForTest): the answer the Owner's own client gives inside the send.
#if VVBC_PROFILING
    public void _AnswerForTest()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_AnswerForTest();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_AnswerForTest()
#else
    public void _AnswerForTest()
#endif
    {
        if (_answerAtOnceForTest && _outstanding == _sentSequenceForTest) AcceptAnswer(MatchControllerBehaviour.Applied, _answeredRevision + 1);
    }

    // The answer of the request on its way (or of an older one) arrived with a change event.
    public void TakeAnswer()
    {
        if (_outstanding == 0 || match == null || match.GetLastEditSequence() != _outstanding) return;
        AcceptAnswer(match.GetLastEditResult(), match.GetLastEditRevision());
    }

    public void AcceptAnswer(int result, int revision)
    {
        _outstanding = 0;
        if (revision > _answeredRevision) _answeredRevision = revision;
        _lastRejection = result < 0 ? result : 0;
        SendNext();
    }

#if VVBC_PROFILING
    public void _EditTimeout()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_EditTimeout();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_EditTimeout()
#else
    public void _EditTimeout()
#endif
    {
        _timeoutsPending--;
        if (_timeoutsPending > 0 || _outstanding == 0) return;
        // No answer: the request or its answer was lost (or the Owner moved). Go on.
        _outstanding = 0;
        _lastRejection = MatchControllerBehaviour.RejectedNotReady;
        SendNext();
        Refresh();
    }

    // ---- Pure display rules ----

    public static string EffectLabel(int effect)
    {
        switch (effect)
        {
            case MatchPresentationBehaviour.EffectCheer: return "CHEER";
            case MatchPresentationBehaviour.EffectGroan: return "GROAN";
            case MatchPresentationBehaviour.EffectApplause: return "APPLAUSE";
            case MatchPresentationBehaviour.EffectFireworks: return "FIREWORKS";
            case MatchPresentationBehaviour.EffectHomeRun: return "HOMER";
        }
        return "";
    }

    public static string KindLabel(int kind)
    {
        switch (kind)
        {
            case PlayEventLogSyncBehaviour.KindTouch: return "TOUCH";
            case PlayEventLogSyncBehaviour.KindRelease: return "LEAVE";
            case PlayEventLogSyncBehaviour.KindTag: return "TAG";
            case PlayEventLogSyncBehaviour.KindCatch: return "CATCH";
            case PlayEventLogSyncBehaviour.KindHomeRun: return "HOMER";
            case PlayEventLogSyncBehaviour.KindNotBatter: return "NOT BATTER";
        }
        return "";
    }

    public static string BaseLabel(int baseIndex)
    {
        switch (baseIndex)
        {
            case 0: return "HOME";
            case 1: return "1B";
            case 2: return "2B";
            case 3: return "3B";
        }
        return "-";
    }

    // A ruling of the play's log as an event log row ("" = not shown: base touches are the
    // TOUCH / LEAVE rows already, bookkeeping codes say nothing to the umpire).
    public static string RulingLabel(int code)
    {
        switch (code)
        {
            case PlayRules.JudgeBall: return "BALL";
            case PlayRules.JudgeCalledStrike: return "STRIKE";
            case PlayRules.JudgeSwingingStrike: return "SWING";
            case PlayRules.JudgeFoul: return "FOUL";
            case PlayRules.JudgeFoulTip: return "TIP";
            case PlayRules.JudgeHitByPitch: return "HBP";
            case PlayRules.JudgeWalk: return "WALK";
            case PlayRules.JudgeStrikeoutCaught: return "K OUT";
            case PlayRules.JudgeThirdStrikeUncaught: return "K DROP";
            case PlayRules.JudgeFairBall: return "FAIR";
            case PlayRules.JudgeCatch: return "CAUGHT";
            case PlayRules.JudgeNoCatch: return "NO CATCH";
            case PlayRules.JudgeForceOut: return "OUT";
            case PlayRules.JudgeForceSafe: return "SAFE";
            case PlayRules.JudgeTagOut: return "OUT";
            case PlayRules.JudgeTagSafe: return "SAFE";
            case PlayRules.JudgeRunnerAdvance: return "ADV";
            case PlayRules.JudgeRunScored: return "RUN";
            case PlayRules.JudgeDeadBall: return "DEAD";
            case PlayRules.JudgeOutOfPlayAward: return "AWARD";
            case PlayRules.JudgeAppealOut: return "OUT";
            case PlayRules.JudgeForceAdvance: return "ADV";
            case PlayRules.RulingAwardBase: return "ADV";
            case PlayRules.RulingOut: return "OUT";
            case PlayRules.RulingHit: return "H";
            case PlayRules.RulingError: return "E";
        }
        return "";
    }

    // The target column of a ruling row: the base it names, if any.
    public static string RulingTarget(int code, int arg)
    {
        switch (code)
        {
            case PlayRules.JudgeForceOut:
            case PlayRules.JudgeForceSafe:
            case PlayRules.JudgeTagSafe:
            case PlayRules.JudgeRunnerAdvance:
            case PlayRules.JudgeForceAdvance:
            case PlayRules.JudgeAppealOut:
                return BaseLabel(arg);
            case PlayRules.RulingAwardBase:
                return arg >= 4 ? "HOME" : BaseLabel(arg);
            case PlayRules.JudgeRunScored: return "HOME";
            case PlayRules.JudgeOutOfPlayAward: return arg + " BASE";
        }
        return "";
    }

    // Results that changed the play (a stashed ruling appears when it is applied).
    public static bool RulingShown(int result)
    {
        return result == PlayRules.ResultApplied || result == PlayRules.ResultEndsLive || result == PlayRules.ResultAppliedFromPending;
    }

    // Why a committed play ended.
    public static string EndLabel(int reason)
    {
        switch (reason)
        {
            case PlayRules.DeadTime: return "TIME";
            case PlayRules.DeadForcedTime: return "TIME (umpire)";
            case PlayRules.DeadHitByPitch: return "HIT BY PITCH";
            case PlayRules.DeadFoul: return "FOUL";
            case PlayRules.DeadOutOfPlay: return "OUT OF PLAY";
            case PlayRules.DeadOther: return "DEAD BALL";
            case PlayRules.DeadThreeOuts: return "THREE OUTS";
            case PlayRules.DeadHomeRun: return "HOME RUN";
        }
        return "";
    }

    // The PLAY / TIME button says what a press does: PLAY while dead, TIME while live.
    public static string PlayTimeLabel(bool live) { return live ? "TIME" : "PLAY"; }

    // The authority button. The umpire sees their own state; nobody can give the authority away.
    public static string AuthorityLabel(bool ready, bool localUmpire, bool handover, bool armed, bool claiming)
    {
        if (!ready) return "SYNCING…";
        if (localUmpire) return handover ? "TAKING OVER…" : "UMPIRE (YOU)";
        if (claiming) return "CLAIMING…";
        return armed ? "CONFIRM CLAIM" : "CLAIM";
    }

    // The umpire line: the name, "…" while the Owner is checked, and the previous umpire after a change.
    public static string UmpireLabel(bool ready, string name, string previous)
    {
        if (!ready) return "UMPIRE: …";
        if (previous != null && previous.Length > 0) return "UMPIRE: " + name + " ← " + previous;
        return "UMPIRE: " + name;
    }

    // Lamp i of a row is lit while the count reaches it.
    public static bool LampLit(int value, int lamp) { return value > lamp; }

    // Seconds of server time, shown with two decimals (minutes dropped past an hour). Zero and
    // negative server times are times like any other (docs/development/server-time.md).
    public static string TimeLabel(double serverTime)
    {
        if (!ServerTimeRules.Finite(serverTime)) return "";
        double time = serverTime;
        if (time >= ServerTimeRules.HalfPeriod) time -= ServerTimeRules.Period;
        else if (time < -ServerTimeRules.HalfPeriod) time += ServerTimeRules.Period;
        double shown = time - System.Math.Floor(time / 3600.0) * 3600.0;
        return shown.ToString("F2");
    }

    public static string RejectionText(int result)
    {
        switch (result)
        {
            case 0: return "";
            case MatchControllerBehaviour.RejectedNotReady: return "not answered / not ready";
            case MatchControllerBehaviour.RejectedDenied: return "not the umpire";
            case MatchControllerBehaviour.RejectedStale: return "changed meanwhile (shown again)";
            case MatchControllerBehaviour.RejectedLive: return "only during TIME";
            case MatchControllerBehaviour.RejectedGeneration: return "umpire changed: request dropped";
            case MatchControllerBehaviour.RejectedNoPitcher: return "no P registered";
            case MatchControllerBehaviour.RejectedNoBatterInRow: return "empty order row";
            case MatchControllerBehaviour.RejectedBatterOnBase: return "the batter cannot be a runner";
            case MatchControllerBehaviour.RejectedNotInOrder: return "not in the batting order";
            case MatchControllerBehaviour.RejectedAttention: return "needs the umpire";
            case MatchControllerBehaviour.RejectedPhase: return "match over: reset first";
            case MatchControllerBehaviour.RejectedRoster: return "roster not ready";
            case MatchControllerBehaviour.RejectedNoBatter: return "no batter: register players in the Roster";
            case MatchControllerBehaviour.RejectedLockTimeout: return "roster lock timed out: press PLAY again";
            case MatchControllerBehaviour.RejectedBatterChanged: return "the batter up changed: set the batter (order number)";
        }
        return "refused (" + result + ")";
    }

    // ---- Drawing ----

    // Practice as the draw in progress reads it (one call for the whole draw), and what the
    // button groups were last set to (-1 not yet): a group is walked only when its state changes.
    private bool _practice;
    private int _deadShown = -1;
    private int _moveShown = -1;
    private int _umpireShown = -1;

    private void Refresh()
    {
        // A full draw covers whatever a listener asked for.
        _dirty = 0;
        if (match == null || !_visible) return;
        _drawCount++;
        bool ready = match.IsMatchReady() && match.CopyEffectiveState(_view);
        _practice = ready && match.IsPracticeActive();
        // Practice (no official match in progress): the count and the bases are the practice umpire's.
        if (_practice)
        {
            _view[MatchRules.Balls] = match.GetShownBalls();
            _view[MatchRules.Strikes] = match.GetShownStrikes();
            _view[MatchRules.Outs] = match.GetShownOuts();
            for (int b = 1; b <= 3; b++) _view[MatchRules.Runners + b - 1] = match.GetShownRunnerOnBase(b);
        }
        bool live = match.IsLive();
        bool umpire = ready && match.IsLocalUmpire();
        bool dead = ready && !live;
        ReadBatters();
        DrawScore(ready);
        DrawOrders(ready);
        DrawCentre(ready, live, umpire);
        RefreshNames();
        RefreshLog();
        int deadOn = umpire && dead ? 1 : 0;
        if (deadOn != _deadShown)
        {
            _deadShown = deadOn;
            for (int i = 0; i < deadButtons.Length; i++) SetInteractable(deadButtons[i], deadOn == 1);
        }
        int moveOn = umpire && roster != null && roster.IsRosterReady() && !roster.IsLiveLocked() ? 1 : 0;
        if (moveOn != _moveShown)
        {
            _moveShown = moveOn;
            for (int i = 0; i < orderMoveButtons.Length; i++) SetInteractable(orderMoveButtons[i], moveOn == 1);
        }
        int umpireOn = umpire ? 1 : 0;
        if (umpireOn != _umpireShown)
        {
            _umpireShown = umpireOn;
            for (int i = 0; i < umpireButtons.Length; i++) SetInteractable(umpireButtons[i], umpire);
        }
        SetInteractable(playTimeButton, umpire && _view[MatchRules.Phase] != MatchRules.PhaseEnded);
        SetInteractable(resetButton, umpire && dead);
        SetText(resetLabel, _resetArmed ? "RESET?" : "RESET");
        DrawStatus(ready, live);
    }

    public const int BaseColumns = 9;      // inning columns shown until an extra inning needs more

    // Inning columns shown: nine, more for the innings the game needs (extra innings), at most 12.
    public static int ShownColumns(bool ready, int inningsToShow)
    {
        if (!ready || inningsToShow < BaseColumns) return BaseColumns;
        return inningsToShow > Innings ? Innings : inningsToShow;
    }

    // The column of the current inning (1..12 on the board; past 12 the last column).
    public static int CurrentColumn(bool ready, int inning)
    {
        if (!ready || inning < 1) return 0;
        return inning > Innings ? Innings - 1 : inning - 1;
    }

    // Width of the other shown columns: what the current column leaves of the area.
    public static float NarrowColumnWidth(float areaWidth, float currentWidth, int shown)
    {
        return shown > 1 ? (areaWidth - currentWidth) / (shown - 1) : areaWidth;
    }

    // Left edge of a column: the current one is wider, the others share the rest.
    public static float ColumnLeft(float left, float width, float currentWidth, int column, int current)
    {
        return left + column * width + (column > current ? currentWidth - width : 0f);
    }

    private int _laidColumn = -1;
    private int _laidShown = -1;

    // Only when the current column or the shown count changes: the shown columns share the
    // area, the current one wider with the run ± in it; the columns past the shown are hidden.
    private void LayoutInnings(int current, int shown)
    {
        if ((current == _laidColumn && shown == _laidShown) || inningColumns.Length < Innings) return;
        if (current >= shown) current = shown - 1;
        _laidColumn = current;
        _laidShown = shown;
        float narrow = NarrowColumnWidth(inningAreaWidth, currentInningColumnWidth, shown);
        for (int c = 0; c < Innings; c++)
        {
            bool isCurrent = c == current;
            float width = isCurrent ? currentInningColumnWidth : narrow;
            RectTransform column = inningColumns[c];
            if (column != null)
            {
                column.gameObject.SetActive(c < shown);
                Vector2 position = column.anchoredPosition;
                column.anchoredPosition = new Vector2(ColumnLeft(inningColumnsLeft, narrow, currentInningColumnWidth, c, current) + width / 2f, position.y);
                column.sizeDelta = new Vector2(width, column.sizeDelta.y);
            }
            if (c < inningRunButtons.Length && inningRunButtons[c] != null) inningRunButtons[c].SetActive(isCurrent);
            float cellWidth = width - 2f - (isCurrent ? inningRunButtonsWidth : 0f);
            for (int team = 0; team < RosterRules.TeamCount; team++)
            {
                int at = team * Innings + c;
                if (at >= inningCellRects.Length || inningCellRects[at] == null) continue;
                RectTransform cell = inningCellRects[at];
                float scale = cell.localScale.x;
                cell.sizeDelta = new Vector2(cellWidth / scale, cell.sizeDelta.y);
                cell.anchoredPosition = new Vector2(1f + cellWidth / 2f, cell.anchoredPosition.y);
            }
        }
    }

    private void DrawScore(bool ready)
    {
        int current = _view[MatchRules.Inning];
        if (inningColumns.Length >= Innings)
            LayoutInnings(CurrentColumn(ready, current), ShownColumns(ready, ready ? match.GetInningsToShow() : 0));
        bool started = ready && _view[MatchRules.Phase] != MatchRules.PhaseNotStarted;
        for (int c = 0; c < Innings; c++)
        {
            int inning = c + 1;
            if (c < inningHeaders.Length) SetText(inningHeaders[c], inning.ToString());
            for (int team = 0; team < RosterRules.TeamCount; team++)
            {
                int at = team * Innings + c;
                int runs = MatchRules.RunsIn(_view, team, inning);
                bool shown = ready && (MatchRules.InningReached(_view, team, inning) || runs > 0);
                if (at < cellTexts.Length) SetText(cellTexts[at], shown ? runs.ToString() : "");
                bool isCurrent = ready && inning == current && (team == RosterRules.TeamAway) == (_view[MatchRules.Half] == MatchRules.HalfTop);
                if (at < cellImages.Length && cellImages[at] != null) cellImages[at].color = isCurrent && started ? currentCellColor : cellColor;
            }
        }
        for (int team = 0; team < RosterRules.TeamCount; team++)
        {
            if (team < runsTotals.Length) SetText(runsTotals[team], ready ? MatchRules.TeamRuns(_view, team).ToString() : "");
            for (int stat = 0; stat < 3; stat++)
            {
                int at = MatchEditRules.StatIndex(stat, team);
                if (team * 3 + stat < statTexts.Length) SetText(statTexts[team * 3 + stat], ready ? _view[at].ToString() : "");
            }
        }
        for (int b = 0; b < 3 && b < baseIcons.Length; b++)
        {
            if (baseIcons[b] == null) continue;
            int runner = ready ? _view[MatchRules.Runners + b] : 0;
            baseIcons[b].color = runner > 0 ? baseOnColor : runner < 0 ? baseVirtualColor : baseOffColor;
        }
    }

    private void DrawOrders(bool ready)
    {
        int offense = MatchRules.OffenseTeam(_view);
        for (int team = 0; team < RosterRules.TeamCount; team++)
        {
            int cursor = _view[MatchRules.Cursor + team];
            for (int row = 0; row < Rows; row++)
            {
                int slot = team * Rows + row;
                int player = _batters[RosterRules.OrderSlot(team, row)];
                if (slot < orderNumberTexts.Length) SetText(orderNumberTexts[slot], (row + 1).ToString());
                if (slot < orderNameTexts.Length) SetText(orderNameTexts[slot], player > 0 ? Name(player) : "-");
                if (slot < orderRowImages.Length && orderRowImages[slot] != null)
                    orderRowImages[slot].color = ready && row == cursor ? currentRowColor : rowColor;
                for (int b = 1; b <= 3; b++)
                {
                    int at = slot * 3 + b - 1;
                    if (at >= rowBaseImages.Length || rowBaseImages[at] == null) continue;
                    bool on = ready && (team == offense || _practice) && player > 0 && _view[MatchRules.Runners + b - 1] == player;
                    rowBaseImages[at].color = on ? baseOnColor : baseOffColor;
                }
            }
            int pitcher = roster != null ? roster.GetPlayerAtRole(team, RosterRules.RoleP) : 0;
            if (team < pitcherTexts.Length) SetText(pitcherTexts[team], pitcher > 0 ? "P " + Name(pitcher) : "P -");
            if (team < pitchCountTexts.Length) SetText(pitchCountTexts[team], pitcher > 0 ? match.GetPitchCount(pitcher).ToString() : "-");
        }
    }

    private void DrawCentre(bool ready, bool live, bool umpire)
    {
        SetText(playTimeText, PlayTimeLabel(live));
        if (playTimeImage != null) playTimeImage.color = live ? timeColor : playColor;
        for (int i = 0; i < Lamps && i < lampImages.Length; i++)
        {
            if (lampImages[i] == null) continue;
            bool lit;
            Color on;
            if (i < 3) { lit = ready && LampLit(_view[MatchRules.Balls], i); on = lampBallColor; }
            else if (i < 5) { lit = ready && LampLit(_view[MatchRules.Strikes], i - 3); on = lampStrikeColor; }
            else { lit = ready && LampLit(_view[MatchRules.Outs], i - 5); on = lampOutColor; }
            lampImages[i].color = lit ? on : lampOffColor;
        }
        SetText(umpireNameText, UmpireText());
        SetText(authorityText, ClaimLabel());
        SetInteractable(authorityButton, IsClaimable());
    }

    private void DrawStatus(bool ready, bool live)
    {
        if (statusText == null) return;
        if (!ready)
        {
            SetText(statusText, match.IsRecovering() ? "Recovering the match…" : "Syncing the match…");
            return;
        }
        string status = _practice ? "PRACTICE (umpire calls on, outs by hand)"
            : (live ? "LIVE" : "TIME") + "  " + (_view[MatchRules.Half] == MatchRules.HalfTop ? "TOP " : "BOT ") + _view[MatchRules.Inning];
        if (_view[MatchRules.Inning] > Innings) status += "  (inning " + _view[MatchRules.Inning] + ": the board shows 1-" + Innings + ")";
        int attention = match.GetAttention();
        if (attention != 0) status += "  CHECK (" + attention + "): PLAY confirms";
        // Live starts before the roster lock (rulings wait for it); the lock is asked for again
        // until it holds, the play is never stopped for it.
        if (live && !_practice && roster != null && roster.GetLockPlayId() != match.GetPlayId()) status += "  ROSTER LOCK PENDING (rulings wait)";
        if (_batterWarning.Length > 0) status += "  " + _batterWarning;
        if (_outstanding != 0 || _qCount > 0) status += "  sending " + (_qCount + (_outstanding != 0 ? 1 : 0)) + "…";
        if (_lastRejection != 0) status += "  " + RejectionText(_lastRejection);
        if (!live && match.GetLastStartRejection() != 0) status += "  PLAY refused: " + RejectionText(match.GetLastStartRejection());
        SetText(statusText, status);
    }

    private void RefreshNames()
    {
        if (!_visible) return;
        for (int team = 0; team < RosterRules.TeamCount; team++)
        {
            string name = teamNames != null ? teamNames.GetTeamName(team) : team == RosterRules.TeamAway ? "AWAY" : "HOME";
            if (team < headerTeamTexts.Length) SetText(headerTeamTexts[team], name);
            if (team >= teamNameInputs.Length || teamNameInputs[team] == null) continue;
            TMP_InputField input = teamNameInputs[team];
            input.interactable = UmpireReady();
            if (!input.isFocused && input.text != name) input.text = name;
        }
    }

    // The entries of the play shown (the live one, else the one committed last) of this match.
    private int LogCountForView()
    {
        if (eventLog == null || match == null || !match.IsMatchReady()) return 0;
        int shownPlay = match.IsLive() ? match.GetPlayId() : match.GetLastCommittedPlayId();
        if (eventLog.GetMatchSerial() != match.GetMatchSerial() || eventLog.GetPlayId() != shownPlay) return 0;
        return eventLog.GetCount();
    }

    // The rows of the play shown, merged on this client from what is synced already (no sync of
    // its own): the event log's touches, tags and catches, the play's applied rulings, the engine's
    // reviews of the play, its PLAY and (once committed) the reason it ended. Sorted by server time;
    // a row of the same time keeps the order of the sources (a touch before the ruling it made).
    private const int MaxMergedRows = PlayEventLogSyncBehaviour.MaxEntries + PlayEvents.MaxLog + UmpireEngineBehaviour.MaxReviews + 2;
    private readonly double[] _rowTimes = new double[MaxMergedRows];
    // False for a row without a time of its own (the END row): its time cell stays empty.
    private readonly bool[] _rowTimed = new bool[MaxMergedRows];
    private readonly string[] _rowLabels = new string[MaxMergedRows];
    private readonly Color[] _rowColors = new Color[MaxMergedRows];
    private readonly string[] _rowActors = new string[MaxMergedRows];
    private readonly string[] _rowTargets = new string[MaxMergedRows];
    private int _rowCount;
    // The sources' rows, copied in one call each (a getter per field and row would be a
    // cross-Behaviour call each).
    private readonly int[] _logKinds = new int[PlayEventLogSyncBehaviour.MaxEntries];
    private readonly int[] _logActors = new int[PlayEventLogSyncBehaviour.MaxEntries];
    private readonly int[] _logTargets = new int[PlayEventLogSyncBehaviour.MaxEntries];
    private readonly int[] _logBases = new int[PlayEventLogSyncBehaviour.MaxEntries];
    private readonly double[] _logEntryTimes = new double[PlayEventLogSyncBehaviour.MaxEntries];
    private readonly int[] _rulingFields = new int[PlayEvents.MaxLog * PlayEvents.LogStride];
    private readonly double[] _rulingTimes = new double[PlayEvents.MaxLog];
    private readonly int[] _reviewFields = new int[UmpireEngineBehaviour.MaxReviews * UmpireEngineBehaviour.ReviewStride];
    private readonly double[] _reviewTimes = new double[UmpireEngineBehaviour.MaxReviews];
    private double _rowLast, _rowSince;
    private bool _rowHasLast;

    // Folds _rowSince, a difference of two server times (docs/development/server-time.md); one
    // copy instead of one per inlined caller.
    public void FoldRowSince()
    {
        if (_rowSince >= ServerTimeRules.HalfPeriod) _rowSince -= ServerTimeRules.Period;
        else if (_rowSince < -ServerTimeRules.HalfPeriod) _rowSince += ServerTimeRules.Period;
    }

    private void AddRow(double time, string label, Color color, string actor, string target)
    {
        if (_rowCount >= MaxMergedRows) return;
        int at = _rowCount;
        while (at > 0)
        {
            _rowSince = time - _rowTimes[at - 1];
            FoldRowSince();
            if (_rowSince >= 0.0) break;
            _rowTimes[at] = _rowTimes[at - 1];
            _rowTimed[at] = _rowTimed[at - 1];
            _rowLabels[at] = _rowLabels[at - 1];
            _rowColors[at] = _rowColors[at - 1];
            _rowActors[at] = _rowActors[at - 1];
            _rowTargets[at] = _rowTargets[at - 1];
            at--;
        }
        _rowTimes[at] = time;
        _rowTimed[at] = true;
        _rowLabels[at] = label;
        _rowColors[at] = color;
        _rowActors[at] = actor;
        _rowTargets[at] = target;
        _rowCount++;
    }

    private void CollectRows()
    {
        _rowCount = 0;
        if (match == null || !match.IsMatchReady()) return;
        bool live = match.IsLive();
        int shownPlay = live ? match.GetPlayId() : match.GetLastCommittedPlayId();
        if (shownPlay <= 0) return;
        if (live) AddRow(match.GetPlayStartServerTime(), "PLAY", playColor, "", "");
        int count = LogCountForView();
        if (count > 0) count = eventLog.CopyEntries(_logKinds, _logActors, _logTargets, _logBases, _logEntryTimes);
        for (int i = 0; i < count; i++)
        {
            int kind = _logKinds[i];
            AddRow(_logEntryTimes[i], KindLabel(kind), KindColor(kind), Name(_logActors[i]), TargetText(kind, _logTargets[i], _logBases[i]));
        }
        // The play's rulings: index 0 while live, else the committed play (newest archived).
        int index = live ? 0 : (match.GetHistoryPlayCount() > 0 && match.GetHistoryPlayField(0, MatchControllerBehaviour.HistoryPlayId) == shownPlay ? 0 : -1);
        // The latest ruling time, in fields: locals here would be saved around every call into
        // the controller (docs/development/server-time.md for the fold).
        _rowLast = 0.0;
        _rowHasLast = false;
        if (index >= 0)
        {
            int entries = match.CopyHistoryEntries(index, _rulingFields, _rulingTimes);
            for (int e = entries - 1; e >= 0; e--)
            {
                int at = e * PlayEvents.LogStride;
                int code = _rulingFields[at + PlayEvents.LogCode];
                string label = RulingLabel(code);
                double time = _rulingTimes[e];
                _rowSince = time - _rowLast;
                FoldRowSince();
                if (!_rowHasLast || _rowSince > 0.0) _rowLast = time;
                _rowHasLast = true;
                if (label.Length == 0 || !RulingShown(_rulingFields[at + PlayEvents.LogResult])) continue;
                AddRow(time, label, rulingColor, Name(_rulingFields[at + PlayEvents.LogPlayer]),
                    RulingTarget(code, _rulingFields[at + PlayEvents.LogArg]));
            }
        }
        if (engine != null && engine.GetReviewPlayId() == shownPlay)
        {
            // Oldest first, as the getters' newest-first index was walked backwards.
            int reviews = engine.CopyReviews(_reviewFields, _reviewTimes);
            for (int i = 0; i < reviews; i++)
                AddRow(_reviewTimes[i], "REVIEW", reviewColor, Name(_reviewFields[i * UmpireEngineBehaviour.ReviewStride + 1]),
                    UmpireReviewNames.Name(_reviewFields[i * UmpireEngineBehaviour.ReviewStride]));
        }
        if (!live && index >= 0)
        {
            // The end has no time of its own: after everything else.
            string end = EndLabel(match.GetHistoryPlayField(index, MatchControllerBehaviour.HistoryEndReason));
            if (end.Length > 0)
            {
                if (_rowCount > 0)
                {
                    _rowSince = _rowTimes[_rowCount - 1] - _rowLast;
                    FoldRowSince();
                    if (!_rowHasLast || _rowSince > 0.0) _rowLast = _rowTimes[_rowCount - 1];
                }
                AddRow(_rowLast, "END", timeColor, "", end);
                _rowTimed[_rowCount - 1] = false;
            }
        }
    }

    private void RefreshLog()
    {
        if (!_visible) return;
        CollectRows();
        int rows = logTimes.Length;
        int count = _rowCount;
        // Oldest at the top; when there are more than fit, the newest that fit.
        int first = count > rows ? count - rows : 0;
        for (int r = 0; r < rows; r++)
        {
            int i = first + r;
            bool has = i < count;
            SetText(logTimes[r], has && _rowTimed[i] ? TimeLabel(_rowTimes[i]) : "");
            if (r < logEvents.Length && logEvents[r] != null)
            {
                SetText(logEvents[r], has ? _rowLabels[i] : "");
                logEvents[r].color = has ? _rowColors[i] : Color.white;
            }
            if (r < logActors.Length) SetText(logActors[r], has ? _rowActors[i] : "");
            if (r < logTargets.Length) SetText(logTargets[r], has ? _rowTargets[i] : "");
        }
    }

    private Color KindColor(int kind)
    {
        if (kind == PlayEventLogSyncBehaviour.KindTouch) return touchColor;
        if (kind == PlayEventLogSyncBehaviour.KindRelease) return releaseColor;
        if (kind == PlayEventLogSyncBehaviour.KindTag) return tagColor;
        if (kind == PlayEventLogSyncBehaviour.KindCatch || kind == PlayEventLogSyncBehaviour.KindHomeRun) return catchColor;
        if (kind == PlayEventLogSyncBehaviour.KindNotBatter) return warningColor;
        return Color.white;
    }

    private string TargetText(int kind, int target, int baseIndex)
    {
        if (kind == PlayEventLogSyncBehaviour.KindTag) return Name(target);
        if (kind == PlayEventLogSyncBehaviour.KindCatch || kind == PlayEventLogSyncBehaviour.KindHomeRun) return "BALL";
        if (kind == PlayEventLogSyncBehaviour.KindNotBatter) return "PITCH";
        return BaseLabel(baseIndex);
    }

    private static void SetInteractable(Button button, bool on)
    {
        if (button != null && button.interactable != on) button.interactable = on;
    }

    private static void SetText(TextMeshProUGUI text, string value)
    {
        if (text != null && text.text != value) text.text = value;
    }

    private string Name(int playerId)
    {
        if (playerId == MatchRules.VirtualRunner) return "(virtual)";
        if (playerId <= 0) return "-";
        if (AiActorRules.IsAiActor(playerId)) return "AI " + RosterRules.RoleName(AiActorRules.SlotOf(playerId) % RosterRules.RoleCount);
        VRCPlayerApi player = VRCPlayerApi.GetPlayerById(playerId);
        return Utilities.IsValid(player) ? RosterRules.ShortName(player.displayName, nameLimit) : "#" + playerId;
    }
}
