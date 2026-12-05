using Tsukimi;

// The defense's catcher for player throw targets. The match and roster answers are passed in
// (CatcherAt), as CatcherPlayerId reads them. Runtime-root program: no Mimic.
public partial class CatcherAdapterBehaviour
{
    private const int Home = RosterRules.TeamHome;

    [TsukimiTest]
    public void WhileDeadTheCurrentRosterNamesTheCatcher()
    {
        Assert.AreEqual(7, CatcherAt(true, Home, false, 0, true, 7));
        Assert.AreEqual(0, CatcherAt(true, Home, false, 0, true, 0), "no catcher registered");
        Assert.AreEqual(0, CatcherAt(true, Home, false, 0, true, RosterRules.InvalidQuery), "an invalid query is no catcher");
        Assert.AreEqual(0, CatcherAt(true, Home, false, 0, false, 7), "the roster is not ready");
    }

    [TsukimiTest]
    public void WhileLiveThePlaysSnapshotNamesTheCatcher()
    {
        Assert.AreEqual(5, CatcherAt(true, Home, true, 5, false, 0));
        Assert.AreEqual(5, CatcherAt(true, Home, true, 5, true, 7), "the snapshot wins over a roster change during the play");
        Assert.AreEqual(0, CatcherAt(true, Home, true, 0, true, 7), "no catcher in the snapshot");
    }

    [TsukimiTest]
    public void NothingIsKnownBeforeTheMatchStateArrives()
    {
        Assert.AreEqual(0, CatcherAt(false, Home, false, 0, true, 7));
        Assert.AreEqual(0, CatcherAt(true, -1, false, 0, true, 7), "no valid defense team");
    }
}
