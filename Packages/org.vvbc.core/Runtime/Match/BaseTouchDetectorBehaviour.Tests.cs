using Tsukimi;
using UnityEngine;

// Base contact: five regions OR-ed per base, enter / exit only on the OR, bases independent.
// Geometry and regions are passed in (the zones and bones are read only in the event wrappers).
public partial class BaseTouchDetectorBehaviour
{
    private static readonly Vector3 Far = new Vector3(50f, 0f, 50f);

    // 1B at (20, 0.1, 20), a 0.4 x 0.2 x 0.4 box; 2B at (0, 0.1, 40); no Home or 3B.
    private void ResetDetectorForTest()
    {
        for (int b = 0; b < ContactRules.BaseCount; b++)
        {
            _hasBase[b] = false;
            _cut[b] = 0f;
            _capsule[b] = false;
            _parts[b] = 0;
            _enters[b] = 0;
            _exits[b] = 0;
        }
        for (int i = 0; i < ContactRules.SphereCount; i++) SetSphere(i, Far, true);
        _touchMask = 0;
        _queued = 0;
        _missedCapsuleExits = 0;
        sphereRadius = 0.1f;
        sphereReleaseMargin = 0.03f;
        activationDistance = 4f;
        capsuleReleaseMargin = 1f;
        SetBaseGeometry(1, new Vector3(20f, 0.1f, 20f), Quaternion.identity, new Vector3(0.2f, 0.1f, 0.2f));
        SetBaseGeometry(2, new Vector3(0f, 0.1f, 40f), Quaternion.identity, new Vector3(0.2f, 0.1f, 0.2f));
    }

    private static readonly Vector3 OnFirst = new Vector3(20f, 0.1f, 20f);
    private static readonly Vector3 NearFirst = new Vector3(20.5f, 0f, 20f);

    [TsukimiTest]
    public void CapsuleAloneTouchesAndLeaves()
    {
        ResetDetectorForTest();
        SetCapsuleFlag(1, true);
        Assert.AreEqual(2, Evaluate(NearFirst), "1B touched");
        Assert.AreEqual(1, GetEnterCount(1));
        Assert.AreEqual(ContactRules.TypeBaseTouchEnter, GetLastEventType());
        Assert.AreEqual(ContactRules.PartCapsule, GetLastEventParts());
        SetCapsuleFlag(1, false);
        Assert.AreEqual(0, Evaluate(NearFirst));
        Assert.AreEqual(1, GetExitCount(1));
        Assert.AreEqual(ContactRules.TypeBaseTouchExit, GetLastEventType());
        Assert.AreEqual(2, GetQueuedCount(), "one enter and one exit for the collector");
    }

    [TsukimiTest]
    public void EachHandAndFootTouchesOnItsOwn()
    {
        int[] parts = { ContactRules.PartLeftHand, ContactRules.PartRightHand, ContactRules.PartLeftFoot, ContactRules.PartRightFoot };
        for (int i = 0; i < ContactRules.SphereCount; i++)
        {
            ResetDetectorForTest();
            SetSphere(i, OnFirst, true);
            Evaluate(NearFirst);
            Assert.AreEqual(1, GetEnterCount(1));
            Assert.AreEqual(parts[i], GetParts(1));
            SetSphere(i, Far, true);
            Evaluate(NearFirst);
            Assert.AreEqual(1, GetExitCount(1));
        }
    }

    [TsukimiTest]
    public void HapticsFollowTheTouchSide()
    {
        Assert.AreEqual(1, TouchHapticHands(ContactRules.PartLeftHand));
        Assert.AreEqual(1, TouchHapticHands(ContactRules.PartLeftFoot));
        Assert.AreEqual(2, TouchHapticHands(ContactRules.PartRightHand));
        Assert.AreEqual(2, TouchHapticHands(ContactRules.PartRightFoot));
        Assert.AreEqual(2, TouchHapticHands(ContactRules.PartCapsule | ContactRules.PartRightFoot | ContactRules.PartRightHand));
        Assert.AreEqual(3, TouchHapticHands(ContactRules.PartLeftHand | ContactRules.PartRightFoot));
        Assert.AreEqual(3, TouchHapticHands(ContactRules.PartCapsule));
    }

    [TsukimiTest]
    public void SeveralRegionsAreOneTouchAndSwappingRegionsSendsNothing()
    {
        ResetDetectorForTest();
        SetCapsuleFlag(1, true);
        SetSphere(3, OnFirst, true);   // right foot
        Evaluate(NearFirst);
        Assert.AreEqual(1, GetEnterCount(1), "two regions at once: one enter");
        Assert.AreEqual(ContactRules.PartCapsule | ContactRules.PartRightFoot, GetParts(1));
        SetSphere(0, OnFirst, true);   // left hand joins
        Evaluate(NearFirst);
        SetSphere(3, Far, true);       // right foot leaves
        SetCapsuleFlag(1, false);
        Evaluate(NearFirst);
        Assert.AreEqual(1, GetEnterCount(1));
        Assert.AreEqual(0, GetExitCount(1), "the left hand still touches");
        Assert.AreEqual(ContactRules.PartLeftHand, GetParts(1));
        SetSphere(0, Far, true);
        Evaluate(NearFirst);
        Assert.AreEqual(1, GetExitCount(1), "the last region left");
        SetSphere(2, OnFirst, true);
        Evaluate(NearFirst);
        Assert.AreEqual(2, GetEnterCount(1), "touching the same base again is a new enter");
    }

    [TsukimiTest]
    public void BasesAreIndependent()
    {
        ResetDetectorForTest();
        SetSphere(0, OnFirst, true);
        SetSphere(1, new Vector3(0f, 0.1f, 40f), true);
        Assert.AreEqual(2 | 4, Evaluate(NearFirst));
        Assert.AreEqual(1, GetEnterCount(1));
        Assert.AreEqual(1, GetEnterCount(2));
        SetSphere(1, Far, true);
        Assert.AreEqual(2, Evaluate(NearFirst));
        Assert.AreEqual(1, GetExitCount(2));
        Assert.AreEqual(0, GetExitCount(1));
        Assert.AreEqual(0, GetEnterCount(0), "no Home base configured");
    }

    [TsukimiTest]
    public void AMissingBoneDisablesOnlyItsSphere()
    {
        ResetDetectorForTest();
        SetSphere(0, OnFirst, false);          // left hand bone not available
        Evaluate(NearFirst);
        Assert.AreEqual(0, GetEnterCount(1));
        SetSphere(2, OnFirst, true);
        Evaluate(NearFirst);
        Assert.AreEqual(ContactRules.PartLeftFoot, GetParts(1));
        Assert.IsFalse(ContactRules.ValidPoint(Vector3.zero), "a zero bone position is a missing bone");
    }

    [TsukimiTest]
    public void ARotatedBoxIsTestedInItsOwnSpace()
    {
        ResetDetectorForTest();
        Quaternion turn = Quaternion.Euler(0f, 45f, 0f);
        SetBaseGeometry(1, new Vector3(20f, 0.1f, 20f), turn, new Vector3(0.2f, 0.1f, 0.2f));
        // (0.22, 0, 0.22) from the centre would touch an axis-aligned box (0.028 m from its
        // corner), but along the rotated box's local axis it is 0.311 m out, beyond 0.2 + 0.1.
        Assert.IsTrue(ContactRules.SphereTouchesBox(new Vector3(20.22f, 0.1f, 20.22f), 0.1f, new Vector3(20f, 0.1f, 20f), Quaternion.identity, new Vector3(0.2f, 0.1f, 0.2f)));
        SetSphere(0, new Vector3(20.22f, 0.1f, 20.22f), true);
        Evaluate(NearFirst);
        Assert.AreEqual(0, GetEnterCount(1));
        // (0.24, 0, 0) is 0.17 m along both local axes: inside the rotated box.
        SetSphere(0, new Vector3(20.24f, 0.1f, 20f), true);
        Evaluate(NearFirst);
        Assert.AreEqual(1, GetEnterCount(1));
    }

    // Home plate: a 0.432 m square with its two +Z corners cut by half the width, a pentagon whose
    // point is at +Z. The cut corners no longer touch; the point, the cut edges and the back do.
    [TsukimiTest]
    public void ACutBoxIsThePentagonOfHomePlate()
    {
        ResetDetectorForTest();
        Vector3 home = new Vector3(0f, 0.1f, 0f);
        Vector3 half = new Vector3(0.216f, 0.1f, 0.216f);
        SetBaseGeometry(0, home, Quaternion.identity, half);
        SetBaseCornerCut(0, 0.216f);
        SetSphere(0, new Vector3(0.2f, 0.1f, 0.2f), true);    // a cut corner: 0.13 m from the edge
        Evaluate(Far);
        Assert.AreEqual(0, GetEnterCount(0), "a cut corner is outside");
        SetSphere(0, new Vector3(-0.2f, 0.1f, -0.2f), true);  // a back corner is kept
        Evaluate(Far);
        Assert.AreEqual(1, GetEnterCount(0));
        Assert.IsTrue(SphereTouchesCutBox(new Vector3(0f, 0.1f, 0.25f), 0.05f, home, Quaternion.identity, half, 0.216f), "0.034 m beyond the point");
        Assert.IsFalse(SphereTouchesCutBox(new Vector3(0f, 0.1f, 0.27f), 0.05f, home, Quaternion.identity, half, 0.216f), "0.054 m beyond the point");
        Assert.IsTrue(SphereTouchesCutBox(new Vector3(0.1f, 0.1f, 0.15f), 0.05f, home, Quaternion.identity, half, 0.216f), "0.024 m off a cut edge");
        Assert.IsFalse(SphereTouchesCutBox(new Vector3(-0.1f, 0.1f, 0.2f), 0.05f, home, Quaternion.identity, half, 0.216f), "0.059 m off the other cut edge");
        Assert.IsTrue(SphereTouchesCutBox(new Vector3(0.25f, 0.1f, -0.1f), 0.05f, home, Quaternion.identity, half, 0.216f), "a side face is unchanged");
        Assert.IsFalse(SphereTouchesCutBox(new Vector3(0f, 0.25f, 0f), 0.05f, home, Quaternion.identity, half, 0.216f), "above the top");
        // Rotated with the base: turned 180 degrees, the point is at -Z.
        Quaternion turn = Quaternion.Euler(0f, 180f, 0f);
        Assert.IsTrue(SphereTouchesCutBox(new Vector3(0f, 0.1f, -0.25f), 0.05f, home, turn, half, 0.216f));
        Assert.IsFalse(SphereTouchesCutBox(new Vector3(0.2f, 0.1f, -0.2f), 0.05f, home, turn, half, 0.216f));
    }

    [TsukimiTest]
    public void TouchingTheSurfaceCountsAndJustBeyondDoesNot()
    {
        ResetDetectorForTest();
        SetSphere(0, new Vector3(20.31f, 0.1f, 20f), true);   // 0.11 from the face: apart
        Evaluate(NearFirst);
        Assert.AreEqual(0, GetEnterCount(1));
        SetSphere(0, new Vector3(20.299f, 0.1f, 20f), true);  // within 0.10: touches
        Evaluate(NearFirst);
        Assert.AreEqual(1, GetEnterCount(1));
        SetSphere(0, new Vector3(20.34f, 0.1f, 20f), true);   // beyond the release margin: apart
        Evaluate(NearFirst);
        Assert.AreEqual(1, GetExitCount(1));
        Assert.IsTrue(ContactRules.SphereTouchesBox(new Vector3(0.25f, 0f, 0f), 0.05f, Vector3.zero, Quaternion.identity, new Vector3(0.2f, 0.1f, 0.2f)));
        Assert.IsFalse(ContactRules.SphereTouchesBox(new Vector3(0.2501f, 0.1501f, 0f), 0.05f, Vector3.zero, Quaternion.identity, new Vector3(0.2f, 0.1f, 0.2f)), "a corner is measured diagonally");
    }

    [TsukimiTest]
    public void ACapsuleLeftInsideIsClearedOnceThePlayerIsAway()
    {
        ResetDetectorForTest();
        SetCapsuleFlag(1, true);
        Evaluate(NearFirst);
        Assert.AreEqual(1, GetEnterCount(1));
        // The exit never came (teleport, respawn): the player is now 10 m away.
        Evaluate(new Vector3(30f, 0f, 20f));
        Assert.IsFalse(GetCapsule(1));
        Assert.AreEqual(1, GetExitCount(1));
        Assert.AreEqual(1, GetMissedCapsuleExitCount());
        Assert.AreEqual(0, GetTouchMask());
    }

    [TsukimiTest]
    public void SamplingRunsOnlyNearABaseOrWhileTouching()
    {
        ResetDetectorForTest();
        Assert.IsTrue(ShouldTrack(new Vector3(22f, 0f, 22f)), "within 4 m of 1B");
        Assert.IsFalse(ShouldTrack(new Vector3(10f, 0f, 10f)));
        SetCapsuleFlag(2, true);
        Assert.IsTrue(ShouldTrack(new Vector3(10f, 0f, 10f)), "a capsule inside keeps it running");
        SetCapsuleFlag(2, false);
        _touchMask = 2;
        Assert.IsTrue(ShouldTrack(new Vector3(10f, 0f, 10f)), "until the exit is sent");
    }

    // The zones' trigger stay sets the capsule flag again and again (or after a missed enter);
    // only the OR of the regions sends an event.
    [TsukimiTest]
    public void StaysFillInAMissedEnterAndNeverRepeatIt()
    {
        ResetDetectorForTest();
        for (int i = 0; i < 5; i++)
        {
            SetCapsuleFlag(1, true);      // stay, the enter was missed
            Evaluate(NearFirst);
        }
        Assert.AreEqual(1, GetEnterCount(1), "one enter however many stays");
        SetCapsuleFlag(1, false);         // exit
        Evaluate(NearFirst);
        Assert.AreEqual(1, GetExitCount(1));
        SetCapsuleFlag(1, true);          // a stay after coming back in
        Evaluate(NearFirst);
        Assert.AreEqual(2, GetEnterCount(1), "re-entering is a new touch");
        SetCapsuleFlag(1, false);
        SetCapsuleFlag(1, true);          // exit and stay out of order within one frame
        Evaluate(NearFirst);
        Assert.AreEqual(2, GetEnterCount(1), "no flicker between frames");
        Assert.AreEqual(1, GetExitCount(1));
    }

    // The margin keeps a touch at the edge one touch; it belongs to that hand or foot on that base only.
    [TsukimiTest]
    public void AFootAtTheEdgeIsOneTouchUntilItIsBeyondTheMargin()
    {
        ResetDetectorForTest();
        Vector3 inside = new Vector3(20.295f, 0.1f, 20f);
        Vector3 edge = new Vector3(20.32f, 0.1f, 20f);       // 0.12 from the face
        SetSphere(2, edge, true);
        Evaluate(NearFirst);
        Assert.AreEqual(0, GetEnterCount(1), "the margin does not widen the way in");
        for (int i = 0; i < 4; i++)
        {
            SetSphere(2, inside, true);
            Evaluate(NearFirst);
            SetSphere(2, edge, true);
            Evaluate(NearFirst);
        }
        Assert.AreEqual(1, GetEnterCount(1), "shaking at the edge is one touch");
        Assert.AreEqual(0, GetExitCount(1));
        SetSphere(3, edge, true);
        Evaluate(NearFirst);
        Assert.AreEqual(ContactRules.PartLeftFoot, GetParts(1), "the other foot has no margin of its own yet");
        SetSphere(2, new Vector3(20.331f, 0.1f, 20f), true);
        Evaluate(NearFirst);
        Assert.AreEqual(1, GetExitCount(1), "beyond 0.13: left");
        SetSphere(2, edge, true);
        Evaluate(NearFirst);
        Assert.AreEqual(1, GetEnterCount(1), "and back within the margin only is no new touch");
    }

    [TsukimiTest]
    public void TheMarginHoldsAtTheCutEdgeOfHomeAndOnARotatedBase()
    {
        ResetDetectorForTest();
        SetBaseGeometry(0, new Vector3(0f, 0.1f, 0f), Quaternion.identity, new Vector3(0.216f, 0.1f, 0.216f));
        SetBaseCornerCut(0, 0.216f);
        // Straight out from the middle of the cut edge x + z = 0.216.
        const float d = 0.70710678f;
        SetSphere(0, new Vector3(0.108f + 0.12f * d, 0.1f, 0.108f + 0.12f * d), true);
        Evaluate(Far);
        Assert.AreEqual(0, GetEnterCount(0));
        SetSphere(0, new Vector3(0.108f + 0.09f * d, 0.1f, 0.108f + 0.09f * d), true);
        Evaluate(Far);
        Assert.AreEqual(1, GetEnterCount(0));
        SetSphere(0, new Vector3(0.108f + 0.12f * d, 0.1f, 0.108f + 0.12f * d), true);
        Evaluate(Far);
        Assert.AreEqual(0, GetExitCount(0), "within the margin of the cut edge");
        SetSphere(0, new Vector3(0.108f + 0.14f * d, 0.1f, 0.108f + 0.14f * d), true);
        Evaluate(Far);
        Assert.AreEqual(1, GetExitCount(0));

        ResetDetectorForTest();
        SetBaseGeometry(1, new Vector3(20f, 0.1f, 20f), Quaternion.Euler(0f, 45f, 0f), new Vector3(0.2f, 0.1f, 0.2f));
        SetSphere(0, new Vector3(20f + 0.29f * d, 0.1f, 20f + 0.29f * d), true);
        Evaluate(NearFirst);
        Assert.AreEqual(1, GetEnterCount(1));
        SetSphere(0, new Vector3(20f + 0.32f * d, 0.1f, 20f + 0.32f * d), true);
        Evaluate(NearFirst);
        Assert.AreEqual(0, GetExitCount(1));
        SetSphere(0, new Vector3(20f + 0.34f * d, 0.1f, 20f + 0.34f * d), true);
        Evaluate(NearFirst);
        Assert.AreEqual(1, GetExitCount(1));
    }
}
