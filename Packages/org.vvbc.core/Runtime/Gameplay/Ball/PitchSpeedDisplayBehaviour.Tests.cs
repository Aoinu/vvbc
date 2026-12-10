using Tsukimi;
using UnityEngine;

// Which pitches are shown, when and how. The ball's events and the delayed event are not raised
// here: Take and ShowDueAt are given the times.
public partial class PitchSpeedDisplayBehaviour
{
    [TsukimiTest]
    public void OnlyAPlayersPitchIsShown()
    {
        Assert.IsTrue(IsHandPitcher(1));
        Assert.IsTrue(IsHandPitcher(PitchLineage.MachineBase - 1));
        Assert.IsFalse(IsHandPitcher(0), "no lineage (a Stage, a recall)");
        Assert.IsFalse(IsHandPitcher(PitchLineage.MachineBase), "a batting pitcher's pitch");
        Assert.IsFalse(IsHandPitcher(PitchLineage.MachineBase + PitchLineage.MachineSlotStride + 7));
        Assert.IsFalse(Take(PitchLineage.MachineBase + 3, new Vector3(0f, 0f, 40f), 0f));
        Assert.AreEqual(-1, PendingKmh(), "nothing waits for a machine pitch");
    }

    [TsukimiTest]
    public void TheSpeedIsShownOneSecondAfterTheLaunchAndKept()
    {
        showDelaySeconds = 1f;
        Assert.IsTrue(Take(5, new Vector3(0f, -2f, -40f), 10f));
        Assert.AreEqual(144, PendingKmh(), "40.05 m/s is 144 km/h");
        Assert.IsFalse(ShowDueAt(10.5f), "not before the delay");
        Assert.AreEqual(-1, ShownKmh(), "nothing before the first pitch");
        Assert.IsTrue(ShowDueAt(11f));
        Assert.AreEqual(144, ShownKmh());
        Assert.IsFalse(ShowDueAt(20f), "shown once; kept until the next pitch");
        Assert.AreEqual(144, ShownKmh());
    }

    [TsukimiTest]
    public void ANewerPitchReplacesOneStillWaiting()
    {
        showDelaySeconds = 1f;
        Take(5, new Vector3(0f, 0f, 30f), 0f);
        Take(5, new Vector3(0f, 0f, 40f), 0.5f);
        Assert.IsFalse(ShowDueAt(1f), "the older pitch's event shows nothing early");
        Assert.IsTrue(ShowDueAt(1.5f));
        Assert.AreEqual(144, ShownKmh());
    }

    [TsukimiTest]
    public void TheTextIsWholeKilometresPerHour()
    {
        Assert.AreEqual(148, SpeedKmh(new Vector3(41.1f, 0f, 0f)));
        Assert.AreEqual("148 km/h", SpeedText(148));
        Assert.AreEqual("0 km/h", SpeedText(0));
    }
}
