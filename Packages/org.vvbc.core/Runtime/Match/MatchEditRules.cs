// The umpire console's single-field corrections of the committed MatchState
// (docs/development/umpire-console.md). Each operation changes one thing of a copy of the state;
// the controller checks the result with MatchRules.FindViolation and publishes it as one
// correction, so every edit passes the same invariants as a whole-state correction.
//
// batters: the 18 resolved batters of the roster (team * 9 + row -> playerId, 0 = empty), as the
// Owner reads them when it decides the edit; only the cursor and runner edits read them.
// No static arrays (every program in a parent folder would carry a copy).
public static class MatchEditRules
{
    public const int OpAddRuns = 1;          // a team, b inning, c delta (+1 / -1)
    public const int OpSelectHalf = 2;       // a inning, b half
    public const int OpAddStat = 3;          // a stat (StatHits, StatErrors, StatWalks), b team, c delta
    public const int OpSetCount = 4;         // a count (CountBalls, CountStrikes, CountOuts), b value
    public const int OpSetCursor = 5;        // a team, b row 0..8
    public const int OpSetRunner = 6;        // a base 1..3, b player (>0), VirtualRunner, or 0 = empty
    public const int OpClearPlayerBases = 7; // a player: off every base
    public const int OpPitchCount = 8;       // a team, b delta: that team's registered P (controller table)
    public const int OpClearAttention = 9;
    public const int OpResetMatch = 10;
    public const int OpStartLive = 11;       // PLAY (starts the match first when it has not started)
    public const int OpTime = 12;            // the umpire's Time
    public const int OpBallToPitcher = 13;   // the ball into the glove of a team's P (a = team)
    public const int OpSetFieldMode = 14;    // a = MatchRules.FieldPractice / FieldMatch
    public const int OpSetAiDuty = 15;       // a team, b role, c duty * 4 + mode (AiActorRules)
    public const int OpEndMatch = 16;        // the umpire ends the match with the score as it stands
    public const int OpMax = 16;

    public const int StatHits = 0;
    public const int StatErrors = 1;
    public const int StatWalks = 2;

    public const int CountBalls = 0;
    public const int CountStrikes = 1;
    public const int CountOuts = 2;

    // Answers of Apply.
    public const int Applied = 1;
    public const int Unchanged = 2;          // nothing to change (the same half selected again)
    public const int Invalid = -1;           // an argument out of range or not allowed now
    public const int NoBatter = -2;          // the order row has no batter
    public const int BatterOnBase = -3;      // the batter cannot be put on a base
    public const int NotInOrder = -4;        // the runner does not bat for the offense

    // An edit that puts right what a play did (play-record.md): not a new match, mode, half or duty.
    public static bool CorrectsPlay(int op)
    {
        return op == OpAddRuns || op == OpAddStat || op == OpSetCount || op == OpSetCursor || op == OpSetRunner
            || op == OpClearPlayerBases || op == OpPitchCount;
    }

    // The edits that change the MatchState (the others are decided by the controller).
    public static bool IsStateEdit(int op)
    {
        return op == OpAddRuns || op == OpSelectHalf || op == OpAddStat || op == OpSetCount || op == OpSetCursor
            || op == OpSetRunner || op == OpClearPlayerBases || op == OpClearAttention || op == OpResetMatch
            || op == OpSetFieldMode || op == OpSetAiDuty;
    }

    public static int BatterAt(int[] batters, int team, int row)
    {
        if (batters == null || !RosterRules.ValidTeam(team) || !RosterRules.ValidRow(row)) return 0;
        return batters[RosterRules.OrderSlot(team, row)];
    }

    public static bool BatsFor(int[] batters, int team, int playerId)
    {
        if (playerId <= 0) return false;
        for (int row = 0; row < RosterRules.OrderCount; row++) if (BatterAt(batters, team, row) == playerId) return true;
        return false;
    }

    // Applies one edit to m (a copy of the committed state). Bookkeeping fields (revisions, the
    // committed play id) are left to the controller.
    public static int Apply(int[] m, int op, int a, int b, int c, int[] batters)
    {
        switch (op)
        {
            case OpAddRuns: return AddRuns(m, a, b, c);
            case OpSelectHalf: return SelectHalf(m, a, b);
            case OpAddStat: return AddStat(m, a, b, c);
            case OpSetCount: return SetCount(m, a, b);
            case OpSetCursor: return SetCursor(m, a, b, batters);
            case OpSetRunner: return SetRunner(m, a, b, batters);
            case OpClearPlayerBases: return ClearPlayer(m, a);
            case OpClearAttention:
                if (m[MatchRules.Attention] == 0) return Unchanged;
                m[MatchRules.Attention] = 0;
                return Applied;
            case OpResetMatch: return ResetMatch(m);
            case OpSetFieldMode: return SetFieldMode(m, a);
            case OpSetAiDuty:
                if (c < 0) return Invalid;
                int duty = AiActorRules.SetDutyMode(m, a, b, c / 4, c % 4);
                return duty == AiActorRules.Applied ? Applied : duty == AiActorRules.Unchanged ? Unchanged : Invalid;
        }
        return Invalid;
    }

    // Practice or match on the main field. Back to practice only while no match is in progress
    // (practice never has a match in progress); to match at any time.
    public static int SetFieldMode(int[] m, int mode)
    {
        if (mode != MatchRules.FieldPractice && mode != MatchRules.FieldMatch) return Invalid;
        if (m[MatchRules.FieldMode] == mode) return Unchanged;
        if (mode == MatchRules.FieldPractice && m[MatchRules.Phase] == MatchRules.PhaseInProgress) return Invalid;
        m[MatchRules.FieldMode] = mode;
        return Applied;
    }

    // The runs of one half-inning cell; the inning and the half do not change. Runs are added to
    // a half the game has reached, and taken from any cell that has some.
    public static int AddRuns(int[] m, int team, int inning, int delta)
    {
        if (!RosterRules.ValidTeam(team) || !MatchRules.ValidInning(inning) || (delta != 1 && delta != -1)) return Invalid;
        int at = MatchRules.InningRunsIndex(team, inning);
        if (delta > 0 && !MatchRules.InningReached(m, team, inning)) return Invalid;
        if (m[at] + delta < 0) return Invalid;
        m[at] += delta;
        return Applied;
    }

    // Moves the game to another half-inning, as a change of sides does: count, outs, bases and the
    // plate appearance in progress are cleared, the order cursors (who bats next for each team),
    // the runs, hits, errors and walks are kept. The same half again changes nothing. The end of
    // the game is never decided here (GameFlowRules.EndHalf is not used).
    public static int SelectHalf(int[] m, int inning, int half)
    {
        if (!MatchRules.ValidInning(inning) || (half != MatchRules.HalfTop && half != MatchRules.HalfBottom)) return Invalid;
        if (m[MatchRules.Phase] == MatchRules.PhaseEnded) return Invalid;
        if (m[MatchRules.Inning] == inning && m[MatchRules.Half] == half) return Unchanged;
        m[MatchRules.Inning] = inning;
        m[MatchRules.Half] = half;
        m[MatchRules.Outs] = 0;
        m[MatchRules.Balls] = 0;
        m[MatchRules.Strikes] = 0;
        for (int i = 0; i < 3; i++) m[MatchRules.Runners + i] = 0;
        m[MatchRules.PaBatter] = 0;
        return Applied;
    }

    public static int StatIndex(int stat, int team)
    {
        if (!RosterRules.ValidTeam(team)) return -1;
        if (stat == StatHits) return MatchRules.Hits + team;
        if (stat == StatErrors) return MatchRules.Errors + team;
        if (stat == StatWalks) return MatchRules.Walks + team;
        return -1;
    }

    public static int AddStat(int[] m, int stat, int team, int delta)
    {
        int at = StatIndex(stat, team);
        if (at < 0 || (delta != 1 && delta != -1) || m[at] + delta < 0) return Invalid;
        m[at] += delta;
        return Applied;
    }

    public static int CountMax(int count)
    {
        if (count == CountBalls) return 3;
        if (count == CountStrikes || count == CountOuts) return 2;
        return -1;
    }

    public static int SetCount(int[] m, int count, int value)
    {
        int max = CountMax(count);
        if (max < 0 || value < 0 || value > max) return Invalid;
        int at = count == CountBalls ? MatchRules.Balls : count == CountStrikes ? MatchRules.Strikes : MatchRules.Outs;
        if (m[at] == value) return Unchanged;
        m[at] = value;
        return Applied;
    }

    // The batter up (offense) or next up (defense) of a team. For the offense the batter of that
    // row is at bat at once and the count is kept; a new player starts a new plate appearance id.
    // A batter who is a runner stays on base as a virtual runner.
    public static int SetCursor(int[] m, int team, int row, int[] batters)
    {
        if (!RosterRules.ValidTeam(team) || !RosterRules.ValidRow(row)) return Invalid;
        if (team != MatchRules.OffenseTeam(m))
        {
            if (m[MatchRules.Cursor + team] == row) return Unchanged;
            m[MatchRules.Cursor + team] = row;
            return Applied;
        }
        int batter = BatterAt(batters, team, row);
        if (batter <= 0) return NoBatter;
        if (m[MatchRules.Cursor + team] == row && m[MatchRules.PaBatter] == batter) return Unchanged;
        if (m[MatchRules.PaBatter] != batter) m[MatchRules.PaId]++;
        m[MatchRules.PaBatter] = batter;
        m[MatchRules.Cursor + team] = row;
        int onBase = MatchRules.BaseOfRunner(m, batter);
        if (onBase > 0) m[MatchRules.Runners + onBase - 1] = MatchRules.VirtualRunner;
        return Applied;
    }

    // One base: empty (0), a virtual runner, or a player of the offense's order (who leaves any
    // other base; whoever stood there is replaced). The batter up cannot be put on a base.
    public static int SetRunner(int[] m, int baseIndex, int player, int[] batters)
    {
        if (baseIndex < 1 || baseIndex > 3 || player < MatchRules.VirtualRunner) return Invalid;
        int at = MatchRules.Runners + baseIndex - 1;
        if (player > 0)
        {
            if (player == m[MatchRules.PaBatter]) return BatterOnBase;
            if (!BatsFor(batters, MatchRules.OffenseTeam(m), player)) return NotInOrder;
            if (m[at] == player) return Unchanged;
            for (int b = 0; b < 3; b++) if (m[MatchRules.Runners + b] == player) m[MatchRules.Runners + b] = 0;
        }
        else if (m[at] == player) return Unchanged;
        m[at] = player;
        return Applied;
    }

    public static int ClearPlayer(int[] m, int player)
    {
        if (player <= 0) return Invalid;
        bool changed = false;
        for (int b = 0; b < 3; b++)
        {
            if (m[MatchRules.Runners + b] != player) continue;
            m[MatchRules.Runners + b] = 0;
            changed = true;
        }
        return changed ? Applied : Unchanged;
    }

    // A new match: inning, count, score, H / E / BB, bases, order progress and attention start
    // over; the serial moves on so nothing of the earlier match is shown in this one. Team names,
    // the roster and the batting order are elsewhere and stay.
    public static int ResetMatch(int[] m)
    {
        int serial = m[MatchRules.MatchSerial];
        MatchRules.Reset(m);
        m[MatchRules.MatchSerial] = serial + 1;
        return Applied;
    }

    // The base a player stands on in m (1..3), 0 when none.
    public static int BaseOf(int[] m, int player) { return MatchRules.BaseOfRunner(m, player); }

    // The most likely runner for an empty base from the last play's touches (the umpire
    // console's estimate when a base is switched on): among the offense's batters who are not up,
    // not on a base and not put out in that play (outPlayers, 0 = none), the one whose latest
    // touch of any base was this base, the most recent first. A virtual runner when there is none.
    // kinds / actors / bases / times: the event log (PlayEventLogSyncBehaviour), count entries.
    public static int EstimateRunner(int[] m, int baseIndex, int[] batters, int[] outPlayers,
        int[] kinds, int[] actors, int[] bases, double[] times, int count, int touchKind)
    {
        int offense = MatchRules.OffenseTeam(m);
        int best = 0;
        double bestTime = 0.0;
        for (int row = 0; row < RosterRules.OrderCount; row++)
        {
            int player = BatterAt(batters, offense, row);
            if (player <= 0 || player == m[MatchRules.PaBatter] || MatchRules.BaseOfRunner(m, player) > 0) continue;
            bool isOut = false;
            for (int i = 0; outPlayers != null && i < outPlayers.Length; i++) if (outPlayers[i] == player) isOut = true;
            if (isOut) continue;
            int lastBase = -1;
            double lastTime = 0.0;
            for (int i = 0; i < count; i++)
            {
                if (kinds[i] != touchKind || actors[i] != player) continue;
                if (lastBase < 0 || ServerTimeRules.AtOrBefore(lastTime, times[i])) { lastBase = bases[i]; lastTime = times[i]; }
            }
            if (lastBase != baseIndex) continue;
            if (best == 0 || ServerTimeRules.Before(bestTime, lastTime)) { best = player; bestTime = lastTime; }
        }
        return best > 0 ? best : MatchRules.VirtualRunner;
    }

    // The count a lamp press asks for: the lamp's own number, or one less when it is the highest
    // one lit (pressing the last lit lamp takes it back).
    public static int LampTarget(int current, int lamp)
    {
        int value = lamp + 1;
        return current == value ? lamp : value;
    }
}
