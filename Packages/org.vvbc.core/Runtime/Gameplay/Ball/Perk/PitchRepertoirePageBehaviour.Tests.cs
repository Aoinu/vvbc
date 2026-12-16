using Tsukimi;
using UnityEngine;

public partial class PitchRepertoirePageBehaviour
{
    [TsukimiTest]
    public void SlotAndHeaderTexts()
    {
        Assert.AreEqual("4-Seam (fixed)", SlotText(0, PitchRepertoire.FourSeam, false));
        Assert.AreEqual("Slider", SlotText(1, PitchRepertoire.Slider, false));
        Assert.AreEqual("Slider", SlotText(4, PitchRepertoire.Slider, true), "a kept type in a locked slot");
        Assert.AreEqual("Empty", SlotText(2, -1, false));
        Assert.AreEqual("Locked", SlotText(5, -1, true));
        Assert.AreEqual("Slots 2 / 4 (Pitch Repertoire: II)", HeaderText(2, 4, 0, "II"));
        Assert.AreEqual("Slots 1 / 1 (+2 locked) (Pitch Repertoire: Debuff)", HeaderText(1, 1, 2, "Debuff"));
    }

    [TsukimiTest]
    public void StatusTextsComeFromTheRules()
    {
        Assert.AreEqual("Curve added.", StatusText(true, PerkRules.Ok, 6));
        Assert.AreEqual("Curve removed.", StatusText(false, PerkRules.Ok, 6));
        Assert.AreEqual("Pitch slots are full: remove a type first or raise Pitch Repertoire.", StatusText(true, PerkRules.PitchSlotsFull, 6));
        Assert.AreEqual("The 4-Seam is always in the repertoire.", StatusText(false, PerkRules.PitchTypeFixed, 0));
        Assert.AreEqual("Curve is already in the repertoire.", StatusText(true, PerkRules.PitchTypeDuplicate, 6));
        Assert.AreEqual("Only the player who owns these perks can change them.", StatusText(true, PerkRules.NotEditable, 6));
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
