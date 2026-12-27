using Tsukimi;
using UnityEngine;

// The settings, the distances and the main field rule. PlayerData, the shader globals and the
// balls' renderers are not modelled here (the stored values are not read before OnPlayerRestored,
// and the globals are written from Start on).
public partial class BallVisibilitySettingsBehaviour
{
    [TsukimiTest]
    public void DefaultsArePathOffEnlargementOnMarkerOnOutlineOnUnlitOff()
    {
        Assert.IsFalse(PathEnabled());
        Assert.IsTrue(EnlargeEnabled());
        Assert.IsTrue(MarkerEnabled());
        Assert.IsTrue(OutlineEnabled());
        Assert.IsFalse(UnlitEnabled());
        Assert.IsFalse(ZoneBorderEnabled(), "the frame keeps its look until the player adds the border");
        Assert.AreEqual(20f, EnlargeDistance());
        Assert.AreEqual(25f, MarkerDistance());
        Assert.AreEqual(15f, OutlineDistance());
        Assert.AreEqual(0.05f, OutlineWidth());
    }

    [TsukimiTest]
    public void SettingsChangeOnlyTheirOwnValue()
    {
        SetMarker(false);
        Assert.IsFalse(MarkerEnabled());
        Assert.IsFalse(PathEnabled());
        SetPath(true);
        Assert.IsTrue(PathEnabled());
        Assert.IsTrue(EnlargeEnabled());
        SetEnlarge(false);
        Assert.IsFalse(EnlargeEnabled());
        SetOutline(false);
        Assert.IsFalse(OutlineEnabled());
        SetUnlit(true);
        Assert.IsTrue(UnlitEnabled());
        Assert.IsFalse(ZoneBorderEnabled());
        SetZoneBorder(true);
        Assert.IsTrue(ZoneBorderEnabled() && UnlitEnabled());
        Assert.IsFalse(MarkerEnabled());
        Assert.IsTrue(PathEnabled());
    }

    [TsukimiTest]
    public void DistancesAreWholeMetresWithinTheirRanges()
    {
        SetEnlargeDistance(33.4f);
        Assert.AreEqual(33f, EnlargeDistance());
        SetEnlargeDistance(0f);
        Assert.AreEqual(5f, EnlargeDistance(), "enlargement starts at 5 m at the nearest");
        SetMarkerDistance(0f);
        Assert.AreEqual(0f, MarkerDistance());
        SetMarkerDistance(90f);
        Assert.AreEqual(60f, MarkerDistance());
        SetOutlineDistance(-3f);
        Assert.AreEqual(0f, OutlineDistance());
        SetOutlineDistance(41.6f);
        Assert.AreEqual(42f, OutlineDistance());
        Assert.AreEqual(5f, EnlargeDistance(), "each slider changes only its own distance");
        Assert.AreEqual("42 m", DistanceText(OutlineDistance()));
    }

    [TsukimiTest]
    public void OutlineWidthIsInStepsOfAHalfHundredthOfADegreeWithinItsRange()
    {
        SetOutlineWidth(0.0234f);
        Assert.IsTrue(Mathf.Abs(OutlineWidth() - 0.025f) < 0.0001f);
        SetOutlineWidth(0.0212f);
        Assert.IsTrue(Mathf.Abs(OutlineWidth() - 0.02f) < 0.0001f);
        SetOutlineWidth(0f);
        Assert.AreEqual(0.01f, OutlineWidth(), "the thinnest outline");
        SetOutlineWidth(0.5f);
        Assert.AreEqual(0.2f, OutlineWidth(), "a width saved by an older build is clamped");
        Assert.AreEqual(15f, OutlineDistance(), "the width changes only the width");
        Assert.AreEqual("0.200 deg", WidthText(0.2f));
        Assert.AreEqual("0.010 deg", WidthText(0.01f));
        Assert.AreEqual("0.050 deg", WidthText(0.05f));
        Assert.AreEqual("0.125 deg", WidthText(0.125f));
    }

    [TsukimiTest]
    public void TheMainFieldBallGetsTheAidsAndAnyOtherBallNone()
    {
        BallBehaviour ball = mainFieldBall;
        Assert.IsTrue(ball != null, "the test places a default ball");
        Assert.IsFalse(IsMainFieldBall(null));
        Assert.IsTrue(IsMainFieldBall(ball));
        SetPath(true);
        SetOutlineDistance(30f);
        SetEnlargeDistance(12f);
        RegisterBall(ball);
        Assert.AreEqual(1, RegisteredBallCount());
        Assert.IsTrue(ball.ShowsPath());
        Assert.IsTrue(ball.ShowsMarker());
        Assert.IsTrue(ball.ShowsOutline());
        Assert.IsTrue(ball.Enlarges());
        Assert.AreEqual(12f, ball.enlargeStartDistance);
        SetEnlarge(false);
        Assert.IsFalse(ball.Enlarges(), "a change is pushed to registered balls");
        SetEnlarge(true);
        mainFieldBall = null;
        SetMarker(false);
        Assert.IsFalse(ball.ShowsPath(), "not the main field's ball: every aid off");
        Assert.IsFalse(ball.Enlarges());
        Assert.IsFalse(ball.ShowsMarker());
        Assert.IsFalse(ball.ShowsOutline());
        RegisterBall(ball);
        Assert.AreEqual(1, RegisteredBallCount(), "registered once");
    }

    [TsukimiTest]
    public void NullBallIsNotRegistered()
    {
        RegisterBall(null);
        Assert.AreEqual(0, RegisteredBallCount());
    }
}
