using Tsukimi;
using UnityEngine;

// The width of the follow shots, from widths and positions written by hand.
public partial class BroadcastDirectorBehaviour
{
    // C2Follow on air and settled at a width.
    private void Settled(float width)
    {
        StartWidth(ShotC2Follow);
        for (int i = 0; i < 11; i++) WidthStep(width, 0.1f);
    }

    [TsukimiTest]
    public void TheWidthFollowsForASecondAfterTheCutAndThenHolds()
    {
        StartWidth(ShotC2Follow);
        WidthStep(0.3f, 0.1f);
        WidthStep(0.2f, 0.1f);
        Assert.IsTrue(Near(0.2f, _width, 0.0001f), "the entry zoom");
        Settled(0.2f);
        // A throw leaves the fielder and is caught: the width stays.
        for (int i = 0; i < 10; i++) WidthStep(0.29f, 0.1f);
        Assert.IsTrue(Near(0.2f, _width, 0.0001f), "a throw does not widen it");
        for (int i = 0; i < 30; i++) WidthStep(0.12f, 0.1f);
        Assert.IsTrue(Near(0.2f, _width, 0.0001f), "a catch does not narrow it");
    }

    [TsukimiTest]
    public void TheWidthOpensAtOnceWhenTheBallNeedsClearlyMore()
    {
        Settled(0.12f);
        WidthStep(0.17f, 0.1f);
        Assert.IsTrue(Near(0.12f, _width, 0.0001f));
        WidthStep(0.19f, 0.1f);
        Assert.IsTrue(Near(0.19f, _width, 0.0001f));
    }

    [TsukimiTest]
    public void TheWidthNarrowsOnlyAfterAWhile()
    {
        Settled(0.3f);
        for (int i = 0; i < 14; i++) WidthStep(0.12f, 0.1f);
        Assert.IsTrue(Near(0.3f, _width, 0.0001f));
        // Wide for a moment: the wait starts again.
        WidthStep(0.25f, 0.1f);
        for (int i = 0; i < 14; i++) WidthStep(0.12f, 0.1f);
        Assert.IsTrue(Near(0.3f, _width, 0.0001f));
        for (int i = 0; i < 2; i++) WidthStep(0.12f, 0.1f);
        Assert.IsTrue(Near(0.12f, _width, 0.0001f));
    }

    [TsukimiTest]
    public void TheWidthStaysWithinTheShotsLimits()
    {
        StartWidth(ShotC2Follow);
        WidthStep(0.01f, 0.1f);
        Assert.IsTrue(Near(0.1051f, _width, 0.0001f), "12 degrees");
        WidthStep(2f, 0.1f);
        Assert.IsTrue(Near(0.3153f, _width, 0.0001f), "35 degrees");
        StartWidth(ShotC5Follow);
        WidthStep(2f, 0.1f);
        Assert.IsTrue(Near(0.3640f, _width, 0.0001f), "40 degrees");
    }

    [TsukimiTest]
    public void TheWidthTakesInTheBallAndTheFielder()
    {
        // 50 m from the ball, the fielder 6 m to its side and 10 m above it (the lead on the ball).
        Vector3 camera = new Vector3(0f, 0f, 50f);
        Vector3 at = Vector3.zero;
        StartWidth(ShotC2Follow);
        _inKey = 4;
        _focusPoint = new Vector3(6f, 10f, 0f);
        _leadPoint = at;
        FrameWidth(camera, at, false, 0.1f);
        Assert.IsTrue(Near(0.1051f, _width, 0.0001f), "the ball alone: the narrowest");
        FrameWidth(camera, at, true, 0.1f);
        // From 1 m below the ball to 0.5 m above the fielder.
        Assert.IsTrue(Near(11.5f / 50f * 0.5f / FollowFill, _width, 0.0001f));
        Assert.IsTrue(Near(4.75f / 50f, (_bottom + _top) * 0.5f, 0.0001f), "the middle of both");
    }
}
