using Tsukimi;
using VRC.SDKBase;

// The view the AI director works on says what the match, the roster and the field duties say
// (docs/development/ai-fielders.md). The Away team (players 11..) bats in the top half, the Home team (21..) fields.
public partial class AiAdapterBehaviour
{
    private PracticeGameStateBehaviour testPractice;
    private readonly int[] _testRoles = new int[RosterRules.RoleTableLength];
    private VVBC.Locomotion.LocomotionBehaviour testLocomotion;
    private VVBC.World.WorldSettingsBehaviour testWorld;
    private PlayerPerkBehaviour testPerks;

    // Before Mimic.Join: the runner refuses what these two do when the local player joins.
    private void BeforeJoinForTest()
    {
        testLocomotion.SetProgramVariable("_activationPending", true);
        testWorld.walkSpeed = -1f;
        testWorld.runSpeed = -1f;
        testWorld.strafeSpeed = -1f;
        testWorld.jumpImpulse = -1f;
    }

    // The match before a first notice: the roster, a match state and, live, a play with a runner on first.
    private void GameForTest(bool practicePlay, bool live)
    {
        int[] batters = new int[RosterRules.OrderTableLength];
        for (int r = 0; r < 9; r++)
        {
            _testRoles[RosterRules.RoleSlot(0, r)] = 11 + r;
            _testRoles[RosterRules.RoleSlot(1, r)] = 21 + r;
            batters[RosterRules.OrderSlot(0, r)] = 11 + r;
            batters[RosterRules.OrderSlot(1, r)] = 21 + r;
        }
        int[] m = MatchRules.NewState();
        m[MatchRules.Revision] = 1;
        m[MatchRules.FieldMode] = practicePlay ? MatchRules.FieldPractice : MatchRules.FieldMatch;
        m[MatchRules.Phase] = practicePlay ? MatchRules.PhaseNotStarted : MatchRules.PhaseInProgress;
        m[MatchRules.Outs] = practicePlay ? 0 : 1;
        // Home's duties: C is always an AI, LF never, the others while nobody is registered there (the default).
        AiActorRules.SetDutyMode(m, 1, RosterRules.RoleC, AiActorRules.DutyField, AiActorRules.FieldAlways);
        AiActorRules.SetDutyMode(m, 1, RosterRules.RoleLF, AiActorRules.DutyField, AiActorRules.FieldOff);
        int[] p = PlayRules.NewPlay();
        double[] t = PlayRules.NewTimes();
        if (live)
        {
            int[] start = MatchRules.NewState();
            for (int i = 0; i < MatchRules.Length; i++) start[i] = m[i];
            start[MatchRules.Runners] = 13;
            PlayRules.TakeRoster(p, _testRoles, batters);
            PlayRules.Begin(p, t, start, 1, 101.0, 1, 1, 9);
            p[PlayRules.Practice] = practicePlay ? 1 : 0;
            // A pitch was called since: before it no play is made on a runner who starts on a base.
            t[PlayRules.TimeLastPitch] = 105.0;
            match.SetProgramVariable("_baseMatch", start);
        }
        match.SetProgramVariable("_match", m);
        match.SetProgramVariable("_play", p);
        match.SetProgramVariable("_playTimes", t);
        match.SetProgramVariable("_stateKnown", true);
        match.SetProgramVariable("_recovering", false);
        match.SetProgramVariable("_playConsistent", live && !practicePlay);
        match.practice = testPractice;
        testPractice.match = match;
        testPractice.SetProgramVariable("_play", p);
        testPractice.SetProgramVariable("_playTimes", t);
        // The context fields as the controller's notice leaves them.
        match.adjReady = true;
        match.adjPractice = practicePlay;
        match.adjLive = live;
        match.adjPlayId = live ? 1 : 0;
        roster.SetProgramVariable("_stateKnown", true);
        roster.SetProgramVariable("_recovering", false);
        roster.SetProgramVariable("_rolePlayerIds", _testRoles);
        director.SetProgramVariable("_decideQueued", true);
        director.showIcons = false;
        // The runner's perks are found already: the test runner cannot look a player up by id.
        _runnerPerkId[0] = 13;
        _runnerPerks[0] = testPerks;
        _registered = true;
    }

    private int FielderForTest(int role) { return director.viewFielders[role]; }

    [TsukimiTest(maxSteps: 4000000)]
    public void ALiveMatchPlayFieldsTheRosterItStartedWith()
    {
        BeforeJoinForTest();
        VRCPlayerApi me = Mimic.Join();
        GameForTest(false, true);
        // Registered during the play: it counts from the next one.
        _testRoles[RosterRules.RoleSlot(1, RosterRules.Role1B)] = 99;
        director.viewPending = true;
        RefreshView();
        Assert.IsFalse(director.viewPending);
        Assert.IsTrue(director.viewReady && director.viewActive && !director.viewPractice);
        int first = FielderForTest(RosterRules.Role1B);
        int catcher = FielderForTest(RosterRules.RoleC);
        Assert.AreEqual(21 + RosterRules.Role1B, first, "as at PLAY");
        Assert.AreEqual(21 + RosterRules.RoleC, catcher, "the snapshot already holds who fields each role");
        int runners = director.viewRunnerCount;
        int runner = director.viewRunnerPlayer[0];
        int runnerBase = director.viewRunnerBase[0];
        int outs = director.viewOuts;
        int batter = director.viewBatter;
        int expected = match.AdjBatterId();
        Assert.AreEqual(1, runners);
        Assert.AreEqual(13, runner);
        Assert.AreEqual(1, runnerBase);
        Assert.AreEqual(1, outs);
        Assert.IsTrue(batter > 0);
        Assert.AreEqual(expected, batter);
        Assert.IsFalse(director.viewLocalDefends, "not registered");
        _testRoles[RosterRules.RoleSlot(1, RosterRules.RoleCF)] = me.playerId;
        RefreshView();
        Assert.IsTrue(director.viewLocalDefends, "on the fielding team");
    }

    [TsukimiTest(maxSteps: 4000000)]
    public void BetweenPlaysTheRosterAndTheDutiesGiveTheFielders()
    {
        BeforeJoinForTest();
        Mimic.Join();
        GameForTest(false, false);
        _testRoles[RosterRules.RoleSlot(1, RosterRules.RoleSS)] = 0;
        _testRoles[RosterRules.RoleSlot(1, RosterRules.RoleLF)] = 0;
        RefreshView();
        Assert.IsTrue(director.viewReady && !director.viewActive && !director.viewPractice);
        int pitcher = FielderForTest(RosterRules.RoleP);
        int catcher = FielderForTest(RosterRules.RoleC);
        int shortstop = FielderForTest(RosterRules.RoleSS);
        int left = FielderForTest(RosterRules.RoleLF);
        int right = FielderForTest(RosterRules.RoleRF);
        int aiCatcher = AiActorRules.ActorId(1, RosterRules.RoleC);
        int aiShortstop = AiActorRules.ActorId(1, RosterRules.RoleSS);
        Assert.AreEqual(21 + RosterRules.RoleP, pitcher);
        Assert.AreEqual(aiCatcher, catcher, "always an AI");
        Assert.AreEqual(aiShortstop, shortstop, "an AI while nobody is registered");
        Assert.AreEqual(0, left, "never an AI, and nobody registered");
        Assert.AreEqual(21 + RosterRules.RoleRF, right, "a registered player comes first");
        int outs = director.viewOuts;
        int runners = director.viewRunnerCount;
        Assert.AreEqual(1, outs, "the match's outs");
        Assert.AreEqual(0, runners);
    }

    // Practice: the Home roster and duties field, also while a practice play is live; its runners are shown.
    [TsukimiTest(maxSteps: 4000000)]
    public void PracticeFieldsTheRosterAndTheDuties()
    {
        BeforeJoinForTest();
        VRCPlayerApi me = Mimic.Join();
        GameForTest(true, true);
        _testRoles[RosterRules.RoleSlot(1, RosterRules.Role1B)] = 99;
        RefreshView();
        Assert.IsTrue(director.viewReady && director.viewActive && director.viewPractice);
        int first = FielderForTest(RosterRules.Role1B);
        int catcher = FielderForTest(RosterRules.RoleC);
        int aiCatcher = AiActorRules.ActorId(1, RosterRules.RoleC);
        int runners = director.viewRunnerCount;
        int runner = director.viewRunnerPlayer[0];
        Assert.AreEqual(99, first, "as registered now");
        Assert.AreEqual(aiCatcher, catcher);
        Assert.AreEqual(1, runners);
        Assert.AreEqual(13, runner);
        Assert.IsTrue(director.viewLocalDefends, "everybody but the batter and the runners");
        int[] play = (int[])testPractice.GetProgramVariable("_play");
        play[RunnerRules.At(RunnerRules.FindActiveByPlayer(play, 13), RunnerRules.Player)] = me.playerId;
        _runnerPerkId[0] = me.playerId;
        RefreshView();
        Assert.IsFalse(director.viewLocalDefends, "a runner");
        // Without a practice state in the scene the mode still counts as practice.
        match.practice = null;
        match.adjPractice = false;
        match.adjLive = false;
        RefreshView();
        Assert.IsTrue(director.viewPractice && director.viewActive);
    }

    [TsukimiTest(maxSteps: 4000000)]
    public void NothingIsFieldedWhileTheMatchOrTheRosterIsUnknown()
    {
        BeforeJoinForTest();
        Mimic.Join();
        GameForTest(false, false);
        roster.SetProgramVariable("_recovering", true);
        RefreshView();
        int catcher = FielderForTest(RosterRules.RoleC);
        Assert.IsTrue(director.viewReady);
        Assert.AreEqual(0, catcher, "the roster is not known");
        match.SetProgramVariable("_recovering", true);
        match.adjReady = false;
        RefreshView();
        int outs = director.viewOuts;
        int batter = director.viewBatter;
        Assert.IsFalse(director.viewReady || director.viewActive || director.viewPractice);
        Assert.AreEqual(0, outs);
        Assert.AreEqual(0, batter);
    }
}
