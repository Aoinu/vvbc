using Tsukimi;
using UnityEngine;
using VRC.SDKBase;

// Pitching forms: the chosen one, the one a scheduled pitch keeps, and the model's poses between pitches.
public partial class BattingPitcherBehaviour
{
    // A right-hander, a left-hander and a quicker right-hander.
    private void WireForms()
    {
        formStates = new string[] { "Over R", "Over L", "Under R" };
        formLeftHanded = new bool[] { false, true, false };
        formReleaseSeconds = new float[] { 2.25f, 2.2f, 1.75f };
        formMotionSeconds = new float[] { 4.2f, 4.1f, 3.4f };
        formReleasePositions = new Vector3[] { new Vector3(0.7f, 1.4f, 1.7f), new Vector3(-0.6f, 1.3f, 1.5f), new Vector3(0.2f, 0.1f, 1.8f) };
    }

    [TsukimiTest]
    public void TheChosenFormIsSharedByEveryone()
    {
        VRCPlayerApi me = Mimic.Join();
        VRCPlayerApi other = Mimic.Join();
        WireForms();
        _stateKnown = true;
        RequestForm(1);
        SaveItem(0, 2, 16, PitchPlaylist.DefaultBuild);
        RequestSequence(true);
        Assert.AreEqual(1, SelectedForm(), "an edit of the list keeps the form");
        Mimic.Deliver();
        Mimic.Become(other);
        WireForms();
        Assert.AreEqual(1, SelectedForm());
        RequestForm(2);
        Assert.IsTrue(Networking.IsOwner(other, gameObject), "choosing a form takes Ownership like any edit");
        Mimic.Deliver();
        Mimic.Become(me);
        Assert.AreEqual(2, SelectedForm());
        Assert.AreEqual(1, PlaylistCount(), "and leaves the list alone");
    }

    [TsukimiTest]
    public void AFormTheModelDoesNotHaveIsItsFirstOne()
    {
        _playlistState = PitchPlaylist.WithForm(_playlistState, 2);
        Assert.AreEqual(0, SelectedForm(), "a machine has no forms");
        Assert.AreEqual(releaseOffsetSeconds, ReleaseSeconds(0));
        Assert.AreEqual(motionSeconds, MotionSeconds(0));
        WireForms();
        Assert.AreEqual(2, SelectedForm());
        Assert.AreEqual(1.75f, ReleaseSeconds(2));
        Assert.AreEqual(3.4f, MotionSeconds(2));
        _playlistState = PitchPlaylist.WithForm(_playlistState, 3);
        Assert.AreEqual(0, SelectedForm());
        Assert.AreEqual(0, SafeForm(-1));
    }

    [TsukimiTest]
    public void TheFormAndTheRestOfThePackedStateDoNotTouchEachOther()
    {
        int[] items = new int[PitchPlaylist.MaxItems];
        int[] builds = new int[PitchPlaylist.MaxItems];
        int state = PitchPlaylist.WithForm(0, 5);
        state = PitchPlaylist.Append(items, builds, state, PitchPlaylist.Pack(1, 16), PitchPlaylist.DefaultBuild);
        state = PitchPlaylist.Append(items, builds, state, PitchPlaylist.Pack(2, 16), PitchPlaylist.DefaultBuild);
        state = PitchPlaylist.MarkDone(state, 1, true);
        state = PitchPlaylist.WithFlag(state, PitchPlaylist.RunningFlag, true);
        state = PitchPlaylist.WithFlag(state, PitchPlaylist.TimerFlag, true);
        state = PitchPlaylist.Sanitize(items, builds, state);
        Assert.AreEqual(5, PitchPlaylist.Form(state));
        state = PitchPlaylist.WithForm(state, 15);
        state = PitchPlaylist.WithForm(state, 2);
        Assert.AreEqual(2, PitchPlaylist.Form(state));
        Assert.AreEqual(2, PitchPlaylist.Count(state));
        Assert.IsTrue(PitchPlaylist.Done(state, 1));
        Assert.IsTrue(PitchPlaylist.Has(state, PitchPlaylist.RunningFlag));
        Assert.IsTrue(PitchPlaylist.Has(state, PitchPlaylist.TimerFlag));
        Assert.IsFalse(PitchPlaylist.Has(state, PitchPlaylist.SequenceFlag));
    }

    [TsukimiTest]
    public void ALeftHandedFormPitchesTheMirrorImage()
    {
        WireForms();
        int sweeper = DefaultOf(PitchType.Sweeper);
        PitchProperties right = PreparedProperties(sweeper);
        _formSnapshot = 1;
        PitchProperties left = PreparedProperties(sweeper);
        PitchProperties mirrored = PitchPropertiesCalculator.MirrorForLeftHand(right);
        Assert.AreNotEqual(right.spinAxisLocal, left.spinAxisLocal);
        Assert.AreEqual(mirrored.spinAxisLocal, left.spinAxisLocal);
        Assert.AreEqual(right.speedMps, left.speedMps);
        Assert.AreEqual(mirrored.wakeLocal.direction, _wakeSnapshot.direction, "the schedule carries the mirrored wake");
    }

    [TsukimiTest]
    public void AScheduledPitchKeepsItsForm()
    {
        Mimic.Join();
        _stateKnown = true;
        WireForms();
        _pitchForm = 1;
        CommitPitch(100.0, true, 3f);
        Assert.AreEqual(1, _appliedForm);
        RequestForm(2);
        Assert.AreEqual(2, SelectedForm());
        Assert.AreEqual(1, _appliedForm);
    }

    [TsukimiTest]
    public void TheEndPoseHoldsUntilShortlyBeforeTheNextPitch()
    {
        WireForms();
        setPoseLeadSeconds = 1f;
        // The helper's pitch is released after 2 s and ready after 5.2 s at the earliest.
        CommitPitch(100.0, true, 10f);
        Assert.IsTrue(Near(111.0, ReturnAt()), "1 s before the reset at 112");
        CommitPitch(200.0, false, 3f);
        Assert.IsTrue(Near(216.0, ReturnAt()), "no contact yet: 1 s before the fallback at 217");
        _appliedHasEvent = true;
        _appliedEventTime = 203.0;
        Assert.IsTrue(Near(205.0, ReturnAt()), "the contact brings it forward: 1 s before 206");
        setPoseLeadSeconds = 5f;
        Assert.IsTrue(Near(204.2, ReturnAt()), "never before the motion has ended");
    }

    [TsukimiTest]
    public void TheSetPoseFollowsTheChoiceOnlyBetweenPitches()
    {
        Mimic.Join();
        _stateKnown = true;
        WireForms();
        RequestForm(1);
        Assert.AreEqual(1, _poseForm, "no pitch yet: at once");
        Assert.IsTrue(_leftHanded);
        _pitchForm = 1;
        CommitPitch(100.0, true, 3f);
        RequestForm(2);
        Assert.AreEqual(1, _poseForm, "not while a pitch is on its way");
        Assert.IsTrue(_leftHanded);
        _returnedId = _appliedId;
        RefreshSetPose();
        Assert.AreEqual(2, _poseForm);
        Assert.IsFalse(_leftHanded);
    }

    [TsukimiTest]
    public void AHaltedPitchLeavesItsEndPose()
    {
        WireForms();
        _stateKnown = true;
        CommitPitch(100.0, true, 3f);
        Assert.AreNotEqual(_appliedId, _returnedId);
        SuspendAt(102.0, false);
        Assert.AreEqual(_appliedId, _returnedId);
        // A leftover return event finds nothing to do.
        _OnReturnDue();
        Assert.AreEqual(_appliedId, _returnedId);
    }

    [TsukimiTest]
    public void AMissingModelDoesNotStopThePitcher()
    {
        Mimic.Join();
        _stateKnown = true;
        WireForms();
        leftFingers = new Transform[1];
        rightFingers = new Transform[1];
        RequestForm(1);
        Assert.IsTrue(_leftHanded);
        _pitchForm = 1;
        CommitPitch(100.0, true, 3f);
        StartMotion(0f);
        Assert.AreEqual(_appliedId, _motionStartedId);
    }

    [TsukimiTest]
    public void TheHandIsEmptyWhileTheBallFlies()
    {
        WireBall();
        ball.flying = true;
        _OnBallPresentationChanged();
        Assert.IsFalse(_ballInHand);
        ball.flying = false;
        _OnBallPresentationChanged();
        Assert.IsTrue(_ballInHand);
    }
}
