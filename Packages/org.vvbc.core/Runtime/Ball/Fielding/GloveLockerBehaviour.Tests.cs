using Tsukimi;

public partial class GloveLockerBehaviour
{
    [TsukimiTest]
    public void TheMenuPageStopsAndResumesDrawing()
    {
        Assert.IsTrue(IsVisible(), "a standalone locker always draws");
        _OnPageHidden();
        Assert.IsFalse(IsVisible());
        OnGloveChanged();
        _OnPageShown();
        Assert.IsTrue(IsVisible());
    }
}
