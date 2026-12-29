using UnityEngine;
using VRC.SDKBase;

// Pitch and batted-ball adjudication of the umpire engine (docs/development/automatic-umpire.md):
// the manual pitch (the ball's HandPitch with its PitchLineage, thrown by the defense's P of the
// play snapshot), the batter's pitch result, the ball's accepted hit and catches, and this
// client's simulation of the batted ball (ground contacts, positions) for fair / foul.
public partial class UmpireEngineBehaviour
{
    // ---- The pitch being adjudicated (local; the handled stages are in the PlayState) ----
    private int _pcPitcher;
    private int _pcNumber;
    private double _pcRelease;

    // ---- What this client saw of the flights (every client, kept across an Owner change) ----
    // Per flight kind (the pitch, its batted ball), keyed by the PitchLineage: when this client
    // started flying it (server time) and its first ground contact here. Not having seen a
    // ground contact is evidence of no contact only when this client flew that flight from its
    // start: the ball's network catch-up stops at the first ground contact, so a flight received
    // late either is in step with the real one or shows its contact right after it started.
    public const int ObsPitch = 0;
    public const int ObsBatted = 1;
    private readonly int[] _obsPitcher = new int[2];
    private readonly int[] _obsNumber = new int[2];
    private readonly double[] _obsStart = new double[2];
    // The flight was seen starting here (_obsStart holds its time).
    private readonly bool[] _obsStartKnown = new bool[2];
    private readonly bool[] _obsGround = new bool[2];
    private readonly double[] _obsGroundTime = new double[2];
    // The ball centre's height at that first contact (NaN when not known).
    private readonly float[] _obsGroundY = new float[2];
    // A ground contact this soon after the flight started here may be where a late flight's
    // catch-up stopped: the real contact can then be anywhere since the release or the hit.
    private const double CatchUpGroundSeconds = 0.1;

    // ---- What this client's own PitchCrossing saw of the newest pitches (every client) ----
    // The pitch's flight is replayed from the same pitch data on every client, so this client's
    // crossing (zone, bounce, no crossing) stands in when the batter's pitch result never arrives
    // (UmpirePitchReporterBehaviour, through the controller). The swing is the batter's alone.
    private const int MaxOwnPitches = 4;
    private readonly int[] _ownPitcher = new int[MaxOwnPitches];
    private readonly int[] _ownNumber = new int[MaxOwnPitches];
    private readonly int[] _ownFlags = new int[MaxOwnPitches];
    private int _ownNext;

    public void ObservePitchOutcome(int pitcher, int number, int flags)
    {
        if (pitcher <= 0 || number <= 0) return;
        int at = -1;
        for (int i = 0; i < MaxOwnPitches; i++) if (_ownPitcher[i] == pitcher) at = i;
        if (at < 0)
        {
            at = _ownNext;
            _ownNext = (_ownNext + 1) % MaxOwnPitches;
        }
        _ownPitcher[at] = pitcher;
        _ownNumber[at] = number;
        _ownFlags[at] = flags & (ContactRules.PitchFlagZoneStrike | ContactRules.PitchFlagBounced | ContactRules.PitchFlagNoCrossing);
    }

    // The flags this client saw for the pitch, -1 when it saw nothing of it.
    private int OwnPitchFlags(int pitcher, int number)
    {
        for (int i = 0; i < MaxOwnPitches; i++)
            if (_ownPitcher[i] == pitcher && _ownNumber[i] == number) return _ownFlags[i];
        return -1;
    }

    // GroundRelation answers.
    public const int GroundNotBefore = 1;   // confirmed: no ground contact before that time
    public const int GroundBefore = 2;      // confirmed: the first ground contact was before it
    public const int GroundTooClose = 3;    // both known, closer than the tolerance
    public const int GroundUnknown = 4;     // this client did not see enough of the flight

    // The batted ball of the pitch, as this client simulates it.
    private int _bbPitcher;
    private int _bbNumber;
    private int _bbDecision;
    private double _bbDecisionTime;
    // The batted ball is a bunt (its foul with two strikes is strike three).
    private bool _bbBunt;
    private bool _bbGrounded;
    private double _bbGroundTime;
    private Vector3 _bbGroundPosition;
    private Vector3 _bbPrevious;
    private bool _bbHasPrevious;
    private double _bbSettleStart;
    // The ball has been slower than settleSpeed since _bbSettleStart.
    private bool _bbSettleActive;
    // The decision came from this client's copy passing a base: a fielder's touch before the
    // bases, still on its way, may yet decide instead (decisionDelaySeconds).
    private bool _bbByPass;
    // The decision came from the ball touching a fence, wall or net at _bbDecisionTime: the flight
    // ended there (a later catch is no fly caught); a fielder's touch before it still decides.
    private bool _bbByObstacle;
    // Early foul: the ball has been rolling foul with no way back to the line since _bbEarlyFoulStart.
    private double _bbEarlyFoulStart;
    private bool _bbEarlyFoulActive;
    // The play's last batted ball caught on the fly, and the catch's time: runners must retouch
    // (UmpireEngineBehaviour.Runners). _settleHeld: the touches held for runners who left early
    // are ruled now (the controller ends the live period, or the third out's dead ball is due).
    private int _flyPitcher;
    private int _flyNumber;
    private double _flyTime;
    private bool _settleHeld;
    // The last pass held a runner who left early after a caught fly.
    private bool _liableRunners;
    // Something waits for a timer (a default's deadline, the third-out dead ball), apart from _open.
    private bool _wantPass;

    private void ResetLocal()
    {
        _evCount = 0;
        _evPlayId = 0;
        _seq = 0;
        _seqPlayId = 0;
        ResetPitchTracking();
    }

    private void ResetPitchTracking()
    {
        _pcPitcher = 0; _pcNumber = 0; _pcRelease = 0.0;
        ResetBatted(0, 0);
        _flyPitcher = 0; _flyNumber = 0; _flyTime = 0.0;
        _settleHeld = false;
        _lateCatchPitcher = 0; _lateCatchNumber = 0;
    }

    private void ResetBatted(int pitcher, int number)
    {
        _bbPitcher = pitcher;
        _bbNumber = number;
        _bbDecision = FairFoulRules.Undecided;
        _bbDecisionTime = 0.0;
        _bbBunt = false;
        _bbGrounded = false;
        _bbGroundTime = 0.0;
        _bbGroundPosition = Vector3.zero;
        _bbHasPrevious = false;
        _bbSettleActive = false;
        _bbByPass = false;
        _bbByObstacle = false;
        _bbEarlyFoulActive = false;
        _bbBasis = 0;
        _factContact = false;
        _factExit = false;
        _exitTold = false;
        ResetExit();
    }

    private void BeginPlay(int playId)
    {
        if (_evPlayId == playId) return;
        _evPlayId = playId;
        _evCount = 0;
        _baseCount = 0;
        _snapCount = 0;
        _snapWanted = true;
        // A new Owner's engine that starts in the middle of this play missed what was handed back.
        _logIncomplete = playId == _logResetPlayId;
        // The field's zones, poles and frame and the roster snapshot are read again for every play.
        _zonesLoaded = false;
        _frameLoaded = false;
        _rosterLoaded = false;
        ResetPitchTracking();
    }

    // ---- The whole decision of one pass ----

    private void Decide()
    {
        _outCount = 0;
        _endsLive = false;
        _open = false;
        _wantPass = false;
        _liableRunners = false;
        if (_seqPlayId != _playId)
        {
            _seqPlayId = _playId;
            _seq = 0;
        }
        _seqNext = _seq + 1;
        int settled = PlayEvents.Watermark(_p, _source);
        if (_seqNext <= settled) _seqNext = settled + 1;
        System.Array.Clear(_evNeeded, 0, _evCount);
        System.Array.Copy(_evDecided, _evDecidedBefore, _evCount);
        DecidePitch();
        DecideRunners();
        DecideThirdOut();
        DecideAcks();
    }

    // ---- Ball history (newest first) ----

    private int HistField(int entry, int field) { return _hist[entry * MatchBallQueryBehaviour.HistoryFields + field]; }

    private bool SameLineage(int entry, int pitcher, int number)
    {
        // A knock shot and what follows it carry no lineage (a later pitch's states carry their own).
        if (pitcher == PlayRules.KnockPitcher) return HistField(entry, MatchBallQueryBehaviour.HistoryPitcher) <= 0;
        return pitcher > 0 && HistField(entry, MatchBallQueryBehaviour.HistoryPitcher) == pitcher && HistField(entry, MatchBallQueryBehaviour.HistoryPitchNumber) == number;
    }

    // The newest manual pitch of pitcher in this play, -1 when none.
    private int LatestHandPitch(int pitcher)
    {
        if (pitcher <= 0) return -1;
        double earliest = _t[PlayRules.TimeStart];
        for (int i = 0; i < _histCount; i++)
        {
            if (HistField(i, MatchBallQueryBehaviour.HistoryKind) != MatchBallQueryBehaviour.KindHandPitch) continue;
            if (HistField(i, MatchBallQueryBehaviour.HistoryPitcher) != pitcher || HistField(i, MatchBallQueryBehaviour.HistoryPitchNumber) <= 0) continue;
            if (ServerTimeRules.Before(_histTimes[i], earliest)) return -1;
            return i;
        }
        return -1;
    }

    // Official: the newest pitch of this play by the defense's P (manual) or by a batting
    // pitcher (machine lineage, the main field's machine standing in for the pitcher).
    private int LatestOfficialPitch(int pitcherP)
    {
        double earliest = _t[PlayRules.TimeStart];
        bool skipSaid = false;
        for (int i = 0; i < _histCount; i++)
        {
            int kind = HistField(i, MatchBallQueryBehaviour.HistoryKind);
            int pitcher = HistField(i, MatchBallQueryBehaviour.HistoryPitcher);
            bool hand = kind == MatchBallQueryBehaviour.KindHandPitch && pitcherP > 0 && pitcher == pitcherP;
            bool machine = kind == MatchBallQueryBehaviour.KindPitch && ContactRules.IsMachinePitcher(pitcher);
            if (!hand && !machine)
            {
                // Someone else's hand pitch in the play: never ruled here. Only the newest one is
                // said, once (the pass runs again on every change).
                if (!skipSaid && kind == MatchBallQueryBehaviour.KindHandPitch && !ServerTimeRules.Before(_histTimes[i], earliest))
                {
                    skipSaid = true;
                    LogPitchSkipped("NotDefenseP", pitcher, HistField(i, MatchBallQueryBehaviour.HistoryPitchNumber), pitcherP);
                }
                continue;
            }
            if (HistField(i, MatchBallQueryBehaviour.HistoryPitchNumber) <= 0) continue;
            if (ServerTimeRules.Before(_histTimes[i], earliest))
            {
                LogPitchSkipped("BeforePlay", pitcher, HistField(i, MatchBallQueryBehaviour.HistoryPitchNumber), pitcherP);
                return -1;
            }
            return i;
        }
        return -1;
    }

    // Practice: the play's own pitch — the first pitch with a lineage (manual or batting pitcher)
    // released at or after the play's start. A later pitch begins the next practice play and is
    // never ruled in this one, whichever of the two notices this pass sees first.
    private int LatestPracticePitch()
    {
        double earliest = _t[PlayRules.TimeStart];
        int own = -1;
        for (int i = 0; i < _histCount; i++)
        {
            int kind = HistField(i, MatchBallQueryBehaviour.HistoryKind);
            if (kind != MatchBallQueryBehaviour.KindHandPitch && kind != MatchBallQueryBehaviour.KindPitch) continue;
            if (HistField(i, MatchBallQueryBehaviour.HistoryPitcher) <= 0 || HistField(i, MatchBallQueryBehaviour.HistoryPitchNumber) <= 0) continue;
            if (ServerTimeRules.Before(_histTimes[i], earliest)) break;
            own = i;
        }
        return own;
    }

    // The accepted hit of the pitch (kind Hit with its lineage), -1 when none.
    private int FindHit(int pitcher, int number, double release)
    {
        for (int i = _histCount - 1; i >= 0; i--)
            if (HistField(i, MatchBallQueryBehaviour.HistoryKind) == MatchBallQueryBehaviour.KindHit && SameLineage(i, pitcher, number) && !ServerTimeRules.Before(_histTimes[i], release)) return i;
        return -1;
    }

    // The earliest possession of the lineage after 'after' by a fielder of the defense (holder
    // = 0: any fielder; else only that player), -1 when none.
    private int FindCatch(int pitcher, int number, double after, int holder)
    {
        for (int i = _histCount - 1; i >= 0; i--)
        {
            if (HistField(i, MatchBallQueryBehaviour.HistoryIsPossession) != 1 || !SameLineage(i, pitcher, number) || ServerTimeRules.Before(_histTimes[i], after)) continue;
            int who = HistField(i, MatchBallQueryBehaviour.HistoryHolder);
            if (holder > 0 ? who == holder : PlayRules.IsDefensiveFielder(_p, _m, who)) return i;
        }
        return -1;
    }

    // The catcher's first hold of the pitch after 'after', -1 when none. When that Possession never
    // reached this client (overwritten by the next state), the catcher's throw of the ball caught
    // from the pitch stands for it. An AI catcher's throw is published by its host: not matched.
    private int FindCatcherTake(int pitcher, int number, double after, int catcher)
    {
        for (int i = _histCount - 1; i >= 0; i--)
        {
            if (!SameLineage(i, pitcher, number) || ServerTimeRules.Before(_histTimes[i], after)) continue;
            if (HistField(i, MatchBallQueryBehaviour.HistoryIsPossession) == 1)
            {
                if (HistField(i, MatchBallQueryBehaviour.HistoryHolder) == catcher) return i;
                continue;
            }
            if (HistField(i, MatchBallQueryBehaviour.HistoryKind) != MatchBallQueryBehaviour.KindThrow || HistField(i, MatchBallQueryBehaviour.HistoryPublisher) != catcher) continue;
            int how = HistField(i, MatchBallQueryBehaviour.HistoryCatch);
            if (how == MatchBallQueryBehaviour.CatchFromPitch || how == MatchBallQueryBehaviour.CatchFromPitchGrounded) return i;
        }
        return -1;
    }

    // The ball had touched the ground before this holder took it, on that player's own client.
    private bool TakenAfterGround(int entry)
    {
        int how = HistField(entry, MatchBallQueryBehaviour.HistoryCatch);
        return how == MatchBallQueryBehaviour.CatchFromPitchGrounded || how == MatchBallQueryBehaviour.CatchGrounded;
    }

    private int DefenseRole(int role) { return _p[PlayRules.SnapRoles + MatchRules.DefenseTeam(_m) * RosterRules.RoleCount + role]; }

    private int FindPitchResult(int pitcher, int number)
    {
        for (int i = 0; i < _evCount; i++)
            if (_evType[i] == ContactRules.TypePitchResult && _evTarget[i] == pitcher && _evArg[i] == number) return i;
        return -1;
    }

    private static bool PitchStageDone(int stage, bool strikeoutOpen)
    {
        if ((stage & PlayRules.PhysStageDropped) != 0) return true;
        if ((stage & PlayRules.PhysStageCall) == 0) return false;
        return !strikeoutOpen || (stage & PlayRules.PhysStageStrikeout) != 0;
    }

    // The pitch (or its batted ball) is dropped: nothing more is ruled for it, and the drop is
    // logged. A knock shot is dropped silently.
    private void DropPitch(int note, int pitcher, int number, double time)
    {
        if (pitcher != PlayRules.KnockPitcher) Note(note, pitcher, number, time);
        Mark(pitcher, number, PlayRules.PhysStageAll);
    }


    // A new knock shot: the previous shot's flight (same key) is forgotten on this client.
    private void ForgetKnockFlight()
    {
        if (_obsPitcher[ObsBatted] == PlayRules.KnockPitcher)
        {
            _obsPitcher[ObsBatted] = 0;
            _obsNumber[ObsBatted] = 0;
        }
        if (_bbPitcher == PlayRules.KnockPitcher) ResetBatted(0, 0);
    }

    // A knock play (docs/development/practice-umpire.md#knock-shots): its knock shot's batted ball
    // only, through the batted-ball rules; only a fly caught, a foul and a home run are ruled.
    private void DecideKnock()
    {
        int pitcher = PlayRules.KnockPitcher;
        int number = PlayRules.KnockNumber;
        int stage = PlayRules.PhysicalStage(_p, pitcher, number);
        if (PitchStageDone(stage, false)) return;
        int hit = FindHit(pitcher, number, _t[PlayRules.TimeStart]);
        if (hit < 0)
        {
            if (ServerTimeRules.Delta(_t[PlayRules.TimeStart], _now) > battedBallTimeoutSeconds) Mark(pitcher, number, PlayRules.PhysStageAll);
            else _open = true;
            return;
        }
        DecideBattedBall(hit, pitcher, number);
    }

    // ---- Pitch ----

    private void DecidePitch()
    {
        // Official: the defense's P's manual pitch. Practice: the play's own pitch, whoever or
        // whatever (a batting pitcher's lineage) threw it.
        if (_p[PlayRules.Knock] == 1)
        {
            DecideKnock();
            return;
        }
        bool practice = _p[PlayRules.Practice] == 1;
        int at = practice ? LatestPracticePitch() : LatestOfficialPitch(DefenseRole(RosterRules.RoleP));
        int pitcher = at >= 0 ? HistField(at, MatchBallQueryBehaviour.HistoryPitcher) : 0;
        if (at < 0) return;
        int number = HistField(at, MatchBallQueryBehaviour.HistoryPitchNumber);
        double release = _histTimes[at];
        // An older pitch than the one last handled is history.
        if (_p[PlayRules.PhysPitcher] == pitcher && number < _p[PlayRules.PhysPitchNumber]) return;
        if (_pcNumber > 0 && (_pcPitcher != pitcher || _pcNumber != number))
        {
            // A new pitch while the previous one is still open: a third strike still waiting for
            // its catch is settled now from what is known (it never blocks the pitches after it);
            // a pitch without its call is dropped, never called late.
            int previous = PlayRules.PhysicalStage(_p, _pcPitcher, _pcNumber);
            bool unmarked = _p[PlayRules.PhysPitcher] != pitcher || _p[PlayRules.PhysPitchNumber] != number;
            if (unmarked && !ServerTimeRules.Before(_pcRelease, _t[PlayRules.TimeStart]))
            {
                if ((previous & PlayRules.PhysStageCall) != 0 && (previous & (PlayRules.PhysStageStrikeout | PlayRules.PhysStageDropped)) == 0 && _p[PlayRules.PendingStrikeout] == 1)
                    DecideStrikeout(FindPitchResult(_pcPitcher, _pcNumber), _pcPitcher, _pcNumber, _pcRelease, true);
                else if (!PitchStageDone(previous, false)) Note(NotePitchOverlap, _pcPitcher, _pcNumber, release);
            }
            // The previous pitch's batted ball only: the new one's may already be tracked.
            if (_bbPitcher == _pcPitcher && _bbNumber == _pcNumber) ResetBatted(0, 0);
        }
        if (_evtOn && (_pcPitcher != pitcher || _pcNumber != number))
            Evt("umpire", "pitch", "\"action\":\"handle\",\"pitcher\":" + pitcher + ",\"pitch\":" + number + ",\"play\":" + _playId
                + ",\"practice\":" + (practice ? "true" : "false"));
        _pcPitcher = pitcher;
        _pcNumber = number;
        _pcRelease = release;
        int stage = PlayRules.PhysicalStage(_p, pitcher, number);
        int result = FindPitchResult(pitcher, number);
        if (result >= 0) _evNeeded[result] = true;
        if (PitchStageDone(stage, _p[PlayRules.PendingStrikeout] == 1))
        {
            if (result >= 0) _evDecided[result] = true;
            if (_lateCatchNumber == number && _lateCatchPitcher == pitcher) LogLateCatch(pitcher, number, release);
            // A fair ball already ruled may still leave the field (two bases, a home run).
            if (FairRuledFor(pitcher, number, stage)) DecideExitAfterFair(pitcher, number, release);
            return;
        }
        int hit = FindHit(pitcher, number, release);
        if ((stage & PlayRules.PhysStageCall) == 0)
        {
            // A pitch ruling at or after the release that the engine did not make: the umpire
            // ruled this pitch by hand, and the engine stands aside for all of it.
            if (_p[PlayRules.PitchSeq] > 0 && !ServerTimeRules.Before(_t[PlayRules.TimeLastPitch], release))
            {
                Mark(pitcher, number, PlayRules.PhysStageAll);
                Evt("umpire", "pitch", "\"action\":\"byHand\",\"pitcher\":" + pitcher + ",\"pitch\":" + number + ",\"play\":" + _playId);
                return;
            }
            if (hit >= 0)
            {
                DecideBattedBall(hit, pitcher, number);
                return;
            }
            if (result >= 0)
            {
                CallPitch(result, pitcher, number, _evParts[result], _evTime[result]);
                return;
            }
            if (ServerTimeRules.Delta(release, _now) > pitchResultTimeoutSeconds)
            {
                // The batter's result never arrived: what this client's own crossing saw of the
                // pitch decides (no swing: nobody measured one); nothing seen is no crossing.
                int own = OwnPitchFlags(pitcher, number);
                Note(NoteNoPitchResult, pitcher, number, _now);
                CallPitch(-1, pitcher, number, own >= 0 ? own : ContactRules.PitchFlagNoCrossing, _now);
                return;
            }
            _open = true;
            return;
        }
        if (_p[PlayRules.PendingStrikeout] == 1) DecideStrikeout(result, pitcher, number, release, false);
    }

    // Ball, called strike or swinging strike from the pitch's flags (the batter's pitch result
    // at index result, or this client's own crossing with result -1). Every pitch is called: what
    // was not observed did not happen (docs/development/automatic-umpire.md#default-rulings).
    private void CallPitch(int result, int pitcher, int number, int flags, double time)
    {
        if ((flags & ContactRules.PitchFlagContact) != 0)
        {
            // The batter's client took a contact, but the ball has no accepted hit (yet): it waits
            // for the hit, then the pitch is a swing without a batted ball.
            if (ServerTimeRules.Delta(time, _now) < hitConfirmSeconds) { _open = true; return; }
            Note(NoteContactUnconfirmed, pitcher, number, time);
        }
        else if ((flags & ContactRules.PitchFlagSwingUnknown) != 0) Note(NoteSwingUnknown, pitcher, number, time);
        else if ((flags & ContactRules.PitchFlagNoCrossing) != 0 && (flags & ContactRules.PitchFlagSwing) == 0) Note(NoteNoCrossing, pitcher, number, time);
        if (result >= 0) _evDecided[result] = true;
        if (!PlayRules.AcceptingPitch(_p, _m))
        {
            // No pitch can be taken (not live, a batter-runner on the way, the half over): ignored.
            Note(NotePitchNotAccepted, pitcher, number, time);
            Mark(pitcher, number, PlayRules.PhysStageAll);
            return;
        }
        int applied = Rule(CallCode(flags), 0, 0, time);
        if (applied == PlayRules.ResultApplied) Mark(pitcher, number, PlayRules.PhysStageCall);
        else
        {
            Note(NoteRulingRefused, pitcher, number, time);
            Mark(pitcher, number, PlayRules.PhysStageAll);
        }
    }

    // The call of a pitch without a batted ball (OBR 5.04 / Definitions): a swing is a strike,
    // and a pitch reported with bat contact is always a swing; without one (a swing that could
    // not be measured is none), a ball the zone snapshot of the pitch contained is a called
    // strike, unless it touched the ground before the plate; everything else (no crossing
    // found included) is a ball.
    public static int CallCode(int flags)
    {
        if ((flags & (ContactRules.PitchFlagSwing | ContactRules.PitchFlagContact)) != 0) return PlayRules.JudgeSwingingStrike;
        if ((flags & ContactRules.PitchFlagZoneStrike) != 0 && (flags & ContactRules.PitchFlagBounced) == 0) return PlayRules.JudgeCalledStrike;
        return PlayRules.JudgeBall;
    }

    // Third strike: legally caught by the catcher (before the ball touched the ground) is a
    // strikeout; otherwise PlayRules decides (out with 1B occupied and fewer than two out, else the
    // batter runs). The catcher's own client says whether its flight had touched the ground
    // (HistoryCatch); this client's ground contact is never ordered against that catch, because
    // each client shows a hand pitch at another time (issue #68). It only decides when no catch
    // arrived within thirdStrikeWaitSeconds of the strike; with neither it is not caught. A foul tip
    // is a catch already ruled. force: settle now from what is known (the next pitch was released).
    private void DecideStrikeout(int result, int pitcher, int number, double release, bool force)
    {
        double strike = _t[PlayRules.TimeLastPitch];
        int catcher = DefenseRole(RosterRules.RoleC);
        int c = catcher > 0 ? FindCatcherTake(pitcher, number, release, catcher) : -1;
        // A throw says that its catch was made, not when.
        double caught = c >= 0 && HistField(c, MatchBallQueryBehaviour.HistoryIsPossession) == 1 ? _histTimes[c] : strike;
        bool grounded = ObservedGround(ObsPitch, pitcher, number);
        bool settle = force || ServerTimeRules.Delta(strike, _now) > thirdStrikeWaitSeconds;
        int code = PlayRules.JudgeThirdStrikeUncaught;
        int basis;
        double time = grounded ? ServerTimeRules.Later(strike, _obsGroundTime[ObsPitch]) : strike;
        if ((PlayRules.PhysicalStage(_p, pitcher, number) & PlayRules.PhysStageBattedBall) != 0) basis = StrikeFoulTip;
        else if (result >= 0 && (_evParts[result] & ContactRules.PitchFlagBounced) != 0) basis = StrikeBounced;
        else if (c >= 0) basis = TakenAfterGround(c) ? StrikeCatcherBounce : StrikeCatcherCatch;
        else if (grounded && (settle || catcher <= 0)) basis = StrikeOwnerGround;
        else if (settle) basis = StrikeTimeout;
        else { _open = true; return; }
        if (basis == StrikeFoulTip || basis == StrikeCatcherCatch)
        {
            code = PlayRules.JudgeStrikeoutCaught;
            time = ServerTimeRules.Later(strike, caught);
        }
        if (!force && ServerTimeRules.Delta(time, _now) < decisionDelaySeconds) { _open = true; return; }
        if (basis == StrikeTimeout) Note(NoteThirdStrikeUnknown, pitcher, number, time);
        int applied = Rule(code, 0, 0, time);
        if (applied == PlayRules.ResultApplied)
        {
            Mark(pitcher, number, PlayRules.PhysStageStrikeout);
            _lateCatchPitcher = pitcher;
            _lateCatchNumber = basis == StrikeOwnerGround || basis == StrikeTimeout ? number : 0;
            if (_evtOn) LogThirdStrike(StrikeBasisName(basis), pitcher, number, strike, c, grounded);
        }
        else
        {
            Note(NoteRulingRefused, pitcher, number, time);
            Mark(pitcher, number, PlayRules.PhysStageStrikeout | PlayRules.PhysStageDropped);
        }
    }

    // What decided a third strike (the umpire.thirdStrike log).
    private const int StrikeCatcherCatch = 1;
    private const int StrikeCatcherBounce = 2;
    private const int StrikeOwnerGround = 3;
    private const int StrikeTimeout = 4;
    private const int StrikeBounced = 5;
    private const int StrikeFoulTip = 6;

    private static string StrikeBasisName(int basis)
    {
        if (basis == StrikeCatcherCatch) return "catcherCatch";
        if (basis == StrikeCatcherBounce) return "catcherBounce";
        if (basis == StrikeOwnerGround) return "ownerGround";
        if (basis == StrikeTimeout) return "timeout";
        if (basis == StrikeBounced) return "bouncedBeforePlate";
        return "foulTip";
    }

    // The third strike ruled uncaught without the catcher's catch: one that arrives later changes
    // nothing (the umpire corrects by hand), it is only logged. 0 when there is none.
    private int _lateCatchPitcher;
    private int _lateCatchNumber;

    private void LogLateCatch(int pitcher, int number, double release)
    {
        int catcher = DefenseRole(RosterRules.RoleC);
        int c = catcher > 0 ? FindCatcherTake(pitcher, number, release, catcher) : -1;
        if (c < 0) return;
        _lateCatchNumber = 0;
        if (_evtOn) LogThirdStrike(TakenAfterGround(c) ? "lateBounce" : "lateCatch", pitcher, number, _t[PlayRules.TimeLastPitch], c,
            ObservedGround(ObsPitch, pitcher, number));
    }

    private void LogThirdStrike(string basis, int pitcher, int number, double strike, int c, bool grounded)
    {
        Evt("umpire", "thirdStrike", "\"basis\":\"" + basis + "\",\"pitcher\":" + pitcher + ",\"pitch\":" + number + ",\"play\":" + _playId
            + ",\"strike\":" + EvtFixed(strike)
            + (c >= 0 ? ",\"" + (HistField(c, MatchBallQueryBehaviour.HistoryIsPossession) == 1 ? "catch" : "throw") + "\":" + EvtFixed(_histTimes[c]) : "")
            + (grounded ? ",\"ownerGround\":" + EvtFixed(_obsGroundTime[ObsPitch]) : ""));
    }

    // ---- Batted ball ----

    private void DecideBattedBall(int hit, int pitcher, int number)
    {
        double hitTime = _histTimes[hit];
        int batter = HistField(hit, MatchBallQueryBehaviour.HistoryBatter);
        // The ball names another batter than the one at the plate: the engine assumes a regular
        // play (a batting-order mistake is an appeal, ruled by hand) and goes on with the batted
        // ball as the plate appearance's.
        if (batter != PlayRules.PaBatter(_p, _m))
        {
            if (pitcher == PlayRules.KnockPitcher) { Mark(pitcher, number, PlayRules.PhysStageAll); return; }
            Note(NoteHitMismatch, batter, number, hitTime);
        }
        if (_bbPitcher != pitcher || _bbNumber != number) ResetBatted(pitcher, number);
        _bbBunt = HistField(hit, MatchBallQueryBehaviour.HistoryBunt) == 1;
        int c = FindCatch(pitcher, number, hitTime, 0);
        // A possession and an exit of the field: the first decides; too close to order (a catch
        // reaching over the fence), the catch stands.
        if (c >= 0 && CatchExitOrder(c, pitcher, number) == ExitFirst) c = -1;
        if (c >= 0)
        {
            double caught = _histTimes[c];
            // A catch is a fly caught unless this client saw the batted ball touch the ground
            // before it (GroundRelation). What was not observed did not happen, and an order
            // that cannot be told is the catch's: a contact too close to the catch, or a flight
            // not seen from the hit, leaves the catch standing (logged).
            int relation = GroundRelation(ObsBatted, pitcher, number, hitTime, caught, _histPositions[c].y);
            // A fence, wall or net the ball touched before the catch (by more than the tolerance)
            // ended its flight as the ground does: no fly caught, the contact's decision stands.
            if (relation != GroundBefore && _bbByObstacle && ServerTimeRules.Delta(_bbDecisionTime, caught) > catchGroundToleranceSeconds)
                relation = GroundBefore;
            // A ball the catcher picked up right after the contact is no foul tip: it was fielded.
            bool tip = IsFoulTip(c, hitTime);
            if (tip && TakenAfterGround(c)) relation = GroundBefore;
            if (relation != GroundBefore)
            {
                // Caught before it touched the ground: a fly (fair or foul) caught, or a foul tip.
                if (relation != GroundNotBefore && pitcher != PlayRules.KnockPitcher)
                    Note(relation == GroundTooClose ? NoteCatchGroundOrder : NoteGroundUnknown, pitcher, number, caught);
                int code = tip ? PlayRules.JudgeFoulTip : PlayRules.JudgeCatch;
                int applied = Rule(code, 0, 0, caught);
                if (applied == PlayRules.ResultApplied)
                {
                    Mark(pitcher, number, PlayRules.PhysStageCall | PlayRules.PhysStageBattedBall);
                    if (code == PlayRules.JudgeCatch)
                    {
                        _flyPitcher = pitcher; _flyNumber = number; _flyTime = caught;
                        _settleHeld = false;
                    }
                }
                else DropPitch(NoteRulingRefused, pitcher, number, caught);
                return;
            }
            // Fielded after the ground: where the fielder first touched it decides, if nothing has,
            // or if only this client's copy passing a base has and the touch was before the bases
            // (the fielder's copy runs behind this one: its touch arrives after the pass), or if only
            // a fence this client's copy reached after that touch has.
            if (_frameValid && (_bbDecision == FairFoulRules.Undecided || (_bbByPass && !FairFoulRules.PastBase(_frame, _histPositions[c]))
                || (_bbByObstacle && ServerTimeRules.Before(caught, _bbDecisionTime))))
            {
                _bbDecision = FairFoulRules.Undecided;
                _bbByPass = false;
                _bbByObstacle = false;
                SetBattedDecision(FairFoulRules.Territory(_frame, _histPositions[c], field != null ? field.ballRadius : 0.037f), caught, BasisTouch, _histPositions[c]);
            }
        }
        if (!_frameValid)
        {
            // No field geometry (home and the bases could not be read): a set-up fault, logged
            // once; an uncaught batted ball is then a foul.
            if (pitcher == PlayRules.KnockPitcher) { Mark(pitcher, number, PlayRules.PhysStageAll); return; }
            if (!_frameFaultLogged)
            {
                _frameFaultLogged = true;
                if (_evtOn) Evt("umpire", "config", "\"fault\":\"NoFieldGeometry\",\"field\":" + (field != null ? "true" : "false"));
            }
            Note(NoteFairFoulUnknown, pitcher, number, hitTime);
            RuleFoul(pitcher, number, hitTime, hitTime);
            return;
        }
        if (_exitKind != OutOfPlayRules.ExitNone)
        {
            DecideExit(pitcher, number, hitTime, false);
            return;
        }
        // This client's own copy decided (a landing, a bag, passing a base, settling): a fielder's
        // touch on its way may still decide instead, so it waits decisionDelaySeconds. The
        // fielder's copy runs behind this one: a grounder fielded before the bases there has
        // passed them here, and a fly caught there can still land here.
        if (c < 0 && _bbDecision != FairFoulRules.Undecided && ServerTimeRules.Delta(_bbDecisionTime, _now) < decisionDelaySeconds)
        {
            _open = true;
            return;
        }
        if (_bbDecision == FairFoulRules.Fair)
        {
            // A knock calls no FAIR; a fair ball on the ground can no longer be caught or leave in flight.
            if (pitcher == PlayRules.KnockPitcher)
            {
                Mark(pitcher, number, PlayRules.PhysStageAll);
                return;
            }
            int applied = Rule(PlayRules.JudgeFairBall, 0, 0, hitTime);
            if (applied == PlayRules.ResultApplied) Mark(pitcher, number, PlayRules.PhysStageCall | PlayRules.PhysStageBattedBall);
            else DropPitch(NoteRulingRefused, pitcher, number, hitTime);
            return;
        }
        if (_bbDecision == FairFoulRules.Foul)
        {
            RuleFoul(pitcher, number, hitTime, ServerTimeRules.Later(_bbDecisionTime, hitTime));
            return;
        }
        if (ServerTimeRules.Delta(hitTime, _now) > battedBallTimeoutSeconds)
        {
            // Nothing decided in time (no landing past a base, bag, pass, rest or touch seen):
            // where this client last saw the ball decides (its last sample, else its landing);
            // never seen at all, it is a foul. The next pass rules it.
            if (pitcher == PlayRules.KnockPitcher) { Mark(pitcher, number, PlayRules.PhysStageAll); return; }
            Note(NoteFairFoulUnknown, pitcher, number, _now);
            float radius = field != null ? field.ballRadius : 0.037f;
            int territory = FairFoulRules.Foul;
            Vector3 seen = Vector3.zero;
            if (_bbHasPrevious) { territory = FairFoulRules.Territory(_frame, _bbPrevious, radius); seen = _bbPrevious; }
            else if (_bbGrounded) { territory = FairFoulRules.Territory(_frame, _bbGroundPosition, radius); seen = _bbGroundPosition; }
            SetBattedDecision(territory, _now, BasisTimeout, seen);
            RuleTimedOut(pitcher, number, hitTime);
            return;
        }
        _open = true;
    }

    // The batted ball whose fair / foul was decided by the timeout default.
    private void RuleTimedOut(int pitcher, int number, double hitTime)
    {
        if (_bbDecision == FairFoulRules.Foul)
        {
            RuleFoul(pitcher, number, hitTime, _now);
            return;
        }
        int applied = Rule(PlayRules.JudgeFairBall, 0, 0, hitTime);
        if (applied == PlayRules.ResultApplied) Mark(pitcher, number, PlayRules.PhysStageCall | PlayRules.PhysStageBattedBall);
        else DropPitch(NoteRulingRefused, pitcher, number, hitTime);
    }
    private bool _frameFaultLogged;

    // An uncaught foul (a bunt's with two strikes is strike three), then its dead ball at deadTime.
    private void RuleFoul(int pitcher, int number, double hitTime, double deadTime)
    {
        int applied = Rule(PlayRules.JudgeFoul, 0, _bbBunt ? PlayRules.FoulArgBunt : 0, hitTime);
        if (applied != PlayRules.ResultApplied && applied != PlayRules.ResultEndsLive)
        {
            DropPitch(NoteRulingRefused, pitcher, number, hitTime);
            return;
        }
        Mark(pitcher, number, PlayRules.PhysStageCall | PlayRules.PhysStageBattedBall);
        if (applied == PlayRules.ResultApplied) DeadBall(PlayRules.DeadFoul, deadTime);
    }

    // Sharp and direct from the bat to the catcher's hands (OBR Definitions: foul tip).
    private bool IsFoulTip(int c, double hitTime)
    {
        int catcher = DefenseRole(RosterRules.RoleC);
        if (catcher <= 0 || HistField(c, MatchBallQueryBehaviour.HistoryHolder) != catcher) return false;
        if (ServerTimeRules.Delta(hitTime, _histTimes[c]) > foulTipMaxSeconds) return false;
        return !_frameValid || FairFoulRules.DistanceFromHome(_frame, _histPositions[c]) <= foulTipMaxDistance;
    }

    // What decided fair / foul (the umpire.fairFoul log, docs/development/fair-foul-markers.md#logs-always-vvbc-evt-comp-marker).
    private const int BasisLanding = 1;
    private const int BasisBag = 2;
    private const int BasisPass = 3;
    private const int BasisSettle = 4;
    private const int BasisEarlyFoul = 5;
    private const int BasisFence = 6;
    private const int BasisTouch = 7;
    private const int BasisTimeout = 8;

    // position: the point that decided (a landing, a bag, the pass, the rest, the fence, the touch).
    private void SetBattedDecision(int decision, double time, int basis, Vector3 position)
    {
        if (_bbDecision != FairFoulRules.Undecided) return;
        _bbDecision = decision;
        _bbDecisionTime = time;
        _bbBasis = basis;
        if (_evtOn && Networking.IsOwner(gameObject))
            Evt("umpire", "fairFoul", "\"decision\":\"" + (decision == FairFoulRules.Fair ? "fair" : "foul") + "\",\"basis\":\"" + BasisName(basis) +
                "\",\"x\":" + EvtFixed(position.x) + ",\"y\":" + EvtFixed(position.y) + ",\"z\":" + EvtFixed(position.z) +
                ",\"t\":" + EvtFixed(time) + ",\"pitcher\":" + _bbPitcher + ",\"pitch\":" + _bbNumber);
    }

    private static string BasisName(int basis)
    {
        if (basis == BasisLanding) return "landing";
        if (basis == BasisBag) return "bag";
        if (basis == BasisPass) return "pass";
        if (basis == BasisSettle) return "settle";
        if (basis == BasisEarlyFoul) return "earlyFoul";
        if (basis == BasisFence) return "fence";
        if (basis == BasisTouch) return "touch";
        if (basis == BasisTimeout) return "timeout";
        return "unknown";
    }

    // ---- Flight observation (every client) ----

    // This client started flying the pitch or the batted ball of a lineage at time (the ball's
    // release / batted-flight event). A repeat for the same lineage (a resent hit) keeps the first.
    public void ObserveStart(int kind, int pitcher, int number, double time)
    {
        if (pitcher <= 0 || number <= 0) return;
        // Already seen (started, or a contact seen without its start: that stays unknown).
        if (_obsPitcher[kind] == pitcher && _obsNumber[kind] == number) return;
        _obsPitcher[kind] = pitcher;
        _obsNumber[kind] = number;
        _obsStart[kind] = time;
        _obsStartKnown[kind] = true;
        _obsGround[kind] = false;
    }

    // The first ground contact of that flight here (later ones are ignored). A contact of a
    // lineage this client did not see starting is kept with an unknown start.
    public void ObserveGround(int kind, int pitcher, int number, double time)
    {
        ObserveGround(kind, pitcher, number, time, float.NaN);
    }

    public void ObserveGround(int kind, int pitcher, int number, double time, float groundY)
    {
        if (pitcher <= 0 || number <= 0) return;
        if (_obsPitcher[kind] != pitcher || _obsNumber[kind] != number)
        {
            _obsPitcher[kind] = pitcher;
            _obsNumber[kind] = number;
            _obsStartKnown[kind] = false;
            _obsGround[kind] = false;
        }
        if (_obsGround[kind]) return;
        _obsGround[kind] = true;
        _obsGroundTime[kind] = time;
        _obsGroundY[kind] = groundY;
    }

    private bool ObservedGround(int kind, int pitcher, int number)
    {
        return pitcher > 0 && _obsPitcher[kind] == pitcher && _obsNumber[kind] == number && _obsGround[kind];
    }

    // The first ground contact of the flight (from = its release or hit time) relative to time
    // (a catch), with catchGroundToleranceSeconds. Confirmed answers need this client to have
    // flown the flight from its start, within the ball's catch-up window; a contact seen right
    // after a late start may have been anywhere since `from`.
    public int GroundRelation(int kind, int pitcher, int number, double from, double time)
    {
        return GroundRelation(kind, pitcher, number, from, time, float.NaN);
    }

    // catchY: the ball centre's height at the catch (NaN for no catch). Within the tolerance, a
    // catch held higher above the contact's height than a rebound could have climbed since the
    // earliest the contact can have been (reboundSpeedLimit) was made before the ground.
    public int GroundRelation(int kind, int pitcher, int number, double from, double time, float catchY)
    {
        if (pitcher <= 0 || _obsPitcher[kind] != pitcher || _obsNumber[kind] != number) return GroundUnknown;
        double start = _obsStart[kind];
        bool startKnown = _obsStartKnown[kind];
        double lag = startKnown ? ServerTimeRules.Delta(from, start) : 1e9;
        double tol = catchGroundToleranceSeconds;
        if (!_obsGround[kind])
        {
            if (!startKnown || lag > flightCatchUpSeconds) return GroundUnknown;
            return GroundNotBefore;
        }
        double latest = _obsGroundTime[kind];
        double earliest = latest;
        if (!startKnown || lag > flightCatchUpSeconds || (lag > CatchUpGroundSeconds && ServerTimeRules.Delta(start, latest) <= CatchUpGroundSeconds))
            earliest = from;
        if (ServerTimeRules.Delta(earliest, time) < -tol) return GroundNotBefore;
        double afterGround = ServerTimeRules.Delta(latest, time);
        if (afterGround > tol) return GroundBefore;
        if (ServerTimeRules.Before(earliest, latest)) return GroundUnknown;
        float rise = catchY - _obsGroundY[kind];
        double since = afterGround + tol;
        if (rise > 0f && rise > Mathf.Max(0f, reboundSpeedLimit) * since) return GroundNotBefore;
        return GroundTooClose;
    }

    // A ground contact of the flight this client simulates (the pitch, or its batted ball).
    public void GroundContact(bool batted, int pitcher, int number, Vector3 position, double time)
    {
        if (pitcher <= 0 || number <= 0) return;
        ObserveGround(batted ? ObsBatted : ObsPitch, pitcher, number, time, position.y);
        if (!batted) return;
        if (_bbPitcher != pitcher || _bbNumber != number) ResetBatted(pitcher, number);
        if (_bbGrounded) return;
        _bbGrounded = true;
        _bbGroundTime = time;
        _bbGroundPosition = position;
        ClassifyLanding(position, time);
    }

    // The batted ball this client simulates touched something that is not the ground (a fence, a
    // wall, a net) while fair / foul is open: the place decides (OBR: a batted ball touching an
    // object other than the ground over foul territory is foul). Over foul ground it is foul there;
    // over fair ground past first or third base (the outfield fence) it is fair; over fair ground
    // before the bases nothing stands to be touched, so that decides nothing.
    public void ObstacleContact(bool batted, int pitcher, int number, Vector3 position, double time)
    {
        if (!batted || pitcher <= 0 || number <= 0) return;
        if (_bbPitcher != pitcher || _bbNumber != number) ResetBatted(pitcher, number);
        if (_bbDecision != FairFoulRules.Undecided || _exitKind != OutOfPlayRules.ExitNone || !FrameReady()) return;
        float radius = field != null ? field.ballRadius : 0.037f;
        // The foul pole itself (OBR: a fair ball off the pole above the fence is a home run): the
        // swept samples miss a touch that turned the ball away between two of them.
        if (!_bbGrounded && PoleContact(position, radius, time)) return;
        if (!FairFoulRules.InFairTerritory(_frame, position, radius)) SetBattedDecision(FairFoulRules.Foul, time, BasisFence, position);
        else if (FairFoulRules.PastBase(_frame, position)) SetBattedDecision(FairFoulRules.Fair, time, BasisFence, position);
        _bbByObstacle = _bbDecision != FairFoulRules.Undecided;
    }

    // Early foul: before the bases, a ball rolling (on the ground, not bouncing) at least
    // earlyFoulLineDistance on the foul side of a line that cannot come back to it
    // (FairFoulRules.CannotReachFair) for earlyFoulSeconds is foul without waiting for it to stop.
    private void TrackEarlyFoul(Vector3 position, Vector3 velocity, double time, float radius)
    {
        bool hold = earlyFoulSeconds > 0f && position.y - _groundY <= radius + rollMaxHeight
            && velocity.y <= rollMaxVerticalSpeed && velocity.y >= -rollMaxVerticalSpeed
            && !FairFoulRules.PastBase(_frame, position)
            && FairFoulRules.CannotReachFair(_frame, position, velocity, radius, earlyFoulLineDistance, rollingDecayPerSecond);
        if (!hold)
        {
            _bbEarlyFoulActive = false;
            return;
        }
        if (!_bbEarlyFoulActive) { _bbEarlyFoulStart = time; _bbEarlyFoulActive = true; }
        else if (ServerTimeRules.Delta(_bbEarlyFoulStart, time) >= earlyFoulSeconds) SetBattedDecision(FairFoulRules.Foul, time, BasisEarlyFoul, position);
    }

    // The first landing: past first or third base it decides; the bags themselves are fair.
    private void ClassifyLanding(Vector3 position, double time)
    {
        if (!FrameReady()) return;
        float radius = field != null ? field.ballRadius : 0.037f;
        if (FairFoulRules.PastBase(_frame, position)) SetBattedDecision(FairFoulRules.Territory(_frame, position, radius), time, BasisLanding, position);
        else if (FairFoulRules.TouchesCornerBase(_frame, position, _groundY, field != null ? field.baseTouchReach : 0.3f)) SetBattedDecision(FairFoulRules.Fair, time, BasisBag, position);
    }

    // Tracking samples may run outside a pass: the frame is built on demand.
    private bool FrameReady()
    {
        if (!_frameValid && field != null)
        {
            _frameValid = field.BuildFrame(_frame);
            _groundY = field.GroundHeight();
        }
        return _frameValid;
    }

    // One sample of the batted ball (this client's simulation) while fair / foul is open or, after
    // a fair ball, while it may still leave the field: an exit of the field (swept from the previous
    // sample), a bag touched, passing a base (interpolated between samples) and settling decide.
    public void TrackSample(bool batted, bool grounded, int pitcher, int number, Vector3 position, Vector3 velocity, double time)
    {
        if (!batted || pitcher <= 0 || number <= 0) return;
        if (_bbPitcher != pitcher || _bbNumber != number) ResetBatted(pitcher, number);
        if (_exitKind != OutOfPlayRules.ExitNone || _bbDecision == FairFoulRules.Foul || !FrameReady()) return;
        ZonesReady();
        float radius = _zoneBallRadius;
        if (grounded && !_bbGrounded) GroundContact(true, pitcher, number, position, time);
        if (!_factContact && !_factExit && TrackExit(position, time))
        {
            RememberSample(position, time);
            return;
        }
        if (_bbDecision == FairFoulRules.Fair) TrackRest(velocity, time);
        else if (_bbGrounded)
        {
            if (FairFoulRules.TouchesCornerBase(_frame, position, _groundY, field != null ? field.baseTouchReach : 0.3f))
                SetBattedDecision(FairFoulRules.Fair, time, BasisBag, position);
            else if (_bbHasPrevious)
            {
                float fraction = FairFoulRules.PassFraction(_frame, _bbPrevious, position);
                if (fraction >= 0f)
                {
                    Vector3 passed = Vector3.Lerp(_bbPrevious, position, fraction);
                    SetBattedDecision(FairFoulRules.Territory(_frame, passed, radius), time, BasisPass, passed);
                    _bbByPass = true;
                }
            }
            if (_bbDecision == FairFoulRules.Undecided)
            {
                if (velocity.magnitude < settleSpeed)
                {
                    if (!_bbSettleActive) { _bbSettleStart = time; _bbSettleActive = true; }
                    else if (ServerTimeRules.Delta(_bbSettleStart, time) >= settleSeconds) SetBattedDecision(FairFoulRules.Territory(_frame, position, radius), time, BasisSettle, position);
                }
                else _bbSettleActive = false;
            }
            if (_bbDecision == FairFoulRules.Undecided) TrackEarlyFoul(position, velocity, time, radius);
        }
        RememberSample(position, time);
    }

    private void RememberSample(Vector3 position, double time)
    {
        _bbPrevious = position;
        _bbPreviousTime = time;
        _bbHasPrevious = true;
    }

    // Samples are wanted while fair / foul is open, and after a fair ball while it flies or rolls
    // and the field has somewhere to leave it (zones, poles, a distance): not after a foul, an
    // exit, a possession (no batted flight any more) or once the ball has come to rest.
    private bool TrackingWanted()
    {
        if (!engineEnabled || _bbPitcher <= 0 || ballQuery == null || !ballQuery.BallBattedFlight()) return false;
        if (_bbDecision == FairFoulRules.Undecided) return true;
        if (_bbPitcher == PlayRules.KnockPitcher) return false;
        return _bbDecision == FairFoulRules.Fair && _exitKind == OutOfPlayRules.ExitNone && !_bbAtRest && ExitWatched();
    }

    // The batted ball of the current pitch is still open: runner decisions wait for it (a foul
    // sends everyone back; a catch changes what runners must do).
    private bool BattedBallOpen()
    {
        if (_pcNumber <= 0) return false;
        int stage = PlayRules.PhysicalStage(_p, _pcPitcher, _pcNumber);
        if ((stage & PlayRules.PhysStageDropped) != 0) return false;
        // The ball left the field: nothing a runner does from here is ruled before the exit is.
        if (_exitKind != OutOfPlayRules.ExitNone && _bbPitcher == _pcPitcher && _bbNumber == _pcNumber) return true;
        if ((stage & PlayRules.PhysStageBattedBall) != 0) return false;
        return FindHit(_pcPitcher, _pcNumber, _pcRelease) >= 0;
    }

    // The time of the play's last catch of a fly (JudgeCatch by this engine, or, for a new Owner,
    // the PlayState's last plate appearance ended by a fly caught on the pitch handled: its last
    // pitch ruling) in _flyCatchTime; false when none.
    private double _flyCatchTime;

    private bool FlyCatchKnown()
    {
        if (_flyNumber > 0)
        {
            _flyCatchTime = _flyTime;
            return true;
        }
        if (_pcNumber > 0 && _p[PlayRules.PhysPitcher] == _pcPitcher && _p[PlayRules.PhysPitchNumber] == _pcNumber
            && (_p[PlayRules.PhysStage] & PlayRules.PhysStageBattedBall) != 0 && _p[PlayRules.DLastPaResult] == PlayRules.PaFlyOut
            && _p[PlayRules.BattedBall] == 0)
        {
            _flyCatchTime = _t[PlayRules.TimeLastPitch];
            return true;
        }
        return false;
    }

    // The touches held after the caught fly are ruled now: asked for (_settleHeld), or a later
    // pitch was released (no appeal before the next pitch).
    private bool FlySettled(double fly)
    {
        if (_settleHeld) return true;
        return _pcNumber > 0 && (_pcPitcher != _flyPitcher || _pcNumber != _flyNumber) && ServerTimeRules.Before(fly, _pcRelease);
    }

    // The controller is ending the live period: runners held after a caught fly are ruled first,
    // so the commit never sees one (their advances stand without an appeal).
    public void _SettleHeldRunners()
    {
        if (!_liableRunners || _processing) return;
        _settleHeld = true;
        Run();
    }

    // Each skipped pitch once per reason (the pass runs again on every change).
    private int _evtSkipPitcher;
    private int _evtSkipNumber;
    private int _evtBeforePitcher;
    private int _evtBeforeNumber;

    private void LogPitchSkipped(string reason, int pitcher, int number, int pitcherP)
    {
        if (!_evtOn) return;
        if (reason == "BeforePlay")
        {
            if (pitcher == _evtBeforePitcher && number == _evtBeforeNumber) return;
            _evtBeforePitcher = pitcher;
            _evtBeforeNumber = number;
        }
        else
        {
            if (pitcher == _evtSkipPitcher && number == _evtSkipNumber) return;
            _evtSkipPitcher = pitcher;
            _evtSkipNumber = number;
        }
        Evt("umpire", "pitch", "\"action\":\"skip\",\"reason\":\"" + reason + "\",\"pitcher\":" + pitcher + ",\"pitch\":" + number
            + ",\"defenseP\":" + pitcherP + ",\"play\":" + _playId);
    }
}
