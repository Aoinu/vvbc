using Tsukimi;
using UnityEngine;

// Steals, pick-offs and runs coming in, from positions and times written by hand (no players and no
// source in a test: the runners are put into the arrays BasesStep reads).
public partial class BroadcastDirectorBehaviour
{
    private static readonly Vector3 AtCatcher = new Vector3(0f, 0.8f, 1f);

    // Runner 5 on base `b` + 1, `way` metres along to the next one.
    private void PutRunner(int b, int player, float way)
    {
        Vector3 from = BroadcastRules.BasePoint(b + 1);
        _onBase[b] = player;
        _onBaseSeen[b] = true;
        _onBaseAt[b] = from + (BroadcastRules.BasePoint(b + 2) - from).normalized * way;
    }

    // A pitch at 10.0 with a runner who goes at 7 m/s from its release on; the catcher has it at 10.8.
    private float RunOnPitch(int b, float until)
    {
        PitchReleased(10f);
        float now = 10f;
        while (now < until - 0.01f)
        {
            now += 0.1f;
            PutRunner(b, 5, 3f + (now - 10f) * 7f);
            bool held = now > 10.75f;
            BasesStep(now, held, held ? AtCatcher : new Vector3(0f, 1.5f, -10f));
            if (_phase != PhaseIdle) return now;
        }
        return -1f;
    }

    [TsukimiTest]
    public void AStealOfSecondIsCutToOnceTheCatcherHasThePitchThenZoomedIn()
    {
        BeginAt(0f);
        float cut = RunOnPitch(0, 12f);
        Assert.IsTrue(cut > 10.9f && cut < 11.2f, "cut at " + cut);
        Assert.AreEqual(PhaseSteal, _phase);
        Assert.AreEqual(ShotStealC5Wide, onAir);
        Assert.AreEqual(2, _stealTarget);
        Due(cut + StealWideSeconds);
        Assert.AreEqual(ShotStealC5, onAir);
        // Safe at second: held two seconds, then the center camera.
        Vector3 second = BroadcastRules.BasePoint(2);
        Assert.IsTrue(StealStep(14f, true, true, second, 1));
        Assert.IsTrue(StealStep(14.1f, true, true, second, 2));
        Due(16f);
        Assert.AreEqual(ShotStealC5, onAir);
        Due(16.1f);
        Assert.AreEqual(ShotC1, onAir);
        Assert.AreEqual(PhaseIdle, _phase);
    }

    [TsukimiTest]
    public void ThirdBaseIsShownFromTheFirstBaseSideAndHomeFromThePlate()
    {
        BeginAt(0f);
        RunOnPitch(1, 12f);
        Assert.AreEqual(ShotStealC2Wide, onAir);
        BeginAt(20f);
        _cutAt = 0f;
        RunOnPitch(2, 12f);
        Assert.AreEqual(PhaseScoring, _phase);
        Assert.AreEqual(ShotC3Home, onAir);
    }

    [TsukimiTest]
    public void ALeadAndABatterRunnerPastTheLaneAreNoSteal()
    {
        BeginAt(0f);
        for (int i = 1; i <= 20; i++)
        {
            PutRunner(0, 5, 3f + Mathf.Sin(i * 0.5f));
            // Walked to second: he is on 2B in the match state and still on his way from first.
            _onBase[1] = 6;
            _onBaseSeen[1] = true;
            _onBaseAt[1] = new Vector3(-15f + i * 0.7f, 0f, -23f - i * 0.7f);
            Assert.IsFalse(BasesStep(i * 0.1f, true, Plate));
        }
        Assert.AreEqual(ShotC1, onAir);
    }

    [TsukimiTest]
    public void ABattedBallWinsOverTheSteal()
    {
        BeginAt(0f);
        RunOnPitch(0, 10.6f);
        Batted(10.65f, GroundBall, 9);
        Assert.AreEqual(PhaseBatted, _phase);
        Assert.IsFalse(Watching());
        Due(12.2f);
        Assert.AreEqual(ShotC2Wide, onAir);
    }

    [TsukimiTest]
    public void TwoRunnersAtOnceAreFollowedWithTheBall()
    {
        BeginAt(0f);
        for (int i = 1; i <= 10 && _phase == PhaseIdle; i++)
        {
            PutRunner(0, 5, 2f + i * 0.7f);
            PutRunner(1, 6, 2f + i * 0.7f);
            BasesStep(i * 0.1f, true, AtCatcher);
        }
        Assert.AreEqual(PhaseFollow, _phase);
        Assert.AreEqual(ShotC5Follow, _followShot);
    }

    [TsukimiTest]
    public void AThrowFromTheMoundToAnOccupiedBaseIsAPickOffTheReturnThrowIsNot()
    {
        BeginAt(0f);
        // The catcher throws back to the mound, towards second base.
        for (int i = 0; i <= 8; i++)
        {
            PutRunner(1, 6, 2f);
            Assert.IsFalse(BasesStep(i * 0.1f, i == 0 || i == 8, new Vector3(0f, 1.5f, -2.3f * i)));
        }
        _onBase[1] = 0;
        Vector3 way = (BroadcastRules.BasePoint(1) - Plate).normalized;
        for (int i = 0; i <= 5 && _phase == PhaseIdle; i++)
        {
            PutRunner(0, 5, 2f);
            BasesStep(2f + i * 0.1f, i == 0, Plate + way * (3f * i));
        }
        Assert.AreEqual(PhaseSteal, _phase);
        Assert.IsTrue(_pickoff);
        Assert.AreEqual(ShotStealC5Wide, onAir);
        // Back on the base with the ball there: one second, then one more.
        Vector3 first = BroadcastRules.BasePoint(1);
        Assert.IsTrue(StealStep(3f, true, true, first, 1));
        Assert.IsTrue(_settledAt < 0f);
        Assert.IsTrue(StealStep(4f, true, true, first, 1));
        Assert.IsTrue(_settledAt >= 0f);
        // The throw gets away and he goes on: the ball is followed.
        Assert.IsFalse(StealStep(4.5f, false, true, first + new Vector3(4f, 0f, -4f), 1));
        Assert.AreEqual(ShotC5Follow, _autoShot);
    }

    [TsukimiTest]
    public void AReturnThrowSeenPastThePitcherIsNoPickOffToSecond()
    {
        BeginAt(0f);
        // 26 m/s; the catch arrives 11 m behind the mound.
        for (int i = 0; i <= 12; i++)
        {
            PutRunner(0, 5, 2f);
            PutRunner(1, 6, 2f);
            PutRunner(2, 7, 2f);
            bool held = i == 0 || i == 12;
            Assert.IsFalse(BasesStep(i * 0.1f, held, i == 12 ? pitchingPlate : new Vector3(0f, 1.5f, -2.45f * i)));
        }
        Assert.AreEqual(PhaseIdle, _phase);
        // Thrown through to second base.
        for (int i = 0; i <= 15 && _phase == PhaseIdle; i++)
        {
            PutRunner(1, 6, 2f);
            BasesStep(2f + i * 0.1f, i == 0, new Vector3(0f, 1.5f, -2.5f * i));
        }
        Assert.AreEqual(PhaseSteal, _phase);
        Assert.IsTrue(_pickoff);
        Assert.AreEqual(2, _stealTarget);
    }

    [TsukimiTest]
    public void AStealThatIsNotSettledGoesOnWithTheBall()
    {
        BeginAt(0f);
        float cut = RunOnPitch(0, 12f);
        Assert.IsTrue(StealStep(cut + 4.9f, false, true, new Vector3(-9f, 0f, -29f), 1));
        Assert.IsFalse(StealStep(cut + 5f, false, true, new Vector3(-9f, 0f, -29f), 1));
        Assert.AreEqual(PhaseFollow, _phase);
        Assert.AreEqual(ShotC5Follow, onAir);
    }

    [TsukimiTest]
    public void ARunnerComingHomeIsShownUntilAMomentAfterHisTouch()
    {
        BeginAt(-5f);
        _lastLive = true;
        FollowGroundBall(0f);
        _homeIds[0] = 7;
        Vector3 lane = BroadcastRules.BasePoint(3).normalized;
        Assert.IsFalse(HomeStep(3f, 0, lane * 14f, 10f));
        Assert.IsFalse(HomeStep(3.2f, 0, lane * 12.6f, 0.2f));
        Assert.IsTrue(HomeStep(3.5f, 0, lane * 10.5f, 0.3f));
        Assert.AreEqual(ShotC3Home, onAir);
        Assert.AreEqual(0, _homeIds[0], "once only");
        Assert.IsTrue(ScoringStep(4f, true, lane * 6f, false));
        Assert.IsTrue(ScoringStep(5f, true, lane * 0.5f, false));
        Assert.IsTrue(ScoringStep(5.9f, true, lane * -4f, false));
        // The play goes on: back to the ball.
        Assert.IsFalse(ScoringStep(6f, true, lane * -4f, false));
        Assert.AreEqual(PhaseFollow, _phase);
        Assert.AreEqual(ShotC2Follow, _autoShot);
    }

    [TsukimiTest]
    public void TheWinningRunIsHeldLongerAndThenTheScoreIsShown()
    {
        BeginAt(-5f);
        PitchReleased(-1f);
        FollowGroundBall(0f);
        StartScoring(4f, 7, BroadcastRules.BasePoint(3) * 0.35f, true);
        Assert.IsTrue(ScoringStep(5f, true, Vector3.zero, false));
        _homeRuns = 1;
        _pendingEnd = true;
        _lastLive = false;
        Assert.IsTrue(ScoringStep(7.8f, true, Vector3.zero, false));
        Assert.IsFalse(ScoringStep(8f, true, Vector3.zero, false));
        Assert.AreEqual(ShotC3Home, onAir);
        Assert.AreEqual(GraphicsScore, _graphicsMode);
        Due(13f);
        Assert.AreEqual(GraphicsFinal, _graphicsMode);
    }

    [TsukimiTest]
    public void ABatterRunningToFirstAndARunnerAcrossThePlateAreNoRun()
    {
        BeginAt(-5f);
        FollowGroundBall(0f);
        _homeIds[3] = 9;
        Assert.IsFalse(HomeStep(3f, 3, new Vector3(-10f, 0f, 0f), 10f));
        Assert.IsFalse(HomeStep(3.1f, 3, new Vector3(-9f, 0f, 0f), 0.1f));
        Assert.AreEqual(PhaseFollow, _phase);
    }
}
