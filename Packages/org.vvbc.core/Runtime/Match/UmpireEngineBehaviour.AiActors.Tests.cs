using Tsukimi;
using UnityEngine;

// Force plays made by an AI fielder (docs/development/ai-fielders.md#facts-for-the-umpire-engine):
// the AI sends no base events; the engine reads its contact intervals. Home's first baseman is
// the AI actor of the slot; the batter 11 runs to first.
public partial class UmpireEngineBehaviour
{
    private int AiFirstBasemanForTest() { return AiActorRules.ActorId(1, RosterRules.Role1B); }

    private void NewGameWithAiFirstBasemanForTest(bool contactsKnown)
    {
        NewGameForTest();
        _p[PlayRules.SnapRoles + RosterRules.RoleSlot(1, RosterRules.Role1B)] = AiFirstBasemanForTest();
        aiContactActor = null;
        if (!contactsKnown) return;
        aiContactActor = new int[4];
        aiContactBase = new int[4];
        aiContactEnter = new double[4];
        aiContactExit = new double[4];
        aiContactOpen = new bool[4];
    }

    private void AiContactForTest(int index, int baseIndex, double enter, bool open, double exit)
    {
        aiContactActor[index] = AiFirstBasemanForTest();
        aiContactBase[index] = baseIndex;
        aiContactEnter[index] = AtForTest(enter);
        aiContactExit[index] = AtForTest(exit);
        aiContactOpen[index] = open;
    }

    [TsukimiTest]
    public void AnAiFielderOnTheBaseWithTheBallForcesTheRunnerOut()
    {
        // The AI stands on first, then catches the throw, then the runner arrives: out.
        NewGameWithAiFirstBasemanForTest(true);
        double hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(10f, 10f), hit + 0.4);
        AiContactForTest(0, 1, hit + 1.0, true, 0.0);
        CatchForTest(1, AiFirstBasemanForTest(), hit + 2.0, FieldPoint(27f, 0.5f));
        EnterForTest(11, 1, hit + 2.2);
        PassForTest(hit + 3.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeFairBall));
        Assert.IsTrue(RuledForTest(PlayRules.JudgeForceOut), "on the base with the ball before the runner");
        Assert.AreEqual(1, OutsForTest());
        Assert.IsFalse(ReviewedForTest(ReviewTouchUnknown), "an AI's contact is never unknown");

        // The runner first: safe.
        NewGameWithAiFirstBasemanForTest(true);
        hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(10f, 10f), hit + 0.4);
        AiContactForTest(0, 1, hit + 1.0, true, 0.0);
        EnterForTest(11, 1, hit + 2.0);
        CatchForTest(1, AiFirstBasemanForTest(), hit + 2.6, FieldPoint(27f, 0.5f));
        PassForTest(hit + 3.5);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeForceSafe));
        Assert.AreEqual(0, OutsForTest());
        Assert.AreEqual(1, BaseOfForTest(11));

        // The AI left the base before the catch (another base's contact does not count): safe.
        NewGameWithAiFirstBasemanForTest(true);
        hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(10f, 10f), hit + 0.4);
        AiContactForTest(0, 1, hit + 1.0, false, hit + 1.5);
        AiContactForTest(1, 2, hit + 1.0, true, 0.0);
        CatchForTest(1, AiFirstBasemanForTest(), hit + 2.0, FieldPoint(24f, 2f));
        EnterForTest(11, 1, hit + 2.2);
        PassForTest(hit + 8.0);
        Assert.AreEqual(0, OutsForTest(), "holding the ball off the base");
        Assert.IsFalse(RuledForTest(PlayRules.JudgeForceOut));
        Assert.IsTrue(RuledForTest(PlayRules.JudgeForceAdvance), "nobody played on the runner");
    }

    [TsukimiTest]
    public void AnAiFielderCarryingTheBallToTheBaseForcesTheRunnerOutFromItsArrival()
    {
        // The AI fields the ball off the base and runs to it: its plan says it arrives at +2.0.
        NewGameWithAiFirstBasemanForTest(true);
        double hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(10f, 10f), hit + 0.4);
        CatchForTest(1, AiFirstBasemanForTest(), hit + 1.0, FieldPoint(20f, 2f));
        AiContactForTest(0, 1, hit + 2.0, true, 0.0);
        PassForTest(hit + 1.5);
        Assert.AreEqual(0, OutsForTest(), "a contact still to come is not read: the plan may change");
        Assert.IsFalse(RuledForTest(PlayRules.JudgeForceOut));
        EnterForTest(11, 1, hit + 2.5);
        PassForTest(hit + 3.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeForceOut), "the AI reached the base first");
        Assert.AreEqual(1, OutsForTest());

        // The runner beats the carry: safe.
        NewGameWithAiFirstBasemanForTest(true);
        hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(10f, 10f), hit + 0.4);
        CatchForTest(1, AiFirstBasemanForTest(), hit + 1.0, FieldPoint(20f, 2f));
        AiContactForTest(0, 1, hit + 2.6, true, 0.0);
        EnterForTest(11, 1, hit + 2.0);
        PassForTest(hit + 4.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeForceSafe), "the late play at the base is called");
        Assert.AreEqual(0, OutsForTest());
    }

    [TsukimiTest]
    public void WithoutTheAiContactsARunnerWhoArrivedIsSafe()
    {
        NewGameWithAiFirstBasemanForTest(false);
        double hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(10f, 10f), hit + 0.4);
        CatchForTest(1, AiFirstBasemanForTest(), hit + 1.0, FieldPoint(27f, 0.5f));
        EnterForTest(11, 1, hit + 2.0);
        PassForTest(hit + 3.0);
        Assert.AreEqual(0, OutsForTest(), "no force out on an unknown contact");
        Assert.IsTrue(RuledForTest(PlayRules.JudgeForceSafe), "the runner's arrival is recorded: safe");
        Assert.AreEqual(0, _reviewCount, "nothing waits for the umpire");
    }

    [TsukimiTest]
    public void AnAiForceAcrossTheServerTimeWrap() { _testBase = WrapCrossBaseForTest; AnAiFielderCarryingTheBallToTheBaseForcesTheRunnerOutFromItsArrival(); }

    // A tag by an AI fielder comes through the receiver with the actor as its source
    // (docs/development/ai-fielders.md#tags) and is ruled by the runner's own contacts.
    [TsukimiTest]
    public void ATagByAnAiFielderIsRuledAsAPlayers()
    {
        int ai = AiActorRules.ActorId(1, RosterRules.Role2B);
        NewGameWithRunnersForTest(11, 0, 0);
        _p[PlayRules.SnapRoles + RosterRules.RoleSlot(1, RosterRules.Role2B)] = ai;
        ExitForTest(11, 1, 101.0);
        TagForTest(ai, 11, 104.0, -1);
        EnterForTest(11, 2, 104.3);
        PassForTest(105.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeTagOut), "tagged between the bases");
        Assert.AreEqual(1, OutsForTest());
        Assert.AreEqual(0, _reviewCount);

        // On the base: nothing, as for a player's tag.
        NewGameWithRunnersForTest(11, 0, 0);
        _p[PlayRules.SnapRoles + RosterRules.RoleSlot(1, RosterRules.Role2B)] = ai;
        TagForTest(ai, 11, 104.0, -1);
        PassForTest(105.0);
        Assert.IsFalse(RuledForTest(PlayRules.JudgeTagOut));
        Assert.AreEqual(0, OutsForTest());
        Assert.AreEqual(0, _reviewCount);
    }
}
