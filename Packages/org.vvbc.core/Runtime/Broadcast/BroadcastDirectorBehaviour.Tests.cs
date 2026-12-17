using Tsukimi;
using UnityEngine;

// The low-profile director: C1 for pitches; after contact C1 until 1.5 s or the first bounce, then
// the class's follow shot cut in wide and zoomed; play over, new batter, half-inning break, game
// start / end and the home-run dolly; the minimum shot length; a manual camera holds until Auto.
// The clock is passed in (the steps below the events); no virtual cameras are placed and no
// source is wired, only the choice is checked.
public partial class BroadcastDirectorBehaviour
{
    private static readonly Vector3 Plate = new Vector3(0f, 0.18f, -18.52f);
    private static readonly Vector3 GroundBall = new Vector3(0f, 2f, -30f);
    private static readonly Vector3 FlyBall = new Vector3(0f, 20f, -30f);
    private static readonly Vector3 PopUp = new Vector3(0f, 30f, -5f);
    private static readonly Vector3 FoulBall = new Vector3(-30f, 5f, -5f);
    private static readonly Vector3 Bunt = new Vector3(0f, 0.5f, -5f);

    // Contact at `at`, then the zoom: C2 follow on air at at + 1.8.
    private void FollowGroundBall(float at)
    {
        Batted(at, GroundBall, 0);
        Due(at + LeaveC1Seconds);
        Due(at + LeaveC1Seconds + WideHoldSeconds);
    }

    [TsukimiTest]
    public void NothingIsOnAirUntilTheBroadcastStarts()
    {
        Assert.AreEqual(-1, onAir);
        Batted(1f, FlyBall, 0);
        PitchReleased(1f);
        Assert.AreEqual(-1, onAir);
        Assert.AreEqual(PhaseIdle, _phase);
        BeginAt(0f);
        Assert.IsTrue(running);
        Assert.AreEqual(ShotC1, onAir);
        Assert.IsFalse(manual);
    }

    [TsukimiTest]
    public void C1HoldsForOneAndAHalfSecondsAfterContactThenC2CutsInWideAndZooms()
    {
        BeginAt(0f);
        Batted(10f, GroundBall, 0);
        Due(11f);
        Assert.AreEqual(ShotC1, onAir);
        Due(11.5f);
        Assert.AreEqual(ShotC2Wide, onAir);
        Due(11.6f);
        Assert.AreEqual(ShotC2Wide, onAir);
        Due(11.8f);
        Assert.AreEqual(ShotC2Follow, onAir);
        Assert.AreEqual(PhaseFollow, _phase);
    }

    [TsukimiTest]
    public void TheFirstBounceLeavesC1Early()
    {
        BeginAt(0f);
        Batted(10f, GroundBall, 0);
        StartFollow(10.4f);
        Assert.AreEqual(ShotC2Wide, onAir);
        // The 1.5 s check was replaced by the zoom.
        Due(10.7f);
        Assert.AreEqual(ShotC2Follow, onAir);
        Due(11.5f);
        Assert.AreEqual(PhaseFollow, _phase);
    }

    [TsukimiTest]
    public void AShotStaysOnAirTwoSecondsBeforeTheNextCut()
    {
        BeginAt(9.5f);
        Batted(10f, GroundBall, 0);
        StartFollow(10.4f);
        // C1 went on air at 9.5: the wide shot waits until 11.5, the zoom until 11.8.
        Assert.AreEqual(ShotC1, onAir);
        ApplyPending(11f);
        Assert.AreEqual(ShotC1, onAir);
        ApplyPending(11.5f);
        Assert.AreEqual(ShotC2Wide, onAir);
        Due(11.6f);
        Assert.AreEqual(ShotC2Wide, onAir);
        Due(11.8f);
        Assert.AreEqual(ShotC2Follow, onAir);
    }

    [TsukimiTest]
    public void PopUpsAndFoulsFollowFromHighHomeAndWeakContactFromTheLowFirstBaseCamera()
    {
        BeginAt(-5f);
        Batted(0f, PopUp, 0);
        Due(1.5f);
        Assert.AreEqual(ShotC5Wide, onAir);
        Due(1.8f);
        Assert.AreEqual(ShotC5Follow, onAir);
        PitchReleased(9.5f);
        Batted(10f, FoulBall, 0);
        Due(11.5f);
        Assert.AreEqual(ShotC5Wide, onAir);
        PitchReleased(19.5f);
        Batted(20f, Bunt, 0);
        Due(21.5f);
        Assert.AreEqual(ShotC3PlateWide, onAir);
        Due(21.8f);
        Assert.AreEqual(ShotC3Plate, onAir);
    }

    [TsukimiTest]
    public void WeakContactHandsOverToTheC2FollowOnceTheBallIsTwelveMetresFromHome()
    {
        BeginAt(-5f);
        Batted(0f, Bunt, 0);
        Due(1.5f);
        Due(1.8f);
        Assert.AreEqual(ShotC3Plate, onAir);
        // Fielded in front of the plate: C3 stays.
        Assert.IsTrue(FollowStep(2f, false, new Vector3(-3f, 0.1f, -8f)));
        Assert.AreEqual(ShotC3Plate, onAir);
        // The throw to 1B passes 12 m: C2 follow at once, whatever the shot length.
        Assert.IsTrue(FollowStep(2.5f, false, new Vector3(-9f, 1.5f, -9f)));
        Assert.AreEqual(ShotC2Follow, onAir);
        Assert.AreEqual(PhaseFollow, _phase);
        // The ball coming back toward home keeps C2.
        Assert.IsTrue(FollowStep(5f, false, new Vector3(0f, 1f, -2f)));
        Assert.AreEqual(ShotC2Follow, onAir);
    }

    [TsukimiTest]
    public void AWeakContactBallLeavingBeforeTheZoomSkipsTheC3Follow()
    {
        BeginAt(-5f);
        Batted(0f, Bunt, 0);
        Due(1.5f);
        Assert.AreEqual(ShotC3PlateWide, onAir);
        Assert.IsTrue(FollowStep(1.6f, false, new Vector3(-12f, 1f, -12f)));
        Assert.AreEqual(ShotC2Follow, onAir);
        Due(1.8f);
        Assert.AreEqual(ShotC2Follow, onAir);
    }

    [TsukimiTest]
    public void ThePitcherHoldingTheBallAtThePlateEndsThePlayAndTheShotIsHeldTwoSeconds()
    {
        BeginAt(-5f);
        FollowGroundBall(0f);
        Assert.IsTrue(FollowStep(5f, true, new Vector3(30f, 1f, -60f)));
        Assert.IsTrue(FollowStep(6f, true, Plate));
        Assert.IsTrue(FollowStep(6.9f, true, Plate));
        Assert.IsFalse(FollowStep(7f, true, Plate));
        Assert.AreEqual(PhasePlayOver, _phase);
        Assert.AreEqual(ShotC2Follow, onAir);
        Due(8.9f);
        Assert.AreEqual(ShotC2Follow, onAir);
        Due(9f);
        Assert.AreEqual(ShotC1, onAir);
        Assert.AreEqual(PhaseIdle, _phase);
    }

    [TsukimiTest]
    public void ABallLeftAtThePlateWithoutBeingHeldDoesNotEndThePlay()
    {
        BeginAt(0f);
        FollowGroundBall(0f);
        Assert.IsTrue(FollowStep(2f, true, Plate));
        Assert.IsTrue(FollowStep(3f, false, Plate));
        Assert.IsTrue(FollowStep(4f, true, Plate));
        Assert.IsTrue(FollowStep(4.9f, true, Plate));
        Assert.IsFalse(FollowStep(5f, true, Plate));
    }

    [TsukimiTest]
    public void AFollowEndsAfterFortySeconds()
    {
        BeginAt(0f);
        FollowGroundBall(0f);
        Assert.IsTrue(FollowStep(41f, false, Vector3.zero));
        Assert.IsFalse(FollowStep(41.6f, false, Vector3.zero));
        Assert.AreEqual(ShotC1, onAir);
    }

    [TsukimiTest]
    public void APitchCutsToC1AtOnceAndTakesTheCaptionOff()
    {
        BeginAt(0f);
        FollowGroundBall(0f);
        _graphicsMode = GraphicsCaption;
        PitchReleased(2f);
        Assert.AreEqual(ShotC1, onAir);
        Assert.AreEqual(GraphicsBug, _graphicsMode);
        Assert.IsFalse(FollowStep(2.1f, true, Plate));
    }

    [TsukimiTest]
    public void ANewBatterIsIntroducedAfterThePlayWithTheCaptionUntilHisFirstPitch()
    {
        BeginAt(0f);
        MatchStep(0f, true, BroadcastRules.MatchInProgress, 1, 0, 5, true);
        FollowGroundBall(1f);
        MatchStep(3f, true, BroadcastRules.MatchInProgress, 1, 0, 6, true);
        Assert.AreEqual(ShotC2Follow, onAir);
        FollowStep(5f, true, Plate);
        Assert.IsFalse(FollowStep(6f, true, Plate));
        Due(8f);
        Assert.AreEqual(PhaseIntro, _phase);
        Assert.AreEqual(ShotC3Batter, onAir);
        Assert.AreEqual(GraphicsCaption, _graphicsMode);
        Due(11f);
        Assert.AreEqual(ShotC1, onAir);
        Assert.AreEqual(GraphicsCaption, _graphicsMode);
        PitchReleased(12f);
        Assert.AreEqual(GraphicsBug, _graphicsMode);
    }

    [TsukimiTest]
    public void ALeftHandedBatterIsIntroducedFromTheThirdBaseSide()
    {
        BeginAt(0f);
        MatchStep(0f, true, BroadcastRules.MatchInProgress, 1, 0, 5, true);
        _batterLeft = true;
        MatchStep(5f, true, BroadcastRules.MatchInProgress, 1, 0, 6, true);
        Assert.AreEqual(ShotC4Batter, onAir);
    }

    [TsukimiTest]
    public void AHalfInningEndShowsTheWideShotWithTheFullScoreThenTheNextBatter()
    {
        BeginAt(0f);
        MatchStep(0f, true, BroadcastRules.MatchInProgress, 1, 0, 1, true);
        PitchReleased(5f);
        MatchStep(6f, true, BroadcastRules.MatchInProgress, 1, 1, 2, true);
        Assert.AreEqual(PhaseBreak, _phase);
        Assert.AreEqual(ShotC11, onAir);
        Assert.AreEqual(GraphicsFull, _graphicsMode);
        Due(10f);
        Assert.AreEqual(ShotC3Batter, onAir);
        Assert.AreEqual(GraphicsCaption, _graphicsMode);
        Due(13f);
        Assert.AreEqual(ShotC1, onAir);
    }

    [TsukimiTest]
    public void TheGameStartsAndEndsOnTheWideShot()
    {
        BeginAt(0f);
        MatchStep(0f, true, BroadcastRules.MatchNotStarted, 1, 0, 0, false);
        MatchStep(3f, true, BroadcastRules.MatchInProgress, 1, 0, 1, true);
        Assert.AreEqual(ShotC11, onAir);
        Assert.AreEqual(GraphicsFull, _graphicsMode);
        Due(7f);
        Assert.AreEqual(ShotC3Batter, onAir);
        PitchReleased(10f);
        MatchStep(20f, true, BroadcastRules.MatchEnded, 9, 1, 40, false);
        Assert.AreEqual(PhaseGameEdge, _phase);
        Assert.AreEqual(ShotC11, onAir);
        Assert.AreEqual(GraphicsFull, _graphicsMode);
    }

    [TsukimiTest]
    public void PracticeIgnoresTheMatch()
    {
        BeginAt(0f);
        MatchStep(5f, false, BroadcastRules.MatchInProgress, 1, 0, 9, true);
        MatchStep(6f, false, BroadcastRules.MatchInProgress, 2, 1, 10, true);
        Assert.AreEqual(ShotC1, onAir);
        Assert.AreEqual(PhaseIdle, _phase);
    }

    [TsukimiTest]
    public void AHomeRunKeepsTheStandsTwoSecondsAndFallsBackToC1WithoutABatterRunner()
    {
        BeginAt(-5f);
        Batted(0f, FlyBall, 0);
        Due(1.5f);
        Due(1.8f);
        HomeRun(5f);
        Assert.AreEqual(PhaseStands, _phase);
        Due(6.9f);
        Assert.AreEqual(ShotC2Follow, onAir);
        Due(7f);
        Assert.AreEqual(ShotC1, onAir);
    }

    [TsukimiTest]
    public void TheDollyEndsOnceTheBatterRunnerIsBackAtHome()
    {
        BeginAt(0f);
        _phase = PhaseDolly;
        _dollyStart = 10f;
        _runnerLeftHome = false;
        // Still at home: not his way back yet.
        Assert.IsTrue(HomeRunStep(11f, true, new Vector3(0.5f, 0f, 0.5f)));
        Assert.IsTrue(HomeRunStep(15f, true, new Vector3(-19f, 0f, -19f)));
        Assert.IsTrue(HomeRunStep(25f, true, new Vector3(3f, 0f, -3f)));
        Assert.IsFalse(HomeRunStep(26f, true, new Vector3(0.5f, 0f, 0.5f)));
        Assert.AreEqual(PhaseHome, _phase);
        Due(27.5f);
        Assert.AreEqual(ShotC1, onAir);
    }

    [TsukimiTest]
    public void ALostBatterRunnerEndsTheDolly()
    {
        BeginAt(0f);
        _phase = PhaseDolly;
        _dollyStart = 10f;
        Assert.IsFalse(HomeRunStep(12f, false, Vector3.zero));
        Assert.AreEqual(PhaseIdle, _phase);
    }

    [TsukimiTest]
    public void AManualCameraHoldsUntilAuto()
    {
        BeginAt(0f);
        SelectCameraAt(CameraC2, 0.5f);
        Assert.IsTrue(manual);
        Assert.AreEqual(ShotC2, onAir);
        // The automatic choice moves on underneath; a held C2 follows the play.
        Batted(1f, GroundBall, 0);
        Assert.AreEqual(ShotC2, onAir);
        Due(2.5f);
        Assert.AreEqual(ShotC2Follow, onAir);
        SelectCameraAt(CameraC1, 2.6f);
        Due(2.8f);
        Assert.AreEqual(ShotC1, onAir);
        SelectCameraAt(CameraAuto, 3f);
        Assert.IsFalse(manual);
        Assert.AreEqual(ShotC2Follow, onAir);
    }

    [TsukimiTest]
    public void TheLowCamerasTakeTheBatterOrThePitcherByTheBattersSide()
    {
        BeginAt(0f);
        SelectCameraAt(CameraC3, 1f);
        Assert.AreEqual(ShotC3Batter, onAir);
        SelectCameraAt(CameraC4, 1f);
        Assert.AreEqual(ShotC4Pitcher, onAir);
        _batterLeft = true;
        SelectCameraAt(CameraC3, 1f);
        Assert.AreEqual(ShotC3Pitcher, onAir);
        SelectCameraAt(CameraC4, 1f);
        Assert.AreEqual(ShotC4Batter, onAir);
        SelectCameraAt(CameraC14, 1f);
        Assert.AreEqual(ShotC14, onAir);
        Assert.AreEqual(CameraC5, BroadcastRules.CameraOfShot(ShotC5Follow));
        Assert.AreEqual(CameraC3, BroadcastRules.CameraOfShot(ShotC3PlateWide));
    }

    [TsukimiTest]
    public void StoppingClearsTheShotAndIgnoresLaterEvents()
    {
        BeginAt(0f);
        Batted(0f, GroundBall, 0);
        End();
        Assert.AreEqual(-1, onAir);
        Due(2f);
        SelectCameraAt(CameraC2, 2f);
        Assert.AreEqual(-1, onAir);
        Assert.IsFalse(manual);
        BeginAt(3f);
        Assert.AreEqual(ShotC1, onAir);
    }
}
