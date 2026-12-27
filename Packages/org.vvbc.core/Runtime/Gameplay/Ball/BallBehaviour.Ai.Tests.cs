using Tsukimi;
using UnityEngine;
using VRC.SDKBase;

// AI actors as holders (BallBehaviour.Ai.cs, docs/development/ai-fielders.md): the catch of the
// director's host, the hold as every client shows it, the release, and the catch geometry.
// Actor 3000015 is Home's SS (slot 15).
public partial class BallBehaviour
{
    private const int AiSsForTest = 3000015;

    [TsukimiTest]
    public void AnAiCatchIsPublishedAsItsActorsPossession()
    {
        VRCPlayerApi host = Mimic.Join();
        throwAim = null;
        _throwAimSearches = MaxThrowAimSearches;
        CatchByAi(15, new Vector3(3f, 1f, 20f), 25f, 100.0);
        Assert.AreEqual(1, aiCatchCount);
        Assert.AreEqual(HoldGlove, LocalHoldState());
        Assert.AreEqual(AiSsForTest, LocalHolderId());
        Assert.IsFalse(HeldLocally(), "nobody is the local holder of an AI hold");
        Assert.IsFalse(_pending, "the host owns the ball: published at once");
        Assert.AreEqual((byte)PossessionState, _kind);
        Assert.AreEqual(AiSsForTest, SyncedHolderId());
        Assert.AreEqual(host.playerId, _publisherId);
        Assert.IsTrue(HasConfirmedHold(), "a confirmed hold like a player's");
        Assert.AreEqual(AiSsForTest, ConfirmedHolderId());
        Assert.AreEqual(HoldGlove, ConfirmedHoldMode());
        Assert.AreEqual(1, catchEffectsRequested, "one catch effect, at once");
    }

    [TsukimiTest]
    public void AnAiCatchByAHostThatDoesNotOwnTheBallTakesOwnership()
    {
        VRCPlayerApi a = Mimic.Join();
        VRCPlayerApi host = Mimic.Join();
        Mimic.Become(host);
        throwAim = null;
        _throwAimSearches = MaxThrowAimSearches;
        Arrive(4, HitState, HoldFree, 0, a.playerId, 9.0);
        CatchByAi(15, new Vector3(3f, 1f, 20f), 25f, 10.0);
        Assert.IsTrue(Networking.IsOwner(host, gameObject), "the catch takes the ball as a player's does");
        Assert.AreEqual(host.playerId, _publisherId);
        Assert.AreEqual(5, _sequence);
        Assert.AreEqual(AiSsForTest, SyncedHolderId());
    }

    [TsukimiTest]
    public void EveryClientShowsAReceivedAiHoldAndNobodyDropsIt()
    {
        VRCPlayerApi a = Mimic.Join();
        VRCPlayerApi b = Mimic.Join();
        Mimic.Become(b);
        throwAim = null;
        _throwAimSearches = MaxThrowAimSearches;
        Arrive(4, PossessionState, HoldGlove, AiSsForTest, a.playerId, 9.0);
        Assert.AreEqual(HoldGlove, LocalHoldState());
        Assert.AreEqual(AiSsForTest, LocalHolderId());
        Assert.IsTrue(HasConfirmedHold());
        Assert.AreEqual(AiSsForTest, ConfirmedHolderId());
        // No glove is looked for and the holder is never taken for a player who left.
        _RetryHolderGlove();
        _CheckHolderPresent();
        Assert.AreEqual(HoldGlove, LocalHoldState(), "an AI actor never leaves");
        Assert.AreEqual(AiSsForTest, LocalHolderId());
        Assert.IsFalse(_pending, "nothing is published for it");
    }

    // Issue #60: an AI throw 45 ms after a recall split the views of the owner.
    [TsukimiTest]
    public void AnAiHolderDoesNotThrowABallThatAnotherPlayerRecalled()
    {
        VRCPlayerApi umpire = Mimic.Join();
        VRCPlayerApi host = Mimic.Join();
        Networking.SetOwner(host, gameObject);
        Mimic.Become(host);
        throwAim = null;
        _throwAimSearches = MaxThrowAimSearches;
        Vector3 from = new Vector3(3f, 1.5f, 20f);
        Vector3 velocity = new Vector3(20f, 4f, 0f);
        CatchByAi(15, new Vector3(3f, 1f, 20f), 25f, 100.0);
        Assert.IsTrue(FollowRecall(umpire));
        Assert.AreEqual(AiSsForTest, LocalHolderId(), "the hold stays shown until the possession arrives");
        Assert.IsFalse(AiRelease(AiSsForTest, from, velocity, Vector3.zero, 101.0));
        Assert.AreEqual(umpire.playerId, OwnerId());
        Assert.IsFalse(_pending);
        // The possession never arrived: the AI may throw again.
        _EndRecallWait();
        RetakeWaitPassesForTest();
        Assert.IsTrue(AiRelease(AiSsForTest, from, velocity, Vector3.zero, 102.0));
        Assert.AreEqual(host.playerId, OwnerId());
    }

    [TsukimiTest]
    public void OnlyTheHoldingActorReleasesTheBall()
    {
        VRCPlayerApi host = Mimic.Join();
        throwAim = null;
        _throwAimSearches = MaxThrowAimSearches;
        Vector3 from = new Vector3(3f, 1.5f, 20f);
        Vector3 velocity = new Vector3(20f, 4f, 0f);
        Assert.IsFalse(AiRelease(AiSsForTest, from, velocity, Vector3.zero, 100.0), "a free ball");
        CatchByAi(15, new Vector3(3f, 1f, 20f), 25f, 100.0);
        int sequence = _sequence;
        Assert.IsFalse(AiRelease(AiSsForTest + 1, from, velocity, Vector3.zero, 101.0), "another actor");
        Assert.IsFalse(AiRelease(host.playerId, from, velocity, Vector3.zero, 101.0), "a player is no AI actor");
        Assert.IsFalse(AiRelease(AiSsForTest, from, new Vector3(float.NaN, 0f, 0f), Vector3.zero, 101.0), "a broken launch");
        Assert.AreEqual(HoldGlove, LocalHoldState());
        Assert.IsTrue(AiRelease(AiSsForTest, from, velocity, Vector3.zero, 101.0));
        Assert.AreEqual(HoldFree, LocalHoldState());
        Assert.AreEqual((byte)ThrowState, _kind, "a throw, like a player's");
        Assert.AreEqual(sequence + 1, _sequence);
        Assert.AreEqual(velocity, _velocity);
        Assert.AreEqual(from, _position);
        Assert.IsFalse(HasConfirmedHold());
        Assert.IsFalse(AiRelease(AiSsForTest, from, velocity, Vector3.zero, 102.0), "released once");
    }

    [TsukimiTest]
    public void APlayerTakesTheBallFromAnAiOnlyByRecall()
    {
        VRCPlayerApi host = Mimic.Join();
        throwAim = null;
        _throwAimSearches = MaxThrowAimSearches;
        CatchByAi(15, new Vector3(3f, 1f, 20f), 25f, 100.0);
        Assert.IsTrue(RecallToLocalGlove(101.0), "the umpire's ball to the pitcher");
        Assert.AreEqual(host.playerId, LocalHolderId());
        Assert.AreEqual(host.playerId, SyncedHolderId());
        Assert.IsTrue(HeldLocally());
    }

    // Home's AI catcher (slot 11) 1.6 m behind the plate, offered a ball in play.
    private void CatcherForTest()
    {
        _aiFeet = new Vector3[AiPlanRules.SlotCount];
        for (int i = 0; i < _aiFeet.Length; i++) _aiFeet[i] = new Vector3(0f, 0f, 100f + 10f * i);
        _aiFeet[11] = new Vector3(0f, 0f, -1.6f);
        _aiCatchSlots = new int[] { 11 };
        _aiCatchRadius = 1f;
        _aiCatchShoulder = 1.5f;
        aiDirector.catchCount = 1;
        _flightGrounded = false;
    }

    // Issue #69: a late swing meets the ball behind the plate, within the AI catcher's reach.
    [TsukimiTest]
    public void AHitLeavingTheAiCatchersReachIsNotCaughtBeforeItLeftIt()
    {
        CatcherForTest();
        Vector3 contact = new Vector3(0.3f, 0.8f, -0.9f);
        MarkLeavingAi(contact, new Vector3(20f, 5f, 8f));
        Assert.AreEqual(-1, AiCatcher(contact));
        Assert.AreEqual(-1, AiCatcher(new Vector3(0.7f, 0.9f, -1f)), "never caught on the way out");
        Assert.AreEqual(-1, AiCatcher(new Vector3(2f, 1.2f, -0.4f)), "out of reach");
        Assert.AreEqual(11, AiCatcher(new Vector3(0.5f, 1.2f, -1.4f)), "a pop-up that comes back is caught");
    }

    [TsukimiTest]
    public void AFoulTipIntoTheAiCatcherIsCaught()
    {
        CatcherForTest();
        Vector3 contact = new Vector3(0.1f, 0.8f, -0.9f);
        MarkLeavingAi(contact, new Vector3(0f, 1f, -30f));
        Assert.AreEqual(11, AiCatcher(contact));
    }

    [TsukimiTest]
    public void AHitThatDropsWithinTheAiCatchersReachIsFieldedOffTheGround()
    {
        CatcherForTest();
        MarkLeavingAi(new Vector3(0.3f, 0.8f, -0.9f), new Vector3(1f, -4f, 0f));
        Assert.AreEqual(-1, AiCatcher(new Vector3(0.4f, 0.4f, -0.9f)));
        _flightGrounded = true;
        Assert.AreEqual(11, AiCatcher(new Vector3(0.5f, 0.05f, -0.9f)));
    }

    // The mark is of one flight: the AI's own throw starts within its reach too.
    [TsukimiTest]
    public void TheMarkEndsWithItsFlight()
    {
        CatcherForTest();
        Vector3 contact = new Vector3(0.3f, 0.8f, -0.9f);
        MarkLeavingAi(contact, new Vector3(20f, 5f, 8f));
        flightSequence++;
        Assert.AreEqual(11, AiCatcher(contact));
    }

    [TsukimiTest]
    public void APitchIsCaughtWhereItCrossesTheCatchPlane()
    {
        // The plane 1.2 m behind the plate, facing the way the pitch travels (-Z).
        Vector3 point = new Vector3(0f, 0f, -1.2f);
        Vector3 normal = new Vector3(0f, 0f, -1f);
        Vector3 crossing;
        Assert.IsFalse(PlaneCrossing(new Vector3(0.2f, 0.8f, 0.5f), new Vector3(0.2f, 0.78f, 0.1f), point, normal, out crossing), "still in front of it");
        Assert.IsTrue(PlaneCrossing(new Vector3(0.2f, 0.8f, -1f), new Vector3(0.2f, 0.76f, -1.4f), point, normal, out crossing));
        Assert.IsTrue(Mathf.Abs(crossing.z + 1.2f) < 0.0001f && Mathf.Abs(crossing.y - 0.78f) < 0.0001f && Mathf.Abs(crossing.x - 0.2f) < 0.0001f);
        Assert.IsFalse(PlaneCrossing(new Vector3(0.2f, 0.8f, -1.4f), new Vector3(0.2f, 0.8f, -1.8f), point, normal, out crossing), "already past it");
        Assert.IsFalse(PlaneCrossing(new Vector3(0.2f, 0.8f, -1.4f), new Vector3(0.2f, 0.8f, -1f), point, normal, out crossing), "a ball coming back is not a pitch to catch");
        // The catcher stands 1.6 m behind the plate: a pitch within its reach is caught, a wild one is not.
        Vector3 feet = new Vector3(0f, 0f, -1.6f);
        Assert.IsTrue(AiPlanRules.InReach(new Vector3(0.2f, 0.78f, -1.2f) - feet, 1f, 1.5f));
        Assert.IsFalse(AiPlanRules.InReach(new Vector3(1.2f, 0.78f, -1.2f) - feet, 1f, 1.5f), "wide");
        Assert.IsFalse(AiPlanRules.InReach(new Vector3(0f, 2.7f, -1.2f) - feet, 1f, 1.5f), "over its head");
    }

    [TsukimiTest]
    public void APredictedPathFliesBouncesLowerEachTimeAndRollsToAStop()
    {
        Vector3[] points = new Vector3[200];
        Vector3 gravity = new Vector3(0f, -9.81f, 0f);
        BallFlightState state = new BallFlightState();
        state.position = new Vector3(0f, 1f, 0f);
        state.velocity = new Vector3(0f, 6f, 20f);
        state.spin = Vector3.zero;
        int count = BallPathPrediction.Fill(points, 0.05f, gravity, state, 0.0366f, 0f, 0f, 1f, 0.5f, 0.5f, 0.35f, 0.23f, 0.8f, false, 0.02f);
        Assert.IsTrue(count > 40, "it goes on after landing");
        Assert.IsTrue((points[0] - state.position).magnitude < 0.0001f, "it starts where the ball is");
        // Without drag the first arc is a parabola: after 0.5 s, 10 m on and 1 + 3 - 1.226 m high.
        Assert.IsTrue(Mathf.Abs(points[10].z - 10f) < 0.05f && Mathf.Abs(points[10].y - 2.774f) < 0.1f);
        float firstPeak = 0f;
        float laterPeak = 0f;
        int landed = -1;
        for (int i = 0; i < count; i++)
        {
            Assert.IsTrue(points[i].y >= 0.0366f - 0.0001f, "never under the floor");
            Assert.IsTrue(i == 0 || points[i].z >= points[i - 1].z - 0.0001f, "never back");
            if (landed < 0 && i > 0 && points[i].y <= 0.0366f + 0.0001f) landed = i;
            if (landed < 0) firstPeak = Mathf.Max(firstPeak, points[i].y);
            else laterPeak = Mathf.Max(laterPeak, points[i].y);
        }
        Assert.IsTrue(landed > 20 && landed < 35, "about 1.4 s in the air");
        Assert.IsTrue(laterPeak < firstPeak * 0.5f, "a bounce is lower than the flight");
        Assert.IsTrue(points[count - 1].y <= 0.0366f + 0.0001f, "it ends on the ground");
        // A ball already rolling keeps its line, slows and ends once it has all but stopped.
        state.position = new Vector3(2f, 0.0366f, 5f);
        state.velocity = new Vector3(3f, 0f, 0f);
        count = BallPathPrediction.Fill(points, 0.05f, gravity, state, 0.0366f, 0f, 0f, 1f, 0.5f, 0.5f, 0.35f, 2f, 0.8f, true, 0.02f);
        Assert.IsTrue(count > 10 && count < 200, "it stops");
        Assert.IsTrue(Mathf.Abs(points[count - 1].z - 5f) < 0.0001f && points[count - 1].x > 3f && points[count - 1].x < 3.6f, "3 m/s decaying at 2 /s rolls about 1.5 m");
        Assert.IsTrue(points[2].x - points[1].x < points[1].x - points[0].x, "slowing");
    }

    // Issue #41: the predicted bounce is the ball's own ground bounce. Friction takes at most
    // friction x (1 + restitution) x the closing speed from the forward speed, and never more than
    // what makes the ball grip (2/7 of the slip of a ball without spin).
    [TsukimiTest]
    public void APredictedBounceLosesNoMoreForwardSpeedThanGripAllows()
    {
        Vector3[] points = new Vector3[8];
        Vector3 gravity = new Vector3(0f, -9.81f, 0f);
        BallFlightState state = new BallFlightState();
        state.position = new Vector3(0f, 0.2f, 0f);
        // A long hit coming down: 25 m/s forward, 20 m/s down (20.49 at the ground).
        state.velocity = new Vector3(0f, -20f, 25f);
        state.spin = Vector3.zero;
        int count = BallPathPrediction.Fill(points, 0.05f, gravity, state, 0.0366f, 0f, 0f, 1f, 0.4f, 0.3f, 0.35f, 0.23f, 0.8f, false, 0.02f);
        Assert.AreEqual(8, count);
        Assert.IsTrue(points[1].y <= 0.0366f + 0.0001f, "the first step lands");
        float forward = (points[2].z - points[1].z) / 0.05f;
        Assert.IsTrue(Mathf.Abs(forward - 25f * 5f / 7f) < 0.02f, "the ball grips: 5/7 of 25 m/s is left, not 25 - 0.35 x 1.3 x 20.49");
        float rise = points[2].y - points[1].y;
        Assert.IsTrue(rise > 0.27f && rise < 0.30f, "restitution 0.3: 6.15 m/s up");
        // A liner: 30 m/s forward, 8 m/s down (8.49 at the ground). The friction limit is reached first.
        state.velocity = new Vector3(0f, -8f, 30f);
        count = BallPathPrediction.Fill(points, 0.05f, gravity, state, 0.0366f, 0f, 0f, 1f, 0.4f, 0.3f, 0.35f, 0.23f, 0.8f, false, 0.02f);
        forward = (points[2].z - points[1].z) / 0.05f;
        Assert.IsTrue(Mathf.Abs(forward - (30f - 0.35f * 1.3f * 8.4905f)) < 0.02f, "sliding: the friction limit");
    }

    // Issue #113: the prediction's longer steps put a high fly 0.4 to 0.6 m too low where it comes
    // down. The ball itself flies here as its Rigidbody does, 90 steps a second; a fielder waits
    // where the AI director sends it, whatever moment of the flight it decides at.
    [TsukimiTest(maxSteps: 60000000)]
    public void AFielderWaitingUnderAPredictedFlyReachesItWheneverItWasPredicted()
    {
        Vector3[] points = new Vector3[200];
        Vector3 gravity = new Vector3(0f, -9.81f, 0f);
        float dt = 1f / 90f;
        float[] speeds = { 30f, 38f, 48f };
        float[] angles = { 42f, 40f, 54f };
        float shortest = 9f;
        float longest = 0f;
        for (int fly = 0; fly < 3; fly++)
        {
            BallFlightState start = new BallFlightState();
            start.position = new Vector3(0f, 1f, 0f);
            float a = angles[fly] * Mathf.Deg2Rad;
            start.velocity = new Vector3(0f, Mathf.Sin(a), Mathf.Cos(a)) * speeds[fly];
            start.spin = new Vector3(-150f, 0f, 0f);
            // The flight until it is on the ground.
            Vector3[] flown = new Vector3[800];
            BallFlightState[] states = new BallFlightState[9];
            BallFlightState state = start;
            int landed = 0;
            for (int i = 0; i < 800 && state.position.y > 0.0366f; i++)
            {
                if (i < 9) states[i] = state;
                flown[i] = state.position;
                landed = i;
                state = BallFlightModel.AdvanceDecayingSpin(state, state.spin, gravity, 0.00622f, 0.00055f, dt, dt, 5f);
            }
            shortest = Mathf.Min(shortest, landed * dt);
            longest = Mathf.Max(longest, landed * dt);
            for (int first = 0; first < 9; first++)
            {
                int count = BallPathPrediction.Fill(points, 0.05f, gravity, states[first], 0.0366f, 0.00622f, 0.00055f, 5f, 0.4f, 0.3f, 0.35f, 0.23f, 0.8f, false, dt);
                int index = 40;
                while (points[index].y > 2.5f) index += 2;
                // A sample is 4.5 steps of the ball: the height between two of its steps.
                float at = first + index * 4.5f;
                int whole = (int)at;
                float actual = Mathf.Lerp(flown[whole].y, flown[whole + 1].y, at - whole);
                if (points[index].y > 0.1f && whole + 1 <= landed)
                    Assert.IsTrue(Mathf.Abs(actual - points[index].y) < 0.03f, "the height it is predicted at");
                int drop = AiPlanRules.DropIndex(points, index, count, 1.5f, 2.5f);
                Vector3 feet = AiPlanRules.PointAtHeight(points, drop, 1.5f);
                feet.y = 0f;
                bool caught = false;
                for (int i = first; i <= landed && !caught; i++) caught = AiPlanRules.InReach(flown[i] - feet, 1f, 1.5f);
                Assert.IsTrue(caught, "within reach");
            }
        }
        Assert.IsTrue(shortest > 4f && shortest < 4.5f && longest > 6.5f && longest < 7f, "flies of 4 to 7 s");
    }
}
