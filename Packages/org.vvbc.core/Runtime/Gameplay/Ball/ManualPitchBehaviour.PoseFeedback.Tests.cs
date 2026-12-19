using Tsukimi;
using UnityEngine;

// The pose guide at the release plate and the last pitch's palm laid over it: where they are
// drawn, what they show and when, the quality colour.
public partial class ManualPitchBehaviour
{
    [TsukimiTest]
    public void TheMeasuredPalmIsLaidOverThePlatesGuide()
    {
        Mimic.Join();
        ActiveForTest(GloveBehaviour.HandRight);
        Assert.IsTrue(CalibrateForTest(Overhand));
        SelectPitchTypeAt(PitchType.Slider, TestGravity, 0.02f);
        LockForTest(new Vector3(0f, 0.75f, 0f));
        // Released 0.3 m past the plate (after the crossing): drawn at the plate centre all the same.
        Assert.IsTrue(CurveReleaseForTest(new Vector3(0f, 0f, 0.3f), TwistHand(IdealTwist(PitchType.Slider) + 40f), TowardPlate(), 0.97f));
        Assert.IsTrue(PoseGuideShown() && PoseFeedbackShown());
        Assert.AreEqual(CurrentReleasePlate().centre, PoseOrigin(), "from the plate centre");
        Vector3 ideal = IdealPalmTip() - PoseOrigin();
        Vector3 actual = ActualPalmTip() - PoseOrigin();
        Assert.IsTrue(Near(ideal.magnitude, poseArrowLength, 0.0001f) && Near(actual.magnitude, poseArrowLength, 0.0001f), "arrow length");
        Vector3 expected = ManualPitchQuality.PalmAtTwist(SlotAxisNow(), Vector3.forward, IdealTwist(PitchType.Slider), false);
        Assert.IsTrue(Vector3.Angle(ideal, ManualPitchMath.Rotate(PlateFrame(), expected)) < 0.05f, "the ideal twist about the slot axis");
        Assert.IsTrue(Vector3.Distance(IdealPalmTip(), GuidePoint(IdealTwist(PitchType.Slider), 0f)) < 0.00001f, "on the guide's half circle");
        Assert.IsTrue(PoseLabelText(_resultQuality).Contains("Ideal Sup -45°") && PoseLabelText(_resultQuality).Contains("Error Pro +40°") &&
            !PoseLabelText(_resultQuality).Contains("Actual"), PoseLabelText(_resultQuality));
        Assert.IsTrue(FormText().Contains("twist ideal 回外 -45°   error 回内 +40°   snap "), FormText());
        Assert.IsTrue(Near(Vector3.Angle(ideal, actual), 40f, 0.1f), "the measured palm, 40 deg off: " + Vector3.Angle(ideal, actual));
        Assert.IsTrue(Near(debugPoseAngle, Vector3.Angle(ideal, actual), 0.1f), "the angle judged");
        // Another type's guide is not the one it was judged against: the palm leaves, the guide stays.
        SelectPitchTypeAt(PitchType.Curve, TestGravity, 0.02f);
        Assert.IsFalse(PoseFeedbackShown());
        Assert.IsTrue(PoseGuideShown());
        SelectPitchTypeAt(PitchType.Slider, TestGravity, 0.02f);
        Assert.IsTrue(PoseFeedbackShown(), "back on the type it was judged against");
        // The next hold clears the palm, never the guide.
        ClearReleaseFeedback();
        Assert.IsFalse(PoseFeedbackShown());
        Assert.IsTrue(PoseGuideShown());
        // A throw shows no palm; showPoseFeedback or showReleaseFeedback off shows none.
        LockForTest(new Vector3(0f, 0.75f, 0f));
        Assert.IsFalse(ReleaseForTest(TestChest, Vector3.zero, IdealHand(TestChest), Vector3.back * 0.5f));
        Assert.IsFalse(PoseFeedbackShown(), "not a pitch");
        Assert.IsTrue(TypeReleaseForTest(PitchType.Slider, TwistHand(IdealTwist(PitchType.Slider))));
        Assert.IsTrue(PoseFeedbackShown());
        showPoseFeedback = false;
        Assert.IsFalse(PoseFeedbackShown());
        showPoseFeedback = true;
        showReleaseFeedback = false;
        Assert.IsFalse(PoseFeedbackShown());
    }

    // The guide is shown in pitcher mode with the plate placed whenever showPoseGuide is on, and
    // never while the plate is moved or out of pitcher mode; with it off, only a pitch's palm brings it.
    [TsukimiTest]
    public void TheGuideIsShownInPitcherModeWhileThePlateStands()
    {
        Mimic.Join();
        Assert.IsFalse(PoseGuideShown(), "not in pitcher mode");
        Assert.IsTrue(PlateReadyForTest());
        Assert.IsTrue(PoseGuideShown());
        Assert.IsTrue(HoldPlateForTest());
        Assert.IsFalse(PoseGuideShown(), "moving the plate");
        Assert.IsTrue(CancelAdjust(""));
        Assert.IsTrue(PoseGuideShown());
        showPoseGuide = false;
        Assert.IsFalse(PoseGuideShown());
        Assert.IsTrue(TypeReleaseForTest(PitchType.Slider, TwistHand(IdealTwist(PitchType.Slider))));
        Assert.IsTrue(PoseGuideShown(), "a pitch's palm brings the guide it is judged against");
        ClearReleaseFeedback();
        Assert.IsFalse(PoseGuideShown());
    }

    // An early release judges the pose at the release and lays it over the same guide.
    [TsukimiTest]
    public void AnEarlyReleaseIsLaidOverTheSameGuide()
    {
        Mimic.Join();
        Assert.IsTrue(PlateReadyForTest());
        SwingForTest(Vector2.zero, 10f, 0.48f, 3, 71);
        Vector3 hand = PlatePointForTest(Vector2.zero, -0.15f);
        Assert.IsTrue(TrackedReleaseForTest(3, hand, 71, InputTrigger), debugReason);
        Assert.AreEqual(ReleasePlateMath.CrossPredicted, _resultCross);
        Assert.AreEqual(CurrentReleasePlate().centre, PoseOrigin());
        Assert.IsTrue(PoseFeedbackShown(), "the 4-Seam is drawn too (grey: not evaluated)");
    }

    // The guide's palms: the half circle of a twist runs from -s (snap -90) through the palm at
    // that twist (snap 0) to +s (snap 90), every point reads that twist, and the snap is the
    // angle tipped toward s. Both hands, several slots.
    [TsukimiTest]
    public void TheGuideIsTheHalfCircleOfEachTwistAboutTheSlotAxis()
    {
        bool[] hands = { false, true };
        Vector3[] axes = { Vector3.up, ManualPitchQuality.SlotAxis(new Vector3(0.7f, 0.6f, -0.2f)), Vector3.right };
        float[] twists = { -60f, -45f, 0f, 30f, 120f };
        float[] snaps = { -60f, -20f, 0f, 45f, 80f };
        for (int h = 0; h < hands.Length; h++)
            for (int a = 0; a < axes.Length; a++)
            {
                Vector3 s = axes[a];
                Assert.IsTrue(Vector3.Distance(GuidePalm(s, 30f, 90f, hands[h]), s) < 0.0001f, "snap 90 is +s");
                Assert.IsTrue(Vector3.Distance(GuidePalm(s, 30f, -90f, hands[h]), -s) < 0.0001f, "snap -90 is -s");
                for (int t = 0; t < twists.Length; t++)
                    for (int k = 0; k < snaps.Length; k++)
                    {
                        Vector3 palm = GuidePalm(s, twists[t], snaps[k], hands[h]);
                        string name = "hand " + h + " axis " + a + " twist " + twists[t] + " snap " + snaps[k];
                        Assert.IsTrue(Near(palm.magnitude, 1f, 0.0001f), name);
                        Assert.IsTrue(Near(Mathf.Asin(Mathf.Clamp(Vector3.Dot(palm, s), -1f, 1f)) * Mathf.Rad2Deg, snaps[k], 0.05f), name + ": snap");
                        Assert.IsTrue(Near(ManualPitchQuality.Twist(s, Vector3.forward, palm, hands[h]), twists[t], 0.05f), name + ": twist");
                    }
            }
    }

    // A palm on the ideal half circle is ideal up to the snap limit and BAD beyond it, for every
    // evaluated type (near the axis every type's band would cover it); the label says why.
    [TsukimiTest]
    public void APalmTippedBeyondTheSnapLimitIsBad()
    {
        Mimic.Join();
        ActiveForTest(GloveBehaviour.HandRight);
        Assert.IsTrue(CalibrateForTest(Overhand));
        Assert.AreEqual(50f, SnapLimit());
        float slider = IdealTwist(PitchType.Slider);
        Assert.IsTrue(TypeReleaseForTest(PitchType.Slider, HandWith(Vector3.right, GuidePalm(SlotAxisNow(), slider, 45f, false))));
        Assert.IsTrue(!_resultQuality.snapLimited && debugQuality == 1f, "snap 45: ideal");
        Assert.IsTrue(TypeReleaseForTest(PitchType.Slider, HandWith(Vector3.right, GuidePalm(SlotAxisNow(), slider, 55f, false))));
        Assert.IsTrue(_resultQuality.snapLimited && debugPoseQuality == 0f, "snap 55: BAD");
        Assert.IsTrue(PoseLabelText(_resultQuality).Contains("Snap 55° > 50°"), PoseLabelText(_resultQuality));
        Assert.IsTrue(FormText().Contains("beyond the limit 50: BAD"), FormText());
        poseSnapLimit = 90f;
        Assert.IsTrue(TypeReleaseForTest(PitchType.Slider, HandWith(Vector3.right, GuidePalm(SlotAxisNow(), slider, 55f, false))));
        Assert.IsTrue(!_resultQuality.snapLimited && debugQuality == 1f, "no limit");
    }

    // The wrist snapped down has no limit: the ideal arc goes on past straight down to the palm
    // facing away from the plate, so those palms are ideal (the snap limit is only upward), a palm
    // off that arc is still judged by the same band, and one tipped up behind it never is.
    [TsukimiTest]
    public void APalmSnappedDownPastStraightDownIsStillJudged()
    {
        Mimic.Join();
        ActiveForTest(GloveBehaviour.HandRight);
        Assert.IsTrue(CalibrateForTest(Overhand));
        float slider = IdealTwist(PitchType.Slider);
        Vector3 s = SlotAxisNow();
        float[] arcs = { -55f, -80f, -90f, -120f, -150f, -180f };
        for (int i = 0; i < arcs.Length; i++)
        {
            Vector3 palm = ManualPitchQuality.BandPalm(s, slider, 0f, arcs[i], false);
            Assert.IsTrue(TypeReleaseForTest(PitchType.Slider, HandWith(Vector3.right, palm)));
            Assert.IsTrue(_resultQuality.poseMeasured && !_resultQuality.snapLimited && debugQuality == 1f, "arc " + arcs[i] + ": ideal");
        }
        Assert.IsTrue(TypeReleaseForTest(PitchType.Slider, HandWith(Vector3.right, ManualPitchQuality.BandPalm(s, slider, 60f, -135f, false))));
        Assert.IsTrue(Near(_resultQuality.poseError, 60f, 0.05f) && debugPoseQuality == 0f, "60 deg off past straight down: BAD " + _resultQuality.poseError);
        Assert.IsTrue(PoseLabelText(_resultQuality).Contains("Error"), PoseLabelText(_resultQuality));
        Vector3 awayUp = -ManualPitchQuality.BandPalm(s, slider, 0f, 0f, false) * Mathf.Cos(0.5f) + s * Mathf.Sin(0.5f);
        Assert.IsTrue(TypeReleaseForTest(PitchType.Slider, HandWith(Vector3.right, awayUp)));
        Assert.IsTrue(debugPoseQuality == 0f && _resultQuality.poseAngle >= 90f, "behind and tipped up: never rewarded");
    }

    [TsukimiTest]
    public void TheMeasuredPalmTurnsFromGoodThroughWarningToBad()
    {
        Assert.AreEqual(goodPalmColor, QualityColor(1f));
        Assert.AreEqual(warnPalmColor, QualityColor(0.5f));
        Assert.AreEqual(badPalmColor, QualityColor(0f));
        Assert.AreEqual(badPalmColor, QualityColor(float.NaN));
        Color quarter = QualityColor(0.25f);
        Assert.IsTrue(Near(quarter.g, 0.5f * (badPalmColor.g + warnPalmColor.g), 0.0001f), "between bad and warning");
    }
}
