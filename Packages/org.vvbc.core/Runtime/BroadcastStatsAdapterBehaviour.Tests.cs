using Tsukimi;
using UnityEngine;

// The half inning's sums and the home run's flight (the record itself: TodayRecordBehaviour.Tests).
public partial class BroadcastStatsAdapterBehaviour
{
    private static void Runner(int[] p, int slot, int id, int player, int pa, int atBase, int status)
    {
        p[RunnerRules.At(slot, RunnerRules.Id)] = id;
        p[RunnerRules.At(slot, RunnerRules.Player)] = player;
        p[RunnerRules.At(slot, RunnerRules.SourcePa)] = pa;
        p[RunnerRules.At(slot, RunnerRules.Base)] = atBase;
        p[RunnerRules.At(slot, RunnerRules.Status)] = status;
    }

    [TsukimiTest]
    public void TheHalfInningIsSummedUpFromThePlayThatEndedIt()
    {
        int[] m = MatchRules.NewState();
        int[] p = PlayRules.NewPlay();
        m[MatchRules.Phase] = MatchRules.PhaseInProgress;
        m[MatchRules.Inning] = 1;
        m[MatchRules.MatchSerial] = 4;
        complete = true;
        Look(m, p, true);
        m[MatchRules.Hits] = 2;
        m[MatchRules.InningRunsIndex(0, 1)] = 1;
        Runner(p, 1, 2, 12, 0, 3, RunnerRules.StatusActive);
        p[PlayRules.DHalfEnd] = 1;
        // Committed: the bottom of the 1st.
        m[MatchRules.Half] = MatchRules.HalfBottom;
        Look(m, p, true);
        Assert.AreEqual(1, breakInning);
        Assert.AreEqual(MatchRules.HalfTop, breakHalf);
        Assert.AreEqual(1, breakRuns);
        Assert.AreEqual(2, breakHits);
        Assert.AreEqual(1, breakLeft);
        PrepareLineScore(false);
        Assert.AreEqual(0, lineCurrent);
        Assert.AreEqual(1, lineRuns[0]);
        Assert.AreEqual(LineBlank, lineRuns[LineInnings]);
        Assert.AreEqual(LineBlank, lineRuns[1]);
    }

    [TsukimiTest]
    public void TheHomeRunIsMeasuredWithoutTheStands()
    {
        // Gravity only: 40 m/s at 30 degrees from the ground comes down after 141 m.
        _flightVelocity = new Vector3(0f, 20f, -34.641f);
        bool flying = true;
        for (int i = 0; i < 60 && flying; i++) flying = FlyOn(FlightStepsPerFrame, new Vector3(0f, -9.81f, 0f), 0f, 0f, 0f);
        Assert.IsFalse(flying);
        Assert.IsTrue(homeRunMetres >= 137 && homeRunMetres <= 143, "metres " + homeRunMetres);
    }
}
