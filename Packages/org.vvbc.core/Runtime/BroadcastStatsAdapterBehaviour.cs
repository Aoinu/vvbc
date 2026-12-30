using Tsukimi;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

// Records today's results on the client that broadcasts (BroadcastStatsSourceBehaviour,
// docs/development/broadcast-camera.md#todays-results). It follows the match state and the play
// that BroadcastAdapterBehaviour hands over, never writes to them and sends nothing.
//
// Plate appearances are kept by their id. The result of the one that ended last may still change
// (the batter-runner reaches a further base, a run comes in) until the next pitch is thrown; an id
// that comes up again (the umpire took a play back) loses its result. People are kept by their
// display name, so a player who joins again goes on with his numbers.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class BroadcastStatsAdapterBehaviour : BroadcastStatsSourceBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "BroadcastStatsAdapterBehaviour", "none" };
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
    // More plate appearances or people than this are not recorded.
    public const int MaxPas = 400;
    public const int MaxPeople = 80;
    // A runner put out this near to the base he had was picked off; farther away he was caught stealing.
    public const float PickedOffDistance = 5f;
    // The home run's flight without the stands, in small parts per frame.
    private const float FlightStep = 1f / 45f;
    private const int FlightStepsPerFrame = 12;
    private const int FlightStepsMax = 600;
    private const float FlightMinSpeed = 25f;

    public BallBehaviour ball;
    public MatchControllerBehaviour match;
    public RosterManagerBehaviour roster;
    public BroadcastSourceBehaviour source;

    private int[] _state;
    private int[] _play;
    private int _serial = -1;
    // People: index + 1 is their key, 0 = nobody.
    private int _people;
    private int[] _personId = new int[MaxPeople];
    private string[] _personName = new string[MaxPeople];
    private int[] _personSteals = new int[MaxPeople];
    private int[] _personRunsAllowed = new int[MaxPeople];
    private int[] _personTopKmh = new int[MaxPeople];
    // Plate appearances by id.
    private int[] _paBatter = new int[MaxPas];
    private int[] _paPitcher = new int[MaxPas];
    private int[] _paResult = new int[MaxPas];
    private int[] _paRuns = new int[MaxPas];
    private int _lastPa;
    private int _settledPa;
    private int _frozenPa;
    // The game as last seen.
    private int _runs = -1;
    private int _half;
    private int _halfStartHits = -1;
    private int _onBase;
    private int _pitcher;
    // Since the last pitch.
    private int _runsAtPitch;
    private int _outsAtPitch;
    private int _playOuts;
    private bool _batted;
    // The runners of the play as last seen.
    private int _playId;
    private int[] _runnerId = new int[RunnerRules.SlotCount];
    private int[] _runnerBase = new int[RunnerRules.SlotCount];
    private int[] _runnerStatus = new int[RunnerRules.SlotCount];
    // The flight of the last batted ball.
    private Vector3 _flightPosition, _flightVelocity, _flightSpin, _flightStart;
    private int _flightSteps;
    private bool _flying;

    // ---- Following ----

    public override void Listen()
    {
        if (ball != null) ball.RegisterPresentationListener((UdonBehaviour)(Component)this);
    }

    public override void Refresh(int[] state)
    {
        if (match == null) return;
        if (_play == null) _play = new int[PlayRules.Length];
        bool played = match.CopyLastPlay(_play);
        Step(state, _play, played, source.awayRuns + source.homeRuns, source.pitcherId);
    }

#if VVBC_PROFILING
    public void _OnBallPitchReleased() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnBallPitchReleased(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_OnBallPitchReleased()
#else
    public void _OnBallPitchReleased()
#endif
    {
        int pitcher = ball.releasedPitchPitcher;
        if (source == null || !source.matchReady || pitcher <= 0 || pitcher >= PitchLineage.MachineBase) return;
        PitchThrown(PersonOf(pitcher), Mathf.RoundToInt(ball.releasedPitchVelocity.magnitude * 3.6f));
    }

#if VVBC_PROFILING
    public void _OnBallBattedFlightStarted() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnBallBattedFlightStarted(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_OnBallBattedFlightStarted()
#else
    public void _OnBallBattedFlightStarted()
#endif
    {
        if (source == null || !source.matchReady) return;
        _batted = true;
        Rigidbody body = ball.body;
        if (body != null) StartFlight(ball.transform.position, ball.ReferenceVelocity(), body.angularVelocity);
    }

    // Everything the last plate appearance brought is in: the pitch is the next one's.
    public void PitchThrown(int pitcher, int kmh)
    {
        _frozenPa = _settledPa;
        _batted = false;
        _runsAtPitch = _runs;
        _outsAtPitch = _playOuts;
        if (pitcher > 0 && kmh > _personTopKmh[pitcher - 1]) _personTopKmh[pitcher - 1] = kmh;
    }

    // One look at the match: `state` the effective state, `play` the play going on or committed last
    // (played = false: neither is known), all runs so far and the defense's pitcher.
    public void Step(int[] state, int[] play, bool played, int runs, int pitcherId)
    {
        _state = state;
        int serial = state[MatchRules.MatchSerial];
        int pa = state[MatchRules.PaId];
        bool waiting = state[MatchRules.Phase] == MatchRules.PhaseNotStarted;
        if (serial != _serial || waiting)
        {
            Restart(serial, waiting || (pa <= 1 && runs == 0));
            if (waiting) return;
        }
        int offense = MatchRules.OffenseTeam(state);
        int half = state[MatchRules.Inning] * 2 + state[MatchRules.Half];
        // A run is the pitcher's who was in when it came in.
        if (_runs >= 0 && _pitcher > 0) _personRunsAllowed[_pitcher - 1] += runs - _runs;
        else if (_runs < 0) _runsAtPitch = runs;
        _runs = runs;
        if (half != _half)
        {
            if (_half > 0) HalfEnded(state, play, played);
            _half = half;
            _halfStartHits = state[MatchRules.Hits + offense];
        }
        _onBase = 0;
        for (int b = 0; b < 3; b++) if (state[MatchRules.Runners + b] != 0) _onBase++;
        _pitcher = PersonOf(pitcherId);

        int batter = state[MatchRules.PaBatter];
        // Taken back: what is not over yet has no result.
        for (int i = batter > 0 ? pa : pa + 1; i <= _lastPa && i < MaxPas; i++) if (i >= 0) _paResult[i] = BroadcastRules.ResultNone;
        _lastPa = pa;
        if (batter > 0 && pa > 0 && pa < MaxPas) _paBatter[pa] = PersonOf(batter);

        if (!played) return;
        if (play[PlayRules.PlayId] != _playId)
        {
            _playId = play[PlayRules.PlayId];
            _outsAtPitch = 0;
            RememberRunners(play);
        }
        _playOuts = play[PlayRules.DOuts];
        int ended = play[PlayRules.DPaEnded] == 0 ? 0 : play[PlayRules.DPaBatter] > 0 ? play[PlayRules.DPaId] - 1 : play[PlayRules.DPaId];
        if (ended > 0 && ended < MaxPas && (ended < pa || (ended == pa && batter <= 0))) Settle(play, ended, runs);
        WatchRunners(play);
        RememberRunners(play);
    }

    private void Restart(int serial, bool fromStart)
    {
        _serial = serial;
        complete = fromStart;
        for (int i = 0; i < MaxPas; i++)
        {
            _paBatter[i] = 0;
            _paResult[i] = BroadcastRules.ResultNone;
        }
        for (int i = 0; i < _people; i++)
        {
            _personSteals[i] = 0;
            _personRunsAllowed[i] = 0;
            _personTopKmh[i] = 0;
        }
        _lastPa = 0;
        _settledPa = 0;
        _frozenPa = 0;
        _runs = -1;
        _half = 0;
        _pitcher = 0;
        _batted = false;
        _playId = 0;
        breakInning = 0;
    }

    private void HalfEnded(int[] state, int[] play, bool played)
    {
        int team = _half % 2 == MatchRules.HalfTop ? RosterRules.TeamAway : RosterRules.TeamHome;
        breakInning = _half / 2;
        breakHalf = _half % 2;
        breakRuns = MatchRules.ValidInning(breakInning) ? state[MatchRules.InningRunsIndex(team, breakInning)] : 0;
        breakHits = _halfStartHits >= 0 && complete ? Mathf.Max(0, state[MatchRules.Hits + team] - _halfStartHits) : -1;
        breakLeft = _onBase;
        if (!played || play[PlayRules.DHalfEnd] != 1) return;
        // The play itself knows who was on when the third out was made.
        breakLeft = 0;
        for (int b = 1; b <= 3; b++) if (RunnerRules.FindActiveOnBase(play, b) >= 0) breakLeft++;
    }

    // ---- Plate appearances ----

    // The plate appearance that ended last: its result, and the runs it brought until the next pitch.
    private void Settle(int[] play, int pa, int runs)
    {
        bool first = _paResult[pa] == BroadcastRules.ResultNone;
        if (!first && _frozenPa == pa) return;
        int result = ResultOf(play, pa);
        if (result == BroadcastRules.ResultNone) return;
        bool award = result == BroadcastRules.ResultWalk || result == BroadcastRules.ResultHitByPitch;
        // A run after a walk came in some other way.
        if (!first && award) return;
        int driven = Mathf.Max(0, runs - _runsAtPitch);
        if (result == BroadcastRules.ResultStrikeout) driven = 0;
        if (result == BroadcastRules.ResultGroundOut && play[PlayRules.DOuts] - _outsAtPitch >= 2) driven = 0;
        if (result == BroadcastRules.ResultFlyOut && driven > 0) result = BroadcastRules.ResultSacrificeFly;
        if (first) _paPitcher[pa] = _pitcher;
        _paResult[pa] = result;
        _paRuns[pa] = driven;
        _settledPa = pa;
        // The next batter may be walked without a pitch.
        if (award) _runsAtPitch = runs;
    }

    // BroadcastRules.Result*, ResultNone while the batter-runner is still on his way to first base.
    private static int ResultOf(int[] play, int pa)
    {
        int result = play[PlayRules.DLastPaResult];
        if (result == PlayRules.PaWalk) return BroadcastRules.ResultWalk;
        if (result == PlayRules.PaHitByPitch) return BroadcastRules.ResultHitByPitch;
        if (result == PlayRules.PaStrikeout || result == PlayRules.PaStrikeoutReached) return BroadcastRules.ResultStrikeout;
        if (result == PlayRules.PaFlyOut) return BroadcastRules.ResultFlyOut;
        if (result != PlayRules.PaInPlay && result != PlayRules.PaFieldersChoice) return BroadcastRules.ResultNone;
        for (int s = 0; s < RunnerRules.SlotCount; s++)
        {
            if (play[RunnerRules.At(s, RunnerRules.Status)] == RunnerRules.StatusEmpty || play[RunnerRules.At(s, RunnerRules.SourcePa)] != pa) continue;
            int reached = play[RunnerRules.At(s, RunnerRules.Base)];
            if (reached <= 0) return play[RunnerRules.At(s, RunnerRules.Status)] == RunnerRules.StatusOut ? BroadcastRules.ResultGroundOut : BroadcastRules.ResultNone;
            if (result == PlayRules.PaFieldersChoice) return BroadcastRules.ResultFieldersChoice;
            return BroadcastRules.ResultSingle + Mathf.Min(reached, 4) - 1;
        }
        return BroadcastRules.ResultNone;
    }

    // ---- Steals ----

    // A runner who moved up, or was put out, while no batted ball and no award explains it.
    private void WatchRunners(int[] play)
    {
        if (_batted || play[PlayRules.BattedBall] == 1) return;
        for (int s = 0; s < RunnerRules.SlotCount; s++)
        {
            int id = play[RunnerRules.At(s, RunnerRules.Id)];
            if (id <= 0 || id != _runnerId[s] || _runnerStatus[s] != RunnerRules.StatusActive || _runnerBase[s] <= 0) continue;
            int from = _runnerBase[s];
            int to = play[RunnerRules.At(s, RunnerRules.Base)];
            int status = play[RunnerRules.At(s, RunnerRules.Status)];
            bool put = status == RunnerRules.StatusOut;
            if ((!put && to <= from) || !OwnDoing(play, id)) continue;
            int person = PersonOf(play[RunnerRules.At(s, RunnerRules.Player)]);
            if (person == 0) continue;
            if (!put)
            {
                _personSteals[person - 1]++;
                Steal(person, BroadcastRules.StealStolen, Mathf.Min(to, 4));
            }
            else if (DistanceFrom(play[RunnerRules.At(s, RunnerRules.Player)], from) < PickedOffDistance) Steal(person, BroadcastRules.StealPickedOff, from);
            else Steal(person, BroadcastRules.StealCaught, Mathf.Min(from + 1, 4));
        }
    }

    // The newest ruling on this runner is about what he did: no walk, no award by the umpire, no
    // force, no ball out of play.
    private static bool OwnDoing(int[] play, int runner)
    {
        int entries = Mathf.Min(play[PlayRules.LogTotal], PlayEvents.MaxLog);
        for (int k = 1; k <= entries; k++)
        {
            int at = PlayRules.Log + (play[PlayRules.LogNext] - k + PlayEvents.MaxLog) % PlayEvents.MaxLog * PlayEvents.LogStride;
            int code = play[at + PlayEvents.LogCode];
            if (code == PlayRules.JudgeBall || code == PlayRules.JudgeWalk || code == PlayRules.JudgeHitByPitch || code == PlayRules.JudgeOutOfPlayAward)
            {
                if (code != PlayRules.JudgeBall || play[PlayRules.DLastPaResult] == PlayRules.PaWalk) return false;
                continue;
            }
            if (play[at + PlayEvents.LogRunner] != runner) continue;
            return code != PlayRules.RulingAwardBase && code != PlayRules.JudgeForceAdvance && code != PlayRules.JudgeForceSafe
                && code != PlayRules.JudgeForceOut && code != PlayRules.JudgeAppealOut;
        }
        return false;
    }

    private void Steal(int person, int kind, int at)
    {
        stealKind = kind;
        stealName = _personName[person - 1];
        stealBase = at;
        stealTotal = complete ? _personSteals[person - 1] : 0;
        stealSerial++;
    }

    private float DistanceFrom(int player, int at)
    {
        VRCPlayerApi api = VRCPlayerApi.GetPlayerById(player);
        if (!Utilities.IsValid(api)) return float.MaxValue;
        Vector3 away = api.GetPosition() - BroadcastRules.BasePoint(at);
        away.y = 0f;
        return away.magnitude;
    }

    private void RememberRunners(int[] play)
    {
        for (int s = 0; s < RunnerRules.SlotCount; s++)
        {
            _runnerId[s] = play[RunnerRules.At(s, RunnerRules.Id)];
            _runnerBase[s] = play[RunnerRules.At(s, RunnerRules.Base)];
            _runnerStatus[s] = play[RunnerRules.At(s, RunnerRules.Status)];
        }
    }

    // ---- People ----

    private int PersonOf(int player)
    {
        if (player <= 0) return 0;
        for (int i = 0; i < _people; i++) if (_personId[i] == player) return i + 1;
        VRCPlayerApi api = VRCPlayerApi.GetPlayerById(player);
        return Utilities.IsValid(api) ? AddPerson(player, api.displayName) : 0;
    }

    // Someone who left and came back has a new id and the old name.
    public int AddPerson(int player, string name)
    {
        for (int i = 0; i < _people; i++)
        {
            if (_personName[i] != name) continue;
            _personId[i] = player;
            return i + 1;
        }
        if (_people >= MaxPeople) return 0;
        _personId[_people] = player;
        _personName[_people] = name;
        _people++;
        return _people;
    }

    // ---- The home run's flight ----

    public void StartFlight(Vector3 position, Vector3 velocity, Vector3 spin)
    {
        float speed = velocity.magnitude;
        homeRunMetres = 0;
        homeRunKmh = Mathf.RoundToInt(speed * 3.6f);
        homeRunDegrees = speed > 0.01f ? Mathf.RoundToInt(Mathf.Asin(Mathf.Clamp(velocity.y / speed, -1f, 1f)) * Mathf.Rad2Deg) : 0;
        if (speed < FlightMinSpeed || velocity.y <= 0f) return;
        _flightStart = position;
        _flightPosition = position;
        _flightVelocity = velocity;
        _flightSpin = spin;
        _flightSteps = 0;
        if (_flying) return;
        _flying = true;
        SendCustomEventDelayedFrames(nameof(_Fly), 1);
    }

#if VVBC_PROFILING
    public void _Fly() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Fly(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_Fly()
#else
    public void _Fly()
#endif
    {
        _flying = FlyOn(FlightStepsPerFrame, Physics.gravity, ball.dragCoefficient, ball.magnusCoefficient, ball.battedSpinHalfLife);
        if (_flying) SendCustomEventDelayedFrames(nameof(_Fly), 1);
    }

    // Some steps of the flight model; false once it is down (homeRunMetres is set) or given up.
    public bool FlyOn(int steps, Vector3 gravity, float drag, float magnus, float halfLife)
    {
        BallFlightState state = new BallFlightState();
        state.position = _flightPosition;
        state.velocity = _flightVelocity;
        Vector3 spin = _flightSpin;
        for (int i = 0; i < steps; i++)
        {
            Vector3 before = state.position;
            state = BallFlightModel.Step(state, spin, gravity, drag, magnus, FlightStep);
            spin = BallFlightModel.DecaySpin(spin, halfLife, FlightStep);
            _flightSteps++;
            if (state.position.y <= 0f)
            {
                Vector3 landing = Vector3.Lerp(before, state.position, before.y / Mathf.Max(0.001f, before.y - state.position.y)) - _flightStart;
                landing.y = 0f;
                homeRunMetres = Mathf.RoundToInt(landing.magnitude);
                return false;
            }
        }
        _flightPosition = state.position;
        _flightVelocity = state.velocity;
        _flightSpin = spin;
        return _flightSteps < FlightStepsMax;
    }

    // ---- Cards ----

    public override void PrepareBatter()
    {
        FillCard(CardBatter, PersonOf(source.batterId), source.batterOrder, source.batterPosition);
        cardTeam[CardBatter] = source.half == MatchRules.HalfTop ? RosterRules.TeamAway : RosterRules.TeamHome;
        if (cardName[CardBatter].Length == 0) cardName[CardBatter] = source.batterName;
    }

    public override void PrepareOut()
    {
        FillRegistered(CardBatter, source.outBatterId);
        int pa = source.outPlateAppearance;
        cardResult = pa > 0 && pa < MaxPas ? _paResult[pa] : BroadcastRules.ResultNone;
    }

    public override void PrepareHomeRun(int batter)
    {
        FillRegistered(CardBatter, batter);
        cardResult = BroadcastRules.ResultHomeRun;
        cardRuns = 0;
        int person = PersonOf(batter);
        for (int i = Mathf.Min(_lastPa, MaxPas - 1); i > 0; i--)
        {
            if (_paBatter[i] != person || _paResult[i] == BroadcastRules.ResultNone) continue;
            if (_paResult[i] == BroadcastRules.ResultHomeRun) cardRuns = _paRuns[i];
            break;
        }
    }

    public override void PrepareDueUp()
    {
        for (int i = 0; i < DueUpCount; i++) cardName[CardDueUp + i] = "";
        if (_state == null || roster == null) return;
        int team = MatchRules.OffenseTeam(_state);
        int row = _state[MatchRules.Cursor + team];
        int card = CardDueUp;
        for (int i = 0; i < RosterRules.OrderCount && card < CardCount; i++)
        {
            int order = (row + i) % RosterRules.OrderCount + 1;
            int player = roster.GetPlayerAtOrder(team, order);
            if (player <= 0) continue;
            FillCard(card, PersonOf(player), order, RoleText(roster.GetRoleAtOrder(team, order)));
            cardTeam[card] = team;
            card++;
        }
    }

    private void FillRegistered(int card, int player)
    {
        int order = roster != null ? roster.GetOrderOfPlayer(player) : 0;
        string position = RoleText(roster != null ? roster.GetRoleOfPlayer(player) : -1);
        FillCard(card, PersonOf(player), order >= RosterRules.FirstOrder && order <= RosterRules.LastOrder ? order : 0, position);
        cardTeam[card] = roster != null && roster.GetTeamOfPlayer(player) == RosterRules.TeamHome ? RosterRules.TeamHome : RosterRules.TeamAway;
    }

    private static string RoleText(int role) { return role >= 0 && role < RosterRules.RoleCount ? RosterRules.RoleName(role) : ""; }

    public void FillCard(int card, int person, int order, string position)
    {
        cardOrder[card] = order;
        cardPosition[card] = position;
        cardName[card] = person > 0 ? _personName[person - 1] : "";
        cardAverage[card] = "";
        cardFirstTotal[card] = "";
        cardSecondTotal[card] = "";
        cardTileCount[card] = 0;
        cardFirstTile[card] = 1;
        if (!complete || person <= 0) return;

        int seen = 0, hits = 0, atBats = 0, homers = 0, driven = 0;
        int last = Mathf.Min(_lastPa, MaxPas - 1);
        for (int i = 1; i <= last; i++) if (_paBatter[i] == person && _paResult[i] != BroadcastRules.ResultNone) seen++;
        int skip = Mathf.Max(0, seen - MaxTiles);
        int at = 0;
        for (int i = 1; i <= last; i++)
        {
            int result = _paResult[i];
            if (_paBatter[i] != person || result == BroadcastRules.ResultNone) continue;
            if (BroadcastRules.IsHit(result)) hits++;
            if (BroadcastRules.IsAtBat(result)) atBats++;
            if (result == BroadcastRules.ResultHomeRun) homers++;
            driven += _paRuns[i];
            if (at >= skip) cardTiles[card * MaxTiles + at - skip] = result;
            at++;
        }
        cardTileCount[card] = seen - skip;
        cardFirstTile[card] = skip + 1;
        if (seen > 0) cardAverage[card] = hits + "-" + atBats;
        AddTotal(card, homers, " HR");
        AddTotal(card, driven, " RBI");
        AddTotal(card, _personSteals[person - 1], " SB");
    }

    private void AddTotal(int card, int count, string unit)
    {
        if (count <= 0) return;
        if (cardFirstTotal[card].Length == 0) cardFirstTotal[card] = count + unit;
        else if (cardSecondTotal[card].Length == 0) cardSecondTotal[card] = count + unit;
    }

    public override void PreparePitcher()
    {
        pitcherName = source.pitcherName;
        FillPitcher(PersonOf(source.pitcherId));
    }

    public void FillPitcher(int person)
    {
        pitcherStrikeouts = 0;
        pitcherWalks = 0;
        pitcherHits = 0;
        pitcherRuns = 0;
        pitcherTopKmh = 0;
        if (person <= 0) return;
        pitcherRuns = Mathf.Max(0, _personRunsAllowed[person - 1]);
        pitcherTopKmh = _personTopKmh[person - 1];
        int last = Mathf.Min(_lastPa, MaxPas - 1);
        for (int i = 1; i <= last; i++)
        {
            int result = _paResult[i];
            if (result == BroadcastRules.ResultNone || _paPitcher[i] != person) continue;
            if (result == BroadcastRules.ResultStrikeout) pitcherStrikeouts++;
            else if (result == BroadcastRules.ResultWalk) pitcherWalks++;
            else if (BroadcastRules.IsHit(result)) pitcherHits++;
        }
    }

    // ---- Boards ----

    public override void PrepareLineScore(bool final)
    {
        if (_state == null) return;
        int inning = _state[MatchRules.Inning];
        bool bottom = _state[MatchRules.Half] == MatchRules.HalfBottom;
        // At a break the state is already in the next half inning.
        int shown = final || bottom ? inning : inning - 1;
        lineFirst = Mathf.Max(1, shown - LineInnings + 1);
        lineCurrent = final ? -1 : shown - lineFirst;
        for (int i = 0; i < LineInnings; i++)
        {
            int n = lineFirst + i;
            bool home = n < inning || (final && n == inning && bottom);
            lineRuns[i] = n <= shown ? _state[MatchRules.InningRunsIndex(RosterRules.TeamAway, n)] : LineBlank;
            lineRuns[LineInnings + i] = home ? _state[MatchRules.InningRunsIndex(RosterRules.TeamHome, n)] : final && n == inning ? LineUnneeded : LineBlank;
        }
        for (int team = 0; team < RosterRules.TeamCount; team++)
        {
            lineHits[team] = _state[MatchRules.Hits + team];
            lineErrors[team] = _state[MatchRules.Errors + team];
        }
        int result = _state[MatchRules.Result];
        winner = !final ? -1 : result == MatchRules.ResultAwayWin ? 0 : result == MatchRules.ResultHomeWin ? 1 : -1;
    }

    public override void PrepareLineups()
    {
        for (int team = 0; team < RosterRules.TeamCount; team++)
        {
            for (int row = 0; row < LineupRows; row++)
            {
                int at = team * LineupRows + row;
                int player = roster != null ? roster.GetPlayerAtOrder(team, row + 1) : 0;
                int person = PersonOf(player);
                lineupNames[at] = person > 0 ? _personName[person - 1] : "";
                lineupPositions[at] = person > 0 ? RoleText(roster.GetRoleAtOrder(team, row + 1)) : "";
            }
            int pitcher = PersonOf(roster != null ? roster.GetPlayerAtRole(team, RosterRules.RoleP) : 0);
            lineupPitchers[team] = pitcher > 0 ? _personName[pitcher - 1] : "";
        }
    }
}
