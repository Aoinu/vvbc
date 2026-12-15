using Tsukimi;
using UnityEngine;

public partial class BallPhantomBehaviour
{
    private bool Same(Color a, Color b) { return a.r == b.r && a.g == b.g && a.b == b.b && a.a == b.a; }

    [TsukimiTest]
    public void ResultColourFollowsTheBattersPitchResult()
    {
        Assert.IsTrue(Same(ResultColor(true, false, false), strikeColor), "in the zone, taken: yellow");
        Assert.IsTrue(Same(ResultColor(true, true, false), strikeColor), "in the zone, swung at: still yellow");
        Assert.IsTrue(Same(ResultColor(false, false, false), ballColor), "outside, taken: green");
        Assert.IsTrue(Same(ResultColor(false, true, false), swingColor), "outside, swung at: orange");
        Assert.IsTrue(Same(ResultColor(true, true, true), contactColor), "contact in the zone: blue");
        Assert.IsTrue(Same(ResultColor(false, true, true), contactColor), "contact outside the zone: blue");
    }
}
