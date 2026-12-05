using Tsukimi;

// The knock page's slider and text rules (its display wiring is checked in ClientSim).
public partial class AutomaticKnockPanelBehaviour
{
    [TsukimiTest]
    public void SliderValuesSnapToTheirSteps()
    {
        knock = null;
        Assert.AreEqual(101f, Quantize(KnockMath.MinIndex(KnockMath.Speed), 100.6f), "speed: 1 km/h");
        Assert.AreEqual(2050f, Quantize(KnockMath.MaxIndex(KnockMath.SpinRate), 2031f), "spin: 50 rpm");
        Assert.AreEqual(-175f, Quantize(KnockMath.MinIndex(KnockMath.SpinRoll), -173f), "roll: 5 deg");
        Assert.AreEqual(2.5f, Quantize(KnockMath.HoldSeconds, 2.6f), "hold: 0.5 s");
    }

    [TsukimiTest]
    public void AMinimumPastItsMaximumPushesTheMaximumAndTheOtherWayRound()
    {
        knock = null;
        sliders = null;
        int min = KnockMath.MinIndex(KnockMath.Speed), max = KnockMath.MaxIndex(KnockMath.Speed);
        EditDraft(min, 80f);
        EditDraft(max, 100f);
        EditDraft(min, 120f);
        Assert.AreEqual(120f, _draft[min]);
        Assert.AreEqual(120f, _draft[max], "the maximum is pushed up");
        EditDraft(max, 60f);
        Assert.AreEqual(60f, _draft[min], "the minimum is pushed down");
        Assert.AreEqual(60f, _draft[max]);
        Assert.IsTrue(_edited[min] && _edited[max], "both wait to be sent together");
    }

    [TsukimiTest]
    public void TheRollRangeIsNotPushed()
    {
        knock = null;
        sliders = null;
        int min = KnockMath.MinIndex(KnockMath.SpinRoll), max = KnockMath.MaxIndex(KnockMath.SpinRoll);
        EditDraft(max, -170f);
        EditDraft(min, 170f);
        Assert.AreEqual(170f, _draft[min]);
        Assert.AreEqual(-170f, _draft[max], "a roll range through 180 stays as set");
        Assert.IsFalse(_edited[KnockMath.MinIndex(KnockMath.Direction)], "other settings are untouched");
    }

    [TsukimiTest]
    public void SettingsAndPhasesReadAsTheyShould()
    {
        Assert.AreEqual("95 km/h", FormatSetting(KnockMath.MaxIndex(KnockMath.Speed), 95f));
        Assert.AreEqual("+12 deg", FormatSetting(KnockMath.MinIndex(KnockMath.LaunchAngle), 12f));
        Assert.AreEqual("-170 deg", FormatSetting(KnockMath.MaxIndex(KnockMath.SpinRoll), -170f));
        Assert.AreEqual("0 deg", FormatSetting(KnockMath.MinIndex(KnockMath.Direction), 0f));
        Assert.AreEqual("2200 rpm", FormatSetting(KnockMath.MinIndex(KnockMath.SpinRate), 2200f));
        Assert.AreEqual("2.0 s", FormatSetting(KnockMath.HoldSeconds, 2f));
        Assert.AreEqual("READY - LAUNCH IN 1.5 s", PhaseLabel(AutomaticKnockBehaviour.PhaseHolding, 1.5f));
        Assert.AreEqual("CAUGHT - RESET IN 2.0 s", PhaseLabel(AutomaticKnockBehaviour.PhaseCaught, 2f));
        Assert.AreEqual("STOPPED", PhaseLabel(AutomaticKnockBehaviour.PhaseStopped, 0f));
        Assert.AreEqual("PITCH IN FLIGHT - WAITING", PhaseLabel(AutomaticKnockBehaviour.PhasePitchInFlight, 0f));
    }
}
