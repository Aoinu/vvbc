using Tsukimi;
using UnityEngine;

// The AI body (docs/development/ai-fielders.md): when the throwing motion starts and what the
// overhead icon shows. Motion, ground and sockets need a scene (simulation F7).
public partial class AiActorBehaviour
{
    private void ThrowPlanForTest(double start, float delay)
    {
        planKind = AiPlanRules.KindThrow;
        planArg = AiPlanRules.Base1;
        planAction = true;
        planActionLocal = start + delay;
        // What _ApplyPlan does with a new release time.
        _windupSent = false;
        _windupKnown = true;
        _windupRelease = planActionLocal;
    }

    private int ThrowStartsForTest(double from, double to)
    {
        int starts = 0;
        for (double t = from; t <= to; t += 0.01) if (ThrowStartDue(t)) starts++;
        return starts;
    }

    [TsukimiTest]
    public void TheThrowingMotionStartsOnceAtItsWindupBeforeTheRelease()
    {
        // Waits of 0.8, 2 and 3 seconds: once, 0.7 s before the release (#38).
        float[] waits = { 0.8f, 2f, 3f };
        for (int i = 0; i < waits.Length; i++)
        {
            double start = 100.0 + i * 10.0;
            ThrowPlanForTest(start, waits[i]);
            double due = start + waits[i] - throwWindupSeconds;
            Assert.AreEqual(0, ThrowStartsForTest(start, due - 0.02), "not before");
            Assert.AreEqual(1, ThrowStartsForTest(due - 0.01, due + 0.02), "0.7 s before the release");
            Assert.AreEqual(0, ThrowStartsForTest(due + 0.03, start + waits[i] + 1.0), "once only");
        }
        // Less than the windup left: at once.
        ThrowPlanForTest(200.0, 0.3f);
        Assert.IsTrue(ThrowStartDue(200.0));
        Assert.IsFalse(ThrowStartDue(200.1));
        // No throw, no start.
        ThrowPlanForTest(300.0, 0.8f);
        planKind = AiPlanRules.KindHold;
        Assert.AreEqual(0, ThrowStartsForTest(300.0, 302.0));
        Assert.IsTrue(Mathf.Abs(throwWindupSeconds - 0.7f) < 0.0001f);
    }

    [TsukimiTest]
    public void TheIconShowsTheBallTheThrowsTargetOrTheWaitForThePitcherToTheDefenseOnly()
    {
        iconEnabled = true;
        planKind = AiPlanRules.KindStation;
        planArg = 0;
        Assert.AreEqual("", IconText(), "no ball: nothing");
        planKind = AiPlanRules.KindCover;
        planArg = AiPlanRules.Base1;
        Assert.AreEqual("", IconText());
        planKind = AiPlanRules.KindHold;
        planArg = 0;
        Assert.AreEqual(iconBallLabel, IconText(), "holding the ball");
        planKind = AiPlanRules.KindCarry;
        planArg = AiPlanRules.Base2;
        Assert.AreEqual(iconBallLabel, IconText());
        planKind = AiPlanRules.KindChase;
        planArg = 1;
        Assert.AreEqual(iconBallLabel, IconText(), "a tag has no icon of its own");
        planKind = AiPlanRules.KindThrow;
        planArg = AiPlanRules.Base1;
        Assert.AreEqual(iconBallLabel + iconArrowLabel + "1", IconText());
        planArg = AiPlanRules.BaseHome;
        Assert.AreEqual(iconBallLabel + iconArrowLabel + "H", IconText());
        planArg = AiPlanRules.ThrowToRole + AiPlanRules.RoleSS;
        Assert.AreEqual(iconBallLabel + iconArrowLabel + "SS", IconText(), "to the relay man");
        planArg = AiPlanRules.ThrowToPitcher;
        Assert.AreEqual(iconBallLabel + iconWaitLabel + "P", IconText(), "the return to the pitcher");
        planKind = AiPlanRules.KindHold;
        planArg = AiPlanRules.HoldForPitcher;
        Assert.AreEqual(iconBallLabel + iconWaitLabel + "P", IconText(), "waiting for the pitcher: the same");
        iconEnabled = false;
        Assert.AreEqual("", IconText(), "not on the defense: nothing");
        // The atlas cells.
        Assert.AreEqual(3, AiPlanRules.IconTargetCell(AiPlanRules.Base1));
        Assert.AreEqual(5, AiPlanRules.IconTargetCell(AiPlanRules.Base3));
        Assert.AreEqual(6, AiPlanRules.IconTargetCell(AiPlanRules.BaseHome));
        Assert.AreEqual(7, AiPlanRules.IconTargetCell(AiPlanRules.ThrowToPitcher));
        Assert.AreEqual(15, AiPlanRules.IconTargetCell(AiPlanRules.ThrowToRole + AiPlanRules.RoleRF));
    }

    [TsukimiTest]
    public void EachRoleWearsItsGloveOrTheDefault()
    {
        // The behaviour's own object stands in for the catcher's mitt; no default glove is set.
        GameObject mitt = gameObject;
        Transform mittPocket = transform;
        defaultGlove = null;
        defaultGlovePocket = null;
        _baseGloveSocket = null;
        roleGloves = new GameObject[] { null, mitt };
        roleGlovePockets = new Transform[] { null, mittPocket };
        Assert.IsTrue(GloveOfRole(1) == mitt, "the catcher's mitt");
        Assert.IsTrue(PocketOfRole(1) == mittPocket);
        Assert.IsTrue(GloveOfRole(0) == null, "no model for P: the default");
        Assert.IsTrue(PocketOfRole(0) == null);
        Assert.IsTrue(GloveOfRole(6) == null, "past the list: the default");
        Assert.IsTrue(GloveOfRole(-1) == null, "no role");
        defaultGlove = mitt;
        Assert.IsTrue(GloveOfRole(0) == mitt, "the default glove");
        slot = 11;
        Assert.AreEqual(1, GloveRole(), "slot 11 is the catcher of the second team (10 roles a team, DH included)");
        slot = -1;
        Assert.AreEqual(-1, GloveRole());
    }

    [TsukimiTest]
    public void TheBodyStandsUntilItsPlansStartAndRunsFromThenOn()
    {
        _length = 10f;
        Assert.IsFalse(OnTheRun(-0.45f, 0f), "the reaction time: no running animation, no turn toward the run");
        Assert.IsFalse(OnTheRun(-0.01f, 0f));
        Assert.IsTrue(OnTheRun(0f, 0f), "the first step");
        Assert.IsTrue(OnTheRun(1f, 4.5f));
        Assert.IsFalse(OnTheRun(3f, 10f), "it arrived");
        _length = 0f;
        Assert.IsFalse(OnTheRun(1f, 0f), "nowhere to go");
    }
}
