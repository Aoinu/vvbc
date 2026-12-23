using Tsukimi;

// BroadcastAdapterBehaviour: what the broadcast asks of the ball reaches it.
public partial class BroadcastAdapterBehaviour
{
    [TsukimiTest]
    public void TheEnlargementSuspensionReachesTheBall()
    {
        SuspendBallEnlargement(true);
        bool suspended = ball.EnlargementSuspended();
        Assert.IsTrue(suspended, "suspended while the broadcast runs");
        SuspendBallEnlargement(false);
        bool lifted = ball.EnlargementSuspended();
        Assert.IsFalse(lifted, "lifted when it stops");
    }

    [TsukimiTest]
    public void AnOutIsAskedForOnlyOnceItWasCountedAfterTheBatterWasUp()
    {
        Assert.IsFalse(EndedBatterMayBeOut(3, 5, 0, 2));
        // A runner is out while he is up, then he walks: not his out.
        Assert.IsFalse(EndedBatterMayBeOut(3, 5, 1, 2));
        Assert.IsFalse(EndedBatterMayBeOut(4, 6, 1, 2));
        Assert.AreEqual(3, _endedBatter);
        // The next one strikes out for the third out: nobody is up, the id stays.
        Assert.IsTrue(EndedBatterMayBeOut(0, 6, 3, 2));
        Assert.AreEqual(4, _endedBatter);
        Assert.AreEqual(6, _endedPa);
        // Known now: not asked again, also after the half inning ended.
        outPlateAppearance = 6;
        Assert.IsFalse(EndedBatterMayBeOut(8, 7, 0, 3));
        // A new match counts from the start.
        Assert.IsFalse(EndedBatterMayBeOut(8, 1, 0, 2));
        Assert.AreEqual(0, outPlateAppearance);
    }
}
