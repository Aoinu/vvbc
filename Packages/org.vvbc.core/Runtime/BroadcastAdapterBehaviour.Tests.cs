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
}
