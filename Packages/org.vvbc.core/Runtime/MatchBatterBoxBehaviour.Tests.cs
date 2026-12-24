using Tsukimi;
using VRC.SDKBase;

// What the batter box shows during a match, read from the match and the roster (docs/development/batter-box-match.md).
// The Away team (players 11.., batting in that order) bats in the top half, the Home team (21..) fields.
public partial class MatchBatterBoxBehaviour
{
    private readonly int[] _testKeys = new int[RosterRules.OrderTableLength];
    private readonly int[] _testRoles = new int[RosterRules.RoleTableLength];
    private VVBC.Locomotion.LocomotionBehaviour testLocomotion;
    private VVBC.World.WorldSettingsBehaviour testWorld;

    // Before Mimic.Join: the runner refuses what these two do when the local player joins.
    private void BeforeJoinForTest()
    {
        testLocomotion.SetProgramVariable("_activationPending", true);
        testWorld.walkSpeed = -1f;
        testWorld.runSpeed = -1f;
        testWorld.strafeSpeed = -1f;
        testWorld.jumpImpulse = -1f;
    }

    // live: the first batter (11) is at bat. Otherwise the fourth in the order comes next.
    private void GameForTest(bool practiceMode, bool live)
    {
        for (int r = 0; r < 9; r++)
        {
            _testRoles[RosterRules.RoleSlot(0, r)] = 11 + r;
            _testRoles[RosterRules.RoleSlot(1, r)] = 21 + r;
            _testKeys[RosterRules.OrderSlot(0, r)] = 11 + r;
            _testKeys[RosterRules.OrderSlot(1, r)] = 21 + r;
        }
        int[] m = MatchRules.NewState();
        m[MatchRules.Revision] = 1;
        m[MatchRules.FieldMode] = practiceMode ? MatchRules.FieldPractice : MatchRules.FieldMatch;
        m[MatchRules.Phase] = practiceMode ? MatchRules.PhaseNotStarted : MatchRules.PhaseInProgress;
        m[MatchRules.Cursor] = live ? 0 : 3;
        int[] p = PlayRules.NewPlay();
        double[] t = PlayRules.NewTimes();
        if (live)
        {
            PlayRules.TakeRoster(p, _testRoles, _testKeys);
            PlayRules.Begin(p, t, m, 7, 101.0, 1, 1, 9);
        }
        match.SetProgramVariable("_match", m);
        match.SetProgramVariable("_baseMatch", m);
        match.SetProgramVariable("_play", p);
        match.SetProgramVariable("_playTimes", t);
        match.SetProgramVariable("_stateKnown", true);
        match.SetProgramVariable("_recovering", false);
        match.SetProgramVariable("_playConsistent", live);
        // The context fields as the controller's notice leaves them.
        match.adjReady = true;
        match.adjPractice = practiceMode;
        match.adjLive = live;
        match.adjPlayId = live ? 7 : 0;
        roster.SetProgramVariable("_stateKnown", true);
        roster.SetProgramVariable("_recovering", false);
        roster.SetProgramVariable("_rolePlayerIds", _testRoles);
        roster.SetProgramVariable("_battingKeys", _testKeys);
        roster.SetProgramVariable("_lockPlayId", live ? 7 : 0);
    }

    [TsukimiTest(maxSteps: 4000000)]
    public void ALivePlayExpectsItsBatterAndShowsStandbyUntilTheRosterIsLocked()
    {
        BeforeJoinForTest();
        VRCPlayerApi me = Mimic.Join();
        GameForTest(false, true);
        strikeZone.SetProgramVariable("occupantPlayerId", 11);
        Evaluate();
        Assert.IsTrue(_matchOn && !_wrong && _blocked);
        Assert.AreEqual(11, _expected);
        Assert.AreEqual(BatterBoxRules.ZoneNone, _zone, "live and locked");
        roster.SetProgramVariable("_lockPlayId", 6);
        strikeZone.SetProgramVariable("occupantPlayerId", 12);
        Evaluate();
        Assert.IsTrue(_wrong, "the next batter is not up yet");
        Assert.AreEqual(BatterBoxRules.ZoneStandby, _zone, "the lock of another play");
        _testRoles[RosterRules.RoleSlot(0, RosterRules.RoleDH)] = me.playerId;
        Evaluate();
        Assert.IsFalse(_blocked, "the offense bats");
    }

    [TsukimiTest(maxSteps: 4000000)]
    public void BetweenPlaysTheNextInTheOrderIsExpectedAndTheZoneShowsTime()
    {
        BeforeJoinForTest();
        Mimic.Join();
        GameForTest(false, false);
        strikeZone.SetProgramVariable("occupantPlayerId", 14);
        Evaluate();
        Assert.IsTrue(_matchOn && !_wrong);
        Assert.AreEqual(14, _expected);
        Assert.AreEqual(BatterBoxRules.ZoneTime, _zone);
        strikeZone.SetProgramVariable("occupantPlayerId", 50);
        Evaluate();
        Assert.IsTrue(_wrong, "not registered");
        Assert.AreEqual(RosterRules.NotRegistered, _occupantTeam);
        // While the roster is not known there is no warning on a guess, and the bats stay as they are.
        _blockKnown = false;
        roster.SetProgramVariable("_recovering", true);
        Evaluate();
        Assert.IsFalse(_wrong || _blockKnown);
        Assert.AreEqual(0, _expected);
    }

    [TsukimiTest(maxSteps: 4000000)]
    public void OutsideAMatchNothingIsShownAndEverybodyBats()
    {
        BeforeJoinForTest();
        VRCPlayerApi me = Mimic.Join();
        GameForTest(true, false);
        strikeZone.SetProgramVariable("occupantPlayerId", me.playerId);
        Evaluate();
        Assert.IsFalse(_matchOn || _wrong || _blocked);
        Assert.IsTrue(_blockKnown);
        Assert.AreEqual(BatterBoxRules.ZoneNone, _zone);
        _blockKnown = false;
        match.SetProgramVariable("_recovering", true);
        match.adjReady = false;
        Evaluate();
        Assert.IsFalse(_matchOn || _blockKnown, "the match is not known: the bats stay as they are");
    }
}
