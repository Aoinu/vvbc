using Tsukimi;
using UnityEngine;

public partial class ManualPitchPanelBehaviour
{
    [TsukimiTest]
    public void AHiddenPageDrawsWhenShownAndNobodyPitches()
    {
        Mimic.Join();
        _OnPageHidden();
        Assert.IsFalse(IsVisible());
        Refresh();
        _OnPageShown();
        Assert.IsTrue(IsVisible());
        Assert.IsNull(PitchingMound(), "no mounds listed: nobody pitches");
        ResetReleasePlate();
    }

    [TsukimiTest]
    public void TheReleasePlateIsShownFromThePitchersPlate()
    {
        // Plate toward -z (as in Ballpark): the pitcher's right is -x.
        Vector3 centre = new Vector3(0f, 0.25f, 18f);
        Vector3 plate = new Vector3(0f, 0f, 0f);
        Vector3 seen = ManualPitchMath.FromRubber(centre, plate, new Vector3(-0.3f, 1.95f, 17.5f));
        Assert.IsTrue(Mathf.Abs(seen.x - 0.3f) < 0.0001f, "to the pitcher's right");
        Assert.IsTrue(Mathf.Abs(seen.y - 1.7f) < 0.0001f, "above the mound surface");
        Assert.IsTrue(Mathf.Abs(seen.z - 0.5f) < 0.0001f, "toward the plate");
        Assert.AreEqual("Height 1.70 m   Right 0.30 m   Forward 0.50 m", ManualPitchMath.ReleaseText(seen));
        Assert.AreEqual("Height 1.20 m   Left 0.25 m   Back 0.10 m", ManualPitchMath.ReleaseText(new Vector3(-0.25f, 1.2f, -0.1f)));
        Assert.AreEqual(Vector3.zero, ManualPitchMath.FromRubber(centre, centre, plate), "no direction to the plate");
    }

    [TsukimiTest]
    public void TheGuideShowsTheMoundsFirstLineOrHowThePlateIsMoved()
    {
        string stand = "Stand on a mound in VR with the glove on, then grab the release plate to move it.";
        Assert.AreEqual(stand, GuideText(false, "Release plate set."));
        Assert.AreEqual(stand, GuideText(false, ""));
        Assert.AreEqual("Release plate reset.", GuideText(false, "Release plate reset."));
        Assert.AreEqual("Left the mound: the release plate went back.", GuideText(false, "Left the mound: the release plate went back."));
        Assert.AreEqual("Release plate set.", GuideText(true, "Release plate set.\nmore"));
        Assert.AreEqual("Grab the release plate to move it, then hold the trigger to set it.", GuideText(true, ""));
    }

    [TsukimiTest]
    public void ThePitcherModeTextSaysWhenTheAvatarHasNoFeet()
    {
        Assert.AreEqual(RubberContactText(false, true), RubberContactText(false, false), "feet matter only with Plate");
        Assert.IsTrue(RubberContactText(true, true) != RubberContactText(true, false));
        Assert.AreEqual("This avatar has no foot bones: pitcher mode works as with Mound.", RubberContactText(true, false));
    }
}
