// Harness seam: the entry points FollowBall uses for a pitch of the main ball, without the ball.
public partial class PracticeGameStateBehaviour
{
    // The play so far is committed, the pitch's own play begins and is published.
    public void PerfPitch(int pitcher, int number, double release, int batter)
    {
        if (StartForPitch(pitcher, number, release, batter)) Publish();
    }

    // The play of a pitch as the host sends it, for this client to receive (OnDeserialization).
    public void PerfPack(int pitcher, int number, double release, int batter)
    {
        StartForPitch(pitcher, number, release, batter);
        PackWire();
    }

    // The network event of a received state (T# cannot call OnDeserialization of another Behaviour).
    public void PerfArrive() { OnDeserialization(); }

    // The notice of a Publish on its own.
    public void PerfNotify() { NotifyChanged(); }
}
