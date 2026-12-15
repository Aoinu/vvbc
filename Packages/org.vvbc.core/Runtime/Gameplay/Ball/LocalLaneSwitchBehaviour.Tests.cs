using Tsukimi;

public partial class LocalLaneSwitchBehaviour
{
    [TsukimiTest]
    public void AnOffPracticeOffersToStart()
    {
        Mimic.Join();
        _OnLaneStateChanged();
        Assert.AreEqual("Start Batting Practice", InteractionText);
    }

    [TsukimiTest]
    public void WithoutALaneTheSwitchStaysOff()
    {
        Mimic.Join();
        lane = null;
        Interact();
        _OnLaneStateChanged();
        Assert.AreEqual("Start Batting Practice", InteractionText);
    }

    [TsukimiTest]
    public void PressingTurnsItsPracticeOnAndOff()
    {
        Mimic.Join();
        state = LocalLaneBehaviour.StatePitching;
        practiceName = "Pitching Practice";
        Interact();
        Assert.AreEqual(LocalLaneBehaviour.StatePitching, lane.State());
        _OnLaneStateChanged();
        Assert.AreEqual("End Pitching Practice", InteractionText);
        Interact();
        Assert.AreEqual(LocalLaneBehaviour.StateOff, lane.State());
        _OnLaneStateChanged();
        Assert.AreEqual("Start Pitching Practice", InteractionText);
    }
}
