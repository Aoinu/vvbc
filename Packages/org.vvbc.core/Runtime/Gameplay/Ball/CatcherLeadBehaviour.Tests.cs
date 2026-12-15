using Tsukimi;
using UnityEngine;
using VRC.SDKBase;

// The mound's lock on a lead (ManualPitchBehaviour.LockToLead) is covered by the mound's tests;
// the catcher's ray and the display read tracking data and transforms and are checked in Unity.
public partial class CatcherLeadBehaviour
{
    // The tests act as the lead alone: no mound, no catcher source, no plate.
    private void Alone()
    {
        manualPitch = null;
        catcherSource = null;
        // As if registered on a mound at Start.
        _attached = true;
    }

    [TsukimiTest]
    public void TheStatePacksTypeCourseAndLeadNumber()
    {
        int state = Pack(OccupiedBit | LockedBit, PitchType.Count - 1, HToIndex(-0.31f), VToIndex(0.87f), 45);
        Assert.IsTrue(Occupied(state));
        Assert.IsTrue(Locked(state));
        Assert.AreEqual(PitchType.Count - 1, TypeOf(state));
        Assert.AreEqual(45, LeadOf(state));
        Assert.IsTrue(Mathf.Abs(HOf(state) + 0.31f) < 0.001f, "h to 1 cm");
        Assert.IsTrue(Mathf.Abs(VOf(state) - 0.87f) < 0.001f, "v to 1 cm");
        Assert.IsTrue(state > 0, "bit 31 is never used");
        // The whole course rectangle of the mound fits.
        Assert.IsTrue(Mathf.Abs(HOf(Pack(0, 0, HToIndex(1.70f), 0, 0)) - 1.70f) < 0.001f);
        Assert.IsTrue(Mathf.Abs(HOf(Pack(0, 0, HToIndex(-1.70f), 0, 0)) + 1.70f) < 0.001f);
        Assert.IsTrue(Mathf.Abs(VOf(Pack(0, 0, 0, VToIndex(2.50f), 0)) - 2.50f) < 0.001f);
    }

    [TsukimiTest]
    public void ALockIsTheCatchersOnlyWhileItIsExactlyTheLead()
    {
        int lead = Pack(0, PitchType.Curve, HToIndex(0.2f), VToIndex(0.6f), 7);
        int key = LeadKey(lead);
        int same = StateOf(true, PitchType.Curve, 0.2f, 0.6f, true, key, 7, false);
        Assert.IsTrue((same & FromCatcherBit) != 0, "the lead's own lock");
        Assert.AreEqual(7, LeadOf(same));
        Assert.IsTrue((StateOf(true, PitchType.Slider, 0.2f, 0.6f, true, key, 7, false) & FromCatcherBit) == 0, "another type");
        Assert.IsTrue((StateOf(true, PitchType.Curve, 0.5f, 0.6f, true, key, 7, false) & FromCatcherBit) == 0, "another course");
        Assert.IsTrue((StateOf(true, PitchType.Curve, 0.2f, 0.6f, false, key, 7, false) & FromCatcherBit) == 0, "the pitcher's own lock");
        int free = StateOf(false, PitchType.Curve, 0.2f, 0.6f, true, key, 7, true);
        Assert.IsTrue(Occupied(free) && !Locked(free));
        Assert.IsTrue((free & FreedBit) != 0, "a release is published");
        Assert.AreEqual(PitchType.Curve, TypeOf(free), "FREE keeps the selected type");
    }

    [TsukimiTest]
    public void OnlyTheCatcherLeadsAFreePitcherWithTheAuthority()
    {
        int free = Pack(OccupiedBit, 0, 0, 0, 0);
        Assert.IsTrue(LeadAcceptable(5, 5, free, true));
        Assert.IsFalse(LeadAcceptable(6, 5, free, true), "not the catcher");
        Assert.IsFalse(LeadAcceptable(0, 0, free, true), "no catcher registered");
        Assert.IsFalse(LeadAcceptable(5, 5, free | LockedBit, true), "LOCKED: no new lead");
        Assert.IsFalse(LeadAcceptable(5, 5, 0, true), "no pitcher");
        Assert.IsFalse(LeadAcceptable(5, 5, free, false), "not the authority");
    }

    [TsukimiTest]
    public void ThePitcherRejectsALeadByChangingOrUnlockingItNotByReleasing()
    {
        int held = Pack(OccupiedBit | LockedBit | FromCatcherBit, PitchType.Curve, 100, 60, 3);
        Assert.IsTrue(LeadRejected(held, Pack(OccupiedBit, PitchType.Curve, 0, 0, 3), 3), "unlocked");
        Assert.IsTrue(LeadRejected(held, Pack(OccupiedBit | LockedBit, PitchType.Slider, 100, 60, 3), 3), "type changed");
        Assert.IsFalse(LeadRejected(held, Pack(OccupiedBit | FreedBit, PitchType.Curve, 0, 0, 3), 3), "released");
        Assert.IsFalse(LeadRejected(held, 0, 3), "the pitcher left");
        Assert.IsFalse(LeadRejected(held, held, 3), "unchanged");
        Assert.IsFalse(LeadRejected(held, Pack(OccupiedBit, 0, 0, 0, 3), 4), "another lead");
        Assert.IsFalse(LeadRejected(Pack(OccupiedBit, 0, 0, 0, 3), Pack(OccupiedBit, 1, 0, 0, 3), 3), "never locked");
    }

    // The catcher's tooltip: the code (the batting panel's), the lock, REJECTED on a wider panel.
    [TsukimiTest]
    public void TheCatchersTooltipShowsTheCodeOrRejectedOnAWiderPanel()
    {
        _tooltipKey = 64 | PitchType.Curve;
        Assert.AreEqual("CB", TooltipText());
        Assert.IsFalse(TooltipLocked());
        _tooltipKey = 64 | 16 | PitchType.Sweeper;
        Assert.AreEqual("SWP", TooltipText());
        Assert.IsTrue(TooltipLocked());
        _tooltipKey = 64 | 16 | 32 | PitchType.Sweeper;
        Assert.AreEqual("REJECTED", TooltipText());
        Vector3 prefab = new Vector3(0.62f, 0.22f, 1f);
        Assert.AreEqual(prefab, TooltipScale(prefab, false));
        Assert.AreEqual(new Vector3(0.62f * rejectedPanelWidth, 0.22f, 1f), TooltipScale(prefab, true));
        Assert.IsTrue(Mathf.Abs(0.62f * rejectedPanelWidth - 0.1f - RejectedTextWidth(0.62f * rejectedPanelWidth)) < 0.0001f,
            "REJECTED spans the widened panel less its margins");
        rejectedPanelWidth = 0.5f;
        Assert.AreEqual(prefab, TooltipScale(prefab, true), "never narrower");
    }

    [TsukimiTest]
    public void TheCatcherAreaIsBehindThePlate()
    {
        Vector3 forward = new Vector3(0f, 0f, -1f);
        Assert.IsTrue(InCatcherArea(new Vector3(0f, 0f, 1f), forward, 3f, 0.5f, 1.5f), "1 m behind");
        Assert.IsTrue(InCatcherArea(new Vector3(1.4f, 0f, 2.9f), forward, 3f, 0.5f, 1.5f));
        Assert.IsFalse(InCatcherArea(new Vector3(0f, 0f, 3.2f), forward, 3f, 0.5f, 1.5f), "too far behind");
        Assert.IsFalse(InCatcherArea(new Vector3(0f, 0f, -1f), forward, 3f, 0.5f, 1.5f), "in front, the batter's way");
        Assert.IsFalse(InCatcherArea(new Vector3(1.6f, 0f, 1f), forward, 3f, 0.5f, 1.5f), "to the side");
    }

    [TsukimiTest]
    public void TheStickSwitchesTheCatchersTypeOncePerDeflection()
    {
        Alone();
        Assert.AreEqual(PitchType.FourSeam, CatcherType());
        Assert.IsTrue(TypeSelectInput(-0.8f));
        Assert.AreEqual(1, CatcherType(), "down: the next type");
        Assert.IsFalse(TypeSelectInput(-0.9f), "held: no second switch");
        TypeSelectInput(0f);
        Assert.IsTrue(TypeSelectInput(0.8f));
        Assert.IsTrue(TypeSelectInput(0.1f) == false);
        Assert.IsTrue(TypeSelectInput(0.8f));
        Assert.AreEqual(PitchType.Count - 1, CatcherType(), "up wraps to the last type");
    }

    [TsukimiTest]
    public void TheCatcherChoosesOnlyFromThePitchersRepertoire()
    {
        Alone();
        int[] types = { PitchType.FourSeam, PitchType.Cutter, PitchType.Split };
        SetLeadRepertoire(types, 3);
        Assert.IsTrue(TypeSelectInput(-0.8f));
        Assert.AreEqual(PitchType.Cutter, CatcherType(), "down: the pitcher's next slot");
        TypeSelectInput(0f);
        Assert.IsTrue(TypeSelectInput(-0.8f));
        Assert.AreEqual(PitchType.Split, CatcherType());
        TypeSelectInput(0f);
        Assert.IsTrue(TypeSelectInput(-0.8f));
        Assert.AreEqual(PitchType.FourSeam, CatcherType(), "wraps to slot 1");
        TypeSelectInput(0f);
        Assert.IsTrue(TypeSelectInput(0.8f));
        Assert.AreEqual(PitchType.Split, CatcherType(), "up wraps to the last slot");
        int[] fewer = { PitchType.FourSeam, PitchType.Cutter };
        SetLeadRepertoire(fewer, 2);
        Assert.AreEqual(PitchType.FourSeam, CatcherType(), "a type the pitcher dropped goes back to 4-Seam");
        int[] single = { PitchType.FourSeam };
        SetLeadRepertoire(single, 1);
        TypeSelectInput(0f);
        Assert.IsFalse(TypeSelectInput(-0.8f), "one type: nothing to switch");
    }

    [TsukimiTest]
    public void ALeadNeedsAFreePitcherAndARayAndWaitsForTheAnswer()
    {
        Alone();
        Assert.AreEqual(-1, NextLead(), "no pitcher");
        _state = Pack(OccupiedBit, 0, 0, 0, 0);
        Assert.AreEqual(-1, NextLead(), "no ray yet");
        Vector3 planePoint = new Vector3(0f, 0f, -0.43f);
        Vector3 normal = new Vector3(0f, 0f, -1f);
        // From behind the plate (the catcher), pointing through the plane.
        Assert.IsTrue(UpdateCursor(new Vector3(0f, 0.8f, 1f), new Vector3(0f, 0f, -1f), planePoint, normal, 0.02f));
        int lead = NextLead();
        Assert.IsTrue(lead >= 0);
        Assert.AreEqual(1, LeadOf(lead));
        Assert.AreEqual(PitchType.FourSeam, TypeOf(lead));
        Assert.IsTrue(Mathf.Abs(VOf(lead) - 0.8f) < 0.011f);
        Assert.IsTrue(Mathf.Abs(HOf(lead)) < 0.011f);
        Assert.AreEqual(-1, NextLead(), "one lead until the pitcher's state answers it");
        OnDeserialization();
        Assert.AreEqual(2, LeadOf(NextLead()), "the next lead has the next number");
        OnDeserialization();
        _state = Pack(OccupiedBit | LockedBit, 0, 0, 0, 2);
        Assert.AreEqual(-1, NextLead(), "LOCKED by the pitcher: no new lead");
        Assert.AreEqual(-1, NextCancel(), "and not the catcher's to take back");
    }

    [TsukimiTest]
    public void TheCatcherTakesBackTheirOwnLeadLockedOrUnanswered()
    {
        Alone();
        _state = Pack(OccupiedBit, 0, 0, 0, 0);
        Assert.AreEqual(-1, NextCancel(), "nothing sent yet");
        Assert.IsTrue(UpdateCursor(new Vector3(0f, 0.8f, 1f), new Vector3(0f, 0f, -1f), new Vector3(0f, 0f, -0.43f), new Vector3(0f, 0f, -1f), 0.02f));
        int lead = NextLead();
        Assert.AreEqual(1, LeadOf(lead));
        // Unanswered (the lead may have been lost): the trigger takes it back and the next press leads again.
        int cancel = NextCancel();
        Assert.IsTrue(cancel >= 0 && (cancel & CancelBit) != 0);
        Assert.AreEqual(1, LeadOf(cancel), "the number of the lead it ends");
        Assert.AreEqual(-1, NextCancel(), "nothing left to take back while FREE");
        Assert.AreEqual(2, LeadOf(NextLead()));
        // Locked on the lead: taken back, shown FREE at once, sent again while the lock stays.
        _state = Pack(OccupiedBit | LockedBit | FromCatcherBit, PitchType.FourSeam, 255, 80, 2);
        OnDeserialization();
        Assert.AreEqual(-1, NextLead(), "LOCKED");
        Assert.AreEqual(2, LeadOf(NextCancel()));
        Assert.AreEqual(2, LeadOf(NextCancel()), "a lost cancel is sent again");
        int previous = _state;
        _state = Pack(OccupiedBit, PitchType.FourSeam, 0, 0, 2);
        OnDeserialization();
        Assert.IsTrue(_rejectedUntil == 0f, "their own cancel is no REJECTED");
        Assert.IsTrue(LeadRejected(previous, _state, 2), "which the same change by the pitcher would be");
        Assert.AreEqual(3, LeadOf(NextLead()), "FREE again: the next lead");
        // The pitcher changed the lock: no longer the catcher's.
        Assert.IsFalse(CancelAllowed(Pack(OccupiedBit | LockedBit, PitchType.Slider, 255, 80, 3), 3, false));
        Assert.IsFalse(CancelAllowed(Pack(OccupiedBit | LockedBit | FromCatcherBit, 0, 255, 80, 4), 3, false), "another lead");
        Assert.IsFalse(CancelAllowed(0, 3, true), "no pitcher");
    }

    [TsukimiTest]
    public void ThePitcherAcceptsACancelOnlyFromTheCatcherForTheirLockedLead()
    {
        int held = Pack(OccupiedBit | LockedBit | FromCatcherBit, PitchType.Curve, 100, 60, 3);
        Assert.IsTrue(CancelAcceptable(5, 5, held, true, 3));
        Assert.IsFalse(CancelAcceptable(6, 5, held, true, 3), "not the catcher");
        Assert.IsFalse(CancelAcceptable(5, 5, held, false, 3), "not the authority");
        Assert.IsFalse(CancelAcceptable(5, 5, held, true, 2), "an older lead");
        Assert.IsFalse(CancelAcceptable(5, 5, held & ~FromCatcherBit, true, 3), "the pitcher changed it");
        Assert.IsFalse(CancelAcceptable(5, 5, Pack(OccupiedBit, PitchType.Curve, 0, 0, 3), true, 3), "FREE already");
    }

    [TsukimiTest]
    public void EveryReleaseIsANewStateAndStartsTheCatchersTypeFromFourSeam()
    {
        Alone();
        VRCPlayerApi pitcher = Mimic.Join();
        VRCPlayerApi catcher = Mimic.Join();
        Mimic.Become(catcher);
        Alone();
        Mimic.Become(pitcher);
        PitcherChanged(true, false, PitchType.Slider, 0f, 0f);
        Mimic.Deliver();
        // A FREE release, twice: each one is published although nothing else changed.
        int before = State();
        _PitcherReleased();
        PitcherChanged(true, false, PitchType.Slider, 0f, 0f);
        int first = State();
        Assert.IsTrue(first != before && (first & FreedBit) != 0);
        _PitcherReleased();
        PitcherChanged(true, false, PitchType.Slider, 0f, 0f);
        Assert.IsTrue(State() != first, "the same FREE state would not be sent");
        Assert.IsTrue(ReleaseSeen(first, State()));
        Assert.IsFalse(ReleaseSeen(first, Pack(OccupiedBit | FreedBit, PitchType.Curve, 0, 0, LeadOf(first))), "the pitcher's type switch is no release");
        Assert.IsFalse(ReleaseSeen(first, Pack(OccupiedBit, PitchType.Slider, 0, 0, LeadOf(first) + 1)), "an unlock is no release");
        // The catcher: an unanswered lead ends with the release, and the type is 4-Seam again.
        Mimic.Become(catcher);
        Assert.IsTrue(TypeSelectInput(-0.8f));
        Assert.AreEqual(1, CatcherType());
        Assert.IsTrue(UpdateCursor(new Vector3(0f, 0.8f, 1f), new Vector3(0f, 0f, -1f), new Vector3(0f, 0f, -0.43f), new Vector3(0f, 0f, -1f), 0.02f));
        Assert.IsTrue(NextLead() >= 0);
        Assert.AreEqual(-1, NextLead(), "unanswered");
        Mimic.Deliver();
        Assert.AreEqual(PitchType.FourSeam, CatcherType(), "a new pitch: chosen again from 4-Seam");
        Assert.IsTrue(NextLead() >= 0, "the release ended the unanswered lead");
    }

    [TsukimiTest]
    public void AMenuClickTakesBackTheTriggerPressThatMadeIt()
    {
        Alone();
        Assert.IsTrue(PressDown(100));
        Assert.IsTrue(PressPending());
        CancelPressAt(102);
        Assert.IsFalse(PressPending(), "the click came within the window after the press");
        Assert.IsTrue(PressDown(110));
        CancelPressAt(113);
        Assert.IsTrue(PressPending(), "a later click is another press's");
        CancelPressAt(120);
        Assert.IsFalse(PressDown(120), "the click came first in the same frame");
        Assert.IsTrue(PressDown(121), "used up by that one press");
    }

    [TsukimiTest]
    public void TheFirstPitcherKeepsTheAuthorityUntilLeaving()
    {
        Alone();
        VRCPlayerApi first = Mimic.Join();
        VRCPlayerApi second = Mimic.Join();
        Mimic.Become(first);
        Alone();
        Mimic.Become(second);
        Alone();
        PitcherChanged(true, false, PitchType.Slider, 0f, 0f);
        Assert.IsTrue(Networking.IsOwner(second, gameObject));
        Mimic.Deliver();
        Mimic.Become(first);
        Assert.IsTrue(Occupied(State()));
        Assert.AreEqual(PitchType.Slider, TypeOf(State()), "FREE with the pitcher's type");
        PitcherChanged(true, false, PitchType.FourSeam, 0f, 0f);
        Assert.IsTrue(Networking.IsOwner(second, gameObject), "a second pitcher does not take it");
        Mimic.Become(second);
        PitcherChanged(true, true, PitchType.Slider, 0.1f, 0.7f);
        Mimic.Deliver();
        Mimic.Become(first);
        Assert.IsTrue(Locked(State()), "the authority's lock is published");
        Mimic.Become(second);
        PitcherChanged(false, false, PitchType.Slider, 0f, 0f);
        Mimic.Deliver();
        Mimic.Become(first);
        // The waiting pitcher takes it as soon as it is free, and starts FREE.
        Assert.IsTrue(Networking.IsOwner(first, gameObject));
        Assert.IsTrue(Occupied(State()) && !Locked(State()));
        Assert.AreEqual(PitchType.FourSeam, TypeOf(State()));
        Mimic.Deliver();
        Mimic.Become(second);
        Assert.AreEqual(PitchType.FourSeam, TypeOf(State()));
    }
}
