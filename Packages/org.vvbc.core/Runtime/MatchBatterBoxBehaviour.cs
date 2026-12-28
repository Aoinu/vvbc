using TMPro;
using Tsukimi;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

// The main field's batter box during a match (docs/development/batter-box-match.md). Every client
// runs it and decides from synced state only (the match, the roster and the StrikeZone's occupant);
// nothing here is synced, and nothing refuses PLAY or a pitch.
//
// - The name of the player in the box is shown on the ground. When that player is not registered,
//   or is not the batter (the batter at bat, else the next in the order), the ground turns red, a
//   warning is shown and the umpire console's status line carries it.
// - The strike zone frame shows a red cross and TIME while the ball is dead, and a yellow STANDBY
//   while the play is live but the roster lock is not held yet (rulings wait).
// - Only the offense bats from the main field: for everyone else the main field's spawn switches
//   are disabled and the own bat is stowed once, when that starts. Bullpen switches stay usable,
//   and a bat carried in from there is accepted.
// Outside a match (practice mode, before or after the game, practice) nothing is shown and the
// switches are back. It lives in Runtime/ because it reads Ball/, Bat/ and Match/ (T# sees the own
// folder and below). Runs on _OnMatchChanged / _OnRosterChanged /
// _OnBoxOccupantChanged, and _OnZoneFrameChanged (the cross and the texts follow the frame), only.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class MatchBatterBoxBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "MatchBatterBoxBehaviour", "none" };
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

    [Tooltip("The scene's MatchController (MatchManager).")]
    public MatchControllerBehaviour match;
    [Tooltip("The scene's RosterManager. Empty = the controller's roster reference.")]
    public RosterManagerBehaviour roster;
    [Tooltip("The main field's StrikeZone (its occupantListener points here).")]
    public StrikeZoneBehaviour strikeZone;
    [Tooltip("The umpire console; it shows the wrong-batter warning on its status line. Optional.")]
    public UmpireConsoleBehaviour console;
    [Tooltip("The main field's bat spawn switches (not the bullpen's).")]
    public BatSpawnSwitchBehaviour[] mainBatSwitches = new BatSpawnSwitchBehaviour[0];
    [Tooltip("The occupant's name on the ground (UI layer).")]
    public TextMeshPro occupantText;
    [Tooltip("The warning on the ground (UI layer).")]
    public TextMeshPro warningText;
    [Tooltip("The red ground shown while the wrong batter is in the box (UI layer).")]
    public GameObject wrongGround;
    [Tooltip("The red cross and TIME on the strike zone frame (UI layer).")]
    public GameObject timeMark;
    [Tooltip("The yellow STANDBY on the strike zone frame (UI layer).")]
    public GameObject standbyMark;
    [Tooltip("The two bars of the cross (children of timeMark); set on the frame's diagonals.")]
    public Transform crossA;
    public Transform crossB;

    // Decided by Evaluate, applied by Apply.
    private int _occupant = -1;
    private bool _wrong;
    private int _expected;
    private int _occupantTeam = RosterRules.NotRegistered;
    private int _zone = BatterBoxRules.ZoneNone;
    private bool _matchOn;
    private bool _blocked;
    private bool _blockKnown;

    // What is shown, to change only on a difference.
    private int _shownOccupant = -2;
    private bool _shownWrong;
    private int _shownExpected = -1;
    private int _shownZone = -1;
    private bool _shownBlocked;
    private bool _registered;
    private bool _evtOn;

    // The displayed MatchState (MatchControllerBehaviour.CopyEffectiveState).
    private readonly int[] _state = new int[MatchRules.Length];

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
        _evtOn = true;
        Evaluate();
        Apply();
        FollowZoneFrame();
    }

    // The cross and the texts stand on the frame as it is drawn: again whenever it is.
    public void FollowZoneFrame()
    {
        if (strikeZone == null || strikeZone.frame == null) return;
        strikeZone.frame.shapeListener = (UdonBehaviour)(Component)this;
        strikeZone.frame.Refresh();
    }

    private void Register()
    {
        if (_registered) return;
        if (roster == null && match != null) roster = match.roster;
        UdonBehaviour self = (UdonBehaviour)(Component)this;
        if (match != null) match.AddDeferredChangeListener(self, false);
        if (roster != null) roster.AddChangeListener(self);
        _registered = true;
    }

#if VVBC_PROFILING
    public void _OnMatchChanged() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnMatchChanged(); VvbcEnd(vvbcStart); } private void VvbcBodyU_OnMatchChanged() { Evaluate(); Apply(); }
#else
    public void _OnMatchChanged() { Evaluate(); Apply(); }
#endif
#if VVBC_PROFILING
    public void _OnRosterChanged() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnRosterChanged(); VvbcEnd(vvbcStart); } private void VvbcBodyU_OnRosterChanged() { Evaluate(); Apply(); }
#else
    public void _OnRosterChanged() { Evaluate(); Apply(); }
#endif
#if VVBC_PROFILING
    public void _OnBoxOccupantChanged() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnBoxOccupantChanged(); VvbcEnd(vvbcStart); } private void VvbcBodyU_OnBoxOccupantChanged() { Evaluate(); Apply(); }
#else
    public void _OnBoxOccupantChanged() { Evaluate(); Apply(); }
#endif

#if VVBC_PROFILING
    public void _OnZoneFrameChanged() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnZoneFrameChanged(); VvbcEnd(vvbcStart); } private void VvbcBodyU_OnZoneFrameChanged() { PlaceMarks(); }
#else
    public void _OnZoneFrameChanged() { PlaceMarks(); }
#endif

    public bool IsWrongBatter() { return _wrong; }
    public int GetZoneStatus() { return _zone; }
    public bool IsBatBlocked() { return _blocked; }

    // Reads the state into fields; no side effects here. The match state is read whole: each call into another
    // Behaviour here saves this method's locals.
    private void Evaluate()
    {
        _occupant = strikeZone != null ? strikeZone.occupantPlayerId : -1;
        if (match == null || !match.adjReady)
        {
            // Not known yet: show nothing and leave the bats as they are.
            _matchOn = false;
            _wrong = false;
            _zone = BatterBoxRules.ZoneNone;
            return;
        }
        match.CopyEffectiveState(_state);
        _matchOn = BatterBoxRules.MatchOn(true, _state[MatchRules.FieldMode] == MatchRules.FieldMatch,
            _state[MatchRules.Phase] == MatchRules.PhaseInProgress, match.adjPractice);
        // The batter the box expects stays the one who hit while the next batter is still a
        // runner of that batted ball (a short order).
        int paBatter = match.GetShownBatterId();
        int offense = MatchRules.OffenseTeam(_state);
        bool rosterReady = roster != null && roster.IsRosterReady();
        int next = rosterReady && RosterRules.ValidTeam(offense) ? roster.GetPlayerAtOrder(offense, _state[MatchRules.Cursor + offense] + RosterRules.FirstOrder) : 0;
        _expected = BatterBoxRules.ExpectedBatter(paBatter, next);
        // While the roster is not known the occupant counts as registered: no warning on a guess.
        _occupantTeam = rosterReady && _occupant > 0 ? roster.GetTeamOfPlayer(_occupant) : 0;
        _wrong = BatterBoxRules.WrongBatter(_matchOn, _occupant, _occupantTeam, _expected);
        // During a match the context is the official play.
        bool lockHeld = _matchOn && roster != null && match.adjPlayId > 0 && roster.GetLockPlayId() == match.adjPlayId;
        _zone = BatterBoxRules.ZoneStatus(_matchOn, match.adjLive, lockHeld);
        if (_matchOn && !rosterReady) return;
        VRCPlayerApi local = Networking.LocalPlayer;
        int localId = Utilities.IsValid(local) ? local.playerId : 0;
        int localTeam = _matchOn && localId > 0 ? roster.GetTeamOfPlayer(localId) : RosterRules.NotRegistered;
        _blocked = BatterBoxRules.BatBlocked(_matchOn, localTeam, offense);
        _blockKnown = true;
    }

    // Applies what Evaluate decided, only where it changed.
    private void Apply()
    {
        if (_occupant != _shownOccupant || _wrong != _shownWrong || _expected != _shownExpected || _zone != _shownZone)
        {
            bool occupantChanged = _occupant != _shownOccupant;
            bool wrongChanged = _wrong != _shownWrong;
            _shownOccupant = _occupant;
            _shownWrong = _wrong;
            _shownExpected = _expected;
            _shownZone = _zone;
            ShowBox();
            if (occupantChanged || wrongChanged) LogBox();
        }
        if (_blockKnown && _blocked != _shownBlocked)
        {
            _shownBlocked = _blocked;
            SetSwitchesBlocked(_blocked);
            if (_blocked) StowLocalBat();
            Evt("block", "\"blocked\":" + (_blocked ? "true" : "false"));
        }
    }

    public void ShowBox()
    {
        string name = _matchOn && _occupant > 0 ? PlayerName(_occupant) : "";
        string warning = "";
        if (_wrong)
        {
            if (_occupantTeam < 0) warning = "NOT REGISTERED";
            else warning = "NOT THE BATTER";
            if (_expected > 0) warning += "  (UP: " + PlayerName(_expected) + ")";
        }
        if (occupantText != null)
        {
            occupantText.text = name;
            occupantText.gameObject.SetActive(name.Length > 0);
        }
        if (warningText != null)
        {
            warningText.text = warning;
            warningText.gameObject.SetActive(_wrong);
        }
        if (wrongGround != null) wrongGround.SetActive(_wrong);
        if (timeMark != null) timeMark.SetActive(_zone == BatterBoxRules.ZoneTime);
        if (standbyMark != null) standbyMark.SetActive(_zone == BatterBoxRules.ZoneStandby);
        if (console != null) console.SetBatterWarning(_wrong ? "BOX: " + name + " " + warning : "");
    }

    // timeMark and standbyMark stand at the middle of the frame's top edge, facing the pitcher (the
    // texts are their children, above it); the bars lie on the frame's diagonals.
    private void PlaceMarks()
    {
        StrikeZoneFrameBehaviour frame = strikeZone.frame;
        float width = frame.frameWidth;
        float height = frame.frameHeight;
        if (width <= 0f || height <= 0f) return;
        Vector3 top = frame.topCenter;
        Quaternion toPitcher = Quaternion.LookRotation(-frame.facing, Vector3.up);
        if (timeMark != null) timeMark.transform.SetPositionAndRotation(top, toPitcher);
        if (standbyMark != null) standbyMark.transform.SetPositionAndRotation(top, toPitcher);
        float angle = StrikeZoneGeometry.DiagonalAngle(width, height);
        float length = StrikeZoneGeometry.DiagonalLength(width, height);
        PlaceBar(crossA, angle, length, height);
        PlaceBar(crossB, -angle, length, height);
    }

    // Only the length changes; the bar keeps its thickness.
    private static void PlaceBar(Transform bar, float angle, float length, float height)
    {
        if (bar == null) return;
        bar.localPosition = new Vector3(0f, height * -0.5f, 0f);
        bar.localRotation = Quaternion.Euler(0f, 0f, angle);
        bar.localScale = new Vector3(length, bar.localScale.y, 1f);
    }

    public void SetSwitchesBlocked(bool blocked)
    {
        if (mainBatSwitches == null) return;
        for (int i = 0; i < mainBatSwitches.Length; i++)
        {
            if (mainBatSwitches[i] != null) mainBatSwitches[i].SetBlocked(blocked);
        }
    }

    // The local player's own bat (exactly one owned BatBehaviour among the PlayerObjects).
    public void StowLocalBat()
    {
        VRCPlayerApi local = Networking.LocalPlayer;
        if (!Utilities.IsValid(local)) return;
        GameObject[] objects = Networking.GetPlayerObjects(local);
        if (objects == null) return;
        BatBehaviour found = null;
        for (int i = 0; i < objects.Length; i++)
        {
            if (objects[i] == null) continue;
            BatBehaviour candidate = objects[i].GetComponentInChildren<BatBehaviour>();
            if (candidate == null || !Networking.IsOwner(local, candidate.gameObject)) continue;
            if (found != null) return;
            found = candidate;
        }
        if (found != null) found._StowNow();
    }

    private static string PlayerName(int playerId)
    {
        VRCPlayerApi player = VRCPlayerApi.GetPlayerById(playerId);
        return Utilities.IsValid(player) ? player.displayName : "#" + playerId;
    }

    private void LogBox()
    {
        Evt("occupant", "\"occupant\":" + _occupant + ",\"team\":" + _occupantTeam + ",\"expected\":" + _expected
            + ",\"wrong\":" + (_wrong ? "true" : "false") + ",\"matchOn\":" + (_matchOn ? "true" : "false") + ",\"zone\":" + _zone);
    }

    // Diagnostic lines (docs/development/diagnostic-logging.md, comp "batterbox"); local output only.
    private void Evt(string ev, string fields)
    {
        if (!_evtOn) return;
        VRCPlayerApi local = Networking.LocalPlayer;
        int localId = Utilities.IsValid(local) ? local.playerId : 0;
        Debug.Log("[VVBC-EVT] {\"fmt\":1,\"comp\":\"batterbox\",\"ev\":\"batterbox." + ev
            + "\",\"sv\":1,\"rt\":" + EvtFixed(Time.realtimeSinceStartupAsDouble)
            + ",\"st\":" + EvtFixed(Networking.GetServerTimeInSeconds())
            + ",\"obs\":" + localId + (fields.Length > 0 ? "," + fields : "") + "}");
    }

    // Culture-independent fixed point with three decimals (as MatchControllerBehaviour.EvtFixed).
    private static string EvtFixed(double value)
    {
        bool negative = value < 0.0;
        long scaled = (long)((negative ? -value : value) * 1000.0 + 0.5);
        long whole = scaled / 1000L;
        string fraction = ((int)(scaled - whole * 1000L)).ToString();
        while (fraction.Length < 3) fraction = "0" + fraction;
        return (negative ? "-" : "") + ((int)whole).ToString() + "." + fraction;
    }
}
