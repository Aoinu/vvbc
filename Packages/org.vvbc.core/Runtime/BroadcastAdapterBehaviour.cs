using Tsukimi;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

// Hands the ball and the match to the broadcast (BroadcastSourceBehaviour). It sits in Runtime/
// because Broadcast/ does not see Gameplay/Ball/ or Match/; it only reads and forwards. It listens
// to the match and the team names only after the first match listener registered (the first
// broadcast start), so nothing runs while the broadcast was never started. Unset ball = no ball
// events, never held; unset match = never matchReady.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class BroadcastAdapterBehaviour : BroadcastSourceBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "BroadcastAdapterBehaviour", "none" };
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
    public BallBehaviour ball;
    public MatchControllerBehaviour match;
    public RosterManagerBehaviour roster;
    public MatchTeamMetadataBehaviour teamNames;
    [Tooltip("Today's results; refreshed before the listeners are told.")] public BroadcastStatsSourceBehaviour stats;

    private UdonBehaviour[] _listeners = new UdonBehaviour[0];
    private int[] _state;
    // The batter up at the last read, and the batter whose plate appearance ended last with the
    // outs and the half inning he was up at (whether he is out may be ruled later).
    private int _upBatter;
    private int _upPa;
    private int _upOuts;
    private int _upHalf;
    private int _endedBatter;
    private int _endedPa;
    private int _endedOuts;
    private int _endedHalf;

    public override void RegisterBallListener(UdonBehaviour listener)
    {
        if (ball != null && listener != null) ball.RegisterPresentationListener(listener);
    }

    public override void RegisterMatchListener(UdonBehaviour listener)
    {
        if (listener == null) return;
        for (int i = 0; i < _listeners.Length; i++) if (_listeners[i] == listener) return;
        UdonBehaviour[] grown = new UdonBehaviour[_listeners.Length + 1];
        for (int i = 0; i < _listeners.Length; i++) grown[i] = _listeners[i];
        grown[_listeners.Length] = listener;
        bool first = _listeners.Length == 0;
        _listeners = grown;
        if (first) Listen();
        Read();
        RefreshStats();
    }

    // Kept out of RegisterMatchListener: the registrations can run other code.
    public void Listen()
    {
        UdonBehaviour self = (UdonBehaviour)(Component)this;
        if (match != null) match.AddDeferredChangeListener(self, true);
        if (teamNames != null) teamNames.AddChangeListener(self);
        if (stats != null) stats.Listen();
    }

    public override bool IsBallHeld() { return ball != null && ball.IsHeld(); }

    public override int BatterInBox()
    {
        return match != null && match.ballQuery != null ? match.ballQuery.BatterInBox() : 0;
    }

    public override void SuspendBallEnlargement(bool suspended)
    {
        if (ball != null) ball.SuspendEnlargement(suspended);
    }

    // The flight itself: at the batted event sampledVelocity still holds the pitch's last sample.
    public override Vector3 GetBattedVelocity()
    {
        if (ball == null) return Vector3.zero;
        return ball.body != null ? ball.body.velocity : ball.sampledVelocity;
    }

#if VVBC_PROFILING
    public void _OnMatchChanged() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnMatchChanged(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_OnMatchChanged()
#else
    public void _OnMatchChanged()
#endif
    {
        Read();
        RefreshStats();
        Notify();
    }

#if VVBC_PROFILING
    public void _OnTeamNamesChanged() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnTeamNamesChanged(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_OnTeamNamesChanged()
#else
    public void _OnTeamNamesChanged()
#endif
    {
        Read();
        Notify();
    }

    // After Read, before the listeners: what they show includes this change. Nothing is recorded
    // while the match state is unknown, and nothing is forgotten then.
    public void RefreshStats()
    {
        if (stats != null && matchReady) stats.Refresh(_state);
    }

    public void Notify()
    {
        for (int i = 0; i < _listeners.Length; i++)
            if (_listeners[i] != null) _listeners[i].SendCustomEvent(MatchChangedEventName);
    }

    // The snapshot of BroadcastSourceBehaviour, from the effective match state in one copy.
    public void Read()
    {
        if (teamNames != null)
        {
            awayName = teamNames.GetTeamName(RosterRules.TeamAway);
            homeName = teamNames.GetTeamName(RosterRules.TeamHome);
        }
        if (_state == null) _state = new int[MatchRules.Length];
        matchReady = match != null && match.IsMatchMode() && match.CopyEffectiveState(_state);
        if (!matchReady)
        {
            ForgetBatters();
            return;
        }
        int[] m = _state;
        phase = m[MatchRules.Phase];
        live = match.IsLive();
        inning = m[MatchRules.Inning];
        half = m[MatchRules.Half];
        outs = m[MatchRules.Outs];
        balls = m[MatchRules.Balls];
        strikes = m[MatchRules.Strikes];
        awayRuns = MatchRules.TeamRuns(m, RosterRules.TeamAway);
        homeRuns = MatchRules.TeamRuns(m, RosterRules.TeamHome);
        for (int b = 0; b < 3; b++) runnerIds[b] = m[MatchRules.Runners + b];
        runnerMask = (m[MatchRules.Runners] != 0 ? 1 : 0) | (m[MatchRules.Runners + 1] != 0 ? 2 : 0) | (m[MatchRules.Runners + 2] != 0 ? 4 : 0);
        plateAppearance = m[MatchRules.PaId];
        batterId = match.GetShownBatterId();
        if (EndedBatterMayBeOut(m[MatchRules.PaBatter], plateAppearance, outs, inning * 2 + half) && match.IsLastBatterOut(_endedBatter))
        {
            outBatterId = _endedBatter;
            outPlateAppearance = _endedPa;
        }
        ReadPeople(MatchRules.DefenseTeam(m));
    }

    private void ForgetBatters()
    {
        _upBatter = 0;
        _endedBatter = 0;
        outBatterId = 0;
        outPlateAppearance = 0;
    }

    // Follows whose plate appearance ended. True while that batter is not known to be out and an
    // out was counted (or the half inning ended) since he was up: only then is the play asked, so
    // an earlier play's strikeout is never taken for his.
    private bool EndedBatterMayBeOut(int batter, int pa, int outsNow, int halfNow)
    {
        // Plate appearance ids start again with a new match.
        if (pa < outPlateAppearance || pa < _endedPa)
        {
            ForgetBatters();
            _endedPa = 0;
        }
        if (_upBatter > 0 && (batter != _upBatter || pa != _upPa))
        {
            _endedBatter = _upBatter;
            _endedPa = _upPa;
            _endedOuts = _upOuts;
            _endedHalf = _upHalf;
        }
        _upBatter = batter;
        _upPa = pa;
        _upOuts = outsNow;
        _upHalf = halfNow;
        return _endedBatter > 0 && outPlateAppearance != _endedPa && (outsNow > _endedOuts || halfNow != _endedHalf);
    }

    // The batter's order, position and name, the defense's pitcher and their pitch count.
    public void ReadPeople(int defense)
    {
        batterOrder = 0;
        batterPosition = "";
        batterName = "";
        pitcherId = 0;
        pitcherName = "";
        pitchCount = -1;
        if (batterId > 0)
        {
            VRCPlayerApi player = VRCPlayerApi.GetPlayerById(batterId);
            if (Utilities.IsValid(player)) batterName = player.displayName;
        }
        if (roster == null || !roster.IsRosterReady()) return;
        if (batterId > 0)
        {
            int order = roster.GetOrderOfPlayer(batterId);
            if (order >= RosterRules.FirstOrder && order <= RosterRules.LastOrder) batterOrder = order;
            int role = roster.GetRoleOfPlayer(batterId);
            if (role >= 0 && role < RosterRules.RoleCount) batterPosition = RosterRules.RoleName(role);
        }
        int pitcher = roster.GetPlayerAtRole(defense, RosterRules.RoleP);
        if (pitcher <= 0) return;
        pitcherId = pitcher;
        pitchCount = match.GetPitchCount(pitcher);
        VRCPlayerApi thrower = VRCPlayerApi.GetPlayerById(pitcher);
        if (Utilities.IsValid(thrower)) pitcherName = thrower.displayName;
    }
}
