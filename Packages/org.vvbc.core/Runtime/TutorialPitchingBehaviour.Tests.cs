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
    public void TheMarkPointsAtTheMoundThenAtThePlateUntilItIsHeld()
    {
        Assert.AreEqual(MarkMound, MarkFor(false, false, false), "off the mound");
        Assert.AreEqual(MarkPlate, MarkFor(true, true, false), "on it, and the plate can be grabbed");
        Assert.AreEqual(MarkNone, MarkFor(true, true, true), "in the hand");
        Assert.AreEqual(MarkNone, MarkFor(true, false, false), "nothing to grab: the ball in the hand, or no glove");
        Assert.AreEqual(MarkNone, MarkFor(false, true, true), "held while stepping off");
    }

    [TsukimiTest]
    public void ATypeIsNamedWithoutItsCode()
    {
        Assert.AreEqual("Sweeper", TypeName(PitchType.Sweeper));
        Assert.AreEqual("4-Seam", TypeName(PitchType.FourSeam));
        _perks = null;
        Assert.AreEqual(PitchType.Sweeper, TargetType(), "before the player's own types are known");
    }

    [TsukimiTest]
    public void ThreeGoodPalmsOrEnoughPitchesEndTheBreakingBall()
    {
        Assert.IsFalse(CountBreaking(true));
        Assert.IsFalse(CountBreaking(false));
        Assert.IsFalse(CountBreaking(true));
        Assert.IsTrue(CountBreaking(true), "three good ones, not in a row");
        _thrown = 0;
        _good = 0;
        for (int i = 1; i < EnoughPitches; i++) Assert.IsFalse(CountBreaking(false));
        Assert.IsTrue(CountBreaking(false), "nobody is kept here for good");
    }

    [TsukimiTest]
    public void OnlyBadPalmsInARowCallForTheHint()
    {
        CountBreaking(false);
        CountBreaking(false);
        Assert.AreEqual(2, _fails);
        CountBreaking(true);
        Assert.AreEqual(0, _fails);
        for (int i = 0; i < HintAfter; i++) CountBreaking(false);
        Assert.AreEqual(HintAfter, _fails);
    }

    [TsukimiTest]
    public void ThePalmIsPutRightBeforeTheTiming()
    {
        Assert.AreEqual(CausePalm, Cause(false, false, ReleasePlateMath.TimingEarly));
        Assert.AreEqual(CausePalmUp, Cause(false, true, ReleasePlateMath.TimingIdeal));
        Assert.AreEqual(CauseEarly, Cause(true, false, ReleasePlateMath.TimingEarly));
        Assert.AreEqual(CauseLate, Cause(true, false, ReleasePlateMath.TimingAuto), "held too long");
        Assert.AreEqual(CauseLate, Cause(true, false, ReleasePlateMath.TimingLate));
        Assert.AreEqual(CauseNone, Cause(true, false, ReleasePlateMath.TimingIdeal));
    }

    // Twists are positive to the throwing arm's side for both hands, and so are the words.
    [TsukimiTest]
    public void ThePalmIsToldByTheBodysSides()
    {
        Assert.AreEqual(string.Format(texts[TextPalmTurn], 60, texts[TextSideGlove]), PalmAsk(true, -60f), "a sweeper");
        Assert.AreEqual(string.Format(texts[TextPalmTurn], 30, texts[TextSideArm]), PalmAsk(true, 30f), "a changeup");
        Assert.AreEqual(texts[TextPalmFront], PalmAsk(true, 0f), "a splitter");
        Assert.AreEqual(texts[TextPalmAny], PalmAsk(false, 0f), "a 4-seam");
        Assert.AreEqual(string.Format(texts[TextPalmFix], 40, texts[TextSideGlove]), PalmFix(TextPalmFix, 41f), "too far to the arm's side");
        Assert.AreEqual(string.Format(texts[TextPalmFix], 50, texts[TextSideArm]), PalmFix(TextPalmFix, -48f), "too far to the glove's side");
    }
}
