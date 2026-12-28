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

    private static bool Near(float expected, float value, float tolerance) { return Mathf.Abs(expected - value) <= tolerance; }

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
    public void TheGraphicsFollowTheShotAndThePlay()
    {
        BeginAt(0f);
        Assert.AreEqual(BroadcastRules.ViewPitch, _graphicsView);
        FollowGroundBall(10f);
        Assert.AreEqual(BroadcastRules.ViewPlay, _graphicsView);
        Recalled(14f);
        Assert.AreEqual(BroadcastRules.ViewPitch, _graphicsView, "back on C1");
        // A camera held by hand: the play folds the score bug although nothing is cut.
        SelectCameraAt(CameraC6, 20f);
        Assert.AreEqual(BroadcastRules.ViewOther, _graphicsView);
        FollowGroundBall(21f);
        Assert.AreEqual(ShotC6, onAir);
        Assert.AreEqual(BroadcastRules.ViewPlay, _graphicsView);
        Recalled(26f);
        Assert.AreEqual(BroadcastRules.ViewOther, _graphicsView);
        SelectCameraAt(CameraC3, 27f);
        Assert.AreEqual(BroadcastRules.ViewCloseUp, _graphicsView);
    }

    [TsukimiTest]
    public void TheFirstBounceLeavesC1EarlyButNotBeforeTheSwingWasSeen()
    {
        BeginAt(0f);
        Batted(10f, GroundBall, 0);
        Bounced(10.1f);
        Assert.AreEqual(ShotC1, onAir);
        // A second bounce does not put it off.
        Bounced(10.4f);
        Due(10.7f);
        Assert.AreEqual(ShotC1, onAir);
        Due(10.8f);
        Assert.AreEqual(ShotC2Wide, onAir);
        // The 1.5 s check was replaced by the zoom.
        Due(11.1f);
        Assert.AreEqual(ShotC2Follow, onAir);
        PitchReleased(19f);
        Batted(20f, GroundBall, 0);
        Bounced(21f);
        Assert.AreEqual(ShotC2Wide, onAir);
        Due(21.3f);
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
    public void APitchCutsToC1AtOnceAndTakesTheCardOff()
    {
        BeginAt(0f);
        FollowGroundBall(0f);
        _graphicsMode = GraphicsBatter;
        PitchReleased(2f);
        Assert.AreEqual(ShotC1, onAir);
        Assert.AreEqual(GraphicsBug, _graphicsMode);
        Assert.IsFalse(FollowStep(2.1f, true, Plate));
    }

    [TsukimiTest]
    public void ANewBatterIsIntroducedAfterThePlayWithHisCardUntilHisFirstPitch()
    {
        BeginAt(0f);
        MatchStep(0f, true, BroadcastRules.MatchInProgress, 1, 0, 5, true);
        FollowGroundBall(1f);
        MatchStep(3f, true, BroadcastRules.MatchInProgress, 1, 0, 6, true);
        Assert.AreEqual(ShotC2Follow, onAir);
        FollowStep(5f, true, Plate);
        Assert.IsFalse(FollowStep(6f, true, Plate));
        _batterReady = true;
        Due(8f);
        Assert.AreEqual(PhaseIntro, _phase);
        Assert.AreEqual(ShotC3Batter, onAir);
        Assert.AreEqual(GraphicsBatter, _graphicsMode);
        Due(15.9f);
        Assert.AreEqual(ShotC3Batter, onAir);
        Due(16f);
        Assert.AreEqual(ShotC1, onAir);
        Assert.AreEqual(GraphicsBatter, _graphicsMode);
        PitchReleased(17f);
        Assert.AreEqual(GraphicsBug, _graphicsMode);
    }

    [TsukimiTest]
    public void ALeftHandedBatterIsIntroducedFromTheThirdBaseSide()
    {
        BeginAt(0f);
        MatchStep(0f, true, BroadcastRules.MatchInProgress, 1, 0, 5, true);
        _batterLeft = true;
        _batterReady = true;
        MatchStep(5f, true, BroadcastRules.MatchInProgress, 1, 0, 6, true);
        Assert.AreEqual(ShotC4Batter, onAir);
    }

    [TsukimiTest]
    public void AHalfInningEndShowsTheLineScoreAndTheBattersDueUpThenTheNextBatter()
    {
        BeginAt(0f);
        MatchStep(0f, true, BroadcastRules.MatchInProgress, 1, 0, 1, true);
        PitchReleased(5f);
        MatchStep(6f, true, BroadcastRules.MatchInProgress, 1, 1, 2, true);
        Assert.AreEqual(PhaseBreak, _phase);
        Assert.AreEqual(ShotC11, onAir);
        Assert.AreEqual(GraphicsBreak, _graphicsMode);
        _batterReady = true;
        Due(10f);
        Assert.AreEqual(ShotC11, onAir);
        Assert.AreEqual(GraphicsDueUp, _graphicsMode);
        Due(14f);
        Assert.AreEqual(ShotC3Batter, onAir);
        Assert.AreEqual(GraphicsBatter, _graphicsMode);
        Due(22f);
        Assert.AreEqual(ShotC1, onAir);
    }

    [TsukimiTest]
    public void TheGameStartsAndEndsOnTheWideShot()
    {
        BeginAt(0f);
        MatchStep(0f, true, BroadcastRules.MatchNotStarted, 1, 0, 0, false);
        MatchStep(3f, true, BroadcastRules.MatchInProgress, 1, 0, 1, true);
        Assert.AreEqual(ShotC11, onAir);
        Assert.AreEqual(GraphicsLineups, _graphicsMode);
        // Nobody in the box yet: the line-ups stay.
        Due(8f);
        Assert.AreEqual(ShotC11, onAir);
        Assert.IsTrue(NeedsTick(), "the box is watched");
        _batterReady = true;
        Next(9f, false);
        Assert.AreEqual(ShotC3Batter, onAir);
        PitchReleased(10f);
        MatchStep(20f, true, BroadcastRules.MatchEnded, 9, 1, 40, false);
        Assert.AreEqual(PhaseGameEdge, _phase);
        Assert.AreEqual(ShotC11, onAir);
        Assert.AreEqual(GraphicsFinal, _graphicsMode);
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
    public void AHomeRunKeepsTheStandsThreeSecondsAndFallsBackToC1WithoutABatterRunner()
    {
        BeginAt(-5f);
        Batted(0f, FlyBall, 0);
        Due(1.5f);
        Due(1.8f);
        HomeRun(5f);
        Assert.AreEqual(PhaseStands, _phase);
        Due(7.9f);
        Assert.AreEqual(ShotC2Follow, onAir);
        Due(8f);
        Assert.AreEqual(ShotC1, onAir);
    }

    [TsukimiTest]
    public void TheDollyEndsOnceTheBatterRunnerIsBackAtHome()
    {
        BeginAt(0f);
        _phase = PhaseDolly;
        _trotStart = 10f;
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
        _trotStart = 10f;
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

    [TsukimiTest]
    public void TheNextBatterIsAwaitedOnC1UntilHeStandsInTheBox()
    {
        BeginAt(0f);
        MatchStep(0f, true, BroadcastRules.MatchInProgress, 1, 0, 5, true);
        MatchStep(5f, true, BroadcastRules.MatchInProgress, 1, 0, 6, true);
        Assert.AreEqual(ShotC1, onAir);
        Assert.IsTrue(_pendingIntro);
        Assert.IsTrue(NeedsTick(), "the box is watched");
        _batterReady = true;
        Next(9f, false);
        Assert.AreEqual(PhaseIntro, _phase);
        Assert.AreEqual(ShotC3Batter, onAir);
        // The pitch cuts at once, however short the close-up was.
        PitchReleased(9.5f);
        Assert.AreEqual(ShotC1, onAir);
        Assert.IsFalse(NeedsTick());
    }

    [TsukimiTest]
    public void AStrikeoutStaysOnC1OneSecondBeforeTheBatterWhoIsOut()
    {
        BeginAt(0f);
        MatchStep(0f, true, BroadcastRules.MatchInProgress, 1, 0, 5, true);
        PitchReleased(5f);
        BatterOutStep(6f, 3, 5, true);
        MatchStep(6f, true, BroadcastRules.MatchInProgress, 1, 0, 6, true);
        Assert.AreEqual(PhaseOutLead, _phase);
        Assert.AreEqual(ShotC1, onAir);
        Assert.AreEqual(3, _pendingOut);
        Assert.AreEqual(ActNext, _action);
        Assert.IsTrue(Near(7f, _actionAt, 0.001f));
        // The same out told again changes nothing.
        BatterOutStep(6.5f, 3, 5, true);
        Assert.IsTrue(Near(7f, _actionAt, 0.001f));
        PitchReleased(6.6f);
        Assert.AreEqual(0, _pendingOut);
        Assert.AreEqual(PhaseIdle, _phase);
    }

    [TsukimiTest]
    public void TheOutBatterIsShownThreeSecondsAtLeastAndUntilTheNextOneIsInTheBox()
    {
        BeginAt(0f);
        _pendingIntro = true;
        ShowOutBatter(5f, 3, new Vector3(0.9f, 0f, 0f), false);
        Assert.IsTrue(NeedsFrame(), "he is followed every frame");
        Assert.AreEqual(ShotC3Batter, onAir);
        _batterReady = true;
        Assert.IsTrue(OutBatterStep(7.5f, true, new Vector3(2f, 0f, 2f)));
        Assert.IsFalse(OutBatterStep(8f, true, new Vector3(2f, 0f, 2f)));
        Assert.AreEqual(PhaseIntro, _phase);
    }

    [TsukimiTest]
    public void TheOutBatterIsShownSixSecondsAtMostThenTheHalfInningEnds()
    {
        BeginAt(0f);
        _pendingBreak = true;
        _batterLeft = true;
        ShowOutBatter(5f, 3, new Vector3(-0.9f, 0f, 0f), false);
        Assert.AreEqual(ShotC4Batter, onAir);
        Assert.IsTrue(OutBatterStep(10f, true, new Vector3(-3f, 0f, 2f)));
        Due(10.9f);
        Assert.AreEqual(PhaseOutBatter, _phase);
        Due(11f);
        Assert.AreEqual(ShotC11, onAir);
        Assert.AreEqual(PhaseBreak, _phase);
    }

    [TsukimiTest]
    public void TheNextBatterInTheBoxDoesNotStartTheWipeIntoTheBreakAgain()
    {
        BeginAt(0f);
        _pendingBreak = true;
        _pendingIntro = true;
        _batterReady = true;
        ShowOutBatter(5f, 3, new Vector3(0.9f, 0f, 0f), false);
        Schedule(ActWiped, WipeCoverSeconds, 8f);
        OutBatterStep(8.1f, true, new Vector3(2f, 0f, 2f));
        OutBatterStep(8.2f, true, new Vector3(2f, 0f, 2f));
        Assert.AreEqual(ActWiped, _action);
        Assert.IsTrue(Near(8f + WipeCoverSeconds, _actionAt, 0.001f), "the cut is not put off");
        Due(8f + WipeCoverSeconds);
        Assert.AreEqual(PhaseBreak, _phase);
        Assert.AreEqual(ShotC11, onAir);
        Assert.AreEqual(GraphicsBreak, _graphicsMode);
    }

    [TsukimiTest]
    public void ABatterRunnerWhoNeverComesHomeDoesNotStartTheWipeAgain()
    {
        BeginAt(0f);
        _phase = PhaseTrot;
        _trotStart = 10f;
        Schedule(ActWiped, WipeCoverSeconds, 50f);
        HomeRunStep(50.1f, true, new Vector3(19f, 0f, -10f));
        Assert.AreEqual(ActWiped, _action, "the cut still comes");
        Assert.IsTrue(Near(50f + WipeCoverSeconds, _actionAt, 0.001f), "the cut is not put off");
        Due(50f + WipeCoverSeconds);
        Assert.AreEqual(PhaseIdle, _phase);
        Assert.AreEqual(ShotC1, onAir);
    }

    [TsukimiTest]
    public void AnOutBatterWhoTeleportsIsNotFollowed()
    {
        BeginAt(0f);
        // Near first base: from the first-base side.
        ShowOutBatter(5f, 3, new Vector3(-18f, 0f, -18f), false);
        Assert.AreEqual(ShotC3Batter, onAir);
        Assert.IsFalse(OutBatterStep(5.5f, true, new Vector3(-30f, 0f, 5f)));
        Assert.AreEqual(ShotC1, onAir);
    }

    [TsukimiTest]
    public void ABatterOutWithNobodyOnBaseEndsThePlayOthersGoOn()
    {
        BeginAt(-5f);
        FollowGroundBall(0f);
        BatterOutStep(4f, 3, 5, false);
        Assert.AreEqual(PhaseFollow, _phase);
        Assert.IsTrue(FollowStep(4.1f, true, new Vector3(-19f, 1f, -19f)));
        // The runner is out too.
        BatterOutStep(6f, 3, 5, true);
        Assert.IsFalse(FollowStep(6.1f, true, new Vector3(-19f, 1f, -19f)));
        Assert.AreEqual(PhasePlayOver, _phase);
        Assert.AreEqual(ShotC2Follow, onAir);
        Assert.IsTrue(Near(8.1f, _actionAt, 0.001f));
    }

    [TsukimiTest]
    public void ARecallDuringAPlayCutsToC1AtOnce()
    {
        BeginAt(-5f);
        FollowGroundBall(0f);
        Recalled(2f);
        Assert.AreEqual(ShotC1, onAir);
        Assert.AreEqual(PhaseIdle, _phase);
        // While the last shot is held.
        FollowGroundBall(10f);
        BeginPlayOver(13f);
        Recalled(13.5f);
        Assert.AreEqual(ShotC1, onAir);
        Due(15f);
        Assert.AreEqual(ShotC1, onAir);
    }

    [TsukimiTest]
    public void ARecallDoesNotEndTheHomeRunSequence()
    {
        BeginAt(-5f);
        FollowGroundBall(0f);
        HomeRun(3f);
        Recalled(4f);
        Assert.AreEqual(PhaseStands, _phase);
        Assert.AreEqual(ShotC2Follow, onAir);
        _phase = PhaseTrot;
        Recalled(7f);
        Assert.AreEqual(PhaseTrot, _phase);
    }

    [TsukimiTest]
    public void TheCenterCameraHandsTheBatterRunnerToTheDollyPastSecond()
    {
        BeginAt(0f);
        _phase = PhaseTrot;
        _trotStart = 10f;
        Cut(ShotC1Runner, 10f);
        Assert.AreEqual(CameraC1, BroadcastRules.CameraOfShot(onAir));
        // A right-handed batter starts on the third-base side.
        Assert.IsTrue(HomeRunStep(10.5f, true, new Vector3(1.5f, 0f, 0f)));
        Assert.IsTrue(HomeRunStep(15f, true, new Vector3(-19f, 0f, -19.5f)));
        Assert.IsTrue(HomeRunStep(19f, true, new Vector3(0f, 0f, -38.5f)));
        Assert.AreEqual(ShotC1Runner, onAir);
        Assert.IsTrue(HomeRunStep(19.5f, true, new Vector3(3f, 0f, -36f)));
        Assert.AreEqual(PhaseDolly, _phase);
        Assert.AreEqual(ShotC14, onAir);
    }

    [TsukimiTest]
    public void TheNearestFielderFadesInAndTheOneBeforeHimOut()
    {
        BeginAt(0f);
        Vector3 camera = new Vector3(-45f, 17.5f, 24f);
        Vector3 at = new Vector3(0f, 0f, -30f);
        FrameStep(camera, at, 0.02f);
        Assert.IsTrue(Near(0f, (_focusPoint - at).magnitude, 0.001f));
        FadeTo(4, new Vector3(3f, 0f, -30f));
        FrameStep(camera, at, 0.02f);
        Assert.IsTrue((_focusPoint - at).magnitude < 0.05f, "no jump");
        for (int i = 0; i < 10; i++) FrameStep(camera, at, 0.1f);
        Assert.IsTrue(Near(3f * FielderPull, _focusPoint.x, 0.01f));
        FadeTo(7, new Vector3(0f, 0f, -34f));
        Assert.AreEqual(7, _inKey);
        Assert.AreEqual(4, _outKey);
        FrameStep(camera, at, 0.5f);
        Assert.IsTrue(Near(1.5f * FielderPull, _focusOutPoint.x, 0.01f));
        Assert.IsTrue(Near(-30f - 2f * FielderPull, _focusPoint.z, 0.01f));
        // A third one waits; the one before comes back from where his fade is.
        FadeTo(9, new Vector3(9f, 0f, -30f));
        Assert.AreEqual(7, _inKey);
        FadeTo(4, new Vector3(3f, 0f, -30f));
        Assert.AreEqual(4, _inKey);
        Assert.IsTrue(Near(0.5f, _fade, 0.001f));
    }

    [TsukimiTest]
    public void TheLeadRunsAheadOfTheBallAndIgnoresAJump()
    {
        BeginAt(0f);
        Vector3 camera = new Vector3(-45f, 17.5f, 24f);
        FrameStep(camera, new Vector3(0f, 5f, 0f), 0.02f);
        for (int i = 1; i <= 60; i++) FrameStep(camera, new Vector3(0f, 5f, -0.4f * i), 0.02f);
        // 20 m/s.
        Assert.IsTrue(Near(-24f - 20f * LeadSeconds, _leadPoint.z, 0.05f));
        FrameStep(camera, new Vector3(0f, 1f, 30f), 0.02f);
        Assert.IsTrue(Near(30f, _leadPoint.z, 0.001f));
    }

    [TsukimiTest]
    public void RunsAreShownFiveSecondsBeforeWhatIsPending()
    {
        BeginAt(-5f);
        PitchReleased(-1f);
        FollowGroundBall(0f);
        _awayRuns = 2;
        BeginPlayOver(6f);
        Assert.AreEqual(GraphicsScore, _graphicsMode);
        Assert.AreEqual(ShotC2Follow, onAir);
        // One more run is counted while they are shown: three together, five seconds from now.
        _awayRuns = 3;
        Assert.IsTrue(ShowRuns(8f));
        Assert.AreEqual(3, _scorePlus);
        // The recall does not take the score off.
        Recalled(9f);
        Assert.AreEqual(GraphicsScore, _graphicsMode);
        Due(11f);
        Assert.AreEqual(GraphicsScore, _graphicsMode);
        Due(13f);
        Assert.AreEqual(GraphicsBug, _graphicsMode);
        Assert.AreEqual(ShotC1, onAir);
    }

    [TsukimiTest]
    public void AScoreCorrectedBetweenPlaysIsNotShownAsARun()
    {
        BeginAt(0f);
        MatchStep(0f, true, BroadcastRules.MatchInProgress, 1, 0, 5, false);
        _homeRuns = 1;
        MatchStep(5f, true, BroadcastRules.MatchInProgress, 1, 0, 5, false);
        Assert.IsFalse(RunsToShow());
        Assert.AreEqual(GraphicsBug, _graphicsMode);
    }

    [TsukimiTest]
    public void AHomeRunsRunsAreShownOnceHeIsHomeAlsoWhenTheyWereCountedFirst()
    {
        BeginAt(-5f);
        PitchReleased(-1f);
        FollowGroundBall(0f);
        _homeRuns = 2;
        BeginPlayOver(3f);
        HomeRun(3.2f);
        Assert.AreEqual(GraphicsHomeRun, _graphicsMode);
        _phase = PhaseDolly;
        _trotStart = 10f;
        _runnerLeftHome = true;
        Assert.IsFalse(HomeRunStep(26f, true, new Vector3(0.5f, 0f, 0.5f)));
        Assert.AreEqual(GraphicsScore, _graphicsMode);
        Assert.AreEqual(2, _scorePlus);
        Assert.IsTrue(WantsWipe(false), "the stadium's name after the home run");
        Due(31f);
        Assert.AreEqual(ShotC1, onAir);
        Assert.IsFalse(WantsWipe(false));
    }

    [TsukimiTest]
    public void ANewPitcherIsIntroducedOnTheCenterCamera()
    {
        BeginAt(0f);
        MatchStep(0f, true, BroadcastRules.MatchInProgress, 1, 0, 5, false);
        PitcherStep(0f, 8);
        Assert.AreEqual(PhaseIdle, _phase);
        PitcherStep(5f, 9);
        Assert.AreEqual(PhasePitcher, _phase);
        Assert.AreEqual(GraphicsPitcher, _graphicsMode);
        Assert.AreEqual(ShotC1, onAir);
        Due(10f);
        Assert.AreEqual(GraphicsBug, _graphicsMode);
        PitcherStep(11f, 9);
        Assert.AreEqual(PhaseIdle, _phase);
    }
}
