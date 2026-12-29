using Tsukimi;
using UnityEngine;
using VRC.SDKBase;

// A batted ball reaching other clients: the age of the Hit snapshot, the batter's own hit
// against the late Pitch it was struck on, ownership and snapshots arriving out of order,
// and old requests against the state that followed them. The runner has no Rigidbody and
// no server clock, so the catch-up decision is checked with chosen ages, and arrivals use
// a batter id of -1 so that applying them does not read the clock.
public partial class BallBehaviour
{
    // ---- Age of a received flight ----

    [TsukimiTest]
    public void AHitWithinTheWindowIsCaughtUpForItsAge()
    {
        Assert.AreEqual(1f, CatchUpSeconds(HitState, 1.0, 0.02f));
        Assert.AreEqual(3f, CatchUpSeconds(HitState, 3.0, 0.02f));
    }

    [TsukimiTest]
    public void AHitThatLooksSlightlyFromTheFutureStartsAtTheContact()
    {
        // Two clients' server clock estimates differ, and the contact is stamped up to a
        // physics step ahead of the frame: a fresh hit can arrive with a negative age.
        Assert.AreEqual(0f, CatchUpSeconds(HitState, -0.03, 0.02f), "launched, not stopped and hidden");
        Assert.AreEqual(0f, CatchUpSeconds(ThrowState, -0.5, 0.02f));
    }

    [TsukimiTest]
    public void AHitOlderThanTheWindowIsShownNotHidden()
    {
        maximumCatchupSeconds = 3f;
        Assert.AreEqual(3f, CatchUpSeconds(HitState, 3.5, 0.02f), "a delayed hit stays visible and fieldable");
        Assert.AreEqual(3f, CatchUpSeconds(ThrowState, 12.0, 0.02f));
    }

    [TsukimiTest]
    public void OnlyASnapshotOlderThanTheWindowIsReportedAsCut()
    {
        // Issue #58: the time shown is the age as a float, which is below the age about every second time.
        double age = 0.0980000000272412;
        Assert.IsFalse(CatchUpCut(age, (float)age, 3f), "a fresh throw is shown from its age");
        Assert.IsFalse(CatchUpCut(0.308999999979278, 0.309f, 3f));
        Assert.IsFalse(CatchUpCut(3.0, 3f, 3f), "exactly the window");
        Assert.IsTrue(CatchUpCut(3.04, 3f, 3f), "shown from the window");
        Assert.IsFalse(CatchUpCut(3.04, 0f, 0f), "no window: nothing is caught up");
    }

    [TsukimiTest]
    public void AStalePitchIsStillStopped()
    {
        maximumCatchupSeconds = 3f;
        Assert.AreEqual(-1f, CatchUpSeconds(PitchState, 3.5, 0.02f), "an old pitch must not cross the zone again");
        Assert.AreEqual(-1f, CatchUpSeconds(HandPitchState, 3.5, 0.02f));
        Assert.AreEqual(-1f, CatchUpSeconds(HitState, 1.0, 0.001f), "a too fine step is still refused");
    }

    [TsukimiTest]
    public void AFreeFlightIsCaughtUpByWholeSteps()
    {
        // The publisher's flight runs contact + n steps; a receiver keeps that grid, so each
        // bounce starts from the same state (PhysX gives it friction or not by that start).
        float step = 0.02f;
        Assert.AreEqual(5, Mathf.RoundToInt(WholeSteps(0.104f, step) / step), "rounded down within half a step");
        Assert.AreEqual(6, Mathf.RoundToInt(WholeSteps(0.111f, step) / step), "rounded up within half a step");
        Assert.IsTrue(Mathf.Abs(WholeSteps(0.111f, step) - 0.12f) < 0.00001f);
        Assert.AreEqual(0f, WholeSteps(0.009f, step), "a fresh snapshot starts at the contact");
        Assert.AreEqual(0f, WholeSteps(0f, step));
    }

    // ---- A received throw held back before the local glove ----

    [TsukimiTest]
    public void AThrowComingToTheGloveWithinTheLeadIsHeldBack()
    {
        Vector3 gravity = new Vector3(0f, -9.81f, 0f);
        Vector3 toward = new Vector3(0f, 0f, 20f);
        Assert.IsTrue(WithinReactionLead(new Vector3(0f, 0f, -5f), toward, gravity, 0.3f, 1.5f), "0.25 s from the glove");
        Assert.IsTrue(WithinReactionLead(new Vector3(1f, 0f, -5f), toward, gravity, 0.3f, 1.5f), "1 m wide is within reach");
        Assert.IsFalse(WithinReactionLead(new Vector3(0f, 0f, -10f), toward, gravity, 0.3f, 1.5f), "0.5 s away: caught up further");
        Assert.IsFalse(WithinReactionLead(new Vector3(0f, 0f, 5f), toward, gravity, 0.3f, 1.5f), "past the glove, moving away");
        Assert.IsFalse(WithinReactionLead(new Vector3(3f, 0f, -5f), toward, gravity, 0.3f, 1.5f), "3 m wide: thrown to someone else");
        Assert.IsFalse(WithinReactionLead(new Vector3(0f, 0f, -5f), toward, gravity, 0f, 1.5f), "lead 0 turns it off");
        Assert.IsFalse(WithinReactionLead(new Vector3(0f, 0f, -1f), Vector3.zero, gravity, 0.3f, 1.5f), "a ball at rest");
    }

    [TsukimiTest]
    public void AThrowCatchUpStopsBeforeTheGloveOnTheStepGrid()
    {
        throwReactionLeadSeconds = 0.3f;
        throwReceiverReach = 1.5f;
        Vector3 gravity = new Vector3(0f, -9.81f, 0f);
        GloveBehaviour glove = _localGlove;
        glove.catchCenter = new Vector3(0f, 1.5f, 10f);
        glove.catchHalfAxis = Vector3.zero;
        glove.catchRadius = 0f;
        _catchUpGlove = glove;
        _catchUpLead = true;
        Vector3 release = new Vector3(0f, 1.5f, 0f);
        Vector3 velocity = new Vector3(0f, 0f, 30f);
        float step = 0.02f;
        BallFlightState held = AdvanceToGroundOn(release, velocity, Vector3.zero, new BallWake(), 0.3f, step, 0f, true, 0, gravity);
        bool heldBack = _catchUpHeldBack;
        float heldTime = held.time;
        Assert.IsTrue(heldBack, "10 m at 30 m/s: stopped 0.3 s before the glove");
        Assert.IsTrue(heldTime > 0.01f && heldTime < 0.09f, "a few steps in, not 0.3 s: " + heldTime);
        float steps = heldTime / step;
        Assert.IsTrue(Mathf.Abs(steps - Mathf.Round(steps)) < 0.001f, "on the step grid: " + heldTime);

        glove.catchCenter = new Vector3(5f, 1.5f, 10f);
        BallFlightState wide = AdvanceToGroundOn(release, velocity, Vector3.zero, new BallWake(), 0.3f, step, 0f, true, 0, gravity);
        bool wideHeld = _catchUpHeldBack;
        float wideTime = wide.time;
        Assert.IsFalse(wideHeld, "a throw 5 m wide of this glove is someone else's");
        Assert.IsTrue(Mathf.Abs(wideTime - 0.3f) < 0.001f, "caught up for its whole age");

        glove.catchCenter = new Vector3(0f, 1.5f, 10f);
        _catchUpLead = false;
        BallFlightState hit = AdvanceToGroundOn(release, velocity, Vector3.zero, new BallWake(), 0.3f, step, 0f, true, 0, gravity);
        bool hitHeld = _catchUpHeldBack;
        Assert.IsFalse(hitHeld, "only a throw is held back");
        _catchUpGlove = null;
    }

    // Issue #69: the contact point lies inside the catcher's capsule. A ball struck away from the
    // glove is no catch; one coming at it (a foul tip) is.
    [TsukimiTest]
    public void AHitThatStartsInsideTheGloveIsCaughtOnlyWhenItHeadsForIt()
    {
        Vector3 gravity = new Vector3(0f, -9.81f, 0f);
        GloveBehaviour glove = _localGlove;
        glove.catchCenter = Vector3.zero;
        glove.catchHalfAxis = new Vector3(0.2f, 0f, 0f);
        glove.catchRadius = 0.3f;
        _catchUpGlove = glove;
        _catchUpLead = false;
        _acceptedKind = HitState;
        Vector3 contact = new Vector3(0f, 0f, 0.2f);
        _catchUpCaught = false;
        AdvanceToGroundOn(contact, new Vector3(0f, 0f, 20f), Vector3.zero, new BallWake(), 0.2f, 0.02f, 0f, true, 0, gravity);
        bool away = _catchUpCaught;
        Assert.IsFalse(away, "struck away from the glove");
        _catchUpCaught = false;
        AdvanceToGroundOn(contact, new Vector3(0f, 0f, -20f), Vector3.zero, new BallWake(), 0.2f, 0.02f, 0f, true, 0, gravity);
        bool toward = _catchUpCaught;
        Assert.IsTrue(toward, "a tip into the glove");
        _catchUpCaught = false;
        AdvanceToGroundOn(new Vector3(0f, 0f, 2f), new Vector3(0f, 0f, -20f), Vector3.zero, new BallWake(), 0.2f, 0.02f, 0f, true, 0, gravity);
        bool outside = _catchUpCaught;
        Assert.IsTrue(outside, "a hit that flies into the glove from outside");
        _catchUpGlove = null;
        _catchUpCaught = false;
    }

    // The same rule for the free flight after the start: blocked until the ball has left once.
    [TsukimiTest]
    public void AHitLeavingTheGloveIsMarkedOnlyWhileItMovesOutOfIt()
    {
        GloveBehaviour glove = _localGlove;
        glove.catchCenter = Vector3.zero;
        glove.catchHalfAxis = new Vector3(0.2f, 0f, 0f);
        glove.catchRadius = 0.3f;
        glove.catchReady = true;
        MarkLeavingGlove(new Vector3(0f, 0f, 0.2f), new Vector3(0f, 0f, 20f));
        Assert.AreEqual(flightSequence, _leavingFlight, "inside, heading out");
        CheckLocalCatch(glove, new Vector3(0f, 0f, 0.25f));
        Assert.AreEqual(flightSequence, _leavingFlight, "still inside");
        CheckLocalCatch(glove, new Vector3(0f, 0f, 1f));
        Assert.AreEqual(-1, _leavingFlight, "left it once");
        Assert.AreEqual(HoldFree, LocalHoldState(), "never caught on the way out");
        MarkLeavingGlove(new Vector3(0f, 0f, 0.2f), new Vector3(0f, 0f, -20f));
        Assert.AreEqual(-1, _leavingFlight, "heading into the glove");
        MarkLeavingGlove(new Vector3(0f, 0f, 1f), new Vector3(0f, 0f, 20f));
        Assert.AreEqual(-1, _leavingFlight, "outside from the start");
    }

    [TsukimiTest]
    public void ACatchOfAHeldBackThrowIsStampedAtTheFlightsTime()
    {
        _heldBackFlight = flightSequence;
        _heldBackSeconds = 0.2;
        double held = LocalCatchServerTime(100.0);
        Assert.IsTrue(System.Math.Abs(held - 99.8) < 0.0001, "the flight's own time: " + held);
        _heldBackFlight = flightSequence - 1;
        double other = LocalCatchServerTime(100.0);
        Assert.IsTrue(other == 100.0, "any other flight: now");
    }

    // ---- A received pitch catch waits for a hit ----

    [TsukimiTest]
    public void AReceivedPitchCatchWaitsForAHitOnlyBriefly()
    {
        pitchCatchHitWaitSeconds = 0.3f;
        Assert.IsTrue(HitWaitRunning(10.1, 10.0), "a catch made 0.1 s ago is held back");
        Assert.IsFalse(HitWaitRunning(10.35, 10.0), "a catch older than the wait is shown");
        Assert.IsTrue(HitWaitRunning(0.05, -0.05), "0.1 s ago, across zero");
        Assert.IsTrue(HitWaitRunning(-2147483.598, 2147483.598), "0.1 s ago, across the server time wrap");
        Assert.IsFalse(HitWaitRunning(-2147483.248, 2147483.598), "older than the wait, across the wrap");
        Assert.IsFalse(HitMayStillArrive(PossessionState, false, LineageForTest(2, 7), 10.0), "a catch not of the pitch flight never waits");
        Assert.IsFalse(HitMayStillArrive(PossessionState, true, LineageForTest(0, 0), 10.0), "a catch without a pitch lineage never waits");
        pitchCatchHitWaitSeconds = 0f;
        Assert.IsFalse(HitMayStillArrive(PossessionState, true, LineageForTest(2, 7), 10.0), "no wait configured");
    }

    [TsukimiTest]
    public void AHitBeatsAPitchCatchThatIsStillHeldBack()
    {
        _candidateUsed[0] = true;
        _candidatePublisherId[0] = 5;
        _candidateKind[0] = PossessionState;
        _candidateFromPitch[0] = true;
        _candidateLineage[0] = LineageForTest(2, 7);
        _candidateServerTime[0] = 10.5;
        _catchDeferred = true;
        _catchDeferredPublisher = 5;
        Assert.IsTrue(HoldsPitchCatchOf(LineageForTest(2, 7)), "a hit of the pitch beats its held catch");
        Assert.IsFalse(HoldsPitchCatchOf(LineageForTest(3, 7)), "another pitch's hit does not");
    }

    // The order of a Hit and a catch of the same pitch is not their stamps: a catch stamped
    // before the Hit (another client's view of the pitcher's avatar) still never happened.
    [TsukimiTest]
    public void AHitOfThePitchVoidsItsCatchWhateverTheStamps()
    {
        NoteHit(LineageForTest(2, 7), 10.0);
        Assert.IsTrue(CatchOfAHitPitch(PossessionState, true, LineageForTest(2, 7)), "a catch of the hit pitch");
        Assert.IsTrue(CatchOfAHitPitch(ThrowState, true, LineageForTest(2, 7)), "a throw of that catch");
        Assert.IsFalse(CatchOfAHitPitch(PossessionState, false, LineageForTest(2, 7)), "a catch of the batted ball");
        Assert.IsFalse(CatchOfAHitPitch(PossessionState, true, LineageForTest(2, 8)), "a catch of the next pitch");
        Assert.IsFalse(CatchOfAHitPitch(HitState, true, LineageForTest(2, 7)), "the Hit itself");
    }

    [TsukimiTest]
    public void APitchThatWentPastTheCatchNoLongerHoldsItBack()
    {
        Vector3 pitch = new Vector3(0f, -2f, 33f);
        Vector3 catchAt = new Vector3(-0.6f, 0.6f, 1.2f);
        Assert.IsTrue(PitchStillComing(catchAt, new Vector3(0f, 1f, -5f), pitch, pitch), "a pitch in the air before the catch");
        Assert.IsTrue(PitchStillComing(catchAt, new Vector3(0f, 0.04f, -3f), new Vector3(0f, 0.5f, 20f), pitch), "a bounced pitch still on its way can still be hit");
        Assert.IsFalse(PitchStillComing(catchAt, new Vector3(-2.3f, 0.04f, 3.9f), new Vector3(-0.01f, 0f, -0.11f), pitch), "a pitch rolling back from behind the catch");
        Assert.IsFalse(PitchStillComing(catchAt, new Vector3(-2.3f, 0.04f, 3.9f), new Vector3(0f, 0f, 5f), pitch), "a pitch past the catch");
        Assert.IsFalse(PitchStillComing(catchAt, new Vector3(0f, 0.04f, -1f), new Vector3(0f, 0f, 0.1f), pitch), "a pitch creeping to rest short of the catch");
        Assert.IsFalse(PitchStillComing(catchAt, new Vector3(0f, 0.04f, -1f), Vector3.zero, Vector3.zero), "no direction");
    }

    private PitchLineage LineageForTest(int pitcher, int number)
    {
        PitchLineage lineage = new PitchLineage();
        lineage.pitcher = pitcher;
        lineage.number = number;
        return lineage;
    }

    // ---- The same Hit sent again ----

    [TsukimiTest]
    public void ARepublishedHitIsAppliedAgainWhenTheBallNoLongerFlies()
    {
        _acceptedSequence = 4;
        _acceptedKind = HitState;
        flying = true;
        Assert.IsTrue(ShowsAccepted(), "a ball in flight is left to physics");
        flying = false;
        Assert.IsFalse(ShowsAccepted(), "a hit that was stopped (staged) is applied again");
        _acceptedKind = StageState;
        Assert.IsTrue(ShowsAccepted(), "a Stage needs no flight");
    }

    // ---- The batter's own hit against the late Pitch ----

    // The batter has launched the pitch released at 10.0 from the shared schedule and hit it;
    // ownership was requested and not granted yet.
    private void HitTheLocalPitch(VRCPlayerApi batter)
    {
        _hasLocalPitch = true;
        _localPitchTime = 10.0;
        _localPitchFlight = flightSequence;
        _pendingHitOnLocalPitch = _hasLocalPitch && _localPitchFlight == flightSequence;
        _pendingHitRelease = _localPitchTime;
        RecordPending(HitState, Vector3.one, new Vector3(0f, 10f, 30f), Vector3.right, 10.45, batter.playerId, 0.8f, HoldFree, 0);
    }

    [TsukimiTest]
    public void ThePitchAHitWasStruckOnArrivingLateDoesNotDiscardTheHit()
    {
        VRCPlayerApi pitcher = Mimic.Join();
        VRCPlayerApi batter = Mimic.Join();
        Networking.SetOwner(pitcher, gameObject);
        Mimic.Become(batter);
        Arrive(3, StageState, HoldFree, 0, pitcher.playerId, 8.0);
        HitTheLocalPitch(batter);
        // The pitcher's formal Pitch for the same release reaches the batter after the contact.
        Arrive(4, PitchState, HoldFree, 0, pitcher.playerId, 10.0);
        Assert.AreEqual(PitchState, _acceptedKind, "the owner's Pitch is accepted");
        Assert.IsTrue(_pending, "the hit is still waiting for ownership");
        Networking.SetOwner(batter, gameObject);
        Assert.IsFalse(_pending);
        Assert.AreEqual((byte)HitState, _kind, "the hit is published");
        Assert.AreEqual(batter.playerId, _publisherId);
        Assert.AreEqual(5, _sequence, "above the pitch");
        Assert.AreEqual(10.45, _serverTime);
    }

    [TsukimiTest]
    public void ANewerPitchStillSupersedesAPendingHit()
    {
        VRCPlayerApi pitcher = Mimic.Join();
        VRCPlayerApi batter = Mimic.Join();
        Networking.SetOwner(pitcher, gameObject);
        Mimic.Become(batter);
        Arrive(3, StageState, HoldFree, 0, pitcher.playerId, 8.0);
        HitTheLocalPitch(batter);
        // Comparing a different release with the local one reads the clock, which the runner
        // does not model; the pending hit keeps its own record of the release.
        _hasLocalPitch = false;
        Arrive(4, PitchState, HoldFree, 0, pitcher.playerId, 20.0);
        Assert.IsFalse(_pending, "a pitch released after the contact is a newer state");
        Networking.SetOwner(batter, gameObject);
        Assert.AreNotEqual((byte)HitState, _kind, "nothing old is published");
    }

    [TsukimiTest]
    public void AHitNotStruckOnTheLocalPitchKeepsTheOldRule()
    {
        VRCPlayerApi pitcher = Mimic.Join();
        VRCPlayerApi batter = Mimic.Join();
        Networking.SetOwner(pitcher, gameObject);
        Mimic.Become(batter);
        Arrive(3, StageState, HoldFree, 0, pitcher.playerId, 8.0);
        HitTheLocalPitch(batter);
        _pendingHitOnLocalPitch = false;
        Arrive(4, PitchState, HoldFree, 0, pitcher.playerId, 10.0);
        Assert.IsFalse(_pending);
    }

    // ---- Before the Hit is published, another state arrives ----

    [TsukimiTest]
    public void ACatchByAnotherPlayerBeforeTheHitIsPublishedWins()
    {
        VRCPlayerApi pitcher = Mimic.Join();
        VRCPlayerApi batter = Mimic.Join();
        VRCPlayerApi fielder = Mimic.Join();
        Networking.SetOwner(pitcher, gameObject);
        Mimic.Become(batter);
        throwAim = null;
        _throwAimSearches = MaxThrowAimSearches;
        Arrive(3, StageState, HoldFree, 0, pitcher.playerId, 8.0);
        HitTheLocalPitch(batter);
        Arrive(4, PossessionState, HoldGlove, fielder.playerId, fielder.playerId, 10.3);
        Networking.SetOwner(fielder, gameObject);
        Assert.IsFalse(_pending, "the hit request is superseded");
        Assert.AreEqual(PossessionState, _acceptedKind);
        Assert.AreEqual(fielder.playerId, LocalHolderId(), "the catch is shown");
    }

    // ---- Ownership notification and Hit out of order ----

    [TsukimiTest]
    public void AHitArrivingBeforeItsOwnershipNoticeIsAppliedWhenTheNoticeArrives()
    {
        VRCPlayerApi pitcher = Mimic.Join();
        VRCPlayerApi batter = Mimic.Join();
        VRCPlayerApi outfielder = Mimic.Join();
        Networking.SetOwner(pitcher, gameObject);
        Mimic.Become(outfielder);
        Arrive(4, PitchState, HoldFree, 0, pitcher.playerId, 10.0);
        Arrive(5, HitState, HoldFree, 0, batter.playerId, 10.45);
        Assert.AreEqual(PitchState, _acceptedKind, "the batter is not the owner here yet");
        Assert.IsTrue(HasCandidates());
        Networking.SetOwner(batter, gameObject);
        Assert.AreEqual(HitState, _acceptedKind);
        Assert.AreEqual(5, _acceptedSequence);
        Assert.AreEqual(batter.playerId, _acceptedPublisherId);
    }

    [TsukimiTest]
    public void ClientsThatJudgeTheSameHitDifferentlyConvergeOnIt()
    {
        VRCPlayerApi pitcher = Mimic.Join();
        VRCPlayerApi batter = Mimic.Join();
        VRCPlayerApi early = Mimic.Join();
        VRCPlayerApi late = Mimic.Join();
        Networking.SetOwner(pitcher, gameObject);
        // One client stashes the hit (the batter is not the owner there yet) ...
        Mimic.Become(late);
        Arrive(4, PitchState, HoldFree, 0, pitcher.playerId, 10.0);
        Arrive(5, HitState, HoldFree, 0, batter.playerId, 10.45);
        Assert.AreEqual(PitchState, _acceptedKind);
        Networking.SetOwner(batter, gameObject);
        // ... another accepts it at once, with the pitch arriving after it.
        Mimic.Become(early);
        Arrive(5, HitState, HoldFree, 0, batter.playerId, 10.45);
        Arrive(4, PitchState, HoldFree, 0, pitcher.playerId, 10.0);
        Assert.AreEqual(HitState, _acceptedKind, "the late pitch of a former owner is not taken");
        int earlySequence = _acceptedSequence;
        int earlyPublisher = _acceptedPublisherId;
        Mimic.Become(late);
        Assert.AreEqual(HitState, _acceptedKind);
        Assert.AreEqual(earlySequence, _acceptedSequence);
        Assert.AreEqual(earlyPublisher, _acceptedPublisherId);
    }

    // ---- An old Hit against the catch that followed it ----

    [TsukimiTest]
    public void AnOldHitCandidateDoesNotUndoTheThrowThatFollowedIt()
    {
        VRCPlayerApi pitcher = Mimic.Join();
        VRCPlayerApi batter = Mimic.Join();
        VRCPlayerApi fielder = Mimic.Join();
        VRCPlayerApi observer = Mimic.Join();
        Networking.SetOwner(pitcher, gameObject);
        Mimic.Become(observer);
        throwAim = null;
        _throwAimSearches = MaxThrowAimSearches;
        Arrive(4, PitchState, HoldFree, 0, pitcher.playerId, 10.0);
        // The hit arrives before the batter's ownership notice, then the ball moves on.
        Arrive(5, HitState, HoldFree, 0, batter.playerId, 10.45);
        Arrive(6, PossessionState, HoldGlove, fielder.playerId, fielder.playerId, 13.0);
        Networking.SetOwner(fielder, gameObject);
        Assert.AreEqual(fielder.playerId, LocalHolderId(), "the catch is shown");
        Arrive(7, ThrowState, HoldFree, 0, fielder.playerId, 14.0);
        Assert.AreEqual(ThrowState, _acceptedKind);
        // The batter takes the ball next; its notice arrives before its own snapshot.
        Networking.SetOwner(batter, gameObject);
        Assert.AreEqual(ThrowState, _acceptedKind, "the old hit is history, not the batter's newest state");
        Assert.AreEqual(7, _acceptedSequence);
    }

    [TsukimiTest]
    public void AnOldHitCandidateDoesNotReleaseAHeldBall()
    {
        VRCPlayerApi pitcher = Mimic.Join();
        VRCPlayerApi batter = Mimic.Join();
        VRCPlayerApi fielder = Mimic.Join();
        VRCPlayerApi observer = Mimic.Join();
        Networking.SetOwner(fielder, gameObject);
        Mimic.Become(observer);
        throwAim = null;
        _throwAimSearches = MaxThrowAimSearches;
        Arrive(6, PossessionState, HoldGlove, fielder.playerId, fielder.playerId, 13.0);
        // The batter's hit, delayed in the network, arrives after the catch.
        Arrive(5, HitState, HoldFree, 0, batter.playerId, 10.45);
        Networking.SetOwner(batter, gameObject);
        Assert.AreEqual(PossessionState, _acceptedKind);
        Assert.AreEqual(fielder.playerId, LocalHolderId(), "the ball stays in the fielder's glove");
    }

    [TsukimiTest]
    public void ANewerHitCandidateIsStillTakenFromTheNewOwner()
    {
        VRCPlayerApi pitcher = Mimic.Join();
        VRCPlayerApi batter = Mimic.Join();
        VRCPlayerApi observer = Mimic.Join();
        Networking.SetOwner(pitcher, gameObject);
        Mimic.Become(observer);
        Arrive(4, PitchState, HoldFree, 0, pitcher.playerId, 10.0);
        // The batter had not seen the pitch: its hit carries the same sequence.
        Arrive(4, HitState, HoldFree, 0, batter.playerId, 10.45);
        Networking.SetOwner(batter, gameObject);
        Assert.AreEqual(HitState, _acceptedKind);
        Assert.AreEqual(batter.playerId, _acceptedPublisherId);
    }

    // Issue #125: whether the physics ran between a flight's start and the next FixedUpdate.
    [TsukimiTest]
    public void AFlightThatWasSteppedBeforeItsFirstFixedUpdateIsRecognised()
    {
        Vector3 launch = new Vector3(0.1f, 1f, -0.5f);
        Vector3 hit = new Vector3(3f, 25f, -42f);
        float step = 1f / 90f;
        Assert.IsFalse(LaunchStepRan(launch, launch, hit, step), "started in Update: still at the launch");
        Vector3 moved = launch + hit * step;
        Assert.IsTrue(LaunchStepRan(moved, launch, hit, step), "one physics step on");
        Assert.IsTrue(LaunchStepRan(moved + new Vector3(0f, -0.002f, 0.006f), launch, hit, step), "with gravity and the pitch's leftover force");
        Assert.IsFalse(LaunchStepRan(launch + new Vector3(0.4f, 0.2f, 0f), launch, hit, step), "moved elsewhere (the hand after a release)");
        Assert.IsFalse(LaunchStepRan(launch, launch, Vector3.zero, step), "a dropped ball that has not moved");
    }
}
