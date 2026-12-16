using Tsukimi;
using UnityEngine;

// The v1 low-profile director: C1 for pitches, C2 after 1.5 s or the first bounce (cut in wide,
// then zoomed), back to C1 when the play is over; a manual camera holds until Auto. The clock is
// passed in (the steps below the events); no virtual cameras are placed, only the choice is checked.
public partial class BroadcastDirectorBehaviour
{
    private static readonly Vector3 Plate = new Vector3(0f, 0.18f, -18.52f);

    [TsukimiTest]
    public void NothingIsOnAirUntilTheBroadcastStarts()
    {
        Assert.AreEqual(-1, onAir);
        Batted(1f);
        PitchReleased();
        Assert.AreEqual(-1, onAir);
        Assert.AreEqual(PhaseIdle, _phase);
        Begin();
        Assert.IsTrue(running);
        Assert.AreEqual(ShotC1, onAir);
        Assert.IsFalse(manual);
    }

    [TsukimiTest]
    public void C1HoldsForOneAndAHalfSecondsAfterContactThenC2CutsInWideAndZooms()
    {
        Begin();
        Batted(10f);
        LeaveC1(11f);
        Assert.AreEqual(ShotC1, onAir);
        LeaveC1(11.5f);
        Assert.AreEqual(ShotC2Wide, onAir);
        ZoomIn(11.6f);
        Assert.AreEqual(ShotC2Wide, onAir);
        ZoomIn(11.8f);
        Assert.AreEqual(ShotC2Follow, onAir);
    }

    [TsukimiTest]
    public void TheFirstBounceLeavesC1Early()
    {
        Begin();
        Batted(10f);
        StartFollow(10.4f);
        Assert.AreEqual(ShotC2Wide, onAir);
        // The delayed 1.5 s check that comes later changes nothing.
        LeaveC1(11.5f);
        Assert.AreEqual(ShotC2Wide, onAir);
        Assert.AreEqual(PhaseWide, _phase);
    }

    [TsukimiTest]
    public void ThePitcherHoldingTheBallAtThePlateEndsThePlay()
    {
        Begin();
        Batted(0f);
        LeaveC1(1.5f);
        ZoomIn(1.8f);
        Assert.IsTrue(FollowStep(5f, true, new Vector3(30f, 1f, -60f)));
        Assert.IsTrue(FollowStep(6f, true, Plate));
        Assert.IsTrue(FollowStep(7f, true, Plate));
        Assert.AreEqual(ShotC2Follow, onAir);
        Assert.IsFalse(FollowStep(7.5f, true, Plate));
        Assert.AreEqual(ShotC1, onAir);
        Assert.AreEqual(PhaseIdle, _phase);
    }

    [TsukimiTest]
    public void ABallLeftAtThePlateWithoutBeingHeldDoesNotEndThePlay()
    {
        Begin();
        Batted(0f);
        LeaveC1(1.5f);
        Assert.IsTrue(FollowStep(2f, true, Plate));
        Assert.IsTrue(FollowStep(3f, false, Plate));
        Assert.IsTrue(FollowStep(4f, true, Plate));
        Assert.IsTrue(FollowStep(5f, true, Plate));
        Assert.IsFalse(FollowStep(5.5f, true, Plate));
    }

    [TsukimiTest]
    public void AFollowEndsAfterFortySeconds()
    {
        Begin();
        Batted(0f);
        LeaveC1(1.5f);
        Assert.IsTrue(FollowStep(41f, false, Vector3.zero));
        Assert.IsFalse(FollowStep(41.5f, false, Vector3.zero));
        Assert.AreEqual(ShotC1, onAir);
    }

    [TsukimiTest]
    public void APitchCutsToC1AtOnce()
    {
        Begin();
        Batted(0f);
        LeaveC1(1.5f);
        ZoomIn(1.8f);
        PitchReleased();
        Assert.AreEqual(ShotC1, onAir);
        Assert.IsFalse(FollowStep(2f, true, Plate));
    }

    [TsukimiTest]
    public void AManualCameraHoldsUntilAuto()
    {
        Begin();
        SelectCamera(CameraC2);
        Assert.IsTrue(manual);
        Assert.AreEqual(ShotC2, onAir);
        // The automatic choice moves on underneath; a held C2 follows the play.
        Batted(0f);
        Assert.AreEqual(ShotC2, onAir);
        LeaveC1(1.5f);
        Assert.AreEqual(ShotC2Follow, onAir);
        SelectCamera(CameraC1);
        ZoomIn(1.8f);
        Assert.AreEqual(ShotC1, onAir);
        SelectCamera(CameraAuto);
        Assert.IsFalse(manual);
        Assert.AreEqual(ShotC2Follow, onAir);
    }

    [TsukimiTest]
    public void StoppingClearsTheShotAndIgnoresLaterEvents()
    {
        Begin();
        Batted(0f);
        End();
        Assert.AreEqual(-1, onAir);
        LeaveC1(2f);
        SelectCamera(CameraC2);
        Assert.AreEqual(-1, onAir);
        Assert.IsFalse(manual);
        Begin();
        Assert.AreEqual(ShotC1, onAir);
    }
}
