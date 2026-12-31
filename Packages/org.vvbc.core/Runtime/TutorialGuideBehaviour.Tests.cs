using Tsukimi;

public partial class TutorialGuideBehaviour
{
    [TsukimiTest]
    public void TheWayIsOpenUntilTheSavedDataIsRead()
    {
        Assert.IsFalse(IsShown());
        Restore(0, 0);
        Assert.IsTrue(IsShown(), "a first visit");
    }

    [TsukimiTest]
    public void OnlyTheWholePerkLessonCounts()
    {
        Restore(0, 1 + 4);
        Assert.IsTrue(IsShown(), "one of its steps is open");
    }

    [TsukimiTest]
    public void NotShownAgainAfterTheTutorial()
    {
        Restore(0, 7);
        Assert.IsFalse(IsShown());
    }

    [TsukimiTest]
    public void NotShownAgainAfterSkip()
    {
        Restore(1, 0);
        Assert.IsFalse(IsShown());
    }

    // What _Skip and _OnTutorialFinished do before they save (PlayerData is not modelled here; the
    // ClientSim test F0_S1_Tutorial_GuideBoard covers the saved choice).
    [TsukimiTest]
    public void ClosingOpensTheWayOnce()
    {
        Restore(0, 0);
        Assert.IsTrue(Close(), "the first time is saved");
        Assert.IsFalse(IsShown());
        Assert.IsFalse(Close(), "nothing to save again");
    }

    [TsukimiTest]
    public void TheMarkFollowsTheLanguageAndKeepsTheBoard()
    {
        Restore(0, 0);
        ShowLanguage(VVBC.Menu.MenuLanguageBehaviour.Japanese);
        Assert.AreEqual(0, ShownFlag());
        ShowLanguage(VVBC.Menu.MenuLanguageBehaviour.English);
        Assert.AreEqual(1, ShownFlag());
        ShowLanguage(VVBC.Menu.MenuLanguageBehaviour.Korean);
        Assert.AreEqual(2, ShownFlag());
        Assert.IsTrue(IsShown(), "choosing a language does not close the board");
    }
}
