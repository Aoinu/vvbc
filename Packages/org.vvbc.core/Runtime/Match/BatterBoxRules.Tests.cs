using Tsukimi;

// Struct tests run once per program of the folder.
public partial struct BatterBoxRules
{
    [TsukimiTest]
    public void OnlyAMatchInProgressOnTheMainFieldCounts()
    {
        Assert.IsTrue(MatchOn(true, true, true, false));
        Assert.IsFalse(MatchOn(true, true, true, true), "practice");
        Assert.IsFalse(MatchOn(true, false, true, false), "practice mode");
        Assert.IsFalse(MatchOn(true, true, false, false), "before or after the game");
        Assert.IsFalse(MatchOn(false, true, true, false), "not synced yet");
    }

    [TsukimiTest]
    public void TheWrongBatterIsShownNeverAnEmptyBox()
    {
        Assert.AreEqual(14, ExpectedBatter(14, 15), "the batter at bat");
        Assert.AreEqual(15, ExpectedBatter(0, 15), "else the next in the order");
        Assert.IsFalse(WrongBatter(true, -1, -1, 14), "an empty box");
        Assert.IsFalse(WrongBatter(true, 14, 0, 14), "the batter");
        Assert.IsTrue(WrongBatter(true, 15, 0, 14), "another player of the team");
        Assert.IsTrue(WrongBatter(true, 40, -1, 14), "not registered");
        Assert.IsTrue(WrongBatter(true, 40, -1, 0), "not registered, no batter expected");
        Assert.IsFalse(WrongBatter(true, 15, 0, 0), "no batter expected");
        Assert.IsFalse(WrongBatter(false, 40, -1, 14), "not in a match");
    }

    [TsukimiTest]
    public void TheZoneShowsTimeAndStandby()
    {
        Assert.AreEqual(ZoneTime, ZoneStatus(true, false, false));
        Assert.AreEqual(ZoneStandby, ZoneStatus(true, true, false), "live, the lock not held yet");
        Assert.AreEqual(ZoneNone, ZoneStatus(true, true, true));
        Assert.AreEqual(ZoneNone, ZoneStatus(false, false, false), "practice shows nothing");
    }

    [TsukimiTest]
    public void OnlyTheOffenseBats()
    {
        Assert.IsFalse(BatBlocked(true, 0, 0));
        Assert.IsTrue(BatBlocked(true, 1, 0), "the defense");
        Assert.IsTrue(BatBlocked(true, -1, 0), "not registered");
        Assert.IsFalse(BatBlocked(false, -1, 0), "no match: anyone");
    }
}
