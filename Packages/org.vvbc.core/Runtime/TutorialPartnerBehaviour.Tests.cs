using Tsukimi;
using UnityEngine;

public partial class TutorialPartnerBehaviour
{
    [TsukimiTest]
    public void AFastBallIsCaughtBetweenTwoFrames()
    {
        Vector3 feet = new Vector3(0f, 0f, 10f);
        Assert.IsTrue(Reached(new Vector3(0f, 1.2f, 8f), new Vector3(0f, 1.2f, 12f), feet, 1.1f, 1.45f), "past the partner in one frame");
        Assert.IsFalse(Reached(new Vector3(0f, 1.2f, 4f), new Vector3(0f, 1.2f, 8f), feet, 1.1f, 1.45f), "not there yet");
        Assert.IsFalse(Reached(new Vector3(3f, 1.2f, 8f), new Vector3(3f, 1.2f, 12f), feet, 1.1f, 1.45f), "wide");
        Assert.IsTrue(Reached(new Vector3(0f, 1.2f, 10f), new Vector3(0f, 1.2f, 10f), feet, 1.1f, 1.45f), "a ball at rest in reach");
    }

    // Flown as the ball flies: with its drag, step by step.
    private static float MissOf(Vector3 from, Vector3 to, float drag)
    {
        Vector3 velocity = TossVelocity(from, to, 14f, drag, 9.81f);
        Vector3 at = from;
        float nearest = 100f;
        for (int i = 0; i < 300; i++)
        {
            velocity += (Vector3.down * 9.81f - velocity * (velocity.magnitude * drag)) * 0.005f;
            at += velocity * 0.005f;
            nearest = Mathf.Min(nearest, (at - to).magnitude);
        }
        return nearest;
    }

    [TsukimiTest]
    public void TheTossArrivesAtTheChest()
    {
        Vector3 from = new Vector3(0f, 1.2f, 0f);
        Assert.IsTrue(MissOf(from, new Vector3(0f, 1.3f, 10f), 0.00622f) < 0.1f);
        Assert.IsTrue(MissOf(from, new Vector3(1f, 0.8f, 10f), 0.00622f) < 0.1f, "a short player");
        Assert.IsTrue(MissOf(from, new Vector3(0f, 1.3f, 10f), 0f) < 0.1f, "without drag");
    }
}
