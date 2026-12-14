using Tsukimi;
using UnityEngine;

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

    [TsukimiTest]
    public void TheAutosaveWaitStartsStopsAndRestarts()
    {
        Assert.IsTrue(AutosaveRestarts(false, 2, 1f, 2, 1f), "not running (just released, or a first valid change): start");
        Assert.IsFalse(AutosaveRestarts(true, 2, 1f, 2, 1f), "other glove news keep the wait");
        Assert.IsTrue(AutosaveRestarts(true, 2, 1.05f, 2, 1f), "a size change starts it again");
        Assert.IsTrue(AutosaveRestarts(true, 1, 1f, 2, 1f), "a hand change starts it again");
    }

    [TsukimiTest]
    public void TheLastSecondsAreCountedDown()
    {
        Assert.AreEqual("", CountdownText(25.0, 10.0, 5f), "before the countdown");
        Assert.AreEqual("Saving in 5s", CountdownText(25.0, 20.0, 5f));
        Assert.AreEqual("Saving in 3s", CountdownText(25.0, 22.5, 5f));
        Assert.AreEqual("", CountdownText(0.0, 22.5, 5f), "no wait");
        Assert.IsTrue(Mathf.Abs(TickDelay(25.0, 10.0, 5f) - 10f) < 0.0001f, "first tick at the countdown");
        Assert.IsTrue(Mathf.Abs(TickDelay(25.0, 22.5, 5f) - 0.5f) < 0.0001f, "then at each whole second");
        Assert.IsTrue(Mathf.Abs(TickDelay(25.0, 20.0, 5f) - 1f) < 0.0001f);
        Assert.AreEqual(0f, TickDelay(25.0, 25.0, 5f), "due: save now");
    }
}
