using Tsukimi;

public partial class TutorialFieldingBehaviour
{
    // Whether the grip is held for a base or for a player follows the player's own setting.
    [TsukimiTest]
    public void ThePagesOfTheTwoThrowsFollowTheGripSetting()
    {
        settings.throwAim.invertTargetMode = false;
        Assert.AreEqual(PageBase, PageOf(StepBase));
        Assert.AreEqual(PagePlayer, PageOf(StepPlayer));
        settings.throwAim.invertTargetMode = true;
        Assert.AreEqual(PageBaseHeld, PageOf(StepBase));
        Assert.AreEqual(PagePlayerFree, PageOf(StepPlayer));
        settings = null;
        Assert.AreEqual(PageBase, PageOf(StepBase), "without a field: the standard way");
        Assert.AreEqual(PageGlove, PageOf(StepGlove));
        Assert.AreEqual(PageCatch, PageOf(StepCatch));
    }

    [TsukimiTest]
    public void AReasonIsShownAfterTheSecondMissAndNamesTheGrip()
    {
        texts = new string[32];
        for (int i = 0; i < texts.Length; i++) texts[i] = "t" + i;
        settings.throwAim.invertTargetMode = false;
        panel.step = StepBase;
        for (int i = 1; i < HintAfter; i++) Bad(TextHintRelease);
        Assert.AreEqual("", panel.Hint(), "not at the first miss");
        Bad(TextHintRelease);
        Assert.AreEqual("t" + TextHintRelease, panel.Hint(), "a base: the grip is let go");
        panel.step = StepPlayer;
        Bad(TextHintRelease);
        Assert.AreEqual("t" + TextHintHold, panel.Hint(), "a player: the grip is held");
        settings.throwAim.invertTargetMode = true;
        Bad(TextHintRelease);
        Assert.AreEqual("t" + TextHintRelease, panel.Hint(), "inverted: let go for a player");
        Good("80 km/h");
        Assert.AreEqual(0, _fails);
    }
}
