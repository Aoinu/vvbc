using Tsukimi;

public partial class ManualPitchPanelBehaviour
{
    [TsukimiTest]
    public void TheMoundButtonsStepThroughTheListAndWrapAround()
    {
        Assert.AreEqual(0, NextIndex(-1, 1, 5), "nothing selected yet: the first");
        Assert.AreEqual(1, NextIndex(0, 1, 5));
        Assert.AreEqual(0, NextIndex(4, 1, 5), "past the last: the first");
        Assert.AreEqual(4, NextIndex(0, -1, 5), "before the first: the last");
        Assert.AreEqual(-1, NextIndex(0, 1, 0), "no mounds");
    }

    [TsukimiTest]
    public void AHiddenPageKeepsItsMoundAndDrawsWhenShown()
    {
        _OnPageHidden();
        Assert.IsFalse(IsVisible());
        Refresh();
        _OnPageShown();
        Assert.IsTrue(IsVisible());
        Assert.AreEqual(-1, SelectedMound(), "no mounds listed: nothing is selected");
    }
}
