using Tsukimi;

public partial class TutorialPitchingBehaviour
{
    [TsukimiTest]
    public void TheZoneIsNumberedAsThePitcherSeesIt()
    {
        // h is to the catcher's right: the pitcher's left.
        Assert.AreEqual(1, ZoneCell(0.2f, 1.1f, 0.45f, 0.5f, 1.2f));
        Assert.AreEqual(3, ZoneCell(-0.2f, 1.1f, 0.45f, 0.5f, 1.2f));
        Assert.AreEqual(5, ZoneCell(0f, 0.85f, 0.45f, 0.5f, 1.2f));
        Assert.AreEqual(7, ZoneCell(0.2f, 0.55f, 0.45f, 0.5f, 1.2f));
        Assert.AreEqual(9, ZoneCell(-0.2f, 0.55f, 0.45f, 0.5f, 1.2f));
        Assert.AreEqual(0, ZoneCell(0.3f, 0.85f, 0.45f, 0.5f, 1.2f), "outside");
        Assert.AreEqual(0, ZoneCell(0f, 1.3f, 0.45f, 0.5f, 1.2f), "high");
        Assert.AreEqual(0, ZoneCell(0f, 0.4f, 0.45f, 0.5f, 1.2f), "low");
    }

    [TsukimiTest]
    public void ATypeIsNamedWithoutItsCode()
    {
        Assert.AreEqual("Sweeper", TypeName(PitchType.Sweeper));
        Assert.AreEqual("4-seam", TypeName(PitchType.FourSeam));
        _perks = null;
        Assert.AreEqual(PitchType.Sweeper, TargetType(), "before the player's own types are known");
    }
}
