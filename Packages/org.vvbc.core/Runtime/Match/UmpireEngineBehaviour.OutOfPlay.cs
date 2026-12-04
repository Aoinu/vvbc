using UnityEngine;
using VRC.SDKBase;

// Out of play of the batted ball (docs/development/automatic-umpire.md#out-of-play): the field's
// dead-ball zones and foul poles, the exit this client's tracker finds in its own samples of the
// batted ball, and the ruling it leads to (foul, home run, two bases, or the umpire).
//
// The exit is watched apart from fair / foul: a fair ball already ruled is still watched until it
// leaves the field, is fielded or comes to rest. Exactly one exit is kept per batted ball (the
// first point where its path entered a zone or touched a pole, whatever order the zones or their
// triggers come in); it is ruled once, after decisionDelaySeconds, and a ruling ends the live
// period, so the same ball is never ruled again. The ball itself is never stopped or moved: the
// dead ball is the game's, its flight goes on.
public partial class UmpireEngineBehaviour
{
    // ---- The field's zones and poles (FairFoulFieldGeometryBehaviour), read once per play ----
    private const int MaxZones = 48;
    private readonly int[] _zoneKind = new int[MaxZones];
    private readonly Vector3[] _zoneCenter = new Vector3[MaxZones];
    private readonly Vector3[] _zoneAxisX = new Vector3[MaxZones];
    private readonly Vector3[] _zoneAxisY = new Vector3[MaxZones];
    private readonly Vector3[] _zoneAxisZ = new Vector3[MaxZones];
    private readonly Vector3[] _zoneHalf = new Vector3[MaxZones];
    private int _zoneCount;
    private const int MaxPoles = 4;
    private readonly Vector3[] _polePosition = new Vector3[MaxPoles];
    private int _poleCount;
    private float _poleRadius;
    private float _poleBottom;   // above the pole base: the fence top
    private float _poleTop;
    private float _exitDistance; // fields without zones only
    private float _zoneBallRadius = 0.037f;
    private bool _zonesLoaded;

    // ---- The exit of the batted ball being tracked (_bbPitcher / _bbNumber) ----
    private int _exitKind;
    private double _exitTime;
    private Vector3 _exitPoint;
    private double _bbPreviousTime;
    private double _bbRestStart = -1.0;
    private bool _bbAtRest;

    // CatchExitOrder answers.
    private const int CatchFirst = 0;
    private const int ExitFirst = 1;
    private const int CatchExitClose = 2;

    public int GetExitKind() { return _exitKind; }
    public double GetExitTime() { return _exitTime; }
    public Vector3 GetExitPoint() { return _exitPoint; }

    private void ResetExit()
    {
        _exitKind = OutOfPlayRules.ExitNone;
        _exitTime = 0.0;
        _exitPoint = Vector3.zero;
        _bbPreviousTime = 0.0;
        _bbRestStart = -1.0;
        _bbAtRest = false;
    }

    // A zone's trigger saw the match ball enter (any client): the Owner samples the ball at once.
    // The sample sweeps from the previous one, so the exit point does not depend on this event.
#if VVBC_PROFILING
    public void _OnDeadBallZoneEntered()
    {
        double vvbcStart = VvbcBegin(14, false);
        VvbcBodyU_OnDeadBallZoneEntered();
        VvbcEnd(14, vvbcStart);
    }
    private void VvbcBodyU_OnDeadBallZoneEntered()
#else
    public void _OnDeadBallZoneEntered()
#endif
    {
        if (!Networking.IsOwner(gameObject) || !TrackingWanted()) return;
        TrackNow();
        Run();
    }

    private void AttachZones()
    {
        if (field == null) return;
        field.AttachZones((VRC.Udon.UdonBehaviour)(Component)this, ballQuery != null ? ballQuery.BallBody() : null);
    }

    // The zones and poles, read from the field once per play (tracking samples may come outside a pass).
    private void ZonesReady()
    {
        if (_zonesLoaded) return;
        _zonesLoaded = true;
        _zoneCount = 0;
        _poleCount = 0;
        _exitDistance = 0f;
        if (field != null) LoadZones();
    }

    private void LoadZones()
    {
        _zoneBallRadius = field.ballRadius;
        _zoneCount = field.DescribeZones(_zoneKind, _zoneCenter, _zoneAxisX, _zoneAxisY, _zoneAxisZ, _zoneHalf);
        _poleCount = field.DescribePoles(_polePosition);
        _poleRadius = field.foulPoleRadius;
        _poleBottom = field.foulPoleFenceHeight;
        _poleTop = field.foulPoleHeight;
        if (_zoneCount == 0) _exitDistance = field.outOfPlayDistance;
    }

    private bool ExitWatched()
    {
        ZonesReady();
        return _zoneCount > 0 || _poleCount > 0 || _exitDistance > 0f;
    }

    // ---- Tracking (Owner, every sample) ----

    // The first exit between the previous sample and this one: the earliest entry into any zone
    // (on a tie the general zone, never an automatic home run from an overlap), a pole touched
    // above the fence before the ground, or the legacy distance. A ball first seen inside a zone
    // left the field somewhere unknown. True when an exit was recorded.
#if VVBC_PROFILING
    private bool TrackExit(Vector3 position, double time)
    {
        double vvbcStart = VvbcBegin(15, false);
        bool vvbcResult = VvbcBody_TrackExit(position, time);
        VvbcEnd(15, vvbcStart);
        return vvbcResult;
    }
    private bool VvbcBody_TrackExit(Vector3 position, double time)
#else
    private bool TrackExit(Vector3 position, double time)
#endif
    {
        float radius = _zoneBallRadius;
        if (!_bbHasPrevious)
        {
            for (int i = 0; i < _zoneCount; i++)
            {
                if (!OutOfPlayRules.InsideBox(position, _zoneCenter[i], _zoneAxisX[i], _zoneAxisY[i], _zoneAxisZ[i], _zoneHalf[i], radius)) continue;
                RecordExit(OutOfPlayRules.ExitUnknownEntry, time, position);
                return true;
            }
            return false;
        }
        float best = 2f;
        int kind = OutOfPlayRules.ExitNone;
        for (int i = 0; i < _zoneCount; i++)
        {
            float f = OutOfPlayRules.BoxEntry(_bbPrevious, position, _zoneCenter[i], _zoneAxisX[i], _zoneAxisY[i], _zoneAxisZ[i], _zoneHalf[i], radius);
            int k = _zoneKind[i];
            if (f == OutOfPlayRules.AlreadyInside) { f = 0f; k = OutOfPlayRules.ExitUnknownEntry; }
            if (f < 0f) continue;
            // Entries within a millimetre of each other are the same point (rounding of boxes
            // that share a face).
            float tie = 0.001f / Mathf.Max(0.001f, Vector3.Distance(_bbPrevious, position));
            if (f < best - tie || (f <= best + tie && k != OutOfPlayRules.ExitHomeRunBoundary))
            {
                best = f;
                kind = k;
            }
        }
        if (!_bbGrounded)
        {
            for (int i = 0; i < _poleCount; i++)
            {
                float y = _polePosition[i].y;
                float f = OutOfPlayRules.PoleEntry(_bbPrevious, position, _polePosition[i], _poleRadius, y + _poleBottom, y + _poleTop, radius);
                if (f < 0f || f >= best) continue;
                best = f;
                kind = OutOfPlayRules.ExitFoulPole;
            }
        }
        if (kind == OutOfPlayRules.ExitNone && _exitDistance > 0f && FairFoulRules.DistanceFromHome(_frame, position) > _exitDistance)
        {
            best = 1f;
            kind = OutOfPlayRules.ExitDistance;
        }
        if (kind == OutOfPlayRules.ExitNone) return false;
        RecordExit(kind, _bbPreviousTime + (time - _bbPreviousTime) * best, Vector3.Lerp(_bbPrevious, position, best));
        return true;
    }

    private void RecordExit(int kind, double time, Vector3 point)
    {
        _exitKind = kind;
        _exitTime = time;
        _exitPoint = point;
    }

    // After a fair ball: at rest (slower than settleSpeed for settleSeconds) it cannot leave the
    // field any more by itself, so the samples stop.
    private void TrackRest(Vector3 velocity, double time)
    {
        if (velocity.magnitude >= settleSpeed)
        {
            _bbRestStart = -1.0;
            return;
        }
        if (_bbRestStart < 0.0) _bbRestStart = time;
        else if (time - _bbRestStart >= settleSeconds) _bbAtRest = true;
    }

    // ---- Decisions ----

    // A possession of the batted ball against its exit: well before it, the ball was fielded and
    // the exit is this client's flight going on until the possession arrived (dropped); after the
    // exit but within decisionDelaySeconds (a catch reaching over the fence, a catch in the
    // stands) the umpire decides; later, the ball was dead already and the possession changes
    // nothing.
#if VVBC_PROFILING
    private int CatchExitOrder(int c)
    {
        double vvbcStart = VvbcBegin(16, false);
        int vvbcResult = VvbcBody_CatchExitOrder(c);
        VvbcEnd(16, vvbcStart);
        return vvbcResult;
    }
    private int VvbcBody_CatchExitOrder(int c)
#else
    private int CatchExitOrder(int c)
#endif
    {
        if (_exitKind == OutOfPlayRules.ExitNone) return CatchFirst;
        double caught = _histTimes[c];
        if (caught < _exitTime - catchGroundToleranceSeconds)
        {
            ResetExit();
            return CatchFirst;
        }
        return caught - _exitTime <= decisionDelaySeconds ? CatchExitClose : ExitFirst;
    }

    // The fair ball of this pitch was ruled by the engine and it is the plate appearance the play
    // ended last (not caught, not a strikeout reached): its exit can still award bases.
    private bool FairRuledFor(int pitcher, int number, int stage)
    {
        if ((stage & PlayRules.PhysStageReview) != 0 || (stage & PlayRules.PhysStageBattedBall) == 0) return false;
        return _p[PlayRules.BattedBall] == 1 && _p[PlayRules.DLastPaResult] == PlayRules.PaInPlay && _bbPitcher == pitcher && _bbNumber == number;
    }

#if VVBC_PROFILING
    private void DecideExitAfterFair(int pitcher, int number, double release)
    {
        double vvbcStart = VvbcBegin(17, false);
        VvbcBody_DecideExitAfterFair(pitcher, number, release);
        VvbcEnd(17, vvbcStart);
    }
    private void VvbcBody_DecideExitAfterFair(int pitcher, int number, double release)
#else
    private void DecideExitAfterFair(int pitcher, int number, double release)
#endif
    {
        if (_exitKind == OutOfPlayRules.ExitNone) return;
        int hit = FindHit(pitcher, number, release);
        if (hit < 0) return;
        double hitTime = _histTimes[hit];
        int c = FindCatch(pitcher, number, hitTime, 0);
        int order = c >= 0 ? CatchExitOrder(c) : ExitFirst;
        if (order == CatchExitClose) { ExitToUmpire(ReviewOutOfPlay, pitcher, number); return; }
        if (_exitKind == OutOfPlayRules.ExitNone) return;
        DecideExit(pitcher, number, hitTime, true);
    }

    // The exit of the batted ball (fair already ruled, or fair / foul still open): once nothing
    // earlier can still arrive, the rules (OutOfPlayRules.Outcome) on what this client saw of the
    // flight. A home run or two bases is the fair ball first (unless ruled already) and then one
    // award that moves every runner, scores every run and ends the live period at once.
#if VVBC_PROFILING
    private void DecideExit(int pitcher, int number, double hitTime, bool fairRuled)
    {
        double vvbcStart = VvbcBegin(18, false);
        VvbcBody_DecideExit(pitcher, number, hitTime, fairRuled);
        VvbcEnd(18, vvbcStart);
    }
    private void VvbcBody_DecideExit(int pitcher, int number, double hitTime, bool fairRuled)
#else
    private void DecideExit(int pitcher, int number, double hitTime, bool fairRuled)
#endif
    {
        if (_now < _exitTime + decisionDelaySeconds) { _open = true; return; }
        if (_exitKind == OutOfPlayRules.ExitUnknownEntry || _exitKind == OutOfPlayRules.ExitDistance)
        {
            ExitToUmpire(ReviewOutOfPlay, pitcher, number);
            return;
        }
        int relation = GroundRelation(ObsBatted, pitcher, number, hitTime, _exitTime);
        if (relation == GroundUnknown) { ExitToUmpire(ReviewGroundUnknown, pitcher, number); return; }
        if (relation == GroundTooClose) { ExitToUmpire(ReviewOutOfPlay, pitcher, number); return; }
        bool grounded = relation == GroundBefore;
        // Fair / foul as known before the exit; a landing in the stands after it is not one.
        int prior = fairRuled ? FairFoulRules.Fair : (_bbDecisionTime <= _exitTime ? _bbDecision : FairFoulRules.Undecided);
        bool fairAt = FairFoulRules.InFairTerritory(_frame, _exitPoint, _zoneBallRadius);
        int outcome = OutOfPlayRules.Outcome(_exitKind, grounded, prior, fairAt, FairFoulRules.PastBase(_frame, _exitPoint));
        if (outcome == OutOfPlayRules.OutcomeFoul)
        {
            int applied = Rule(PlayRules.JudgeFoul, 0, 0, hitTime);
            if (applied == PlayRules.ResultApplied)
            {
                Mark(pitcher, number, PlayRules.PhysStageCall | PlayRules.PhysStageBattedBall);
                DeadBall(PlayRules.DeadFoul, Later(_exitTime, hitTime));
            }
            else HandToUmpire(ReviewRulingRefused, pitcher, number, hitTime);
            return;
        }
        if (outcome == OutOfPlayRules.OutcomeReview)
        {
            ExitToUmpire(ReviewOutOfPlay, pitcher, number);
            return;
        }
        int bases = outcome == OutOfPlayRules.OutcomeHomeRun ? RunnerRules.Scored : 2;
        if (pitcher == PlayRules.KnockPitcher)
        {
            // A knock shot: a home run only (no FAIR first, no runners); two bases is not ruled.
            if (bases != RunnerRules.Scored) { HandToUmpire(ReviewOutOfPlay, pitcher, number, _exitTime); return; }
            int homeRun = Rule(PlayRules.JudgeOutOfPlayAward, 0, bases, Later(_exitTime, hitTime));
            if (homeRun != PlayRules.ResultEndsLive) HandToUmpire(ReviewRulingRefused, pitcher, number, hitTime);
            return;
        }
        if (!fairRuled)
        {
            int fair = Rule(PlayRules.JudgeFairBall, 0, 0, hitTime);
            if (fair != PlayRules.ResultApplied)
            {
                HandToUmpire(ReviewRulingRefused, pitcher, number, hitTime);
                return;
            }
            Mark(pitcher, number, PlayRules.PhysStageCall | PlayRules.PhysStageBattedBall);
        }
        // A runner ruled after the ball left the field, or already past the award, cannot be
        // put right automatically.
        if (!AwardFits(bases))
        {
            ExitToUmpire(ReviewOutOfPlay, pitcher, number);
            return;
        }
        int award = Rule(PlayRules.JudgeOutOfPlayAward, 0, bases, Later(_exitTime, hitTime));
        if (award != PlayRules.ResultEndsLive) ExitToUmpire(ReviewRulingRefused, pitcher, number);
    }

#if VVBC_PROFILING
    private bool AwardFits(int bases)
    {
        double vvbcStart = VvbcBegin(19, false);
        bool vvbcResult = VvbcBody_AwardFits(bases);
        VvbcEnd(19, vvbcStart);
        return vvbcResult;
    }
    private bool VvbcBody_AwardFits(int bases)
#else
    private bool AwardFits(int bases)
#endif
    {
        for (int s = 0; s < RunnerRules.SlotCount; s++)
        {
            int status = _p[RunnerRules.At(s, RunnerRules.Status)];
            if (status == RunnerRules.StatusEmpty) continue;
            if (_t[PlayRules.TimeRunner + s] > _exitTime) return false;
            if (status != RunnerRules.StatusActive) continue;
            int target = _p[RunnerRules.At(s, RunnerRules.StartBase)] + bases;
            if (_p[RunnerRules.At(s, RunnerRules.Base)] > (target > RunnerRules.Scored ? RunnerRules.Scored : target)) return false;
        }
        return true;
    }

    // The exit goes to the umpire, with the pitch and every runner: the ball is dead, so nothing
    // a runner does from here is ruled automatically.
    private void ExitToUmpire(int review, int pitcher, int number)
    {
        HandToUmpire(review, pitcher, number, _exitKind != OutOfPlayRules.ExitNone ? _exitTime : _now);
        for (int s = 0; s < RunnerRules.SlotCount; s++)
        {
            if (!RunnerRules.IsActive(_p, s)) continue;
            int player = _p[RunnerRules.At(s, RunnerRules.Player)];
            if (player > 0) Defer(player);
        }
    }
}
