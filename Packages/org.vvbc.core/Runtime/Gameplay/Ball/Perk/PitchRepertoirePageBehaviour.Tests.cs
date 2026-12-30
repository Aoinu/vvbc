using Tsukimi;
using UnityEngine;

public partial class PitchRepertoirePageBehaviour
{
    [TsukimiTest]
    public void TheStatusSaysWhyAPressDidNothing()
    {
        Assert.AreEqual("", StatusText(PerkRules.Ok, true));
        Assert.AreEqual("", StatusText(PerkRules.PitchTypeFixed, true), "the 4-Seam's row says it is fixed");
        Assert.AreEqual("Could not change it", StatusText(PerkRules.NotEditable, true));
        Assert.AreEqual("Loading your saved data", StatusText(PerkRules.Ok, false));
    }

    [TsukimiTest]
    public void ASlotIsChosenByItsNumber()
    {
        Mimic.Join();
        Assert.AreEqual(1, ChosenSlot(), "after the 4-Seam");
        _Slot3();
        Assert.AreEqual(2, ChosenSlot());
        _Type6();
        Assert.AreEqual(2, ChosenSlot(), "no perks yet: nothing changes");
    }

    [TsukimiTest]
    public void ThePitchNamesFollowTheTypes()
    {
        Assert.AreEqual("4-Seam 4SFB", texts[TextPitch + PitchRepertoire.FourSeam]);
        Assert.AreEqual("Slider SL", texts[TextPitch + PitchRepertoire.Slider]);
        Assert.AreEqual("Knuckle KN", texts[TextPitch + PitchRepertoire.TypeCount - 1]);
    }

    [TsukimiTest]
    public void RepertoireHelpersCycleAndSanitize()
    {
        int[] types = { 0, 6, 8, 0, 0, 0 };
        Assert.AreEqual(6, PitchRepertoire.Step(types, 3, 0, 1));
        Assert.AreEqual(8, PitchRepertoire.Step(types, 3, 0, -1), "wraps back");
        Assert.AreEqual(0, PitchRepertoire.Step(types, 3, 8, 1), "wraps forward");
        Assert.AreEqual(0, PitchRepertoire.Step(types, 3, 4, 1), "a type not held starts from slot 1");
        int[] into = new int[PitchRepertoire.MaxSlots];
        int[] source = { 9, 0, 9, 3, 11, 2, 5, 7, 1 };
        Assert.AreEqual(6, PitchRepertoire.Sanitize(source, source.Length, 6, into));
        Assert.AreEqual(0, into[0]);
        Assert.AreEqual(9, into[1]);
        Assert.AreEqual(3, into[2]);
        Assert.AreEqual(2, into[3]);
        Assert.AreEqual(5, into[4]);
        Assert.AreEqual(7, into[5]);
        Assert.AreEqual(1, PitchRepertoire.Sanitize(source, source.Length, 0, into), "at least the 4-Seam");
        Assert.AreEqual("4-Seam, Curve, Change", PitchRepertoire.ListText(types, 3));
    }
}
