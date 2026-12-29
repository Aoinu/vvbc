using Tsukimi;
using UnityEngine;
using VRC.SDKBase;

// The batter's facts of a batted ball (docs/development/batted-ball-agreement.md#the-umpire). The
// batter's client is the reference for where the ball first touched something and whether it left
// the field; the Owner's own copy decides only until, or unless, they arrive. The batter's engine
// tracks its own ball for the exit (it rules nothing).
public partial class UmpireEngineBehaviour
{
    // What decided _bbDecision (Basis*).
    private int _bbBasis;
    // Facts of the batted ball being tracked that this client took from its batter: from the first
    // one on, this client's own copy makes no exit.
    private bool _factContact;
    private bool _factExit;
    // The batter: its exit was told to the others.
    private bool _exitTold;

    // This client samples the batted ball: the Owner, and the batter for its exit.
    private bool Tracks()
    {
        return Networking.IsOwner(gameObject) || (ballQuery != null && ballQuery.BallBattedHere());
    }

    private void TellExit()
    {
        if (_exitTold || _exitKind == OutOfPlayRules.ExitNone || !ballQuery.BallBattedHere()) return;
        _exitTold = true;
        ballQuery.AnnounceBattedExit(_exitKind, _bbGrounded, _exitPoint, _exitTime);
    }

#if VVBC_PROFILING
    public void _OnBallBattedFact()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnBallBattedFact();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnBallBattedFact()
#else
    public void _OnBallBattedFact()
#endif
    {
        if (ballQuery == null || !engineEnabled || !Networking.IsOwner(gameObject)) return;
        int pitcher = ballQuery.BallLineagePitcher();
        int number = pitcher > 0 ? ballQuery.BallLineageNumber() : PlayRules.KnockNumber;
        int decision = _bbDecision, exit = _exitKind, kind = ballQuery.BattedFactKind();
        TakeBattedFact(kind, ballQuery.BattedFactGrounded(), pitcher > 0 ? pitcher : PlayRules.KnockPitcher, number,
            ballQuery.BattedFactPosition(), ballQuery.BattedFactTime());
        if (_evtOn && (decision != _bbDecision || exit != _exitKind))
            Evt("umpire", "fact", "\"kind\":" + kind + ",\"decisionBefore\":" + decision + ",\"decision\":" + _bbDecision +
                ",\"exitBefore\":" + exit + ",\"exit\":" + _exitKind + ",\"pitcher\":" + _bbPitcher + ",\"pitch\":" + _bbNumber);
        Run();
    }

    // kind: MatchBallQueryBehaviour.Fact*. A ruling already made is not touched; what is still open
    // is decided from here on by the batter's contact or exit.
    public void TakeBattedFact(int kind, bool grounded, int pitcher, int number, Vector3 position, double time)
    {
        if (pitcher <= 0 || number <= 0) return;
        if (_bbPitcher != pitcher || _bbNumber != number) ResetBatted(pitcher, number);
        if (kind >= MatchBallQueryBehaviour.FactExit)
        {
            if (_factExit) return;
            if (!_factContact && !grounded) DropOwnContact(pitcher, number);
            else if (!_bbGrounded && grounded)
            {
                _bbGrounded = true;
                _bbGroundTime = time;
                _bbGroundPosition = position;
                ObserveGround(ObsBatted, pitcher, number, time, position.y);
            }
            ResetExit();
            _factExit = true;
            RecordExit(kind - MatchBallQueryBehaviour.FactExit, time, position);
            return;
        }
        if (_factContact) return;
        // The first contact behind the fence, or in the stands: the ball had left the field before it.
        bool beyond = _factExit || (_exitKind != OutOfPlayRules.ExitNone && InAnyZone(position));
        if (beyond) return;
        _factContact = true;
        int decision = _bbDecision, basis = _bbBasis;
        double decided = _bbDecisionTime;
        bool byPass = _bbByPass;
        DropOwnContact(pitcher, number);
        ResetExit();
        if (kind == MatchBallQueryBehaviour.FactGround) GroundContact(true, pitcher, number, position, time);
        else ObstacleContact(true, pitcher, number, position, time);
        // The contact leaves it open: what this client saw of the ball after its first contact stands.
        if (_bbDecision != FairFoulRules.Undecided || _exitKind != OutOfPlayRules.ExitNone || decision == FairFoulRules.Undecided ||
            basis == BasisLanding || basis == BasisFence) return;
        _bbDecision = decision;
        _bbDecisionTime = decided;
        _bbBasis = basis;
        _bbByPass = byPass;
    }

    // The first contact this client's own copy made, and what it decided, did not happen.
    private void DropOwnContact(int pitcher, int number)
    {
        _bbDecision = FairFoulRules.Undecided;
        _bbDecisionTime = 0.0;
        _bbBasis = 0;
        _bbByPass = false;
        _bbByObstacle = false;
        _bbGrounded = false;
        _bbSettleActive = false;
        _bbEarlyFoulActive = false;
        if (_obsPitcher[ObsBatted] == pitcher && _obsNumber[ObsBatted] == number) _obsGround[ObsBatted] = false;
    }

    private bool InAnyZone(Vector3 position)
    {
        ZonesReady();
        for (int i = 0; i < _zoneCount; i++)
            if (OutOfPlayRules.InsideBox(position, _zoneCenter[i], _zoneAxisX[i], _zoneAxisY[i], _zoneAxisZ[i], _zoneHalf[i], _zoneBallRadius)) return true;
        return false;
    }
}
