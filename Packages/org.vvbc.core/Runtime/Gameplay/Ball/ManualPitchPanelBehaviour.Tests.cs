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
        Assert.AreEqual("1.70 m high   0.30 m right   0.50 m forward", ReleaseText(seen));
        Assert.AreEqual("1.20 m high   0.25 m left   0.10 m back", ReleaseText(new Vector3(-0.25f, 1.2f, -0.1f)));
        Assert.AreEqual(Vector3.zero, ManualPitchMath.FromRubber(centre, centre, plate), "no direction to the plate");
    }

    [TsukimiTest]
    public void TheGuideSaysWhyThePlateWentBackOrHowItIsMoved()
    {
        Assert.AreEqual("Back to the default position", GuideText("Release plate reset."));
        Assert.AreEqual("You left the mound: it went back", GuideText("Left the mound: the release plate went back."));
        Assert.AreEqual("On a mound with the glove on, grab the plate to move it (VR)", GuideText("Release plate set.\nmore"));
    }
}
