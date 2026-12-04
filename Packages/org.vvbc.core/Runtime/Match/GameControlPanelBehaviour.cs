using TMPro;
using Tsukimi;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.Udon;

// Match operation and display (GameControlPanel prefab, docs/development/match-state.md).
//
// Local only, nothing synced. It shows the effective state (live) or the committed state
// (dead), the play and revisions, the sync state and the umpire, and turns presses into
// MatchControllerBehaviour / ProductionMatchOperatorAuthorityBehaviour submissions. Buttons a
// player may not use are disabled, and the Owner checks every request again anyway.
// Anyone may ask for Time. Manual corrections are edited in a local buffer and applied in one
// request. The ruling buttons for development appear only for the umpire when the controller
// allows development rulings.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class GameControlPanelBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md). T# cannot share a helper type across
    // module folders, so every profiled Behaviour carries this same block; keep the copies identical.
    // _vvbcNames: component, sync mode, then the events by VvbcBegin index. _vvbcStats: [0] period start,
    // [1] next flush, [2] requests, [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes,
    // then calls, samples, summed seconds and max seconds per event.
    private string[] _vvbcNames = { "GameControlPanelBehaviour", "none", "Start", "OnEnable", "_OnMatchChanged", "_OnAuthorityChanged", "_OnContactsChanged", "_OnUmpireChanged", "_ClearReviews", "_Initialize", "_StartMatch", "_EndMatch", "_StartLive", "_Time", "_ForceTime", "_NextTransferTarget", "_ClaimUmpire", "_Transfer", "_EditLoad", "_EditPrevField", "_EditNextField", "_EditMinus", "_EditPlus", "_EditApply", "_RulingBall", "_RulingStrike", "_RulingFoul", "_RulingHitByPitch", "_RulingWalk", "_RulingStrikeoutCaught", "_RulingThirdStrikeUncaught", "_RulingFair", "_RulingCatch", "_RulingForceOut", "_RulingForceSafe", "_RulingTagOut", "_RulingAdvance", "_RulingRunScored", "_RulingAward", "_RulingOut", "_RulingHit", "_RulingError", "_RulingClearPending", "_NextRulingRunner", "_NextRulingTarget" };
    private double[] _vvbcStats = new double[8 + 4 * 43];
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
    // Fields of the correction buffer.
    public const int FieldPhase = 0;
    public const int FieldInning = 1;
    public const int FieldHalf = 2;
    public const int FieldOuts = 3;
    public const int FieldBalls = 4;
    public const int FieldStrikes = 5;
    public const int FieldScoreInning = 6;   // which inning the two run fields edit
    public const int FieldAwayRuns = 7;
    public const int FieldHomeRuns = 8;
    public const int FieldAwayHits = 9;
    public const int FieldHomeHits = 10;
    public const int FieldAwayErrors = 11;
    public const int FieldHomeErrors = 12;
    public const int FieldAwayCursor = 13;
    public const int FieldHomeCursor = 14;
    public const int FieldBatter = 15;
    public const int Field1B = 16;
    public const int Field2B = 17;
    public const int Field3B = 18;
    public const int FieldAttention = 19;
    public const int FieldResult = 20;
    public const int FieldCount = 21;

    public MatchControllerBehaviour controller;
    public ProductionMatchOperatorAuthorityBehaviour authority;
    [Tooltip("Contact event receiver (MatchManager). Empty = no contact log.")]
    public MatchEventReceiverBehaviour contacts;
    [Tooltip("Automatic umpire (MatchManager). Empty = no review list.")]
    public UmpireEngineBehaviour umpireEngine;

    [Header("Display")]
    public TextMeshProUGUI statusText;
    public TextMeshProUGUI scoreText;
    public TextMeshProUGUI situationText;
    public TextMeshProUGUI playersText;
    public TextMeshProUGUI umpireText;
    public TextMeshProUGUI answerText;
    public TextMeshProUGUI editText;
    public TextMeshProUGUI rulingText;
    [Tooltip("Recent contact events (base touch / tag), newest first. Facts only, not rulings.")]
    public TextMeshProUGUI contactText;
    [Range(1, 16)] public int contactLines = 4;
    [Tooltip("What the automatic umpire handed to the umpire in the live play (review items), newest first.")]
    public TextMeshProUGUI reviewText;
    [Range(1, 8)] public int reviewLines = 3;
    [Tooltip("Clears the review list once the umpire has dealt with it (umpire only).")]
    public Button clearReviewsButton;

    [Header("Match")]
    public Button initializeButton;
    public Button startMatchButton;
    public Button endMatchButton;
    public Button startLiveButton;
    public Button timeButton;
    public Button forceTimeButton;
    public Button transferTargetButton;
    public Button transferButton;
    [Tooltip("Takes the umpire authority for the local player (anyone, at any time). Empty = the Controls/Match/ClaimUmpire button of this panel, if there is one.")]
    public Button claimButton;
    [Tooltip("Correction buttons (load, field, -/+, apply): enabled for the umpire while dead.")]
    public Button[] editButtons = new Button[0];
    [Tooltip("Shown only for the umpire when the controller allows development rulings.")]
    public GameObject developmentRulings;
    public int nameLimit = 14;

    private readonly int[] _view = new int[MatchRules.Length];
    private readonly int[] _edit = new int[MatchRules.Length];
    private bool _editLoaded;
    private int _editField = FieldInning;
    private int _editInning = 1;
    private int _transferTarget;
    private int _rulingBase;        // base of the runner the runner rulings name (0 = batter-runner)
    private int _rulingTarget = 1;  // base the force / advance / award rulings name
    private bool _registered;
    private const int MaxPlayers = 128;
    private readonly VRCPlayerApi[] _players = new VRCPlayerApi[MaxPlayers];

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
        Register();
        Refresh();
    }

#if VVBC_PROFILING
    void OnEnable()
    {
        double vvbcStart = VvbcBegin(1, false);
        VvbcBody_OnEnable();
        VvbcEnd(1, vvbcStart);
    }
    private void VvbcBody_OnEnable()
#else
    void OnEnable()
#endif
    {
        if (_registered) Refresh();
    }

    private void Register()
    {
        if (_registered) return;
        _registered = true;
        // Scene instances that override this panel's variables keep their own table, without
        // a field added to the prefab later: find the prefab's button by its place.
        if (claimButton == null)
        {
            Transform claim = transform.Find("Controls/Match/ClaimUmpire");
            if (claim != null) claimButton = claim.GetComponent<Button>();
        }
        UdonBehaviour self = (UdonBehaviour)GetComponent(typeof(UdonBehaviour));
        if (controller != null) controller.AddChangeListener(self);
        if (authority != null) authority.AddChangeListener(self);
        if (contacts != null) contacts.AddChangeListener(self);
        if (umpireEngine != null) umpireEngine.AddChangeListener(self);
    }

#if VVBC_PROFILING
    public void _OnMatchChanged() { double vvbcStart = VvbcBegin(2, false); VvbcBodyU_OnMatchChanged(); VvbcEnd(2, vvbcStart); } private void VvbcBodyU_OnMatchChanged() { Refresh(); }
#else
    public void _OnMatchChanged() { Refresh(); }
#endif
#if VVBC_PROFILING
    public void _OnAuthorityChanged() { double vvbcStart = VvbcBegin(3, false); VvbcBodyU_OnAuthorityChanged(); VvbcEnd(3, vvbcStart); } private void VvbcBodyU_OnAuthorityChanged() { Refresh(); }
#else
    public void _OnAuthorityChanged() { Refresh(); }
#endif
#if VVBC_PROFILING
    public void _OnContactsChanged() { double vvbcStart = VvbcBegin(4, false); VvbcBodyU_OnContactsChanged(); VvbcEnd(4, vvbcStart); } private void VvbcBodyU_OnContactsChanged() { RefreshContacts(); }
#else
    public void _OnContactsChanged() { RefreshContacts(); }
#endif
#if VVBC_PROFILING
    public void _OnUmpireChanged() { double vvbcStart = VvbcBegin(5, false); VvbcBodyU_OnUmpireChanged(); VvbcEnd(5, vvbcStart); } private void VvbcBodyU_OnUmpireChanged() { RefreshReviews(); }
#else
    public void _OnUmpireChanged() { RefreshReviews(); }
#endif

    // The umpire has dealt with the review items: they no longer flag the commit. Nothing is ruled.
#if VVBC_PROFILING
    public void _ClearReviews()
    {
        double vvbcStart = VvbcBegin(6, false);
        VvbcBodyU_ClearReviews();
        VvbcEnd(6, vvbcStart);
    }
    private void VvbcBodyU_ClearReviews()
#else
    public void _ClearReviews()
#endif
    {
        if (umpireEngine != null && controller != null && controller.IsLocalUmpire()) umpireEngine.SubmitClearReviews();
    }

    private void RefreshReviews()
    {
        if (clearReviewsButton != null)
            clearReviewsButton.interactable = umpireEngine != null && controller != null && controller.IsLocalUmpire() && umpireEngine.GetReviewCount() > 0;
        if (reviewText == null || umpireEngine == null) return;
        int count = Mathf.Min(umpireEngine.GetReviewCount(), reviewLines);
        string text = "Umpire review (" + umpireEngine.GetReviewCount() + ")";
        for (int i = 0; i < count; i++)
        {
            int player = umpireEngine.GetReviewField(i, 1);
            text += "\n" + UmpireReviewNames.Name(umpireEngine.GetReviewField(i, 0)) + (player > 0 ? " " + Name(player) : "")
                + " (" + umpireEngine.GetReviewField(i, 2) + ")";
        }
        SetText(reviewText, text);
    }

    // ---- Buttons ----

#if VVBC_PROFILING
    public void _Initialize()
    {
        double vvbcStart = VvbcBegin(7, false);
        VvbcBodyU_Initialize();
        VvbcEnd(7, vvbcStart);
    }
    private void VvbcBodyU_Initialize()
#else
    public void _Initialize()
#endif
    {
        // After a recovery that found only invalid states, Initialize is the umpire's reset.
        if (controller != null && controller.IsRecoveryFailed() && controller.IsLocalUmpire()) controller.SubmitRecoveryReset();
        else if (Umpire()) controller.SubmitInitializeMatch();
    }
#if VVBC_PROFILING
    public void _StartMatch() { double vvbcStart = VvbcBegin(8, false); VvbcBodyU_StartMatch(); VvbcEnd(8, vvbcStart); } private void VvbcBodyU_StartMatch() { if (Umpire()) controller.SubmitStartMatch(); }
#else
    public void _StartMatch() { if (Umpire()) controller.SubmitStartMatch(); }
#endif
#if VVBC_PROFILING
    public void _EndMatch() { double vvbcStart = VvbcBegin(9, false); VvbcBodyU_EndMatch(); VvbcEnd(9, vvbcStart); } private void VvbcBodyU_EndMatch() { if (Umpire()) controller.SubmitEndMatch(ResultByScore(controller.GetRuns(0), controller.GetRuns(1))); }
#else
    public void _EndMatch() { if (Umpire()) controller.SubmitEndMatch(ResultByScore(controller.GetRuns(0), controller.GetRuns(1))); }
#endif
#if VVBC_PROFILING
    public void _StartLive() { double vvbcStart = VvbcBegin(10, false); VvbcBodyU_StartLive(); VvbcEnd(10, vvbcStart); } private void VvbcBodyU_StartLive() { if (Umpire()) controller.SubmitStartLive(); }
#else
    public void _StartLive() { if (Umpire()) controller.SubmitStartLive(); }
#endif
#if VVBC_PROFILING
    public void _Time() { double vvbcStart = VvbcBegin(11, false); VvbcBodyU_Time(); VvbcEnd(11, vvbcStart); } private void VvbcBodyU_Time() { if (controller != null && controller.IsLive()) controller.SubmitTime(); }
#else
    public void _Time() { if (controller != null && controller.IsLive()) controller.SubmitTime(); }
#endif
#if VVBC_PROFILING
    public void _ForceTime() { double vvbcStart = VvbcBegin(12, false); VvbcBodyU_ForceTime(); VvbcEnd(12, vvbcStart); } private void VvbcBodyU_ForceTime() { if (Umpire() && controller.IsLive()) controller.SubmitForceTime(); }
#else
    public void _ForceTime() { if (Umpire() && controller.IsLive()) controller.SubmitForceTime(); }
#endif

#if VVBC_PROFILING
    public void _NextTransferTarget()
    {
        double vvbcStart = VvbcBegin(13, false);
        VvbcBodyU_NextTransferTarget();
        VvbcEnd(13, vvbcStart);
    }
    private void VvbcBodyU_NextTransferTarget()
#else
    public void _NextTransferTarget()
#endif
    {
        _transferTarget = NextPlayer(_transferTarget, true);
        Refresh();
    }

    // Anyone present takes the umpire authority for themselves, live play or not.
#if VVBC_PROFILING
    public void _ClaimUmpire()
    {
        double vvbcStart = VvbcBegin(14, false);
        VvbcBodyU_ClaimUmpire();
        VvbcEnd(14, vvbcStart);
    }
    private void VvbcBodyU_ClaimUmpire()
#else
    public void _ClaimUmpire()
#endif
    {
        if (authority != null) authority.SubmitClaim();
    }

#if VVBC_PROFILING
    public void _Transfer()
    {
        double vvbcStart = VvbcBegin(15, false);
        VvbcBodyU_Transfer();
        VvbcEnd(15, vvbcStart);
    }
    private void VvbcBodyU_Transfer()
#else
    public void _Transfer()
#endif
    {
        if (authority == null || _transferTarget <= 0) return;
        authority.SubmitTransfer(_transferTarget);
    }

#if VVBC_PROFILING
    public void _EditLoad()
    {
        double vvbcStart = VvbcBegin(16, false);
        VvbcBodyU_EditLoad();
        VvbcEnd(16, vvbcStart);
    }
    private void VvbcBodyU_EditLoad()
#else
    public void _EditLoad()
#endif
    {
        if (controller == null || !controller.CopyMatchState(_edit)) return;
        _editLoaded = true;
        _editInning = _edit[MatchRules.Inning];
        Refresh();
    }

#if VVBC_PROFILING
    public void _EditPrevField() { double vvbcStart = VvbcBegin(17, false); VvbcBodyU_EditPrevField(); VvbcEnd(17, vvbcStart); } private void VvbcBodyU_EditPrevField() { _editField = (_editField + FieldCount - 1) % FieldCount; Refresh(); }
#else
    public void _EditPrevField() { _editField = (_editField + FieldCount - 1) % FieldCount; Refresh(); }
#endif
#if VVBC_PROFILING
    public void _EditNextField() { double vvbcStart = VvbcBegin(18, false); VvbcBodyU_EditNextField(); VvbcEnd(18, vvbcStart); } private void VvbcBodyU_EditNextField() { _editField = (_editField + 1) % FieldCount; Refresh(); }
#else
    public void _EditNextField() { _editField = (_editField + 1) % FieldCount; Refresh(); }
#endif
#if VVBC_PROFILING
    public void _EditMinus() { double vvbcStart = VvbcBegin(19, false); VvbcBodyU_EditMinus(); VvbcEnd(19, vvbcStart); } private void VvbcBodyU_EditMinus() { Step(-1); }
#else
    public void _EditMinus() { Step(-1); }
#endif
#if VVBC_PROFILING
    public void _EditPlus() { double vvbcStart = VvbcBegin(20, false); VvbcBodyU_EditPlus(); VvbcEnd(20, vvbcStart); } private void VvbcBodyU_EditPlus() { Step(1); }
#else
    public void _EditPlus() { Step(1); }
#endif

#if VVBC_PROFILING
    public void _EditApply()
    {
        double vvbcStart = VvbcBegin(21, false);
        VvbcBodyU_EditApply();
        VvbcEnd(21, vvbcStart);
    }
    private void VvbcBodyU_EditApply()
#else
    public void _EditApply()
#endif
    {
        if (!_editLoaded || !Umpire()) return;
        controller.SubmitCorrection(_edit, _editField);
        _editLoaded = false;
        Refresh();
    }

    private void Step(int delta)
    {
        if (!_editLoaded) return;
        if (_editField == FieldScoreInning)
            _editInning = Mathf.Clamp(_editInning + delta, 1, MatchRules.MaxInnings);
        else if (IsPlayerField(_editField))
            SetPlayerField(_edit, _editField, delta > 0 ? NextPlayer(PlayerField(_edit, _editField), false) : 0);
        else
            StepField(_edit, _editField, delta, _editInning);
        Refresh();
    }

    // Development rulings (the umpire, with allowDevelopmentRulings).
#if VVBC_PROFILING
    public void _RulingBall() { double vvbcStart = VvbcBegin(22, false); VvbcBodyU_RulingBall(); VvbcEnd(22, vvbcStart); } private void VvbcBodyU_RulingBall() { Ruling(PlayRules.JudgeBall, false); }
#else
    public void _RulingBall() { Ruling(PlayRules.JudgeBall, false); }
#endif
#if VVBC_PROFILING
    public void _RulingStrike() { double vvbcStart = VvbcBegin(23, false); VvbcBodyU_RulingStrike(); VvbcEnd(23, vvbcStart); } private void VvbcBodyU_RulingStrike() { Ruling(PlayRules.JudgeCalledStrike, false); }
#else
    public void _RulingStrike() { Ruling(PlayRules.JudgeCalledStrike, false); }
#endif
#if VVBC_PROFILING
    public void _RulingFoul() { double vvbcStart = VvbcBegin(24, false); VvbcBodyU_RulingFoul(); VvbcEnd(24, vvbcStart); } private void VvbcBodyU_RulingFoul() { Ruling(PlayRules.JudgeFoul, false); }
#else
    public void _RulingFoul() { Ruling(PlayRules.JudgeFoul, false); }
#endif
#if VVBC_PROFILING
    public void _RulingHitByPitch() { double vvbcStart = VvbcBegin(25, false); VvbcBodyU_RulingHitByPitch(); VvbcEnd(25, vvbcStart); } private void VvbcBodyU_RulingHitByPitch() { Ruling(PlayRules.JudgeHitByPitch, false); }
#else
    public void _RulingHitByPitch() { Ruling(PlayRules.JudgeHitByPitch, false); }
#endif
#if VVBC_PROFILING
    public void _RulingWalk() { double vvbcStart = VvbcBegin(26, false); VvbcBodyU_RulingWalk(); VvbcEnd(26, vvbcStart); } private void VvbcBodyU_RulingWalk() { Ruling(PlayRules.JudgeWalk, false); }
#else
    public void _RulingWalk() { Ruling(PlayRules.JudgeWalk, false); }
#endif
#if VVBC_PROFILING
    public void _RulingStrikeoutCaught() { double vvbcStart = VvbcBegin(27, false); VvbcBodyU_RulingStrikeoutCaught(); VvbcEnd(27, vvbcStart); } private void VvbcBodyU_RulingStrikeoutCaught() { Ruling(PlayRules.JudgeStrikeoutCaught, false); }
#else
    public void _RulingStrikeoutCaught() { Ruling(PlayRules.JudgeStrikeoutCaught, false); }
#endif
#if VVBC_PROFILING
    public void _RulingThirdStrikeUncaught() { double vvbcStart = VvbcBegin(28, false); VvbcBodyU_RulingThirdStrikeUncaught(); VvbcEnd(28, vvbcStart); } private void VvbcBodyU_RulingThirdStrikeUncaught() { Ruling(PlayRules.JudgeThirdStrikeUncaught, false); }
#else
    public void _RulingThirdStrikeUncaught() { Ruling(PlayRules.JudgeThirdStrikeUncaught, false); }
#endif
#if VVBC_PROFILING
    public void _RulingFair() { double vvbcStart = VvbcBegin(29, false); VvbcBodyU_RulingFair(); VvbcEnd(29, vvbcStart); } private void VvbcBodyU_RulingFair() { Ruling(PlayRules.JudgeFairBall, false); }
#else
    public void _RulingFair() { Ruling(PlayRules.JudgeFairBall, false); }
#endif
#if VVBC_PROFILING
    public void _RulingCatch() { double vvbcStart = VvbcBegin(30, false); VvbcBodyU_RulingCatch(); VvbcEnd(30, vvbcStart); } private void VvbcBodyU_RulingCatch() { Ruling(PlayRules.JudgeCatch, _rulingBase == 0); }
#else
    public void _RulingCatch() { Ruling(PlayRules.JudgeCatch, _rulingBase == 0); }
#endif
#if VVBC_PROFILING
    public void _RulingForceOut() { double vvbcStart = VvbcBegin(31, false); VvbcBodyU_RulingForceOut(); VvbcEnd(31, vvbcStart); } private void VvbcBodyU_RulingForceOut() { Ruling(PlayRules.JudgeForceOut, true); }
#else
    public void _RulingForceOut() { Ruling(PlayRules.JudgeForceOut, true); }
#endif
#if VVBC_PROFILING
    public void _RulingForceSafe() { double vvbcStart = VvbcBegin(32, false); VvbcBodyU_RulingForceSafe(); VvbcEnd(32, vvbcStart); } private void VvbcBodyU_RulingForceSafe() { Ruling(PlayRules.JudgeForceSafe, true); }
#else
    public void _RulingForceSafe() { Ruling(PlayRules.JudgeForceSafe, true); }
#endif
#if VVBC_PROFILING
    public void _RulingTagOut() { double vvbcStart = VvbcBegin(33, false); VvbcBodyU_RulingTagOut(); VvbcEnd(33, vvbcStart); } private void VvbcBodyU_RulingTagOut() { Ruling(PlayRules.JudgeTagOut, true); }
#else
    public void _RulingTagOut() { Ruling(PlayRules.JudgeTagOut, true); }
#endif
#if VVBC_PROFILING
    public void _RulingAdvance() { double vvbcStart = VvbcBegin(34, false); VvbcBodyU_RulingAdvance(); VvbcEnd(34, vvbcStart); } private void VvbcBodyU_RulingAdvance() { Ruling(PlayRules.JudgeRunnerAdvance, true); }
#else
    public void _RulingAdvance() { Ruling(PlayRules.JudgeRunnerAdvance, true); }
#endif
#if VVBC_PROFILING
    public void _RulingRunScored() { double vvbcStart = VvbcBegin(35, false); VvbcBodyU_RulingRunScored(); VvbcEnd(35, vvbcStart); } private void VvbcBodyU_RulingRunScored() { Ruling(PlayRules.JudgeRunScored, true); }
#else
    public void _RulingRunScored() { Ruling(PlayRules.JudgeRunScored, true); }
#endif
#if VVBC_PROFILING
    public void _RulingAward() { double vvbcStart = VvbcBegin(36, false); VvbcBodyU_RulingAward(); VvbcEnd(36, vvbcStart); } private void VvbcBodyU_RulingAward() { Ruling(PlayRules.RulingAwardBase, true); }
#else
    public void _RulingAward() { Ruling(PlayRules.RulingAwardBase, true); }
#endif
#if VVBC_PROFILING
    public void _RulingOut() { double vvbcStart = VvbcBegin(37, false); VvbcBodyU_RulingOut(); VvbcEnd(37, vvbcStart); } private void VvbcBodyU_RulingOut() { Ruling(PlayRules.RulingOut, true); }
#else
    public void _RulingOut() { Ruling(PlayRules.RulingOut, true); }
#endif
#if VVBC_PROFILING
    public void _RulingHit() { double vvbcStart = VvbcBegin(38, false); VvbcBodyU_RulingHit(); VvbcEnd(38, vvbcStart); } private void VvbcBodyU_RulingHit() { if (Umpire()) controller.SubmitRuling(PlayRules.RulingHit, 0, controller.GetOffenseTeam()); }
#else
    public void _RulingHit() { if (Umpire()) controller.SubmitRuling(PlayRules.RulingHit, 0, controller.GetOffenseTeam()); }
#endif
#if VVBC_PROFILING
    public void _RulingError() { double vvbcStart = VvbcBegin(39, false); VvbcBodyU_RulingError(); VvbcEnd(39, vvbcStart); } private void VvbcBodyU_RulingError() { if (Umpire()) controller.SubmitRuling(PlayRules.RulingError, 0, controller.GetDefenseTeam()); }
#else
    public void _RulingError() { if (Umpire()) controller.SubmitRuling(PlayRules.RulingError, 0, controller.GetDefenseTeam()); }
#endif
#if VVBC_PROFILING
    public void _RulingClearPending() { double vvbcStart = VvbcBegin(40, false); VvbcBodyU_RulingClearPending(); VvbcEnd(40, vvbcStart); } private void VvbcBodyU_RulingClearPending() { Ruling(PlayRules.RulingClearPending, false); }
#else
    public void _RulingClearPending() { Ruling(PlayRules.RulingClearPending, false); }
#endif
#if VVBC_PROFILING
    public void _NextRulingRunner() { double vvbcStart = VvbcBegin(41, false); VvbcBodyU_NextRulingRunner(); VvbcEnd(41, vvbcStart); } private void VvbcBodyU_NextRulingRunner() { _rulingBase = (_rulingBase + 1) % 4; Refresh(); }
#else
    public void _NextRulingRunner() { _rulingBase = (_rulingBase + 1) % 4; Refresh(); }
#endif
#if VVBC_PROFILING
    public void _NextRulingTarget() { double vvbcStart = VvbcBegin(42, false); VvbcBodyU_NextRulingTarget(); VvbcEnd(42, vvbcStart); } private void VvbcBodyU_NextRulingTarget() { _rulingTarget = _rulingTarget % 4 + 1; Refresh(); }
#else
    public void _NextRulingTarget() { _rulingTarget = _rulingTarget % 4 + 1; Refresh(); }
#endif

    // withRunner: the ruling names the runner on _rulingBase (Catch with a batter-runner).
    private void Ruling(int code, bool withRunner)
    {
        if (!Umpire() || !controller.IsLive()) return;
        int runner = withRunner ? controller.GetRunnerIdOnBase(_rulingBase) : 0;
        if (withRunner && runner == 0 && code != PlayRules.RulingOut) return;
        controller.SubmitRuling(code, runner, _rulingTarget);
    }

    private bool Umpire()
    {
        return controller != null && controller.IsMatchReady() && controller.IsLocalUmpire();
    }

    // ---- Pure rules (tested) ----

    public static int ResultByScore(int away, int home)
    {
        if (away > home) return MatchRules.ResultAwayWin;
        if (home > away) return MatchRules.ResultHomeWin;
        return MatchRules.ResultTie;
    }

    public static bool IsPlayerField(int field)
    {
        return field == FieldBatter || field == Field1B || field == Field2B || field == Field3B;
    }

    public static int PlayerField(int[] m, int field)
    {
        if (field == FieldBatter) return m[MatchRules.PaBatter];
        if (field >= Field1B && field <= Field3B) return m[MatchRules.Runners + field - Field1B];
        return 0;
    }

    public static void SetPlayerField(int[] m, int field, int playerId)
    {
        if (field == FieldBatter)
        {
            m[MatchRules.PaBatter] = playerId;
            if (playerId > 0 && m[MatchRules.PaId] == 0) m[MatchRules.PaId] = 1;
        }
        else if (field >= Field1B && field <= Field3B) m[MatchRules.Runners + field - Field1B] = playerId;
    }

    // The value a numeric field shows (cursors as orders 1..9).
    public static int FieldValue(int[] m, int field, int inning)
    {
        switch (field)
        {
            case FieldPhase: return m[MatchRules.Phase];
            case FieldInning: return m[MatchRules.Inning];
            case FieldHalf: return m[MatchRules.Half];
            case FieldOuts: return m[MatchRules.Outs];
            case FieldBalls: return m[MatchRules.Balls];
            case FieldStrikes: return m[MatchRules.Strikes];
            case FieldScoreInning: return inning;
            case FieldAwayRuns: return MatchRules.RunsIn(m, 0, inning);
            case FieldHomeRuns: return MatchRules.RunsIn(m, 1, inning);
            case FieldAwayHits: return m[MatchRules.Hits];
            case FieldHomeHits: return m[MatchRules.Hits + 1];
            case FieldAwayErrors: return m[MatchRules.Errors];
            case FieldHomeErrors: return m[MatchRules.Errors + 1];
            case FieldAwayCursor: return m[MatchRules.Cursor] + 1;
            case FieldHomeCursor: return m[MatchRules.Cursor + 1] + 1;
            case FieldAttention: return m[MatchRules.Attention];
            case FieldResult: return m[MatchRules.Result];
        }
        return PlayerField(m, field);
    }

    // Moves a numeric field within its range. Nothing is checked against the other fields
    // here: the Owner rejects an inconsistent proposal and names the broken rule.
    public static void StepField(int[] m, int field, int delta, int inning)
    {
        switch (field)
        {
            case FieldPhase: m[MatchRules.Phase] = Mathf.Clamp(m[MatchRules.Phase] + delta, 0, 2); return;
            case FieldInning: m[MatchRules.Inning] = Mathf.Clamp(m[MatchRules.Inning] + delta, 1, MatchRules.MaxInnings); return;
            case FieldHalf: m[MatchRules.Half] = 1 - m[MatchRules.Half]; return;
            case FieldOuts: m[MatchRules.Outs] = Mathf.Clamp(m[MatchRules.Outs] + delta, 0, 2); return;
            case FieldBalls: m[MatchRules.Balls] = Mathf.Clamp(m[MatchRules.Balls] + delta, 0, 3); return;
            case FieldStrikes: m[MatchRules.Strikes] = Mathf.Clamp(m[MatchRules.Strikes] + delta, 0, 2); return;
            case FieldAwayRuns: StepRuns(m, 0, inning, delta); return;
            case FieldHomeRuns: StepRuns(m, 1, inning, delta); return;
            case FieldAwayHits: m[MatchRules.Hits] = Mathf.Max(0, m[MatchRules.Hits] + delta); return;
            case FieldHomeHits: m[MatchRules.Hits + 1] = Mathf.Max(0, m[MatchRules.Hits + 1] + delta); return;
            case FieldAwayErrors: m[MatchRules.Errors] = Mathf.Max(0, m[MatchRules.Errors] + delta); return;
            case FieldHomeErrors: m[MatchRules.Errors + 1] = Mathf.Max(0, m[MatchRules.Errors + 1] + delta); return;
            case FieldAwayCursor: m[MatchRules.Cursor] = (m[MatchRules.Cursor] + delta + RosterRules.OrderCount) % RosterRules.OrderCount; return;
            case FieldHomeCursor: m[MatchRules.Cursor + 1] = (m[MatchRules.Cursor + 1] + delta + RosterRules.OrderCount) % RosterRules.OrderCount; return;
            case FieldAttention: if (delta < 0) m[MatchRules.Attention] = 0; return;
            case FieldResult: m[MatchRules.Result] = Mathf.Clamp(m[MatchRules.Result] + delta, 0, 3); return;
        }
    }

    private static void StepRuns(int[] m, int team, int inning, int delta)
    {
        if (!MatchRules.ValidInning(inning)) return;
        int at = MatchRules.InningRunsIndex(team, inning);
        m[at] = Mathf.Max(0, m[at] + delta);
    }

    public static string FieldName(int field)
    {
        switch (field)
        {
            case FieldPhase: return "Phase";
            case FieldInning: return "Inning";
            case FieldHalf: return "Top/Bottom";
            case FieldOuts: return "Outs";
            case FieldBalls: return "Balls";
            case FieldStrikes: return "Strikes";
            case FieldScoreInning: return "Runs of inning";
            case FieldAwayRuns: return "Away runs";
            case FieldHomeRuns: return "Home runs";
            case FieldAwayHits: return "Away H";
            case FieldHomeHits: return "Home H";
            case FieldAwayErrors: return "Away E";
            case FieldHomeErrors: return "Home E";
            case FieldAwayCursor: return "Away order";
            case FieldHomeCursor: return "Home order";
            case FieldBatter: return "Batter";
            case Field1B: return "1B runner";
            case Field2B: return "2B runner";
            case Field3B: return "3B runner";
            case FieldAttention: return "Attention (- clears)";
            case FieldResult: return "Result";
        }
        return "";
    }

    // "  1 2 3 ... | R H E" lines for innings 1..count.
    public static string ScoreLines(int[] m, int count)
    {
        string head = "     ";
        string away = "AWAY ";
        string home = "HOME ";
        for (int i = 1; i <= count; i++)
        {
            head += Pad(i.ToString());
            away += Pad(MatchRules.InningReached(m, 0, i) ? MatchRules.RunsIn(m, 0, i).ToString() : "");
            home += Pad(MatchRules.InningReached(m, 1, i) ? MatchRules.RunsIn(m, 1, i).ToString() : "");
        }
        head += "|  R  H  E";
        away += "|" + Pad(MatchRules.TeamRuns(m, 0).ToString()) + Pad(m[MatchRules.Hits].ToString()) + Pad(m[MatchRules.Errors].ToString());
        home += "|" + Pad(MatchRules.TeamRuns(m, 1).ToString()) + Pad(m[MatchRules.Hits + 1].ToString()) + Pad(m[MatchRules.Errors + 1].ToString());
        return head + "\n" + away + "\n" + home;
    }

    private static string Pad(string text)
    {
        while (text.Length < 3) text = " " + text;
        return text;
    }

    public static string SituationLine(int[] m)
    {
        string half = m[MatchRules.Half] == MatchRules.HalfTop ? "Top" : "Bottom";
        return half + " " + m[MatchRules.Inning] + "   B " + m[MatchRules.Balls] + "  S " + m[MatchRules.Strikes] + "  O " + m[MatchRules.Outs];
    }

    public static string PhaseName(int phase, int result)
    {
        if (phase == MatchRules.PhaseNotStarted) return "Not started";
        if (phase == MatchRules.PhaseInProgress) return "In progress";
        if (result == MatchRules.ResultAwayWin) return "Final: Away wins";
        if (result == MatchRules.ResultHomeWin) return "Final: Home wins";
        return "Final: tie";
    }

    // ---- Display ----

    private void Refresh()
    {
        if (controller == null) return;
        bool ready = controller.IsMatchReady();
        bool live = controller.IsLive();
        bool umpire = ready && controller.IsLocalUmpire();
        if (!ready || !controller.CopyEffectiveState(_view))
        {
            bool failed = controller.IsRecoveryFailed();
            SetText(statusText, failed ? "Recovery found no valid match state.\nUmpire: Initialize starts a new match (flagged)."
                : controller.IsRecovering() ? "Recovering the match state…" : "Syncing the match…");
            SetText(scoreText, "");
            SetText(situationText, "");
            SetText(playersText, "");
            SetButtons(false, false, false);
            SetInteractable(initializeButton, failed && controller.IsLocalUmpire());
            RefreshClaim();
            return;
        }
        string status = (live ? "LIVE" : "DEAD") + "   " + PhaseName(_view[MatchRules.Phase], _view[MatchRules.Result])
            + "\nplay " + controller.GetPlayId() + " (rev " + controller.GetPlayRevision() + ")   match rev " + controller.GetMatchRevision()
            + "   last committed " + controller.GetLastCommittedPlayId();
        if (controller.IsPreparingLive()) status += "\nLocking the roster…";
        if (live && !controller.RosterLockHolds()) status += "\nRoster lock lost: rulings paused";
        if (controller.GetLastStartRejection() != 0) status += "\nLive start refused (" + controller.GetLastStartRejection() + ")";
        int attention = controller.GetAttention();
        if (attention != 0) status += "\nNeeds the umpire (attention " + attention + ")";
        if (controller.IsHalfEndPending()) status += "\nThird out: Time to change sides";
        if (controller.IsStrikeoutPending()) status += "\nThird strike: caught or not?";
        if (controller.GetSerializationFailureStreak() > 0) status += "\n(match send retrying)";
        SetText(statusText, status);
        // Monospaced so the inning columns line up whatever the font.
        SetText(scoreText, "<mspace=0.6em>" + ScoreLines(_view, Mathf.Min(controller.GetInningsToShow(), MatchRules.MaxInnings)));
        SetText(situationText, SituationLine(_view));
        string players = "Batter: " + Name(_view[MatchRules.PaBatter]) + "   (PA " + _view[MatchRules.PaId] + ")";
        for (int b = 1; b <= 3; b++) players += "\n" + b + "B: " + Name(_view[MatchRules.Runners + b - 1]);
        if (live) players += "\nPitch " + controller.GetPitchSequence() + "   pending rulings " + controller.GetPendingRulingCount();
        SetText(playersText, players);
        SetText(umpireText, "Umpire: " + Name(authority != null ? authority.GetUmpireId() : 0)
            + (umpire ? "  (you)" : "") + "   hand over to: " + Name(_transferTarget));
        if (controller.GetLastCommand() != 0)
            SetText(answerText, "Last request " + controller.GetLastCommand() + ": " + controller.GetLastCommandResult());
        if (_editLoaded)
            SetText(editText, "Edit  " + FieldName(_editField) + " = "
                + (IsPlayerField(_editField) ? Name(PlayerField(_edit, _editField)) : FieldValue(_edit, _editField, _editInning).ToString())
                + "   (inning " + _editInning + ")");
        else SetText(editText, umpire && !live ? "Load the state to correct it" : "");
        SetText(rulingText, "Runner on " + (_rulingBase == 0 ? "home" : _rulingBase + "B") + ": " + Name(PlayerOnRulingBase())
            + "   target " + (_rulingTarget == 4 ? "home" : _rulingTarget + "B"));
        SetButtons(true, live, umpire);
        RefreshClaim();
        RefreshContacts();
        RefreshReviews();
    }

    // The receiver's recent checked contact events: play, type, who, base or target, result.
    private void RefreshContacts()
    {
        if (contactText == null || contacts == null) return;
        int count = Mathf.Min(contacts.GetLogCount(), contactLines);
        string text = "Contacts (" + contacts.GetLogTotal() + ")";
        for (int i = 0; i < count; i++)
        {
            int type = contacts.GetLogEntry(i, MatchEventReceiverBehaviour.LogType);
            text += "\n" + contacts.GetLogEntry(i, MatchEventReceiverBehaviour.LogPlay) + "-" + contacts.GetLogEntry(i, MatchEventReceiverBehaviour.LogSeq)
                + " " + ContactRules.TypeName(type) + " " + Name(contacts.GetLogEntry(i, MatchEventReceiverBehaviour.LogSource))
                + (type == ContactRules.TypeTagContactEnter ? " > " + Name(contacts.GetLogEntry(i, MatchEventReceiverBehaviour.LogTarget))
                    : " " + ContactRules.BaseName(contacts.GetLogEntry(i, MatchEventReceiverBehaviour.LogBase)))
                + " " + ContactRules.PartName(ContactRules.PrimaryPart(contacts.GetLogEntry(i, MatchEventReceiverBehaviour.LogParts)))
                + " [" + contacts.GetLogEntry(i, MatchEventReceiverBehaviour.LogResult) + "]";
        }
        SetText(contactText, text);
    }

    private int PlayerOnRulingBase()
    {
        int runner = controller.GetRunnerIdOnBase(_rulingBase);
        for (int s = 0; s < RunnerRules.SlotCount; s++)
            if (runner != 0 && controller.GetRunnerId(s) == runner) return controller.GetRunnerPlayer(s);
        return 0;
    }

    private void SetButtons(bool ready, bool live, bool umpire)
    {
        bool dead = ready && !live && !controller.IsPreparingLive();
        int phase = _view[MatchRules.Phase];
        SetInteractable(initializeButton, umpire && dead);
        SetInteractable(startMatchButton, umpire && dead && phase == MatchRules.PhaseNotStarted);
        SetInteractable(endMatchButton, umpire && dead && phase == MatchRules.PhaseInProgress);
        SetInteractable(startLiveButton, umpire && dead && phase == MatchRules.PhaseInProgress);
        SetInteractable(timeButton, ready && live);
        SetInteractable(forceTimeButton, umpire && live);
        SetInteractable(transferTargetButton, umpire);
        SetInteractable(transferButton, umpire && _transferTarget > 0);
        for (int i = 0; i < editButtons.Length; i++) SetInteractable(editButtons[i], umpire && dead);
        if (developmentRulings != null) developmentRulings.SetActive(umpire && controller.allowDevelopmentRulings);
    }

    // The authority decides on its own state, so a claim works while the match is not ready
    // (an umpire may be needed to recover it).
    private void RefreshClaim()
    {
        SetInteractable(claimButton, CanClaim(authority != null && authority.IsReady(), authority != null && authority.IsLocalUmpire()));
    }

    public static bool CanClaim(bool authorityReady, bool localIsUmpire) { return authorityReady && !localIsUmpire; }

    private static void SetInteractable(Button button, bool on)
    {
        if (button != null) button.interactable = on;
    }

    private static void SetText(TextMeshProUGUI text, string value)
    {
        if (text != null) text.text = value;
    }

    // The present player after `after` in id order, wrapping (skipLocal leaves the local player out).
    private int NextPlayer(int after, bool skipLocal)
    {
        int count = VRCPlayerApi.GetPlayerCount();
        VRCPlayerApi.GetPlayers(_players);
        int best = 0;
        int first = 0;
        int local = LocalId();
        for (int i = 0; i < _players.Length && i < count; i++)
        {
            VRCPlayerApi player = _players[i];
            if (!Utilities.IsValid(player)) continue;
            int id = player.playerId;
            if (skipLocal && id == local) continue;
            if (first == 0 || id < first) first = id;
            if (id > after && (best == 0 || id < best)) best = id;
        }
        return best != 0 ? best : first;
    }

    private string Name(int playerId)
    {
        if (playerId <= 0) return "-";
        VRCPlayerApi player = VRCPlayerApi.GetPlayerById(playerId);
        return Utilities.IsValid(player) ? RosterRules.ShortName(player.displayName, nameLimit) : "#" + playerId;
    }

    private int LocalId()
    {
        VRCPlayerApi local = Networking.LocalPlayer;
        return Utilities.IsValid(local) ? local.playerId : 0;
    }
}
