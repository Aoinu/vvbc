using Tsukimi;
using UnityEngine;
using VRC.SDKBase;

public partial class GloveBehaviour
{
    // Three types: 0 fielder (the base), 1 catcher's mitt (pocket sphere), 2 first baseman's mitt.
    private void SetUpThreeTypes()
    {
        _listener = null; // the menu row is tested on its own (GloveLockerBehaviour)
        typeNames = new string[] { "Fielder", "Catcher", "First Base" };
        roleTypeLists = new string[] { "0", "1", "2", "0", "0", "0", "0 2", "0", "0" };
        typePocketSphere = new bool[] { false, true, false };
        typeSphereRadius = new float[] { 0f, 0.25f, 0f };
    }

    [TsukimiTest]
    public void RoleListsAreReadFromTheirText()
    {
        Assert.AreEqual(1, ParseTypeMask("", 3), "empty: type 0");
        Assert.AreEqual(1, ParseTypeMask(null, 3));
        Assert.AreEqual(2, ParseTypeMask("1", 3));
        Assert.AreEqual(5, ParseTypeMask("0 2", 3));
        Assert.AreEqual(5, ParseTypeMask("2,0", 3));
        Assert.AreEqual(2, ParseTypeMask("1 7", 3), "an id outside the catalog is skipped");
        Assert.AreEqual(1, ParseTypeMask("9", 3), "nothing valid: type 0");
        Assert.AreEqual(2, ParseFirstType("2,0", 3), "the first valid id is the default");
        Assert.AreEqual(1, ParseFirstType("7 1", 3));
        Assert.AreEqual(0, ParseFirstType("", 3));
        Assert.AreEqual(1 << 12, ParseTypeMask("12", 16));
    }

    [TsukimiTest]
    public void AFielderOfAMatchWearsTheDefaultOfTheRole()
    {
        SetUpThreeTypes();
        Mimic.Join();
        Start();
        Assert.AreEqual(3, TypeCount());
        Assert.AreEqual(3, typeCount, "published for the locker");
        Assert.AreEqual(0, gloveType);
        SetAutomaticEquipment(true, true, true, AutoReasonDefense, 1);   // C, dead ball
        Assert.IsTrue(equipped);
        Assert.AreEqual(1, gloveType, "the catcher's mitt");
        Assert.IsTrue(CatchIsSphere(), "the mitt catches with the pocket sphere");
        SetAutomaticEquipment(true, true, true, AutoReasonDefense, 2);   // moved to 1B
        Assert.AreEqual(2, gloveType);
        Assert.IsFalse(CatchIsSphere());
        SetAutomaticEquipment(true, false, true, AutoReasonOffense, NoRole);
        Assert.AreEqual(2, gloveType, "the offense keeps the type it had (the glove is off)");
        SetAutomaticEquipment(false, false, true, AutoReasonNone, NoRole);
        Assert.AreEqual(0, gloveType, "after the match: the free choice");
    }

    [TsukimiTest]
    public void AMatchOffersOnlyTheRolesTypesWhileTheBallIsDead()
    {
        SetUpThreeTypes();
        Mimic.Join();
        Start();
        SetAutomaticEquipment(true, true, true, AutoReasonDefense, 6);   // LF: "0 2"
        Assert.AreEqual(0, gloveType);
        Assert.IsFalse(TypeSelectable(1), "not in the LF list");
        Assert.IsFalse(SelectType(1));
        Assert.IsTrue(SelectType(2));
        Assert.AreEqual(2, gloveType);
        Assert.AreEqual(2, RolePreference(6), "kept for the role");
        Assert.AreEqual(0, ManualType(), "the free choice is not changed");
        SetAutomaticEquipment(true, true, false, AutoReasonDefense, 6);  // live
        Assert.IsFalse(TypeSelectable(0), "no change while the ball is live");
        SetAutomaticEquipment(true, true, true, AutoReasonDefense, 0);   // P: "0"
        Assert.AreEqual(0, gloveType, "another role uses its own list");
        SetAutomaticEquipment(true, true, true, AutoReasonDefense, 6);
        Assert.AreEqual(2, gloveType, "back on LF: the preference of LF");
    }

    [TsukimiTest]
    public void OutsideAMatchAnyTypeCanBeChosen()
    {
        SetUpThreeTypes();
        Mimic.Join();
        Start();
        Assert.IsTrue(TypeSelectable(1));
        Assert.IsTrue(SelectType(1));
        Assert.AreEqual(1, gloveType);
        Assert.AreEqual(1, ManualType());
        Assert.IsFalse(SelectType(3), "outside the catalog");
        Assert.AreEqual(1, gloveType);
    }

    [TsukimiTest]
    public void TheTypeWaitsForTheBallToLeaveTheGlove()
    {
        SetUpThreeTypes();
        Mimic.Join();
        Start();
        SetEquipped(true);
        HoldBall(transform, BallInSocket, Vector3.zero);
        Assert.IsTrue(SelectType(1), "the choice is taken");
        Assert.AreEqual(0, gloveType, "but not worn with the ball inside");
        Assert.IsTrue(IsTypePending());
        Assert.AreEqual("Catcher", pendingTypeName, "the locker reads the waiting type");
        Assert.AreEqual("Fielder", wornTypeName);
        _ReleaseBall();
        Assert.AreEqual(1, gloveType, "worn once the ball left");
        Assert.IsFalse(IsTypePending());
        Assert.AreEqual("", pendingTypeName);
        Assert.AreEqual(1, wornType);
        Assert.AreEqual("Catcher", wornTypeName);
    }

    [TsukimiTest]
    public void TheTypeAndItsFineAdjustmentReachOtherClients()
    {
        SetUpThreeTypes();
        Mimic.Join();
        VRCPlayerApi other = Mimic.Join();
        Start();
        SelectType(2);
        Assert.IsTrue(_BeginCalibration());
        Assert.IsFalse(AdjustsBase(), "another type adjusts only its fine adjustment");
        _activeTypePosition = new Vector3(0.02f, 0f, 0f);
        Assert.IsTrue(DraftChanged());
        Assert.IsTrue(CommitDraft());
        Assert.AreEqual(new Vector3(0.02f, 0f, 0f), typeOffsetPosition);
        Assert.AreEqual(Vector3.zero, offsetPosition, "the base fitting is unchanged");
        Mimic.Deliver();
        Mimic.Become(other);
        Assert.AreEqual(2, gloveType);
        Assert.AreEqual(new Vector3(0.02f, 0f, 0f), typeOffsetPosition);
    }

    [TsukimiTest]
    public void AnotherTypeKeepsTheHandOfTheBaseAndChangesTheSharedSize()
    {
        SetUpThreeTypes();
        Mimic.Join();
        Start();
        SelectType(1);
        _BeginCalibration();
        SetDraftThrowHand(HandLeft);
        Assert.AreEqual(HandRight, DraftThrowHand(), "the hand belongs to the base glove");
        StepDraftScale(1);
        Assert.IsTrue(Mathf.Abs(DraftScale() - 1.05f) < 0.0001f, "the size is shared by every type and changes with any of them");
        Assert.IsTrue(DraftChanged());
        Assert.IsTrue(CommitDraft());
        Assert.IsTrue(Mathf.Abs(gloveScale - 1.05f) < 0.0001f, "saved as the one synced size");
        Assert.AreEqual(Vector3.zero, typeOffsetPosition, "the fine adjustment is unchanged");
        _BeginCalibration();
        _activeTypePosition = new Vector3(0.11f, 0f, 0f);
        Assert.IsFalse(DraftValid(), "past 0.10 m from the base glove");
        _activeTypePosition = Vector3.zero;
        _activeTypeRotation = Quaternion.Euler(0f, 31f, 0f);
        Assert.IsFalse(DraftValid(), "past 30 degrees");
        _activeTypeRotation = Quaternion.Euler(0f, 29f, 0f);
        Assert.IsTrue(DraftValid());
    }

    [TsukimiTest]
    public void TheFineAdjustmentIsInTheBaseGlovesFrame()
    {
        Mimic.Join();
        Start();
        _activePosition = new Vector3(0f, 0.05f, 0f);
        _activeRotation = Quaternion.Euler(0f, 90f, 0f);
        _activeScale = 1.2f;
        _activeTypePosition = new Vector3(0.1f, 0f, 0f);
        _activeTypeRotation = Quaternion.Euler(10f, 0f, 0f);
        RecomputeMountOffset();
        Vector3 expected = new Vector3(0f, 0.05f, 0f) + Quaternion.Euler(0f, 90f, 0f) * new Vector3(0.12f, 0f, 0f);
        Assert.IsTrue((_mountPosition - expected).magnitude < 0.0001f, "scaled and turned with the base glove");
        Quaternion rotation = Quaternion.Euler(0f, 90f, 0f) * Quaternion.Euler(10f, 0f, 0f);
        float dot = _mountRotation.x * rotation.x + _mountRotation.y * rotation.y + _mountRotation.z * rotation.z + _mountRotation.w * rotation.w;
        Assert.IsTrue(Mathf.Abs(dot) > 0.99999f, "base rotation x fine rotation");
    }

    [TsukimiTest]
    public void ResettingTheFineAdjustmentReturnsToTheBase()
    {
        SetUpThreeTypes();
        Mimic.Join();
        Start();
        SelectType(1);
        Assert.IsFalse(HasTypeOffset());
        typeOffsetPosition = new Vector3(0.03f, 0f, 0f);
        Assert.IsTrue(HasTypeOffset());
        Assert.IsTrue(ResetTypeOffset());
        Assert.IsFalse(HasTypeOffset());
        SelectType(0);
        Assert.IsFalse(ResetTypeOffset(), "the base glove has no fine adjustment");
    }

    [TsukimiTest]
    public void TheMittCatchesWithASphereOnThePocket()
    {
        SetUpThreeTypes();
        Mimic.Join();
        Start();
        SelectType(1);
        Assert.IsTrue(CatchIsSphere());
        Assert.IsTrue(Mathf.Abs(TypeSphereRadius(1) - 0.25f) < 0.0001f, "the type's radius");
        Assert.IsTrue(Mathf.Abs(CatchRadiusOf(true, 0.25f, 0.18f, 1.5f) - 0.375f) < 0.0001f, "the Catch Radius perk applies to the sphere");
        Assert.IsTrue(Mathf.Abs(CatchRadiusOf(false, 0.25f, 0.18f, 1.5f) - 0.27f) < 0.0001f, "and to the capsule");
        SelectType(0);
        Assert.IsFalse(CatchIsSphere(), "the capsule again");
        Vector3 center = PocketSphereCenter(new Vector3(1f, 1f, 0f), new Vector3(0.1f, 1.1f, 0.2f), new Vector3(0f, 1f, 0f));
        Assert.IsTrue((center - new Vector3(1.1f, 1.1f, 0.2f)).magnitude < 0.0001f, "controller + (pocket - bone)");
        Assert.AreEqual(DefaultSphereRadius, TypeSphereRadius(2), "a type without a radius uses the default");
    }

    [TsukimiTest]
    public void OffsetAnglesAreMeasuredInDegrees()
    {
        Assert.IsTrue(OffsetAngle(Quaternion.identity) < 0.01f);
        Assert.IsTrue(Mathf.Abs(OffsetAngle(Quaternion.Euler(0f, 30f, 0f)) - 30f) < 0.05f);
        Assert.IsTrue(Mathf.Abs(OffsetAngle(Quaternion.Euler(0f, -45f, 0f)) - 45f) < 0.05f);
        Assert.AreEqual(999f, OffsetAngle(new Quaternion(0f, 0f, 0f, 0f)));
        Assert.IsTrue(TypeOffsetValid(new Vector3(0.1f, 0f, 0f), Quaternion.Euler(30f, 0f, 0f), 0.1f, 30f));
        Assert.IsFalse(TypeOffsetValid(new Vector3(0.1f, 0.01f, 0f), Quaternion.identity, 0.1f, 30f));
    }

    [TsukimiTest]
    public void TheViewerSettingsHideOwnAndOthersGloves()
    {
        Mimic.Join();
        Start();
        Assert.IsFalse(ViewerHidden());
        display.hideOthers = true;
        Assert.IsFalse(ViewerHidden(), "others' setting: not the owner's own glove");
        display.hideOwn = true;
        Assert.IsTrue(ViewerHidden());
        Assert.IsNull(shownVisual, "nothing is shown");
        display.hideOwn = false;
        display.hideOthers = false;
    }
}
