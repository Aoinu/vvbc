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
        ToggleCalibration();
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
        Assert.AreEqual("Height 1.70 m   Right 0.30 m   Forward 0.50 m", ReleaseText(seen));
        Assert.AreEqual("Height 1.20 m   Left 0.25 m   Back 0.10 m", ReleaseText(new Vector3(-0.25f, 1.2f, -0.1f)));
        Assert.AreEqual(Vector3.zero, ManualPitchMath.FromRubber(centre, centre, plate), "no direction to the plate");
    }

    [TsukimiTest]
    public void TheGuideShowsTheMoundsFirstLineOrTheStartCondition()
    {
        Assert.AreEqual("Stand on a mound in VR with the glove on to calibrate.", GuideText(false, "Calibration saved."));
        Assert.AreEqual("Left the mound: calibration cancelled.", GuideText(false, "Left the mound: calibration cancelled."));
        Assert.AreEqual("Calibration saved.", GuideText(true, "Calibration saved.\nRelease (0.10, 0.20, 0.30)"));
        Assert.AreEqual("", GuideText(true, ""));
    }
}
