using Tsukimi;

// The knock panel's step and text rules (its display wiring is checked in ClientSim).
public partial class AutomaticKnockPanelBehaviour
{
    [TsukimiTest]
    public void StepsMoveBySmallAndBigAmounts()
    {
        Assert.AreEqual(95f, SteppedValue(100f, KnockMath.CenterIndex(KnockMath.Speed), 0), "<< speed");
        Assert.AreEqual(99f, SteppedValue(100f, KnockMath.CenterIndex(KnockMath.Speed), 1), "< speed");
        Assert.AreEqual(101f, SteppedValue(100f, KnockMath.CenterIndex(KnockMath.Speed), 2), "> speed");
        Assert.AreEqual(105f, SteppedValue(100f, KnockMath.CenterIndex(KnockMath.Speed), 3), ">> speed");
        Assert.AreEqual(2250f, SteppedValue(2000f, KnockMath.CenterIndex(KnockMath.SpinRate), 3), ">> spin");
        Assert.AreEqual(1.5f, SteppedValue(2f, KnockMath.HoldSeconds, 1), "- hold");
        Assert.AreEqual(35f, SteppedValue(30f, KnockMath.TimeoutSeconds, 2), "+ timeout");
        Assert.AreEqual(7f, SteppedValue(7f, 99, 2), "an unknown setting is unchanged");
    }

    [TsukimiTest]
    public void SettingsAndPhasesReadAsTheyShould()
    {
        Assert.AreEqual("120 km/h", FormatSetting(0, 120f));
        Assert.AreEqual("+15 deg", FormatSetting(1, 15f));
        Assert.AreEqual("-30 deg", FormatSetting(2, -30f));
        Assert.AreEqual("0 deg", FormatSetting(4, 0f));
        Assert.AreEqual("+/- 5 km/h", FormatSetting(5, 5f));
        Assert.AreEqual("2.0 s", FormatSetting(KnockMath.HoldSeconds, 2f));
        Assert.AreEqual("READY - LAUNCH IN 1.5 s", PhaseLabel(AutomaticKnockBehaviour.PhaseHolding, 1.5f));
        Assert.AreEqual("CAUGHT - RESET IN 2.0 s", PhaseLabel(AutomaticKnockBehaviour.PhaseCaught, 2f));
        Assert.AreEqual("STOPPED", PhaseLabel(AutomaticKnockBehaviour.PhaseStopped, 0f));
        Assert.AreEqual("PITCH IN FLIGHT - WAITING", PhaseLabel(AutomaticKnockBehaviour.PhasePitchInFlight, 0f));
    }
}
