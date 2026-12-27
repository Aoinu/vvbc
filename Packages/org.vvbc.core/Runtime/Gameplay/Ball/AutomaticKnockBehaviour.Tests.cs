using Tsukimi;
using UnityEngine;
using VRC.SDKBase;

// The knock's shot lifecycle and settings. The runner has no server clock and no Rigidbody, so
// times are passed in, shots are committed by writing the synced schedule and accepting it, and
// the Ball is left out (ball = null) where it would be read.
public partial class AutomaticKnockBehaviour
{
    // A committed shot launched at launch, with the reset rule of the current settings.
    private void CommitShot(double launch)
    {
        _shotId++;
        _launchTime = launch;
        _launchPosition = Vector3.up;
        _launchVelocity = new Vector3(0f, 10f, 30f);
        _launchSpin = Vector3.left * 200f;
        _shotCatchDelay = catchResetSeconds;
        _shotBounceDelay = bounceResetSeconds;
        _shotTimeout = timeoutSeconds;
        _shotCancelled = false;
        AcceptShot(_appliedId == 0 ? 1f : (float)(launch - _appliedLaunch));
    }

    // The committed shot launched on this client.
    private void Launched()
    {
        _launchedId = _appliedId;
        _localLaunchId = _appliedId;
    }

    // ---- Reset rule ----

    [TsukimiTest]
    public void WithoutAnyEventTheBallResetsAtTheSafetyTimeout()
    {
        ball = null;
        CommitShot(100.0);
        Launched();
        Assert.AreEqual(130.0, ResetAt(), "launch 100 + 30 s");
    }

    [TsukimiTest]
    public void ACatchResetsTwoSecondsLater()
    {
        Mimic.Join();
        ball = null;
        CommitShot(100.0);
        Launched();
        Assert.IsTrue(RecordCatchAt(103.5));
        Assert.AreEqual(105.5, ResetAt());
        Assert.IsFalse(RecordCatchAt(104.0), "a repeated catch is ignored");
        Assert.AreEqual(105.5, ResetAt(), "and never restarts the timer");
    }

    [TsukimiTest]
    public void TheFirstBounceResetsEightSecondsLaterAndLaterBouncesDoNothing()
    {
        Mimic.Join();
        ball = null;
        CommitShot(100.0);
        Launched();
        Assert.IsTrue(RecordBounceAt(101.0));
        Assert.AreEqual(109.0, ResetAt());
        Assert.IsFalse(RecordBounceAt(101.6), "second bounce");
        Assert.IsFalse(RecordBounceAt(102.1), "third bounce");
        Assert.AreEqual(109.0, ResetAt());
    }

    [TsukimiTest]
    public void ACatchAfterABounceReplacesTheBounceTimerOnce()
    {
        Mimic.Join();
        ball = null;
        CommitShot(100.0);
        Launched();
        RecordBounceAt(101.0);
        Assert.IsTrue(RecordCatchAt(104.0), "a fielded grounder is a catch");
        Assert.AreEqual(106.0, ResetAt(), "catch 104 + 2, not bounce 101 + 8");
        Assert.IsFalse(RecordBounceAt(105.0), "a bounce after the catch (a throw) does not count");
        Assert.AreEqual(106.0, ResetAt());
    }

    [TsukimiTest]
    public void TheTimeoutCapsALateCatch()
    {
        Mimic.Join();
        ball = null;
        CommitShot(100.0);
        Launched();
        RecordCatchAt(129.5);
        Assert.AreEqual(130.0, ResetAt(), "one reset per shot, never after launch + timeout");
    }

    [TsukimiTest]
    public void EventsBeforeTheLaunchOrOfACancelledShotAreIgnored()
    {
        Mimic.Join();
        ball = null;
        CommitShot(100.0);
        Assert.IsFalse(RecordCatchAt(99.0), "the ball still waits at the origin: nothing to catch");
        Launched();
        Assert.IsFalse(RecordCatchAt(99.5), "an event stamped before the launch belongs to an earlier flight");
        CommitShot(140.0);
        StopShot();
        Assert.IsFalse(RecordBounceAt(141.0), "a cancelled shot never launched");
    }

    [TsukimiTest]
    public void ANewShotClearsTheEventsOfThePreviousOne()
    {
        Mimic.Join();
        ball = null;
        CommitShot(100.0);
        Launched();
        RecordCatchAt(103.0);
        CommitShot(110.0);
        Launched();
        Assert.AreEqual(140.0, ResetAt(), "the old catch does not reset the new shot");
        Assert.AreEqual(-1f, _appliedCatchAt);
    }

    // ---- ShotId ordering ----

    [TsukimiTest]
    public void ARepeatedOrOlderScheduleIsNotTakenAgain()
    {
        ball = null;
        CommitShot(100.0);
        int generation = _appliedId;
        int shot = _appliedShotId;
        Assert.IsFalse(AcceptShot(0f), "the same launch delivered again");
        Assert.IsFalse(AcceptShot(-5f), "an older launch arriving late");
        Assert.AreEqual(generation, _appliedId);
        Assert.AreEqual(shot, _appliedShotId);
        // A reused id after an Ownership change is still new when its launch is later.
        _launchTime = 120.0;
        Assert.IsTrue(AcceptShot(20f));
        Assert.AreEqual(generation + 1, _appliedId);
    }

    [TsukimiTest]
    public void SyncedContactsAreAdoptedOnlyForTheShotInPlay()
    {
        ball = null;
        CommitShot(100.0);
        Launched();
        _eventLaunch = 50.0;
        _eventCatchAt = 2f;
        AdoptSyncedEvents();
        Assert.AreEqual(-1f, _appliedCatchAt, "a stale contact of another shot");
        _eventLaunch = 100.0;
        _eventCatchAt = -1f;
        _eventBounceAt = 1.5f;
        AdoptSyncedEvents();
        Assert.AreEqual(109.5, ResetAt(), "the Owner's bounce for a late joiner");
    }

    [TsukimiTest]
    public void TheOwnersContactsArePublishedOncePerChange()
    {
        Mimic.Join();
        VRCPlayerApi other = Mimic.Join();
        // A non-Owner records without publishing, so the publish step is checked on its own.
        Mimic.Become(other);
        ball = null;
        CommitShot(100.0);
        Launched();
        Assert.IsFalse(PublishLocalEvents(), "nothing seen yet");
        RecordBounceAt(101.0);
        Assert.IsTrue(PublishLocalEvents());
        Assert.IsFalse(PublishLocalEvents(), "unchanged");
        RecordCatchAt(102.0);
        Assert.IsTrue(PublishLocalEvents());
        Assert.AreEqual(100.0, _eventLaunch);
        Assert.AreEqual(2f, _eventCatchAt);
    }

    // ---- STOP ----

    [TsukimiTest]
    public void StopCancelsAShotThatHasNotLaunched()
    {
        ball = null;
        _running = true;
        CommitShot(100.0);
        StopShot();
        Assert.IsTrue(_appliedCancelled);
        Assert.IsTrue(_shotCancelled, "travels with the state");
        Assert.AreEqual(_appliedId, _launchedId, "its launch event finds it handled");
    }

    [TsukimiTest]
    public void StopLeavesAFlightAlone()
    {
        ball = null;
        CommitShot(100.0);
        Launched();
        StopShot();
        Assert.IsFalse(_appliedCancelled, "the ball in flight is not removed");
        Assert.IsFalse(_shotCancelled);
    }

    [TsukimiTest]
    public void AStopReceivedAfterTheShotWasCommittedCancelsIt()
    {
        ball = null;
        CommitShot(100.0);
        _shotCancelled = true;
        AdoptSyncedCancel();
        Assert.IsTrue(_appliedCancelled);
        CommitShot(120.0);
        Assert.IsFalse(_appliedCancelled, "the next shot is not cancelled");
    }

    // ---- Settings ----

    [TsukimiTest]
    public void SettingsAreLimitedToTheirRanges()
    {
        Assert.AreEqual(20f, LimitSetting(0, 5f));
        Assert.AreEqual(200f, LimitSetting(0, 300f));
        Assert.AreEqual(-10f, LimitSetting(1, -40f));
        Assert.AreEqual(85f, LimitSetting(1, 90f));
        Assert.AreEqual(180f, LimitSetting(2, 190f), "a direction bound stops at 180");
        Assert.AreEqual(3500f, LimitSetting(3, 9000f));
        Assert.AreEqual(180f, LimitSetting(KnockMath.MaxIndex(KnockMath.SpinRoll), 180f), "a roll bound of 180 is kept");
        Assert.AreEqual(200f, LimitSetting(KnockMath.MaxIndex(KnockMath.Speed), 300f), "a maximum has the same range");
        Assert.AreEqual(0f, LimitSetting(KnockMath.MinIndex(KnockMath.SpinRate), -3f));
        Assert.AreEqual(2f, LimitSetting(KnockMath.HoldSeconds, 2f));
        Assert.AreEqual(0.5f, LimitSetting(KnockMath.HoldSeconds, 0f));
    }

    [TsukimiTest]
    public void EditsByTheOwnerApplyAndMarkThePresetEdited()
    {
        Mimic.Join();
        _stateKnown = true;
        float[] values = { 117f, 57f, -14f, 2200f, -10f, 123f, 63f, -6f, 2600f, 10f };
        RequestPreset(KnockMath.PresetIndex(KnockPresetTableBehaviour.Short, KnockPresetTableBehaviour.Fly), values);
        Assert.AreEqual(15, PresetId());
        Assert.IsFalse(PresetModified(), "loading a preset is not an edit");
        Assert.AreEqual(117f, speedMinKmh);
        Assert.AreEqual(123f, speedMaxKmh);
        Assert.AreEqual(-14f, directionMin);
        Assert.AreEqual(-6f, directionMax);
        Assert.IsFalse(IsRunning(), "loading a preset never starts anything");
        RequestSetting(KnockMath.MinIndex(KnockMath.Speed), 125f);
        Assert.AreEqual(123f, speedMinKmh, "a minimum above the maximum is swapped");
        Assert.AreEqual(125f, speedMaxKmh);
        Assert.IsTrue(PresetModified(), "still editable after the preset");
        Assert.IsTrue(PresetModified());
        RequestSetting(KnockMath.HoldSeconds, 3f);
        Assert.AreEqual(3f, holdSeconds);
    }

    [TsukimiTest]
    public void ACommittedShotKeepsItsResetRuleWhenSettingsChange()
    {
        Mimic.Join();
        _stateKnown = true;
        ball = null;
        CommitShot(100.0);
        Launched();
        RequestSetting(KnockMath.TimeoutSeconds, 60f);
        RequestSetting(KnockMath.CatchResetSeconds, 5f);
        Assert.AreEqual(130.0, ResetAt(), "the shot in play keeps its 30 s timeout");
        RecordCatchAt(101.0);
        Assert.AreEqual(103.0, ResetAt(), "and its 2 s catch delay");
        CommitShot(140.0);
        Launched();
        Assert.AreEqual(200.0, ResetAt(), "the next shot uses the new values");
    }

    // ---- Random draw ----

    [TsukimiTest]
    public void ARangeSetByOneRequestKeepsItsOrderAndTheRollMayWrap()
    {
        Mimic.Join();
        _stateKnown = true;
        RequestRange(KnockMath.Direction, 20f, -20f);
        Assert.AreEqual(-20f, directionMin, "an inverted range is put in order");
        Assert.AreEqual(20f, directionMax);
        RequestRange(KnockMath.SpinRoll, 170f, -170f);
        Assert.AreEqual(170f, rollMin, "the roll range through 180 is kept");
        Assert.AreEqual(-170f, rollMax);
        RequestRange(KnockMath.SpinRoll, -180f, 180f);
        Assert.AreEqual(-180f, rollMin, "the whole circle");
        Assert.AreEqual(180f, rollMax);
    }

    [TsukimiTest]
    public void EqualBoundsDrawThatValueExactly()
    {
        speedMinKmh = 87f; angleMin = 12f; directionMin = -33f; spinMinRpm = 1800f; rollMin = 45f;
        speedMaxKmh = 87f; angleMax = 12f; directionMax = -33f; spinMaxRpm = 1800f; rollMax = 45f;
        for (int i = 0; i < 20; i++)
        {
            DrawShot();
            Assert.AreEqual(87f, _preparedSpeed);
            Assert.AreEqual(12f, _preparedAngle);
            Assert.AreEqual(-33f, _preparedDirection);
            Assert.AreEqual(1800f, _preparedRpm);
            Assert.AreEqual(45f, _preparedRoll);
        }
    }

    [TsukimiTest]
    public void EachParameterIsDrawnIndependentlyInsideItsRange()
    {
        speedMinKmh = 95f; angleMin = 17f; directionMin = -10f; spinMinRpm = 1700f; rollMin = -20f;
        speedMaxKmh = 105f; angleMax = 23f; directionMax = 10f; spinMaxRpm = 2300f; rollMax = 20f;
        int different = 0;
        float lastSpeed = 0f;
        for (int i = 0; i < 300; i++)
        {
            DrawShot();
            Assert.IsTrue(_preparedSpeed >= 95f - 0.001f && _preparedSpeed <= 105f + 0.001f, "speed");
            Assert.IsTrue(_preparedAngle >= 17f - 0.001f && _preparedAngle <= 23f + 0.001f, "angle");
            Assert.IsTrue(_preparedDirection >= -10f - 0.001f && _preparedDirection <= 10f + 0.001f, "direction");
            Assert.IsTrue(_preparedRpm >= 1700f - 0.1f && _preparedRpm <= 2300f + 0.1f, "spin");
            Assert.IsTrue(_preparedRoll >= -20f - 0.001f && _preparedRoll <= 20f + 0.001f, "roll");
            if (_preparedSpeed != lastSpeed) different++;
            lastSpeed = _preparedSpeed;
            // The five offsets are not one shared draw scaled.
            Assert.IsFalse(Mathf.Abs((_preparedSpeed - 100f) / 5f - (_preparedDirection / 10f)) < 0.00001f &&
                Mathf.Abs((_preparedAngle - 20f) / 3f - (_preparedRoll / 20f)) < 0.00001f, "independent draws");
        }
        Assert.IsTrue(different > 290, "a new value every shot");
    }

    [TsukimiTest]
    public void ATopspinRangeIsDrawnThroughOneEighty()
    {
        rollMin = 170f; rollMax = -170f;
        bool high = false, low = false;
        for (int i = 0; i < 200; i++)
        {
            DrawShot();
            Assert.IsTrue(_preparedRoll >= 170f - 0.001f || _preparedRoll <= -170f + 0.001f, "never the backspin side: " + _preparedRoll);
            if (_preparedRoll > 0f) high = true; else low = true;
        }
        Assert.IsTrue(high && low, "both sides of 180");
    }

    [TsukimiTest]
    public void TheDrawIsUniformOverTheWidth()
    {
        int[] bins = new int[10];
        const int Samples = 4000;
        for (int i = 0; i < Samples; i++)
        {
            float u = NextUnit();
            Assert.IsTrue(u >= 0f && u <= 1f);
            bins[Mathf.Min(9, (int)(u * 10f))]++;
        }
        for (int b = 0; b < 10; b++)
            Assert.IsTrue(bins[b] > 320 && bins[b] < 480, "every tenth of the width is about equally likely: " + bins[b]);
    }

    [TsukimiTest]
    public void DrawnValuesStayValidAtTheRangeEdges()
    {
        speedMinKmh = 12f; speedMaxKmh = 32f;
        spinMinRpm = -400f; spinMaxRpm = 600f;
        angleMin = 74f; angleMax = 94f;
        directionMin = 168f; directionMax = 188f;
        for (int i = 0; i < 200; i++)
        {
            DrawShot();
            Assert.IsTrue(_preparedSpeed >= minSpeedKmh, "never below the minimum speed");
            Assert.IsTrue(_preparedRpm >= 0f, "never a negative spin rate");
            Assert.IsTrue(_preparedAngle <= maxLaunchAngle, "launch angle range");
            Assert.IsTrue(_preparedDirection >= -180f && _preparedDirection < 180f, "direction wraps");
        }
    }

    // ---- Phases (UI) ----

    [TsukimiTest]
    public void PhasesOfAShot()
    {
        Mimic.Join();
        ball = null;
        _stateKnown = false;
        Assert.AreEqual(PhaseSyncing, PhaseAt(90.0));
        _stateKnown = true;
        Assert.AreEqual(PhaseStopped, PhaseAt(90.0));
        _shown = true;
        _running = true;
        Assert.AreEqual(PhasePreparing, PhaseAt(90.0));
        CommitShot(100.0);
        Assert.AreEqual(PhaseHolding, PhaseAt(98.5));
        Assert.AreEqual(1.5f, PhaseRemainingAt(98.5), "counts down to the launch");
        Launched();
        Assert.AreEqual(PhaseInFlight, PhaseAt(101.0));
        RecordBounceAt(101.0);
        Assert.AreEqual(PhaseBounced, PhaseAt(102.0));
        Assert.AreEqual(7f, PhaseRemainingAt(102.0));
        RecordCatchAt(103.0);
        Assert.AreEqual(PhaseCaught, PhaseAt(103.5));
        Assert.AreEqual(PhasePreparing, PhaseAt(105.5), "reset due: the next shot is prepared");
    }

    // ---- Network ----

    [TsukimiTest]
    public void SettingsAndStartReachTheOtherClient()
    {
        VRCPlayerApi me = Mimic.Join();
        VRCPlayerApi other = Mimic.Join();
        _stateKnown = true;
        RequestRange(KnockMath.Speed, 130f, 140f);
        RequestSetting(KnockMath.MaxIndex(KnockMath.Direction), 12f);
        RequestSetting(KnockMath.BounceResetSeconds, 6f);
        RequestShown(true);
        RequestRunning(true);
        Mimic.Deliver();
        Mimic.Become(other);
        Assert.IsTrue(StateKnown());
        Assert.IsTrue(IsShown());
        Assert.AreEqual(130f, speedMinKmh);
        Assert.AreEqual(140f, speedMaxKmh);
        Assert.AreEqual(12f, directionMax);
        Assert.AreEqual(6f, bounceResetSeconds);
        Assert.IsTrue(IsRunning());
    }

    [TsukimiTest]
    public void ANonOwnerEditTakesOwnershipAndEveryoneConverges()
    {
        VRCPlayerApi me = Mimic.Join();
        VRCPlayerApi other = Mimic.Join();
        _stateKnown = true;
        RequestShown(true);
        RequestRunning(true);
        Mimic.Deliver();
        Mimic.Become(other);
        RequestSetting(KnockMath.MaxIndex(KnockMath.LaunchAngle), 40f);
        Assert.IsTrue(Networking.IsOwner(other, gameObject), "editing takes Ownership");
        RequestRunning(false);
        Mimic.Deliver();
        Mimic.Become(me);
        Assert.AreEqual(40f, angleMax);
        Assert.IsFalse(IsRunning(), "STOP from the other client reaches the first one");
    }

    [TsukimiTest]
    public void ALateJoinerReceivesTheStateAndTheShotInPlay()
    {
        VRCPlayerApi me = Mimic.Join();
        _stateKnown = true;
        ball = null;
        RequestShown(true);
        RequestRunning(true);
        RequestSetting(KnockMath.MaxIndex(KnockMath.SpinRate), 2200f);
        _shotId = 7;
        _launchTime = 500.0;
        _launchVelocity = new Vector3(1f, 2f, 3f);
        _shotSpeed = 95f;
        RequestSerialization();
        Mimic.Deliver();
        VRCPlayerApi late = Mimic.Join();
        Mimic.Become(late);
        Assert.AreEqual(2200f, spinMaxRpm);
        Assert.IsTrue(IsShown());
        Assert.IsTrue(IsRunning());
        Assert.AreEqual(7, _shotId);
        Assert.AreEqual(500.0, _launchTime);
        Assert.AreEqual(new Vector3(1f, 2f, 3f), _launchVelocity, "the Owner's drawn shot, not a draw of its own");
        Assert.AreEqual(95f, _shotSpeed);
    }

    [TsukimiTest]
    public void AnEditWithoutTheSyncedStateWaitsInsteadOfTakingOwnership()
    {
        VRCPlayerApi me = Mimic.Join();
        VRCPlayerApi other = Mimic.Join();
        _stateKnown = true;
        Mimic.Become(other);
        _stateKnown = false;
        RequestSetting(KnockMath.MinIndex(KnockMath.Speed), 150f);
        Assert.IsFalse(Networking.IsOwner(other, gameObject), "no Ownership without the state");
        Assert.IsTrue(HasPendingEdits(), "the edit waits");
    }

    // ---- Display ----

    [TsukimiTest]
    public void StartIsRefusedWhileHiddenAndHidingStopsTheKnock()
    {
        Mimic.Join();
        _stateKnown = true;
        ball = null;
        RequestRunning(true);
        Assert.IsFalse(IsRunning(), "hidden: START is refused");
        RequestShown(true);
        Assert.IsTrue(IsShown());
        RequestRunning(true);
        Assert.IsTrue(IsRunning());
        RequestShown(false);
        Assert.IsFalse(IsShown());
        Assert.IsFalse(IsRunning(), "OFF stops the knock");
        RequestRange(KnockMath.Speed, 60f, 80f);
        Assert.AreEqual(80f, speedMaxKmh, "settings stay editable while hidden");
    }

    [TsukimiTest]
    public void KnockEventsAreKeptInARingForThePlayRecord()
    {
        recordCount = 0;
        for (int i = 0; i <= PlayRecordEvents.Capacity; i++) Record(PlayRecordEvents.KnockLaunch, 0, i, PlayRecordEvents.KnockLate);
        Assert.AreEqual(PlayRecordEvents.Capacity + 1, recordCount);
        Assert.AreEqual(PlayRecordEvents.Capacity, recordData[2], "the oldest is replaced");
        Assert.AreEqual(1, recordData[PlayRecordEvents.Stride + 2]);
        Assert.AreEqual(PlayRecordEvents.KnockLate, recordData[3]);
    }
}
