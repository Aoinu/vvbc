using Tsukimi;
using UnityEngine;

// A square diamond with home at the origin facing +z: first base at (19.4, 0, 19.4) / sqrt 2
// rotated onto the axes as (13.72, 0, 13.72) and third base at (-13.72, 0, 13.72), so the
// first-third base line is z = 13.72.
public partial class FairFoulMarkerBehaviour
{
    private const float TestBase = 13.72f;

    private void SetTestLine()
    {
        eventLogging = false;
        SetLine(Vector3.zero, new Vector3(TestBase, 0f, TestBase), new Vector3(-TestBase, 0f, TestBase));
    }

    // A batted ball of pitch (7, 3) hit by player 5 at server time 100, in the history.
    private void SetTestHit(int pitcher, int number, int publisher, double time)
    {
        eventLogging = false;
        _histCount = 1;
        PutTestEntry(0, BallBehaviour.HistoryKindHit, pitcher, number, publisher, 0, time, Vector3.zero);
    }

    // Shifts the history by one and puts a new newest entry.
    private void PushTestEntry(int kind, int pitcher, int number, int publisher, int holder, double time, Vector3 position)
    {
        for (int e = _histCount; e > 0; e--)
        {
            for (int f = 0; f < Stride; f++) _histFields[e * Stride + f] = _histFields[(e - 1) * Stride + f];
            _histTimes[e] = _histTimes[e - 1];
            _histPositions[e] = _histPositions[e - 1];
        }
        _histCount++;
        PutTestEntry(0, kind, pitcher, number, publisher, holder, time, position);
    }

    private void PutTestEntry(int e, int kind, int pitcher, int number, int publisher, int holder, double time, Vector3 position)
    {
        for (int f = 0; f < Stride; f++) _histFields[e * Stride + f] = 0;
        _histFields[e * Stride + BallBehaviour.HistoryKind] = kind;
        _histFields[e * Stride + BallBehaviour.HistoryPitcher] = pitcher;
        _histFields[e * Stride + BallBehaviour.HistoryPitchNumber] = number;
        _histFields[e * Stride + BallBehaviour.HistoryPublisher] = publisher;
        _histFields[e * Stride + BallBehaviour.HistoryIsPossession] = kind == BallBehaviour.HistoryKindPossession ? 1 : 0;
        _histFields[e * Stride + BallBehaviour.HistoryHolder] = holder;
        _histTimes[e] = time;
        _histPositions[e] = position;
    }

    private bool Near(Vector3 a, Vector3 b, float tolerance)
    {
        return (a - b).magnitude < tolerance;
    }

    // ---- Crossing ----

    [TsukimiTest]
    public void TheLineNormalPointsAwayFromHome()
    {
        SetTestLine();
        Assert.IsTrue(lineValid, "valid");
        Assert.IsTrue(LineSide(Vector3.zero) < 0f, "home is on the near side");
        Assert.IsTrue(LineSide(new Vector3(0f, 0f, 30f)) > 0f, "the outfield is on the far side");
        Assert.IsTrue(Mathf.Abs(LineSide(new Vector3(40f, 5f, TestBase))) < 0.001f, "the line goes on past the bases, at any height");
        // Bases given the other way round: the same sides.
        SetLine(Vector3.zero, new Vector3(-TestBase, 0f, TestBase), new Vector3(TestBase, 0f, TestBase));
        Assert.IsTrue(LineSide(Vector3.zero) < 0f, "home near side with the bases swapped");
        Assert.IsFalse(SetLine(Vector3.zero, Vector3.one, Vector3.one), "coincident bases make no line");
        Assert.IsFalse(lineValid, "no line");
    }

    [TsukimiTest]
    public void ACrossingIsInterpolatedBetweenTwoSteps()
    {
        SetTestLine();
        open = true;
        BeginFlight(1, 7, 3, 100.0, new Vector3(0f, 1f, 0.5f), 0f);
        Assert.IsTrue(tracking, "watching");
        TrackStep(new Vector3(1f, 3f, 12.72f), 100.5, 20f, 0.5f);
        Assert.IsFalse(localCrossingSeen, "not yet");
        TrackStep(new Vector3(2f, 4f, 14.72f), 100.6, 20f, 0.6f);
        Assert.IsTrue(localCrossingSeen, "crossed");
        Assert.IsFalse(tracking, "the watch stops at the crossing");
        Assert.IsTrue(Near(new Vector3(1.5f, 3.5f, TestBase), localCrossing, 0.001f), "half way between the steps");
        Assert.IsTrue(System.Math.Abs(localCrossingTime - 100.55) < 0.0001, "the time likewise");
    }

    [TsukimiTest]
    public void AShortBallHasNoCrossing()
    {
        SetTestLine();
        BeginFlight(1, 7, 3, 100.0, new Vector3(0f, 1f, 0.5f), 0f);
        TrackStep(new Vector3(0f, 0.04f, 5f), 100.5, 3f, 0.5f);
        NoteLocalLanding(KindLanding, new Vector3(0f, 0.04f, 5f), 100.5);
        TrackStep(new Vector3(0f, 0.04f, 6f), 100.6, 0.04f, 0.6f);
        Assert.IsTrue(tracking, "just slow");
        TrackStep(new Vector3(0f, 0.04f, 6f), 101.0, 0.01f, 1.0f);
        Assert.IsTrue(tracking, "slow for 0.4 s");
        TrackStep(new Vector3(0f, 0.04f, 6f), 101.2, 0.01f, 1.2f);
        Assert.IsFalse(tracking, "at rest for 0.6 s: the watch stops");
        Assert.IsFalse(localCrossingSeen, "no crossing");
    }

    [TsukimiTest]
    public void AFlyThatNeverLandsStopsAtTheTimeLimit()
    {
        SetTestLine();
        BeginFlight(1, 7, 3, 100.0, new Vector3(0f, 1f, 0.5f), 0f);
        TrackStep(new Vector3(0f, 30f, 5f), 110.0, 20f, 10f);
        Assert.IsTrue(tracking, "watching at 10 s");
        TrackStep(new Vector3(0f, 30f, 6f), 121.0, 20f, 21f);
        Assert.IsFalse(tracking, "stopped after 20 s");
    }

    [TsukimiTest]
    public void NoLineNoWatch()
    {
        lineValid = false;
        BeginFlight(1, 7, 3, 100.0, Vector3.zero, 0f);
        Assert.IsTrue(open, "the batted ball is open");
        Assert.IsFalse(tracking, "no crossing watch");
    }

    // ---- The batted ball ----

    [TsukimiTest]
    public void TheHitIsTakenFromTheHistoryWhenItArrives()
    {
        BeginFlight(1, 7, 3, 100.0, Vector3.zero, 0f);
        Assert.IsFalse(hitKnown, "the batter's own hit is not accepted yet");
        SetTestHit(7, 3, 5, 99.9);
        _ApplyHistory();
        Assert.IsTrue(hitKnown, "known");
        Assert.AreEqual(5, hitPublisher, "the batter");
        Assert.IsTrue(hitTime == 99.9, "the Hit stamp");
    }

    [TsukimiTest]
    public void AHitOfAnotherPitchIsNotThisBattedBall()
    {
        SetTestHit(7, 2, 5, 90.0);
        BeginFlight(1, 7, 3, 100.0, Vector3.zero, 0f);
        Assert.IsFalse(hitKnown, "the newest Hit is the previous pitch's");
    }

    [TsukimiTest]
    public void AResentHitKeepsTheMarkers()
    {
        SetTestHit(7, 3, 5, 99.9);
        BeginFlight(1, 7, 3, 100.0, Vector3.zero, 0f);
        landingKnown = true;
        landingTime = 101.0;
        BeginFlight(2, 7, 3, 100.4, Vector3.zero, 0.4f);
        Assert.IsTrue(open && hitKnown && landingKnown, "the same batted ball flown again");
    }

    [TsukimiTest]
    public void AKnockAfterAKnockIsANewBattedBall()
    {
        SetTestHit(0, 0, 4, 50.0);
        BeginFlight(1, 0, 0, 50.1, Vector3.zero, 0f);
        Assert.IsTrue(hitKnown, "the first knock");
        landingKnown = true;
        // The knock Owner launches the next knock before its formal Hit is published.
        BeginFlight(2, 0, 0, 60.0, Vector3.zero, 10f);
        Assert.IsFalse(landingKnown, "cleared");
        Assert.IsFalse(hitKnown, "the previous knock's Hit is not taken for the new one");
        PushTestEntry(BallBehaviour.HistoryKindHit, 0, 0, 4, 0, 59.95, Vector3.zero);
        _ApplyHistory();
        Assert.IsTrue(hitKnown, "the new knock's Hit");
        Assert.IsTrue(hitTime == 59.95, "its stamp");
    }

    // ---- The catch ----

    [TsukimiTest]
    public void TheFirstPossessionAfterTheHitIsTheCatch()
    {
        SetTestHit(7, 3, 5, 99.9);
        BeginFlight(1, 7, 3, 100.0, Vector3.zero, 0f);
        PushTestEntry(BallBehaviour.HistoryKindPossession, 7, 3, 8, 8, 102.0, new Vector3(3f, 1.2f, 40f));
        PushTestEntry(BallBehaviour.HistoryKindThrow, 7, 3, 8, 0, 103.0, new Vector3(3f, 1.5f, 40f));
        PushTestEntry(BallBehaviour.HistoryKindPossession, 7, 3, 9, 9, 104.0, new Vector3(0f, 1f, 20f));
        _ApplyHistory();
        Assert.IsTrue(catchKnown, "caught");
        Assert.AreEqual(8, catchHolder, "the first fielder");
        Assert.IsTrue(Near(new Vector3(3f, 1.2f, 40f), catchPoint, 0.0001f), "where it was caught");
        Assert.IsTrue(catchTime == 102.0, "when");
        Assert.IsFalse(tracking, "a catch ends the crossing watch");
    }

    [TsukimiTest]
    public void ARecallIsNotACatch()
    {
        SetTestHit(7, 3, 5, 99.9);
        BeginFlight(1, 7, 3, 100.0, Vector3.zero, 0f);
        // A recall clears the lineage.
        PushTestEntry(BallBehaviour.HistoryKindPossession, 0, 0, 1, 1, 110.0, Vector3.zero);
        _ApplyHistory();
        Assert.IsFalse(catchKnown, "no catch");
    }

    [TsukimiTest]
    public void TheCatchDiscLiesOnTheGround()
    {
        _ground = 0.2f;
        Vector3 center = DiscCenter(new Vector3(3f, 1.2f, 40f));
        Assert.IsTrue(Near(new Vector3(3f, 0.21f, 40f), center, 0.0001f), "below the catch, on the plane");
        _ballRadius = 0.0366f;
        Assert.IsTrue(Mathf.Abs(DiscSize() - 0.0732f) < 0.00001f, "the ball's diameter");
    }

    // ---- Shown or hidden ----

    [TsukimiTest]
    public void ACatchWithinTheToleranceHidesTheLanding()
    {
        open = true;
        landingKnown = true;
        landingTime = 101.0;
        Assert.IsTrue(LandingVisible(), "before the catch arrives the landing shows");
        catchKnown = true;
        catchTime = 100.5;
        Assert.IsFalse(LandingVisible(), "caught before the ground");
        catchTime = 101.07;
        Assert.IsFalse(LandingVisible(), "caught within the tolerance: the catch stands");
        catchTime = 101.09;
        Assert.IsTrue(LandingVisible(), "caught after the ground");
        catchGroundToleranceSeconds = 0.2f;
        Assert.IsFalse(LandingVisible(), "the Inspector tolerance");
    }

    [TsukimiTest]
    public void ACrossingAtOrAfterTheCatchIsNotShown()
    {
        open = true;
        crossingKnown = true;
        crossingTime = 101.0;
        Assert.IsTrue(CrossingVisible(), "no catch");
        catchKnown = true;
        catchTime = 101.0;
        Assert.IsFalse(CrossingVisible(), "at the catch");
        catchTime = 101.01;
        Assert.IsTrue(CrossingVisible(), "before the catch");
    }

    [TsukimiTest]
    public void TimesAreComparedAcrossTheWrap()
    {
        open = true;
        landingKnown = true;
        landingTime = 2147483.6;
        catchKnown = true;
        catchTime = -2147483.5;
        Assert.IsTrue(LandingVisible(), "0.248 s after the landing, across the wrap");
    }

    // ---- The batter's points ----

    [TsukimiTest]
    public void OnlyTheBatterTakesItsOwnPoints()
    {
        Mimic.Join();
        SetTestHit(7, 3, 5, 99.9);
        BeginFlight(1, 7, 3, 100.0, Vector3.zero, 0f);
        NoteLocalLanding(KindLanding, new Vector3(1f, 0.04f, 30f), 101.0);
        // Tests run as player 1: the batter is player 5.
        Assert.IsFalse(TakeLocalPointsAsBatter(), "not the batter");
        Assert.IsFalse(landingKnown, "nothing shown from this client's own copy");
        hitPublisher = LocalId();
        Assert.IsTrue(TakeLocalPointsAsBatter(), "the batter");
        Assert.IsTrue(landingKnown && sendLanding, "shown and to be sent");
        Assert.IsFalse(TakeLocalPointsAsBatter(), "taken once");
    }

    [TsukimiTest]
    public void AFenceBeforeTheGroundIsTheLanding()
    {
        eventLogging = false;
        BeginFlight(1, 7, 3, 100.0, Vector3.zero, 0f);
        NoteLocalLanding(KindFence, new Vector3(30f, 2f, 90f), 103.0);
        NoteLocalLanding(KindLanding, new Vector3(28f, 0.04f, 85f), 103.4);
        Assert.AreEqual(KindFence, localLandingKind, "the first contact");
        Assert.IsTrue(Near(new Vector3(30f, 2f, 90f), localLanding, 0.0001f), "where the fence was touched");
    }

    // ---- Received points ----

    [TsukimiTest]
    public void APointOfTheBattedBallIsShown()
    {
        SetTestHit(7, 3, 5, 99.9);
        BeginFlight(1, 7, 3, 100.0, Vector3.zero, 0f);
        Assert.AreEqual("shown", ReceivePoint(5, KindCrossing, new Vector3(2f, 4f, TestBase), 100.6, 99.9), "shown");
        Assert.IsTrue(crossingKnown, "the crossing");
        Assert.AreEqual("stale", ReceivePoint(6, KindLanding, Vector3.zero, 101.0, 99.9), "another sender");
        Assert.AreEqual("stale", ReceivePoint(5, KindLanding, Vector3.zero, 101.0, 80.0), "another batted ball");
        Assert.IsFalse(landingKnown, "neither is taken");
    }

    [TsukimiTest]
    public void APointBeforeItsHitWaits()
    {
        BeginFlight(1, 7, 3, 100.0, Vector3.zero, 0f);
        Assert.AreEqual("waiting", ReceivePoint(5, KindLanding, new Vector3(1f, 0.04f, 30f), 101.0, 99.9), "the Hit has not arrived");
        Assert.IsFalse(landingKnown, "not shown yet");
        SetTestHit(7, 3, 5, 99.9);
        _ApplyHistory();
        Assert.IsTrue(landingKnown, "shown once the Hit is known");
        Assert.IsTrue(landingTime == 101.0, "its time");
    }

    [TsukimiTest]
    public void AWaitingPointOfAnotherBattedBallIsDropped()
    {
        BeginFlight(1, 7, 3, 100.0, Vector3.zero, 0f);
        ReceivePoint(5, KindLanding, new Vector3(1f, 0.04f, 30f), 101.0, 80.0);
        SetTestHit(7, 3, 5, 99.9);
        _ApplyHistory();
        Assert.IsFalse(landingKnown, "not this batted ball's");
    }

    [TsukimiTest]
    public void ALatePointOfTheClearedBattedBallIsStale()
    {
        SetTestHit(7, 3, 5, 99.9);
        BeginFlight(1, 7, 3, 100.0, Vector3.zero, 0f);
        _ClearMarkers();
        Assert.AreEqual("stale", ReceivePoint(5, KindLanding, Vector3.zero, 101.0, 99.9), "after the next pitch");
        Assert.AreEqual("stale", ReceivePoint(5, 9, Vector3.zero, 101.0, 99.9), "an unknown kind");
    }

    // ---- Clear ----

    [TsukimiTest]
    public void ThePitchClearsEverything()
    {
        Mimic.Join();
        SetTestHit(7, 3, 5, 99.9);
        BeginFlight(1, 7, 3, 100.0, Vector3.zero, 0f);
        hitPublisher = LocalId();
        NoteLocalLanding(KindLanding, new Vector3(1f, 0.04f, 30f), 101.0);
        TakeLocalPointsAsBatter();
        NoteCatch(new Vector3(1f, 1f, 31f), 101.5, 8, 8);
        _ClearMarkers();
        Assert.IsFalse(open || hitKnown || landingKnown || crossingKnown || catchKnown, "nothing left");
        Assert.IsFalse(sendLanding || sendCrossing, "unsent points dropped");
        Assert.IsFalse(LandingVisible() || CrossingVisible(), "nothing shown");
    }

    [TsukimiTest]
    public void AnotherPitchesBattedBallClearsTheLastOne()
    {
        SetTestHit(7, 3, 5, 99.9);
        BeginFlight(1, 7, 3, 100.0, Vector3.zero, 0f);
        landingKnown = true;
        BeginFlight(2, 7, 4, 130.0, Vector3.zero, 30f);
        Assert.IsFalse(landingKnown, "cleared");
        Assert.AreEqual(4, lineageNumber, "the new pitch");
    }

    [TsukimiTest]
    public void TheLoggedStepTellsFastDisplaysApart()
    {
        Assert.AreEqual("0.020000", FixedStep(0.02f));
        Assert.AreEqual("0.005000", FixedStep(1f / 200f));
        Assert.AreEqual("0.004998", FixedStep(1f / 200.1f));
        Assert.AreEqual("0.004167", FixedStep(1f / 240f));
    }
}
