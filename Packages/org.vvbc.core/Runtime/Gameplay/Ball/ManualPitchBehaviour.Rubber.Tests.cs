using Tsukimi;
using UnityEngine;

// Pitcher mode by contact with the pitcher's plate. The mound is the test mound (forward to home
// is world -Z, the pitcher's right world -X); feet are given as seen from the rubber's centre.
public partial class ManualPitchBehaviour
{
    private const int RubberHold = 7;
    private static readonly Vector3 OnRubber = new Vector3(0f, 0.09f, 0f);
    private static readonly Vector3 BehindRubber = new Vector3(0f, 0.09f, -0.6f);

    // side to the pitcher's right, up from the rubber's surface, ahead toward home.
    private Vector3 FootForTest(Vector3 seen)
    {
        return _rubberCentre + new Vector3(-seen.x, seen.y, -seen.z);
    }

    private void PivotForTest(double time, Vector3 foot, int session)
    {
        TrackRubberAt(time, FootForTest(foot), session);
    }

    // Ready with rubber contact and the pivot foot not on it yet.
    private void RubberForTest()
    {
        ActiveForTest(GloveBehaviour.HandRight);
        PlaceRubberAt(TestCentre, TestPlate);
        rubberContact = true;
        offRubber = true;
    }

    // In pitcher mode at 1 s: the pivot foot touches, the ball is in the hand.
    private void OnRubberForTest()
    {
        RubberForTest();
        PivotForTest(0.0, OnRubber, RubberHold);
        PivotForTest(1.0, OnRubber, RubberHold);
    }

    [TsukimiTest]
    public void WithoutTheSettingReadyIsPitcherMode()
    {
        Assert.IsFalse(rubberContact, "the default");
        Assert.IsFalse(offRubber);
    }

    [TsukimiTest]
    public void TheRubberReachesTenCentimetresAroundAndTwentyUp()
    {
        PlaceRubberAt(TestCentre, TestPlate);
        Assert.IsTrue(Mathf.Abs(_rubberCentre.z - (TestCentre.z + 0.076f)) < 0.0001f, "MoundCenter lies on the front edge");
        Assert.AreEqual(FootOn, FootZone(FootForTest(new Vector3(0.40f, 0.19f, 0.17f)), false));
        Assert.AreEqual(FootOn, FootZone(FootForTest(new Vector3(-0.40f, 0.01f, -0.17f)), false));
        // The next three centimetres only keep a contact.
        Assert.AreEqual(FootLifted, FootZone(FootForTest(new Vector3(0f, 0.22f, 0f)), false));
        Assert.AreEqual(FootOn, FootZone(FootForTest(new Vector3(0f, 0.22f, 0f)), true));
        Assert.AreEqual(FootOn, FootZone(FootForTest(new Vector3(0f, 0.09f, -0.20f)), true));
        Assert.AreEqual(FootLifted, FootZone(FootForTest(new Vector3(0f, 0.24f, 0f)), true), "straight up");
        Assert.AreEqual(FootHome, FootZone(FootForTest(new Vector3(0f, 0.09f, 0.22f)), true));
        Assert.AreEqual(FootHome, FootZone(FootForTest(new Vector3(0.6f, 0.3f, 0.5f)), true), "a stride to home and to the side");
        Assert.AreEqual(FootAway, FootZone(FootForTest(new Vector3(0f, 0.09f, -0.22f)), true));
        Assert.AreEqual(FootAway, FootZone(FootForTest(new Vector3(0.45f, 0.09f, 0f)), true));
        Assert.AreEqual(FootNone, FootZone(Vector3.zero, true), "no bone");
    }

    [TsukimiTest]
    public void ThePivotFootIsTheThrowingArmsSide()
    {
        ActiveForTest(GloveBehaviour.HandRight);
        Assert.IsTrue(PivotFoot() == HumanBodyBones.RightFoot, "right-hander");
        ActiveForTest(GloveBehaviour.HandLeft);
        Assert.IsTrue(PivotFoot() == HumanBodyBones.LeftFoot, "left-hander");
    }

    [TsukimiTest]
    public void PitcherModeStartsAfterThePivotFootStayed()
    {
        RubberForTest();
        PivotForTest(1.0, OnRubber, RubberHold);
        PivotForTest(1.1, OnRubber, RubberHold);
        Assert.IsTrue(offRubber, "not yet");
        PivotForTest(1.12, BehindRubber, RubberHold);
        PivotForTest(1.14, OnRubber, RubberHold);
        PivotForTest(1.25, OnRubber, RubberHold);
        Assert.IsTrue(offRubber, "walking over it starts the time again");
        PivotForTest(1.30, OnRubber, RubberHold);
        Assert.IsFalse(offRubber);
    }

    [TsukimiTest]
    public void AShakingFootKeepsPitcherMode()
    {
        OnRubberForTest();
        for (int i = 0; i < 6; i++)
        {
            PivotForTest(1.1 + i * 0.1, new Vector3(0f, (i & 1) == 0 ? 0.22f : 0.19f, (i & 1) == 0 ? 0.20f : 0.17f), RubberHold);
            Assert.IsFalse(offRubber, "sample " + i);
            Assert.IsTrue(_footOn);
        }
    }

    [TsukimiTest]
    public void SteppingOffBehindOrToTheSideEndsItAtOnce()
    {
        OnRubberForTest();
        PivotForTest(1.02, BehindRubber, RubberHold);
        Assert.IsTrue(offRubber, "behind");
        OnRubberForTest();
        PivotForTest(1.02, new Vector3(0.5f, 0.09f, 0f), RubberHold);
        Assert.IsTrue(offRubber, "to the side");
    }

    [TsukimiTest]
    public void ThePitchingMotionKeepsItForHalfASecond()
    {
        Vector3 home = new Vector3(0f, 0.2f, 0.4f);
        Vector3 lifted = new Vector3(0f, 0.3f, 0f);
        OnRubberForTest();
        PivotForTest(1.0, lifted, RubberHold);
        PivotForTest(1.3, home, RubberHold);
        PivotForTest(1.49, home, RubberHold);
        Assert.IsFalse(offRubber, "lifted, then toward home");
        PivotForTest(1.51, home, RubberHold);
        Assert.IsTrue(offRubber, "over");
        OnRubberForTest();
        PivotForTest(1.0, home, RubberHold);
        PivotForTest(1.4, OnRubber, RubberHold);
        PivotForTest(2.0, OnRubber, RubberHold);
        Assert.IsFalse(offRubber, "touched again: it goes on at once");
        PivotForTest(2.1, lifted, RubberHold);
        PivotForTest(2.2, BehindRubber, RubberHold);
        Assert.IsTrue(offRubber, "a lifted foot put down behind steps off");
    }

    [TsukimiTest]
    public void WithoutTheBallInTheHandLeavingEndsItAtOnce()
    {
        Vector3 home = new Vector3(0f, 0.2f, 0.4f);
        OnRubberForTest();
        PivotForTest(1.02, home, -1);
        Assert.IsTrue(offRubber);
        OnRubberForTest();
        PivotForTest(1.02, home, RubberHold);
        Assert.IsFalse(offRubber);
        PivotForTest(1.04, home, -1);
        Assert.IsTrue(offRubber, "released during the motion");
    }

    [TsukimiTest]
    public void ACrossingKeepsItUntilTheRelease()
    {
        OnRubberForTest();
        _crossed = true;
        _crossSession = RubberHold;
        PivotForTest(1.02, BehindRubber, RubberHold);
        PivotForTest(3.0, BehindRubber, RubberHold);
        Assert.IsFalse(offRubber, "even behind the rubber");
        ClearCrossing();
        PivotForTest(3.02, BehindRubber, -1);
        Assert.IsTrue(offRubber);
    }

    [TsukimiTest]
    public void AnAvatarWithoutFeetWorksAsWithoutTheSetting()
    {
        RubberForTest();
        TrackRubberAt(1.0, Vector3.zero, RubberHold);
        Assert.IsFalse(offRubber);
        TrackRubberAt(2.0, Vector3.zero, -1);
        Assert.IsFalse(offRubber);
    }

    [TsukimiTest]
    public void TheHandPassingThePlateOffTheRubberIsNoCrossing()
    {
        Mimic.Join();
        RubberForTest();
        Assert.IsTrue(CalibrateForTest(Overhand));
        SetReleasePlate(ReleasePlateMath.Build(TestP0(), TestCentre, TestPlate, releasePlateWidth, releasePlateHeight));
        FrameForTest(10, PlatePointForTest(Vector2.zero, -0.1f), RubberHold);
        Assert.IsFalse(FrameForTest(11, PlatePointForTest(Vector2.zero, 0.1f), RubberHold));
        Assert.IsFalse(HasCrossing(RubberHold));
        // The sample before pitcher mode is not joined to the first one in it.
        FrameForTest(12, PlatePointForTest(Vector2.zero, -0.1f), RubberHold);
        SetOffRubber(false);
        Assert.IsFalse(FrameForTest(13, PlatePointForTest(Vector2.zero, 0.1f), RubberHold));
        FrameForTest(14, PlatePointForTest(Vector2.zero, -0.1f), RubberHold);
        Assert.IsTrue(FrameForTest(15, PlatePointForTest(Vector2.zero, 0.1f), RubberHold), "both in pitcher mode");
        SetOffRubber(true);
        Assert.IsFalse(HasCrossing(RubberHold), "stepping off forgets it");
        Assert.IsFalse(AutoReleaseDueAt(99));
    }

    [TsukimiTest]
    public void TheLockIsMadeOffTheRubberAndOutlivesTheFeet()
    {
        Mimic.Join();
        RubberForTest();
        Assert.IsTrue(CalibrateForTest(Overhand));
        Assert.IsTrue(LockToLeadAt(0.2f, 0.6f, PitchType.Curve, TestP0(), TestPlate, TestNormal, TestGravity, 0.02f), "a lead before the contact");
        LockForTest(new Vector3(0.2f, 0.6f, 0f));
        int epoch = _lockEpoch;
        PivotForTest(1.0, OnRubber, RubberHold);
        PivotForTest(1.2, OnRubber, RubberHold);
        Assert.IsFalse(offRubber);
        Assert.AreEqual(PitchType.Curve, CourseFor(PitchType.Curve).pitchType);
        Assert.IsTrue(CourseFor(PitchType.Curve).ready, "ready to pitch");
        PivotForTest(1.3, BehindRubber, RubberHold);
        Assert.IsTrue(offRubber);
        Assert.AreEqual(StateLockedReady, state);
        Assert.AreEqual(epoch, _lockEpoch);
        ReleasedOffRubber();
        Assert.AreEqual(StateTargeting, state, "a throw frees it");
        Assert.AreEqual(PitchType.Curve, SelectedPitchType(), "the type stays");
    }

    [TsukimiTest]
    public void TheReleasePlateIsNotGrabbedOffTheRubber()
    {
        RubberForTest();
        Assert.IsFalse(HoldPlateForTest());
        SetOffRubber(false);
        Assert.IsTrue(HoldPlateForTest());
        SetOffRubber(true);
        Assert.IsTrue(Adjusting(), "a move goes on");
    }
}
