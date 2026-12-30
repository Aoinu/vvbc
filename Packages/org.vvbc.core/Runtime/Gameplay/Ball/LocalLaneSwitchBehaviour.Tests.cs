using Tsukimi;

public partial class LocalLaneSwitchBehaviour
{
    [TsukimiTest]
    public void AnOffPracticeOffersToStart()
    {
        Mimic.Join();
        _OnLaneStateChanged();
        Assert.AreEqual("Start batting practice", InteractionText);
    }

    [TsukimiTest]
    public void WithoutALaneTheSwitchStaysOff()
    {
        Mimic.Join();
        lane = null;
        Interact();
        _OnLaneStateChanged();
        Assert.AreEqual("Start batting practice", InteractionText);
    }

    [TsukimiTest]
    public void PressingTurnsItsPracticeOnAndOff()
    {
        Mimic.Join();
        state = LocalLaneBehaviour.StatePitching;
        Interact();
        Assert.AreEqual(LocalLaneBehaviour.StatePitching, lane.State());
        _OnLaneStateChanged();
        Assert.AreEqual("Stop pitching practice", InteractionText);
        Interact();
        Assert.AreEqual(LocalLaneBehaviour.StateOff, lane.State());
        _OnLaneStateChanged();
        Assert.AreEqual("Start pitching practice", InteractionText);
    }
}
