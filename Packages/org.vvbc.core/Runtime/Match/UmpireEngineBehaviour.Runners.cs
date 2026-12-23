using UnityEngine;

// Runner adjudication of the umpire engine (docs/development/automatic-umpire.md#runners): force
// plays, tag plays, advances and runs, from the accepted base touches and tags (server times of
// the players' own clients) and the ball's accepted possessions. Touching a base never awards it
// by itself: a ruling does, through PlayRules, and only in server-time order per runner.
public partial class UmpireEngineBehaviour
{
    // Candidate of one runner (NextRunnerDecision).
    private const int CandNone = 0;
    private const int CandRuling = 1;
    private const int CandNoRuling = 2;   // decided: nothing to rule (a tag on a protected runner)
    private int _candKind;
    private int _candCode;
    private int _candArg;
    private int _candEvent;
    private double _candTime;

    // ---- Local event log ----

    // Where Ingest looks first: after the entry it found last. The log keeps the inbox's order, so the events of
    // a pass already in it are found at once, one after the other.
    private int _ingestNext;

    private void Ingest(int source, int seq, int type, int target, int baseIndex, int parts, int arg, double time)
    {
        for (int n = 0, i = _ingestNext; n < _evCount; n++, i++)
        {
            if (i >= _evCount) i = 0;
            if (_evSource[i] != source || _evSeq[i] != seq) continue;
            _evInInbox[i] = true;
            _ingestNext = i + 1;
            return;
        }
        if (_evCount >= MaxEvents && !DropOldestAcked())
        {
            _logOverflow++;
            _logIncomplete = true;
            return;
        }
        int at = _evCount++;
        _evSource[at] = source;
        _evSeq[at] = seq;
        _evType[at] = type;
        _evTarget[at] = target;
        _evBase[at] = baseIndex;
        _evParts[at] = parts;
        _evArg[at] = arg;
        _evTime[at] = time;
        _evJudged[at] = type == ContactRules.TypeTagContactEnter ? JudgedTagTime(source, arg, time) : time;
        _evAcked[at] = false;
        _evDecided[at] = false;
        _evNeeded[at] = false;
        _evInInbox[at] = true;
    }

    private bool DropOldestAcked()
    {
        int oldest = -1;
        for (int i = 0; i < _evCount; i++)
            if (_evAcked[i] && (oldest < 0 || ServerTimeRules.Before(_evTime[i], _evTime[oldest]))) oldest = i;
        if (oldest < 0) return false;
        // A base contact leaving the log becomes its player's baseline: the contact state at
        // its time, from which the later events continue the timeline (TouchAt).
        if (ContactRules.IsBaseType(_evType[oldest])) KeepBaseline(_evSource[oldest], _evTime[oldest]);
        int last = _evCount - 1;
        for (int i = oldest; i < last; i++)
        {
            _evSource[i] = _evSource[i + 1]; _evSeq[i] = _evSeq[i + 1]; _evType[i] = _evType[i + 1];
            _evTarget[i] = _evTarget[i + 1]; _evBase[i] = _evBase[i + 1]; _evParts[i] = _evParts[i + 1];
            _evArg[i] = _evArg[i + 1]; _evTime[i] = _evTime[i + 1]; _evJudged[i] = _evJudged[i + 1]; _evAcked[i] = _evAcked[i + 1];
            _evDecided[i] = _evDecided[i + 1]; _evNeeded[i] = _evNeeded[i + 1]; _evInInbox[i] = _evInInbox[i + 1];
        }
        _evCount = last;
        return true;
    }

    // ---- Contact timelines ----
    //
    // A player's base contact at a past time comes from the player's own events of the play
    // (Enter / Exit with their server times) and the contact bits the engine saw at the play's
    // first pass (the snapshot), never from the current bits alone: those only continue the
    // timeline after its last event when they agree with it. A player with no event at a base
    // kept the snapshot's contact there, as long as the current bits still show it. Anything
    // the log cannot show (the log lost events: a new Owner, an overflow; the events, the
    // snapshot or the current bits disagree: events still on the way; no snapshot; a time
    // before what the play's stream covers) is TouchUnknown, never read as "not touching".

    public const int TouchNo = 0;
    public const int TouchYes = 1;
    public const int TouchUnknown = 2;
    // Why the last TouchAt gave TouchUnknown (umpire.tag's "unknown", diagnostics only).
    private const int WhyIncomplete = 1;     // no contact bits for the player, or the log lost their events
    private const int WhyBeforePlay = 2;     // before the play's start
    private const int WhyBeforeBaseline = 3; // before the oldest event still in the log
    private const int WhySnapshot = 4;       // the events contradict the play's snapshot
    private const int WhyNoState = 5;        // nothing tells the state, or no current bits
    private const int WhyCurrentBits = 6;    // the current bits contradict the last event
    private int _touchWhy;

    // The live play's log lost events (a new Owner, the log overflowing): each player's timeline
    // is then complete only where the log shows every sequence the receiver settled for them.
    private bool _logIncomplete;
    private int _logResetPlayId;
    // Baselines: the contact state of a player when their oldest base event left the log.
    private readonly int[] _basePlayer = new int[MaxMasks];
    private readonly double[] _baseTime = new double[MaxMasks];
    private readonly int[] _baseYes = new int[MaxMasks];
    private readonly int[] _baseUnknown = new int[MaxMasks];
    private int _baseCount;
    // Per player of the mask list: whether their timeline in the log is complete (LoadMasks).
    private readonly bool[] _maskComplete = new bool[MaxMasks];
    // The contact bits of the play's players at the engine's first pass of the play (-1: no
    // collector), at _snapTime.
    private readonly int[] _snapPlayer = new int[MaxMasks];
    private readonly int[] _snapBits = new int[MaxMasks];
    private int _snapCount;
    private double _snapTime;
    private bool _snapWanted;

    private int SnapIndex(int player)
    {
        for (int i = 0; i < _snapCount; i++) if (_snapPlayer[i] == player) return i;
        return -1;
    }

    // Takes the snapshot from the contact bits just loaded (the first pass of a play).
    private void TakeSnapshot(double time)
    {
        _snapWanted = false;
        _snapTime = time;
        _snapCount = 0;
        for (int i = 0; i < _maskCount && _snapCount < MaxMasks; i++)
        {
            _snapPlayer[_snapCount] = _maskPlayer[i];
            _snapBits[_snapCount] = _maskValue[i];
            _snapCount++;
        }
    }

    private int MaskIndex(int player)
    {
        for (int i = 0; i < _maskCount; i++) if (_maskPlayer[i] == player) return i;
        return -1;
    }

    private int BaselineIndex(int player)
    {
        for (int i = 0; i < _baseCount; i++) if (_basePlayer[i] == player) return i;
        return -1;
    }

    private void KeepBaseline(int player, double time)
    {
        int at = BaselineIndex(player);
        if (at < 0)
        {
            if (_baseCount >= MaxMasks) { _logIncomplete = true; return; }
            at = _baseCount++;
            _basePlayer[at] = player;
        }
        else if (ServerTimeRules.Before(time, _baseTime[at])) return;
        int yes = 0, unknown = 0;
        for (int b = 0; b < ContactRules.BaseCount; b++)
        {
            int state = TouchAt(player, b, time);
            if (state == TouchYes) yes |= 1 << b;
            else if (state == TouchUnknown) unknown |= 1 << b;
        }
        _baseTime[at] = time;
        _baseYes[at] = yes;
        _baseUnknown[at] = unknown;
    }

    // Every sequence 1..watermark of player's events is in the log (rejected ones count as
    // missing: the answer is then "not known").
    private bool SequencesInLog(int player, int watermark)
    {
        for (int seq = 1; seq <= watermark; seq++)
        {
            bool found = false;
            for (int i = 0; i < _evCount && !found; i++) found = _evSource[i] == player && _evSeq[i] == seq;
            if (!found) return false;
        }
        return true;
    }

    // Player's contact with baseIndex (0 home .. 3) at time: TouchYes, TouchNo or TouchUnknown.
    private int TouchAt(int player, int baseIndex, double time)
    {
        if (player >= AiActorRules.ActorBase && player < AiActorRules.ActorBase + RosterRules.RoleTableLength) return AiTouchAt(player, baseIndex, time);
        int mi = MaskIndex(player);
        if (mi < 0 || !_maskComplete[mi]) { _touchWhy = WhyIncomplete; return TouchUnknown; }
        if (ServerTimeRules.Delta(_t[PlayRules.TimeStart], time) < -PlayRules.TimeSkew) { _touchWhy = WhyBeforePlay; return TouchUnknown; }
        int bit = 1 << baseIndex;
        // Event times are taken relative to time (folded, d > 0 later): the baseline's (from) and
        // the snapshot's (snap) too.
        bool hasFrom = false;
        double from = 0.0;
        int startState = -1;
        int bi = BaselineIndex(player);
        if (bi >= 0)
        {
            from = ServerTimeRules.Delta(time, _baseTime[bi]);
            if (from > 0.0) { _touchWhy = WhyBeforeBaseline; return TouchUnknown; }
            hasFrom = true;
            startState = (_baseUnknown[bi] & bit) != 0 ? TouchUnknown : (_baseYes[bi] & bit) != 0 ? TouchYes : TouchNo;
        }
        // The snapshot is a known point of the timeline when no baseline replaced it.
        int snapState = -1;
        if (bi < 0)
        {
            int si = SnapIndex(player);
            if (si >= 0 && _snapBits[si] >= 0) snapState = (_snapBits[si] & bit) != 0 ? TouchYes : TouchNo;
        }
        double snap = ServerTimeRules.Delta(time, _snapTime);
        // The snapshot holds the bits received by its time: an event up to decisionDelaySeconds
        // before it (detected in the same frame, or still on its way) may not be in them yet.
        double seen = snap - decisionDelaySeconds;
        int first = -1, latest = -1, last = -1, atSnap = -1, beforeSnap = -1;
        double firstD = 0.0, latestD = 0.0, lastD = 0.0, atSnapD = 0.0, beforeSnapD = 0.0;
        for (int i = 0; i < _evCount; i++)
        {
            if (_evSource[i] != player || _evBase[i] != baseIndex || !ContactRules.IsBaseType(_evType[i])) continue;
            double d = _evTime[i] - time;
            if (d >= ServerTimeRules.HalfPeriod) d -= ServerTimeRules.Period; else if (d < -ServerTimeRules.HalfPeriod) d += ServerTimeRules.Period;
            if (hasFrom && d <= from) continue;
            if (first < 0 || d < firstD) { first = i; firstD = d; }
            if (last < 0 || d >= lastD) { last = i; lastD = d; }
            if (d <= 0.0 && (latest < 0 || d >= latestD)) { latest = i; latestD = d; }
            if (d <= snap && (atSnap < 0 || d >= atSnapD)) { atSnap = i; atSnapD = d; }
            if (d <= seen && (beforeSnap < 0 || d >= beforeSnapD)) { beforeSnap = i; beforeSnapD = d; }
        }
        if (snapState >= 0 && first >= 0)
        {
            // The events must say at the snapshot's time what the snapshot saw, with or without
            // the events just before it it may not have received; otherwise one is missing and
            // nothing of this base's timeline can be told.
            int beforeFirst = _evType[first] == ContactRules.TypeBaseTouchExit ? TouchYes : TouchNo;
            int eventsAtSnap = atSnap >= 0 ? (_evType[atSnap] == ContactRules.TypeBaseTouchEnter ? TouchYes : TouchNo) : beforeFirst;
            int eventsSeen = beforeSnap >= 0 ? (_evType[beforeSnap] == ContactRules.TypeBaseTouchEnter ? TouchYes : TouchNo) : beforeFirst;
            if (eventsAtSnap != snapState && eventsSeen != snapState) { _touchWhy = WhySnapshot; return TouchUnknown; }
        }
        int state;
        if (latest >= 0) state = _evType[latest] == ContactRules.TypeBaseTouchEnter ? TouchYes : TouchNo;
        else if (first >= 0) state = startState == TouchYes || startState == TouchNo ? startState
            : _evType[first] == ContactRules.TypeBaseTouchExit ? TouchYes : TouchNo;
        else state = bi >= 0 ? startState : snapState;
        if (last >= 0 && lastD >= 0.0) return state;
        // No event at all, up to the snapshot: what it saw.
        if (last < 0 && bi < 0 && snapState >= 0 && snap >= 0.0) return state;
        // After the last known point: the current bits must agree with it.
        int mask = _maskValue[mi];
        _touchWhy = WhyNoState;
        if (mask < 0 || state < 0 || state == TouchUnknown) return TouchUnknown;
        int now = (mask & bit) != 0 ? TouchYes : TouchNo;
        _touchWhy = WhyCurrentBits;
        return state == now ? state : TouchUnknown;
    }

    // ---- AI actors ----
    //
    // An AI actor sends no events: its contacts are intervals derived from its plans
    // (docs/development/ai-fielders.md#facts-for-the-umpire-engine), written by the AI director
    // into arrays the root AiAdapter hands over once. They are exact, so never TouchUnknown
    // while the arrays are there. A contact that begins after this pass's time is not read: its
    // plan may still change.
    [HideInInspector] public int[] aiContactActor;
    [HideInInspector] public int[] aiContactBase;
    [HideInInspector] public double[] aiContactEnter;
    [HideInInspector] public double[] aiContactExit;
    [HideInInspector] public bool[] aiContactOpen;

    private int AiTouchAt(int actor, int baseIndex, double time)
    {
        if (aiContactActor == null) return TouchUnknown;
        int count = aiContactActor.Length;
        for (int i = 0; i < count; i++)
        {
            if (aiContactActor[i] != actor || aiContactBase[i] != baseIndex) continue;
            if (ServerTimeRules.Delta(aiContactEnter[i], time) < 0.0) continue;
            if (aiContactOpen[i] || ServerTimeRules.Delta(time, aiContactExit[i]) > 0.0) return TouchYes;
        }
        return TouchNo;
    }

    // TouchOverlap for an AI actor: the earliest time in [start, end) it is on the base.
    private bool AiTouchOverlap(int actor, int baseIndex, double start, bool endKnown, double end)
    {
        _overlapLo = start;
        if (aiContactActor == null) return true;   // not known
        bool found = false;
        double best = 0.0;
        int count = aiContactActor.Length;
        for (int i = 0; i < count; i++)
        {
            if (aiContactActor[i] != actor || aiContactBase[i] != baseIndex) continue;
            double t = ServerTimeRules.Delta(start, aiContactEnter[i]) > 0.0 ? aiContactEnter[i] : start;
            if (!aiContactOpen[i] && ServerTimeRules.Delta(t, aiContactExit[i]) <= 0.0) continue;
            if (endKnown && ServerTimeRules.Delta(t, end) <= 0.0) continue;
            if (ServerTimeRules.Delta(t, _now) < 0.0) continue;
            if (found && !ServerTimeRules.Before(t, best)) continue;
            best = t;
            found = true;
        }
        if (!found) return false;
        _overlapLo = best;
        _overlapHi = best;
        _overlapHiKnown = true;
        return true;
    }

    // The earliest touch of baseIndex by player strictly after 'after', -1 when none.
    private int FirstEnter(int player, int baseIndex, double after)
    {
        int best = -1;
        double bestD = 0.0;
        for (int i = 0; i < _evCount; i++)
        {
            if (_evSource[i] != player || _evType[i] != ContactRules.TypeBaseTouchEnter || _evBase[i] != baseIndex) continue;
            double d = _evTime[i] - after;
            if (d >= ServerTimeRules.HalfPeriod) d -= ServerTimeRules.Period; else if (d < -ServerTimeRules.HalfPeriod) d += ServerTimeRules.Period;
            if (d <= 0.0 || (best >= 0 && d >= bestD)) continue;
            best = i;
            bestD = d;
        }
        return best;
    }

    // The same, skipping touches already decided (one that led to a ruling or to nothing).
    private int FirstOpenEnter(int player, int baseIndex, double after)
    {
        int best = -1;
        double bestD = 0.0;
        for (int i = 0; i < _evCount; i++)
        {
            if (_evDecided[i] || _evSource[i] != player || _evType[i] != ContactRules.TypeBaseTouchEnter || _evBase[i] != baseIndex) continue;
            double d = _evTime[i] - after;
            if (d >= ServerTimeRules.HalfPeriod) d -= ServerTimeRules.Period; else if (d < -ServerTimeRules.HalfPeriod) d += ServerTimeRules.Period;
            if (d <= 0.0 || (best >= 0 && d >= bestD)) continue;
            best = i;
            bestD = d;
        }
        return best;
    }

    // The nearest change of player's contact with a base outside ignoredBases (bits by base
    // index) to time, in seconds (large when none).
    private double NearestContactChange(int player, double time, int ignoredBases)
    {
        double best = 1e9;
        for (int i = 0; i < _evCount; i++)
        {
            if (_evSource[i] != player || !ContactRules.IsBaseType(_evType[i])) continue;
            if (_evBase[i] >= 0 && (ignoredBases & (1 << _evBase[i])) != 0) continue;
            double d = _evTime[i] - time;
            if (d >= ServerTimeRules.HalfPeriod) d -= ServerTimeRules.Period; else if (d < -ServerTimeRules.HalfPeriod) d += ServerTimeRules.Period;
            if (d < 0.0) d = -d;
            if (d < best) best = d;
        }
        return best;
    }

    // The nearest change of player's contact with baseIndex to time, in seconds (large when none).
    private double NearestBaseChange(int player, int baseIndex, double time)
    {
        double best = 1e9;
        for (int i = 0; i < _evCount; i++)
        {
            if (_evSource[i] != player || _evBase[i] != baseIndex || !ContactRules.IsBaseType(_evType[i])) continue;
            double d = _evTime[i] - time;
            if (d >= ServerTimeRules.HalfPeriod) d -= ServerTimeRules.Period; else if (d < -ServerTimeRules.HalfPeriod) d += ServerTimeRules.Period;
            if (d < 0.0) d = -d;
            if (d < best) best = d;
        }
        return best;
    }

    // The latest exit of baseIndex by player at or before time, -1 when none.
    private int LastExit(int player, int baseIndex, double time)
    {
        int best = -1;
        double bestD = 0.0;
        for (int i = 0; i < _evCount; i++)
        {
            if (_evSource[i] != player || _evType[i] != ContactRules.TypeBaseTouchExit || _evBase[i] != baseIndex) continue;
            double d = _evTime[i] - time;
            if (d >= ServerTimeRules.HalfPeriod) d -= ServerTimeRules.Period; else if (d < -ServerTimeRules.HalfPeriod) d += ServerTimeRules.Period;
            if (d > 0.0 || (best >= 0 && d <= bestD)) continue;
            best = i;
            bestD = d;
        }
        return best;
    }

    // ---- Holds ----

    // When a fielder of the defense holds the ball (an accepted possession, until the next state
    // that is not the same possession) while touching baseIndex, at or after 'from': the force is
    // made then. Known exactly, _forceLo == _forceHi; with a hold whose start fell out of the
    // history or a fielder's contact not known, the force was made somewhere in
    // [_forceLo, _forceHi] (_forceHiKnown false: maybe never). False when no hold can make the
    // force.
    private double _forceLo;
    private double _forceHi;
    private bool _forceHiKnown;
    private double _overlapLo;
    private double _overlapHi;
    private bool _overlapHiKnown;

    private bool ForceHoldTime(int baseIndex, double from)
    {
        bool found = false;
        _forceLo = 0.0;
        _forceHi = 0.0;
        _forceHiKnown = false;
        // Every possession of a fielder of the defense (PlayRules.IsDefensiveFielder: the play's
        // roster roles in a game, anyone but the batter and the runners in practice).
        for (int h = _histCount - 1; h >= 0; h--)
        {
            if (HistField(h, MatchBallQueryBehaviour.HistoryIsPossession) != 1) continue;
            int fielder = HistField(h, MatchBallQueryBehaviour.HistoryHolder);
            if (!PlayRules.IsDefensiveFielder(_p, _m, fielder)) continue;
            // Only the start of a possession (a republish of the same hold continues it).
            if (h + 1 < _histCount && SamePossession(h + 1, fielder, HistField(h, MatchBallQueryBehaviour.HistoryHold))) continue;
            double start = _histTimes[h];
            // The oldest entry of a full history may continue an older, dropped one.
            bool startKnown = h + 1 < _histCount || _histCount < MaxHistory;
            bool endKnown = false;
            double end = 0.0;
            for (int n = h - 1; n >= 0; n--)
            {
                if (SamePossession(n, fielder, HistField(h, MatchBallQueryBehaviour.HistoryHold))) continue;
                end = _histTimes[n];
                endKnown = true;
                break;
            }
            if (!TouchOverlap(fielder, baseIndex, ServerTimeRules.Later(start, from), endKnown, end)) continue;
            double lo = _overlapLo;
            if (!startKnown && ServerTimeRules.AtOrBefore(lo, start)) lo = from;
            if (!found || ServerTimeRules.Before(lo, _forceLo)) _forceLo = lo;
            found = true;
            if (_overlapHiKnown && (!_forceHiKnown || ServerTimeRules.Before(_overlapHi, _forceHi)))
            {
                _forceHi = _overlapHi;
                _forceHiKnown = true;
            }
        }
        return found;
    }

    private bool SamePossession(int entry, int holder, int hold)
    {
        return HistField(entry, MatchBallQueryBehaviour.HistoryIsPossession) == 1 && HistField(entry, MatchBallQueryBehaviour.HistoryHolder) == holder
            && HistField(entry, MatchBallQueryBehaviour.HistoryHold) == hold;
    }

    // The earliest time in [start, end) (no end: open) at which fielder touches baseIndex, in
    // _overlapLo; false when never. With the contact at start not known, the touch is somewhere
    // from start to the first known touch (_overlapHi; _overlapHiKnown false without one).
    private bool TouchOverlap(int fielder, int baseIndex, double start, bool endKnown, double end)
    {
        _overlapHiKnown = false;
        if (endKnown && ServerTimeRules.AtOrBefore(end, start)) return false;
        if (fielder >= AiActorRules.ActorBase && fielder < AiActorRules.ActorBase + RosterRules.RoleTableLength)
            return AiTouchOverlap(fielder, baseIndex, start, endKnown, end);
        int state = TouchAt(fielder, baseIndex, start);
        int e = FirstEnter(fielder, baseIndex, start);
        bool entered = e >= 0 && (!endKnown || ServerTimeRules.Before(_evTime[e], end));
        double enter = entered ? _evTime[e] : 0.0;
        _overlapLo = start;
        if (state == TouchYes)
        {
            _overlapHi = start;
            _overlapHiKnown = true;
            return true;
        }
        if (state == TouchUnknown)
        {
            if (entered) { _overlapHi = enter; _overlapHiKnown = true; }
            return true;
        }
        if (!entered)
        {
            // No touch in the log; still possible if the timeline is not known up to the end.
            double until = endKnown ? ServerTimeRules.Earlier(end, _now) : _now;
            return TouchAt(fielder, baseIndex, until) == TouchUnknown;
        }
        _overlapLo = enter;
        _overlapHi = enter;
        _overlapHiKnown = true;
        return true;
    }

    // ---- Forces ----

    // Forced at time (RunnerRules.IsForced, with outs made after that time not yet counted): the
    // force a following runner's out removes only exists from that out on.
    private bool ForcedAt(int slot, double time)
    {
        if (_p[PlayRules.BattedBall] == 0 || !RunnerRules.IsActive(_p, slot)) return false;
        int start = _p[RunnerRules.At(slot, RunnerRules.StartBase)];
        if (_p[RunnerRules.At(slot, RunnerRules.Base)] != start) return false;
        for (int behind = start - 1; behind >= 0; behind--)
        {
            bool held = false;
            for (int s = 0; s < RunnerRules.SlotCount && !held; s++)
            {
                if (s == slot || _p[RunnerRules.At(s, RunnerRules.StartBase)] != behind) continue;
                int status = _p[RunnerRules.At(s, RunnerRules.Status)];
                if (status == RunnerRules.StatusActive || status == RunnerRules.StatusScored) held = true;
                else if (status == RunnerRules.StatusOut && ServerTimeRules.Before(time, _t[PlayRules.TimeRunner + s])) held = true;
            }
            if (!held) return false;
        }
        return true;
    }

    private static int TouchBase(int target) { return target == RunnerRules.Scored ? 0 : target; }

    private bool HasPendingFor(int runnerId)
    {
        for (int i = 0; i < _p[PlayRules.PendingCount]; i++)
            if (_p[PlayRules.Pending + i * PlayRules.PendingStride + 1] == runnerId) return true;
        return false;
    }

    // ---- Runner decisions ----

    private void DecideRunners()
    {
        // Nothing is ruled after the end of the live period (the pass's ruling or dead ball that
        // ended it supersedes what would still wait).
        if (_endsLive) return;
        if (BattedBallOpen())
        {
            // Nothing a runner did is ruled before fair / foul: keep every event.
            for (int i = 0; i < _evCount; i++) if (_evType[i] != ContactRules.TypePitchResult) _evNeeded[i] = true;
            _open = true;
            return;
        }
        int over = 0; // bit per slot: nothing more of the runner is ruled in this pass
        for (int guard = 0; guard < 12 && !_endsLive; guard++)
        {
            int bestSlot = -1;
            int bestKind = CandNone, bestCode = 0, bestArg = 0, bestEvent = -1;
            double bestTime = 0.0;
            for (int s = 0; s < RunnerRules.SlotCount; s++)
            {
                if ((over & (1 << s)) != 0 || !RunnerRules.IsActive(_p, s)) continue;
                NextRunnerDecision(s);
                if (_candKind == CandNone) continue;
                if (bestSlot >= 0 && !ServerTimeRules.Before(_candTime, bestTime)) continue;
                bestSlot = s; bestKind = _candKind; bestCode = _candCode; bestArg = _candArg;
                bestEvent = _candEvent; bestTime = _candTime;
            }
            if (bestSlot < 0) return;
            int runnerId = _p[RunnerRules.At(bestSlot, RunnerRules.Id)];
            int player = _p[RunnerRules.At(bestSlot, RunnerRules.Player)];
            // Nothing later than the third out is ruled (issue #70): the play only waits for its dead
            // ball. An event is decided without a ruling; a hold on a base has none and would stay
            // the runner's next thing in every pass, so the runner is left out of the rest of this one.
            bool ruled = bestKind == CandRuling && !PlayRules.AfterThirdOut(_p, _t, bestCode, bestTime);
            if (bestEvent >= 0)
            {
                _evDecided[bestEvent] = true;
                if (_evType[bestEvent] == ContactRules.TypeTagContactEnter) LogTag(bestEvent, player, ruled ? bestCode : 0);
            }
            else if (!ruled) over |= 1 << bestSlot;
            if (ruled)
            {
                // A ruling the rules refuse (it contradicts one already applied, e.g. a force
                // whose events came after a later out) is dropped and logged by Rule; the engine
                // then rules nothing more for that runner in the play (IsRefused), so the same
                // candidate is not sent again.
                Rule(bestCode, runnerId, bestArg, bestTime);
            }
            // CandNoRuling: the event is decided and nothing is ruled (the runner is safe).
        }
    }

    // The earliest decidable thing of the runner in slot, by server time: an undecided tag, the
    // force play at the force base, or the touch of the next base. Fills _cand*; CandNone when
    // nothing is decidable yet (waiting marks the events it needs and keeps the engine open).
    private void NextRunnerDecision(int slot)
    {
        _candKind = CandNone;
        _candEvent = -1;
        int player = _p[RunnerRules.At(slot, RunnerRules.Player)];
        int runnerId = _p[RunnerRules.At(slot, RunnerRules.Id)];
        int baseIndex = _p[RunnerRules.At(slot, RunnerRules.Base)];
        double since = _t[PlayRules.TimeRunner + slot];
        // A virtual runner (MatchRules.VirtualRunner) has no body, no contacts and no tags: nothing
        // about them is observed, so they are ruled by hand only (no ruling).
        if (player < 0 || HasPendingFor(runnerId) || IsRefused(player)) return;

        // After a caught fly a runner who held a base at the catch must retouch it
        // (docs/development/automatic-umpire.md#retouch-after-a-caught-fly): only touches from the
        // retouch on count; until then the runner is liable to an appeal and the other touches
        // are held.
        bool flyKnown = FlyCatchKnown();
        double fly = _flyCatchTime;
        if (flyKnown && ServerTimeRules.Before(since, fly) && baseIndex >= 1 && baseIndex <= 3)
        {
            // Once settled nothing more is appealed: only the retouch is looked for.
            bool settled = FlySettled(fly);
            int atCatch = TouchAt(player, baseIndex, fly);
            if (!settled)
            {
                MarkPlayerEventsNeeded(player);
                if (ServerTimeRules.Delta(fly, _now) < decisionDelaySeconds) { _open = true; return; }
                _candTime = fly;
            }
            // The runner's favour: a contact with the base not known at the catch is a runner on
            // it, and one that changed within contestedMarginSeconds of the catch is a legal
            // start (no retouch needed either way).
            if (atCatch == TouchUnknown)
            {
                if (!settled) Note(NoteTouchUnknown, player, baseIndex, fly);
                atCatch = TouchYes;
            }
            else if (NearestBaseChange(player, baseIndex, fly) < contestedMarginSeconds)
            {
                if (!settled) Note(NoteRetouchContested, player, baseIndex, fly);
                atCatch = TouchYes;
            }
            bool retouched = true;
            double retouch = fly;
            if (atCatch != TouchYes)
            {
                int back = FirstEnter(player, baseIndex, fly);
                retouched = back >= 0;
                retouch = retouched ? _evTime[back] : 0.0;
                if (!settled && DecideAppeal(player, baseIndex, fly, retouched, retouch)) return;
                if (!retouched && !settled)
                {
                    // Liable, nothing to appeal yet: held until a retouch, an appeal, or the
                    // settlement (the next pitch, the end of the live period).
                    _liableRunners = true;
                    return;
                }
            }
            // Settled without a retouch: the held touches are ruled in order from the start.
            if (retouched) since = retouch;
        }

        // The earliest undecided tag of this runner.
        int tag = -1;
        double tagTime = 0.0;
        for (int i = 0; i < _evCount; i++)
        {
            if (_evType[i] != ContactRules.TypeTagContactEnter || _evTarget[i] != player || _evDecided[i]) continue;
            double judged = _evJudged[i];
            if (tag < 0 || ServerTimeRules.Before(judged, tagTime)) { tag = i; tagTime = judged; }
        }

        // Judged before what this runner was already ruled with (the tag came too late, see
        // HeldByPlayerAt): the ruling stands and the tag is decided without one.
        if (tag >= 0 && ServerTimeRules.Before(tagTime, _t[PlayRules.TimeRunner + slot]))
        {
            _candTime = tagTime;
            SetNoRuling(tag);
            return;
        }

        // The force play, or the next base. Whether the runner is forced is a question about the
        // time of each candidate (a following runner's out removes the force only from then on,
        // ForcedAt), never about now: a force made before that out stays a force.
        bool forceable = ForcedAt(slot, _t[PlayRules.TimeLastPitch]);
        int target = forceable ? RunnerRules.ForceTarget(_p, slot) : baseIndex + 1;
        if (!forceable && baseIndex >= 3) target = RunnerRules.Scored;
        if (target > RunnerRules.Scored) target = RunnerRules.Scored;
        int arrival = FirstOpenEnter(player, TouchBase(target), since);
        // A base beyond the target touched first: the bases skipped count as passed (a missed
        // base is an appeal, ruled by hand; without one the advance stands, OBR 5.09(c)(2)).
        int reach = target;
        int skip = FirstSkippedEnter(player, baseIndex, target, since);
        if (skip >= 0 && (arrival < 0 || ServerTimeRules.Before(_evTime[skip], _evTime[arrival])))
        {
            arrival = skip;
            reach = _skipBase;
        }
        bool arrived = arrival >= 0;
        double arrivalTime = arrived ? _evTime[arrival] : 0.0;
        bool force = false, forceHiKnown = false;
        double forceLo = 0.0, forceHi = 0.0;
        if (forceable && ForceHoldTime(TouchBase(target), _t[PlayRules.TimeLastPitch]))
        {
            // A force already removed when the hold met the base is none.
            force = ForcedAt(slot, _forceLo);
            forceLo = _forceLo;
            forceHi = _forceHi;
            forceHiKnown = force && _forceHiKnown;
        }

        double next = 0.0;
        int what = 0; // 1 tag, 2 force out, 3 arrival
        if (tag >= 0) { next = tagTime; what = 1; }
        if (force && (what == 0 || ServerTimeRules.Before(forceLo, next)) && (!arrived || ServerTimeRules.Before(forceLo, arrivalTime))) { next = forceLo; what = 2; }
        if (arrived && (what == 0 || ServerTimeRules.Before(arrivalTime, next))) { next = arrivalTime; what = 3; }
        if (what == 0) return;
        if (tag >= 0) _evNeeded[tag] = true;
        if (arrived) _evNeeded[arrival] = true;
        MarkPlayerEventsNeeded(player);
        // A touch made while a player of the defense held the ball: their tag may still come up to
        // the display delay later and be judged before the touch.
        float settle = decisionDelaySeconds;
        if (what == 3 && HeldByPlayerAt(arrivalTime)) settle += maxTagCorrectionSeconds;
        if (ServerTimeRules.Delta(next, _now) < settle)
        {
            _open = true;
            return;
        }
        _candTime = next;
        if (what == 1) { DecideTag(slot, player, tag, tagTime, forceable); return; }
        if (what == 2) { DecideForceOut(slot, player, target, forceLo, forceHi, forceHiKnown, arrived, arrivalTime, reach == target ? arrival : -1); return; }
        // Arrival at the target base.
        if (forceable && ForcedAt(slot, arrivalTime))
        {
            // The runner first, however close: safe (logged when within contestedMarginSeconds).
            double margin = force ? ServerTimeRules.Delta(arrivalTime, forceLo) : 1e9;
            if (margin > 0.0 && margin < contestedMarginSeconds) Note(NoteForceContested, player, target, arrivalTime);
            // Safe is called when the play at the base comes (the hold on it after the runner's
            // touch), or forceSafeWaitSeconds after the touch without one while a fielder of the
            // defense has the ball; with nobody holding it no play is coming: at once.
            double call = force ? forceLo : DefenseHoldsBall() ? ServerTimeRules.Add(arrivalTime, forceSafeWaitSeconds) : arrivalTime;
            if (ServerTimeRules.Delta(call, _now) < decisionDelaySeconds)
            {
                _open = true;
                _candKind = CandNone;
                return;
            }
            // Only a play is called: the hold on the base after the touch (SAFE); the runner
            // nobody played on is awarded the base without a call (JudgeForceAdvance). A touch
            // beyond the force base reaches it in passing and stays open for the rest of the way.
            SetRuling(force ? PlayRules.JudgeForceSafe : PlayRules.JudgeForceAdvance, target, reach == target ? arrival : -1);
            return;
        }
        int check = RunnerRules.CanAdvance(_p, slot, reach);
        if (check == RunnerRules.AdvancePassing)
        {
            // It would pass the runner ahead: the touch is ignored (no advance, never an
            // automatic out; the umpire can rule one by hand from the log).
            LogPassing(slot, player, reach, arrivalTime);
            SetNoRuling(arrival);
            return;
        }
        if (check == RunnerRules.AdvanceInvalid) { SetNoRuling(arrival); return; }
        SetRuling(reach == RunnerRules.Scored ? PlayRules.JudgeRunScored : PlayRules.JudgeRunnerAdvance, reach, arrival);
    }

    // The earliest open touch of target or a base beyond it (up to home) at or after since: the
    // base in _skipBase. Home is a base ahead only from second or third: the batter-runner has
    // not left the plate (stepping on it before first means nothing), a batter walked to first
    // still stands at it, and from first a run that missed both second and third is no run
    // around the bases. A touch at since itself counts: a runner awarded the force base in
    // passing goes on from the same touch.
    private int _skipBase;

    private int FirstSkippedEnter(int player, int baseIndex, int target, double since)
    {
        int best = -1;
        double bestD = 0.0;
        _skipBase = 0;
        int last = baseIndex <= 1 ? 3 : RunnerRules.Scored;
        for (int b = target; b <= last; b++)
        {
            int touched = TouchBase(b);
            for (int i = 0; i < _evCount; i++)
            {
                if (_evDecided[i] || _evSource[i] != player || _evType[i] != ContactRules.TypeBaseTouchEnter || _evBase[i] != touched) continue;
                double d = _evTime[i] - since;
                if (d >= ServerTimeRules.HalfPeriod) d -= ServerTimeRules.Period; else if (d < -ServerTimeRules.HalfPeriod) d += ServerTimeRules.Period;
                if (d < 0.0 || (best >= 0 && d >= bestD)) continue;
                best = i;
                bestD = d;
                _skipBase = b;
            }
        }
        return best;
    }

    // The touch of base `reach` by the runner in slot would pass a runner ahead: one log line with
    // the runner, the base, the runner ahead and where they are, and the time (once per play
    // for the same runner and base).
    private void LogPassing(int slot, int player, int reach, double time)
    {
        bool fresh = !HasNote(NotePassing, player, reach);
        Note(NotePassing, player, reach, time);
        if (!fresh || !_evtOn) return;
        int current = _p[RunnerRules.At(slot, RunnerRules.Base)];
        int ahead = 0, aheadBase = 0;
        for (int s = 0; s < RunnerRules.SlotCount; s++)
        {
            if (s == slot || !RunnerRules.IsActive(_p, s)) continue;
            int other = _p[RunnerRules.At(s, RunnerRules.Base)];
            if (other <= current || other >= reach || (ahead != 0 && other >= aheadBase)) continue;
            ahead = _p[RunnerRules.At(s, RunnerRules.Player)];
            aheadBase = other;
        }
        Evt("umpire", "passing", "\"runner\":" + player + ",\"from\":\"" + BaseName(current) + "\",\"touched\":\"" + BaseName(reach)
            + "\",\"ahead\":" + ahead + ",\"aheadBase\":\"" + BaseName(aheadBase) + "\",\"play\":" + _playId + ",\"t\":" + EvtFixed(time));
    }

    // The force made (by a hold on the base) before the runner reached it: out at the time the
    // force is certainly made. Everything else is the runner's: with the fielder's contact time
    // not known, or the runner's arrival within contestedMarginSeconds of it, a runner whose
    // arrival is recorded is safe (without one: out); a runner whose own contact with the base
    // at the force is not known, or who was already touching it, is safe.
    private void DecideForceOut(int slot, int player, int target, double lo, double hi, bool hiKnown, bool arrived, double arrivalTime, int arrival)
    {
        if (!hiKnown || (arrived && ServerTimeRules.Delta(hi, arrivalTime) < contestedMarginSeconds))
        {
            int note = !hiKnown || ServerTimeRules.Before(lo, hi) ? NoteTouchUnknown : NoteForceContested;
            if (arrived)
            {
                if (ServerTimeRules.Delta(arrivalTime, _now) < decisionDelaySeconds) { _open = true; return; }
                Note(note, player, target, arrivalTime);
                _candTime = arrivalTime;
                SetRuling(PlayRules.JudgeForceSafe, target, arrival);
                return;
            }
            // No arrival recorded: the force stands at the earliest it can have been made.
            Note(note, player, target, lo);
            _candTime = lo;
            SetRuling(PlayRules.JudgeForceOut, target, -1);
            return;
        }
        int runner = TouchAt(player, TouchBase(target), hi);
        if (runner != TouchNo)
        {
            Note(runner == TouchUnknown ? NoteTouchUnknown : NoteForceContested, player, target, hi);
            _candTime = hi;
            SetRuling(PlayRules.JudgeForceSafe, target, -1);
            return;
        }
        if (ServerTimeRules.Before(lo, hi) && ServerTimeRules.Delta(hi, _now) < decisionDelaySeconds) { _open = true; return; }
        _candTime = hi;
        SetRuling(PlayRules.JudgeForceOut, target, -1);
    }

    // A runner who left the base before the catch (liable, until the retouch if retouched) is out on
    // appeal: tagged anywhere, or a fielder of the defense holding the ball touches the base
    // (as a force is made, ForceHoldTime), before the retouch. Too close to the retouch, or a
    // contact not known, is the runner's: no out (a tag is decided without a ruling, a hold on
    // the base is passed over). True when it filled the candidate or waits for it.
    private bool DecideAppeal(int player, int baseIndex, double fly, bool retouched, double retouch)
    {
        double until = retouched ? ServerTimeRules.Add(retouch, contestedMarginSeconds) : 0.0;
        double tagUntil = retouched ? ServerTimeRules.Add(retouch, tagContestedMarginSeconds) : 0.0;
        int tag = -1;
        double tagTime = 0.0;
        for (int i = 0; i < _evCount; i++)
        {
            if (_evType[i] != ContactRules.TypeTagContactEnter || _evTarget[i] != player || _evDecided[i]) continue;
            double judged = _evJudged[i];
            if (ServerTimeRules.Before(judged, fly) || (retouched && !ServerTimeRules.Before(judged, tagUntil))) continue;
            if (tag < 0 || ServerTimeRules.Before(judged, tagTime)) { tag = i; tagTime = judged; }
        }
        bool force = false, hiKnown = false;
        double lo = 0.0, hi = 0.0;
        if (ForceHoldTime(baseIndex, fly) && (!retouched || ServerTimeRules.Before(_forceLo, until)))
        {
            force = true;
            lo = _forceLo;
            hi = _forceHi;
            hiKnown = _forceHiKnown;
        }
        if (tag < 0 && !force) return false;
        bool byTag = tag >= 0 && (!force || ServerTimeRules.AtOrBefore(tagTime, lo));
        double time = byTag ? tagTime : lo;
        if (tag >= 0) _evNeeded[tag] = true;
        if (ServerTimeRules.Delta(time, _now) < decisionDelaySeconds) { _open = true; return true; }
        _candTime = time;
        if (byTag)
        {
            if (retouched && ServerTimeRules.Delta(tagTime, retouch) < tagContestedMarginSeconds)
            {
                Note(NoteTagContested, player, baseIndex, tagTime);
                SetNoRuling(tag);
                return true;
            }
            if (TouchAt(player, baseIndex, tagTime) != TouchNo)
            {
                Note(NoteTouchUnknown, player, baseIndex, tagTime);
                SetNoRuling(tag);
                return true;
            }
            SetRuling(PlayRules.JudgeAppealOut, baseIndex, tag);
            return true;
        }
        if (!hiKnown) { Note(NoteTouchUnknown, player, baseIndex, lo); return false; }
        if (retouched && ServerTimeRules.Delta(hi, retouch) < contestedMarginSeconds)
        {
            Note(ServerTimeRules.Before(lo, hi) ? NoteTouchUnknown : NoteRetouchContested, player, baseIndex, hi);
            return false;
        }
        if (TouchAt(player, baseIndex, hi) != TouchNo) { Note(NoteTouchUnknown, player, baseIndex, hi); return false; }
        if (ServerTimeRules.Before(lo, hi) && ServerTimeRules.Delta(hi, _now) < decisionDelaySeconds) { _open = true; return true; }
        _candTime = hi;
        SetRuling(PlayRules.JudgeAppealOut, baseIndex, -1);
        return true;
    }

    // The newest accepted state is a possession of a fielder of the defense.
    // The defense has the ball: a defensive fielder holds it, or it is in flight from one's throw
    // (a play at a base may still come: a throw is no loose ball).
    private bool DefenseHoldsBall()
    {
        if (_histCount == 0) return false;
        if (HistField(0, MatchBallQueryBehaviour.HistoryIsPossession) == 1)
            return PlayRules.IsDefensiveFielder(_p, _m, HistField(0, MatchBallQueryBehaviour.HistoryHolder));
        return HistField(0, MatchBallQueryBehaviour.HistoryKind) == MatchBallQueryBehaviour.KindThrow && _histCount > 1
            && HistField(1, MatchBallQueryBehaviour.HistoryIsPossession) == 1
            && PlayRules.IsDefensiveFielder(_p, _m, HistField(1, MatchBallQueryBehaviour.HistoryHolder));
    }

    private void SetRuling(int code, int arg, int eventIndex) { _candKind = CandRuling; _candCode = code; _candArg = arg; _candEvent = eventIndex; }
    private void SetNoRuling(int eventIndex) { _candKind = CandNoRuling; _candEvent = eventIndex; }

    private void MarkPlayerEventsNeeded(int player)
    {
        for (int i = 0; i < _evCount; i++) if (_evSource[i] == player || _evTarget[i] == player) _evNeeded[i] = true;
    }

    // One line per decided tag (docs/development/automatic-umpire.md#tag-time): the time it was
    // judged at, the raw time, the display delay the fielder's client measured, the runner's
    // nearest base contact change (which, where, how long before (-) or after (+) the tag) and
    // the ruling (0 = none: safe). The device log shows how large the delay really is.
    private void LogTag(int tag, int player, int ruling)
    {
        double time = _evJudged[tag];
        int near = -1;
        double gap = 1e9, nearest = 1e9;
        for (int i = 0; i < _evCount; i++)
        {
            if (_evSource[i] != player || !ContactRules.IsBaseType(_evType[i])) continue;
            double d = _evTime[i] - time;
            if (d >= ServerTimeRules.HalfPeriod) d -= ServerTimeRules.Period; else if (d < -ServerTimeRules.HalfPeriod) d += ServerTimeRules.Period;
            double a = d < 0.0 ? -d : d;
            if (a < nearest) { nearest = a; gap = d; near = i; }
        }
        _lastTagDelayMs = _evArg[tag];
        _lastTagGap = gap;
        _lastTagRuling = ruling;
        _tagDecisions++;
        if (!_evtOn) return;
        // A safe tag: it came after the runner's ruling (late), and the bases whose contact was
        // not known then, each with its reason (Why*).
        string extra = "";
        if (ruling == 0)
        {
            int slot = RunnerRules.FindActiveByPlayer(_p, player);
            if (slot >= 0 && ServerTimeRules.Before(time, _t[PlayRules.TimeRunner + slot])) extra = ",\"late\":true";
            if (PlayRules.AfterThirdOut(_p, _t, PlayRules.JudgeTagOut, time)) extra += ",\"afterThirdOut\":true";
            string unknown = "";
            for (int b = 0; b < ContactRules.BaseCount; b++)
                if (TouchAt(player, b, time) == TouchUnknown) unknown += (unknown.Length > 0 ? " " : "") + BaseName(b) + ":" + _touchWhy;
            if (unknown.Length > 0) extra += ",\"unknown\":\"" + unknown + "\",\"log\":" + _evCount;
        }
        Evt("umpire", "tag", "\"play\":" + _playId + ",\"fielder\":" + _evSource[tag] + ",\"runner\":" + player
            + ",\"t\":" + EvtFixed(time) + ",\"raw\":" + EvtFixed(_evTime[tag]) + ",\"delay_ms\":" + _evArg[tag]
            + (near >= 0 ? ",\"near\":\"" + (_evType[near] == ContactRules.TypeBaseTouchEnter ? "touch" : "leave") + "\",\"base\":\"" + BaseName(_evBase[near])
                + "\",\"gap\":" + EvtFixed(gap) : "")
            + extra + ",\"ruling\":" + ruling + ",\"result\":\"" + (ruling != 0 ? "out" : "safe") + "\"");
    }

    // The time a tag is judged at (docs/development/automatic-umpire.md#tag-time): as the fielder
    // saw it, the tag's own time less how late the fielder's client showed the runner, but never
    // before the fielder had the ball (a runner who touched the base before the catch is safe). An
    // AI fielder's tag already reads the runner ahead by that delay; it, a tag without a
    // measured delay and one whose hold is not in the history keep their own time.
    private double JudgedTagTime(int source, int delayMs, double time)
    {
        if (delayMs <= 0 || AiActorRules.IsAiActor(source)) return time;
        int held = StateAt(time);
        if (held < 0 || !HeldBy(held, source)) return time;
        // A change of hand or a republish by the same player continues the hold.
        while (held + 1 < _histCount && HeldBy(held + 1, source)) held++;
        float delay = Mathf.Min(delayMs / 1000f, Mathf.Max(0f, maxTagCorrectionSeconds));
        return ServerTimeRules.Later(ServerTimeRules.Add(time, -delay), _histTimes[held]);
    }

    // The ball's accepted state at time (index in the history), -1 when not known.
    private int StateAt(double time)
    {
        for (int i = 0; i < _histCount; i++) if (!ServerTimeRules.Before(time, _histTimes[i])) return i;
        return -1;
    }

    private bool HeldBy(int entry, int player)
    {
        return HistField(entry, MatchBallQueryBehaviour.HistoryIsPossession) == 1 && HistField(entry, MatchBallQueryBehaviour.HistoryHolder) == player;
    }

    // A player (no AI) of the defense held the ball at time.
    private bool HeldByPlayerAt(double time)
    {
        int at = StateAt(time);
        if (at < 0 || HistField(at, MatchBallQueryBehaviour.HistoryIsPossession) != 1) return false;
        int holder = HistField(at, MatchBallQueryBehaviour.HistoryHolder);
        return !AiActorRules.IsAiActor(holder) && PlayRules.IsDefensiveFielder(_p, _m, holder);
    }

    // A tag at time: out when the runner touched no base they are entitled to (OBR 5.09(b)(4)),
    // nothing when they were on their base or had reached the next one, or when a batter-runner was
    // returning from an overrun of first base (5.09(b)(4) exception); safe (nothing, logged) when
    // a contact is not known, when the touch and the tag are too close to order, or when the
    // runner stood on a base they do not hold. A
    // batter-runner's own plate protects nothing: their contact with it is not read.
    private void DecideTag(int slot, int player, int tag, double time, bool forced)
    {
        _lastTagRawTime = _evTime[tag];
        _lastTagCorrectedTime = time;
        _lastTagCorrection = (float)ServerTimeRules.Delta(time, _evTime[tag]);
        _candEvent = tag;
        int baseIndex = _p[RunnerRules.At(slot, RunnerRules.Base)];
        int start = _p[RunnerRules.At(slot, RunnerRules.StartBase)];
        // The runner's contacts at the (corrected) tag time, from the timeline only.
        int mask = 0, unknown = 0;
        for (int b = 0; b < ContactRules.BaseCount; b++)
        {
            int state = TouchAt(player, b, time);
            if (state == TouchYes) mask |= 1 << b;
            else if (state == TouchUnknown) unknown |= 1 << b;
        }
        int ignored = baseIndex == RunnerRules.HomePlate ? 1 << RunnerRules.HomePlate : 0;
        mask &= ~ignored;
        unknown &= ~ignored;
        bool forcedThen = forced && ForcedAt(slot, time);
        int own = baseIndex == RunnerRules.Scored ? 0 : (1 << baseIndex);
        // A batter-runner at home has no base yet; a forced runner has lost the start base.
        if (baseIndex == RunnerRules.HomePlate || (forcedThen && baseIndex == start)) own = 0;
        int next = baseIndex < 3 ? 1 << (baseIndex + 1) : 1;
        if ((mask & (own | next)) != 0)
        {
            SetNoRuling(tag);
            return;
        }
        // On or off a base not known (never read as off), a contact changing too close to the
        // tag to order, or standing on a base they do not hold: safe.
        int safe = 0;
        if (unknown != 0) safe = NoteTouchUnknown;
        else if (NearestContactChange(player, time, ignored) < tagContestedMarginSeconds) safe = NoteTagContested;
        else if (mask != 0 && !(forcedThen && (mask & (1 << start)) != 0)) safe = NoteRunnerConflict;
        if (safe != 0)
        {
            Note(safe, player, 0, time);
            SetNoRuling(tag);
            return;
        }
        if (start == RunnerRules.HomePlate && baseIndex == 1)
        {
            // Overrunning: off first within overrunWindowSeconds of reaching it, tagged within that
            // of leaving it, not toward second: safe (no ruling; a doubtful one is corrected by hand
            // from the event log). A runner who stood on first and then led off is not.
            int exit = LastExit(player, 1, time);
            int reached = FirstEnter(player, 1, _t[PlayRules.TimeLastPitch]);
            bool overran = reached < 0 || (exit >= 0 && ServerTimeRules.Delta(_evTime[reached], _evTime[exit]) <= overrunWindowSeconds);
            if (exit >= 0 && overran && ServerTimeRules.Delta(_evTime[exit], time) <= overrunWindowSeconds && FirstEnter(player, 2, _evTime[exit]) < 0)
            {
                SetNoRuling(tag);
                return;
            }
        }
        SetRuling(PlayRules.JudgeTagOut, 0, tag);
    }

    // ---- Third out ----

    // After the third out the half-inning waits for a dead ball; once nothing is open for a while
    // the engine reports it, so the commit and the change of sides need no Time.
    private void DecideThirdOut()
    {
        if (_endsLive || _p[PlayRules.DHalfEnd] != 1 || thirdOutDeadBallSeconds <= 0f) return;
        if (_open) return;
        if (ServerTimeRules.Delta(_t[PlayRules.TimeThirdOut], _now) < thirdOutDeadBallSeconds)
        {
            _wantPass = true;
            return;
        }
        // Runners held after a caught fly are ruled before the dead ball (their runs may count).
        if (_liableRunners && !_settleHeld)
        {
            _settleHeld = true;
            _wantPass = true;
            return;
        }
        DeadBall(PlayRules.DeadThreeOuts, _now);
    }

    // ---- Handing events back to the receiver ----

    // An event leaves the inbox once nothing open needs it: decided pitch results and tags at
    // once, events of players who are neither runners nor fielders at once, base contacts after
    // eventRetentionSeconds. When the inbox nears its capacity the oldest events nothing open
    // needs go first (counted), so the senders are never blocked by the engine.
    private void DecideAcks()
    {
        int inbox = receiver != null ? receiver.GetInboxCount() : 0;
        int capacity = receiver != null ? receiver.GetInboxCapacity() : MatchEventReceiverBehaviour.MaxInbox;
        bool pressure = inbox >= capacity - 4;
        for (int i = 0; i < _evCount; i++)
        {
            if (_evAcked[i]) continue;
            if (!_evInInbox[i]) { _evAcked[i] = true; continue; }
            if (_evDecided[i] && !_evNeeded[i]) { Ack(i); continue; }
            if (_evNeeded[i]) continue;
            if (!Relevant(i)) { Ack(i); continue; }
            if (ServerTimeRules.Delta(_evTime[i], _now) > eventRetentionSeconds) { Ack(i); continue; }
            if (pressure) { _ackEarly++; Ack(i); pressure = false; }
        }
    }

    private bool Relevant(int index)
    {
        int source = _evSource[index];
        if (_evType[index] == ContactRules.TypePitchResult) return !_evDecided[index];
        if (RunnerRules.FindActiveByPlayer(_p, source) >= 0) return true;
        if (_evType[index] == ContactRules.TypeTagContactEnter) return RunnerRules.FindActiveByPlayer(_p, _evTarget[index]) >= 0;
        return PlayRules.IsDefensiveFielder(_p, _m, source) && _p[PlayRules.BattedBall] == 1;
    }
}
