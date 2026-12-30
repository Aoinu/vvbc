using Tsukimi;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

// Today's results for the broadcast (BroadcastStatsSourceBehaviour, docs/development/broadcast-camera.md#todays-results).
// The record itself is TodayRecordBehaviour's, which this client keeps up while the broadcast runs; here are the
// texts of the cards and boards, the half inning's sums and the home run's flight. It writes to nothing and sends nothing.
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
    // The home run's flight without the stands, in small parts per frame.
    private const float FlightStep = 1f / 45f;
    private const int FlightStepsPerFrame = 12;
    private const int FlightStepsMax = 600;
    private const float FlightMinSpeed = 25f;

    public BallBehaviour ball;
    public MatchControllerBehaviour match;
    public RosterManagerBehaviour roster;
    public BroadcastSourceBehaviour source;
    public TodayRecordBehaviour record;
    [Tooltip("Career statistics. Unset = none are shown.")]
    public CareerStatsSourceBehaviour career;
    [Tooltip("The players' pictures. Unset = none.")]
    public PlayerPicturesBehaviour pictures;

    private int[] _state;
    private int _serial = -1;
    private int _half;
    private int _halfStartHits = -1;
    private int _onBase;
    // The flight of the last batted ball.
    private Vector3 _flightPosition, _flightVelocity, _flightSpin, _flightStart;
    private int _flightSteps;
    private bool _flying;

    // ---- Following ----

    public override void Listen()
    {
        if (ball != null) ball.RegisterPresentationListener((UdonBehaviour)(Component)this);
        if (record != null) record._Lead();
    }

    public override void Refresh(int[] state)
    {
        if (match == null || record == null) return;
        record.Follow(state);
        complete = record.complete;
        Look(state, record.play, record.played);
        if (stealSerial != record.stealSerial) ReadSteal();
    }

    private void ReadSteal()
    {
        stealKind = record.stealKind;
        stealName = NameOf(record.stealPerson > 0 ? record.personId[record.stealPerson - 1] : 0);
        stealBase = record.stealBase;
        stealTotal = record.stealTotal;
        stealSerial = record.stealSerial;
    }

#if VVBC_PROFILING
    public void _OnBallBattedFlightStarted() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnBallBattedFlightStarted(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_OnBallBattedFlightStarted()
#else
    public void _OnBallBattedFlightStarted()
#endif
    {
        if (source == null || !source.matchReady) return;
        Rigidbody body = ball.body;
        if (body != null) StartFlight(ball.transform.position, ball.ReferenceVelocity(), body.angularVelocity);
    }

    // The half inning's sums. `state` the effective state, `play` the play going on or committed last (played =
    // false: neither is known).
    public void Look(int[] state, int[] play, bool played)
    {
        _state = state;
        int serial = state[MatchRules.MatchSerial];
        bool waiting = state[MatchRules.Phase] == MatchRules.PhaseNotStarted;
        if (serial != _serial || waiting)
        {
            _serial = serial;
            _half = 0;
            breakInning = 0;
            if (waiting) return;
        }
        int half = state[MatchRules.Inning] * 2 + state[MatchRules.Half];
        if (half != _half)
        {
            if (_half > 0) HalfEnded(state, play, played);
            _half = half;
            _halfStartHits = state[MatchRules.Hits + MatchRules.OffenseTeam(state)];
        }
        _onBase = 0;
        for (int b = 0; b < 3; b++) if (state[MatchRules.Runners + b] != 0) _onBase++;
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
        FillCard(CardBatter, source.batterId, source.batterOrder, source.batterPosition);
        cardTeam[CardBatter] = source.half == MatchRules.HalfTop ? RosterRules.TeamAway : RosterRules.TeamHome;
        if (cardName[CardBatter].Length == 0) cardName[CardBatter] = source.batterName;
        cardPicture[CardBatter] = PictureOf(source.batterId);
        FillCareer(CardBatter, source.batterId, false);
    }

    // Outs and home runs come without a picture.
    public override void PrepareOut()
    {
        FillRegistered(CardBatter, source.outBatterId);
        int pa = source.outPlateAppearance;
        cardResult = pa > 0 && pa < TodayRecordBehaviour.MaxPas ? record.ResultAt(pa) : BroadcastRules.ResultNone;
    }

    public override void PrepareHomeRun(int batter)
    {
        FillRegistered(CardBatter, batter);
        cardResult = BroadcastRules.ResultHomeRun;
        cardRuns = 0;
        int person = record.PersonOf(batter);
        if (person == 0) return;
        for (int i = Mathf.Min(record.lastPa, TodayRecordBehaviour.MaxPas - 1); i > 0; i--)
        {
            if (record.pas[i * TodayRecordBehaviour.PaStride] != person || record.ResultAt(i) == BroadcastRules.ResultNone) continue;
            if (record.ResultAt(i) == BroadcastRules.ResultHomeRun) cardRuns = record.DrivenAt(i);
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
            FillCard(card, player, order, RoleText(roster.GetRoleAtOrder(team, order)));
            cardTeam[card] = team;
            cardPicture[card] = PictureOf(player);
            FillCareer(card, player, false);
            card++;
        }
    }

    private void FillRegistered(int card, int player)
    {
        int order = roster != null ? roster.GetOrderOfPlayer(player) : 0;
        string position = RoleText(roster != null ? roster.GetRoleOfPlayer(player) : -1);
        FillCard(card, player, order >= RosterRules.FirstOrder && order <= RosterRules.LastOrder ? order : 0, position);
        cardTeam[card] = roster != null && roster.GetTeamOfPlayer(player) == RosterRules.TeamHome ? RosterRules.TeamHome : RosterRules.TeamAway;
    }

    private static string RoleText(int role) { return role >= 0 && role < RosterRules.RoleCount ? RosterRules.RoleName(role) : ""; }

    private static string NameOf(int player)
    {
        if (player <= 0) return "";
        VRCPlayerApi api = VRCPlayerApi.GetPlayerById(player);
        return Utilities.IsValid(api) ? api.displayName : "";
    }

    private Texture PictureOf(int player) { return pictures != null ? pictures.PictureOf(player) : null; }

    // The day of the card's player, without a picture and career.
    public void FillCard(int card, int player, int order, string position)
    {
        cardOrder[card] = order;
        cardPosition[card] = position;
        cardName[card] = NameOf(player);
        cardPicture[card] = null;
        cardCareerCount[card] = 0;
        record.FillBatter(record.PersonOf(player));
        cardAverage[card] = record.average;
        cardFirstTotal[card] = record.firstTotal;
        cardSecondTotal[card] = record.secondTotal;
        cardTileCount[card] = record.tileCount;
        cardFirstTile[card] = record.firstTile;
        System.Array.Copy(record.tiles, 0, cardTiles, card * MaxTiles, record.tileCount);
    }

    private void FillCareer(int card, int player, bool pitching)
    {
        cardCareerCount[card] = 0;
        if (career == null || player <= 0) return;
        career.Fill(player, pitching);
        int count = Mathf.Min(career.valueCount, CareerValues);
        cardCareerCount[card] = count;
        for (int i = 0; i < count; i++)
        {
            cardCareerCaptions[card * CareerValues + i] = career.captions[i];
            cardCareerValues[card * CareerValues + i] = career.values[i];
        }
    }

    public override void PreparePitcher()
    {
        pitcherName = source.pitcherName;
        record.FillPitcher(record.PersonOf(source.pitcherId));
        pitcherStrikeouts = record.strikeouts;
        pitcherWalks = record.walks;
        pitcherHits = record.hits;
        pitcherRuns = record.runsAllowed;
        pitcherTopKmh = record.topKmh;
        cardPicture[CardPitcher] = PictureOf(source.pitcherId);
        FillCareer(CardPitcher, source.pitcherId, true);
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
                int player = roster != null ? roster.GetPlayerAtOrder(team, row + 1) : 0;
                FillLineup(team * LineupRows + row, player);
                lineupPositions[team * LineupRows + row] = player > 0 ? RoleText(roster.GetRoleAtOrder(team, row + 1)) : "";
            }
            FillLineup(LineupPitcher + team, roster != null ? roster.GetPlayerAtRole(team, RosterRules.RoleP) : 0);
        }
    }

    private void FillLineup(int at, int player)
    {
        lineupNames[at] = NameOf(player);
        lineupPictures[at] = PictureOf(player);
        lineupCareerValues[at] = "";
        if (career == null || player <= 0) return;
        career.Fill(player, at >= LineupPitcher);
        if (career.valueCount <= 0) return;
        lineupCareerValues[at] = career.values[0];
    }
}
