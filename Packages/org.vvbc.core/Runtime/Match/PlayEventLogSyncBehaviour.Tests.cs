using Tsukimi;
using VRC.SDKBase;

public partial class PlayEventLogSyncBehaviour
{
    private void ResetForTest(int playId)
    {
        match = null;
        receiver = null;
        ballQuery = null;
        _serial = 0;
        _playId = playId;
        _count = 0;
        _dirty = false;
        _flushScheduled = false;
        _lastSendTime = -100f;
        _liveStartTime = -100f;
        _cloggedSince = -1f;
        _capacity = MaxEntries;
    }

    // The controller's context starts the log of each play; the log of an ended play stays.
    [TsukimiTest]
    public void TheLogFollowsTheControllersPlay()
    {
        Mimic.Join();
        MatchControllerBehaviour controller = match;
        ResetForTest(0);
        match = controller;
        controller.adjReady = false;
        controller.adjLive = true;
        controller.adjPlayId = 5;
        controller.adjMatchSerial = 3;
        _OnMatchChanged();
        Assert.AreEqual(0, GetPlayId(), "not ready: nothing is followed");
        controller.adjReady = true;
        _OnMatchChanged();
        Assert.AreEqual(5, GetPlayId());
        Assert.AreEqual(3, GetMatchSerial());
        Assert.IsTrue(Add(5, 5, KindTouch, 11, 0, 1, 12.0));
        controller.adjLive = false;
        controller.adjPlayId = 0;
        controller.adjLastPlayId = 5;
        _OnMatchChanged();
        Assert.AreEqual(5, GetPlayId());
        Assert.AreEqual(1, GetCount());
        controller.adjLive = true;
        controller.adjPlayId = 6;
        _OnMatchChanged();
        Assert.AreEqual(6, GetPlayId());
        Assert.AreEqual(0, GetCount());
    }

    [TsukimiTest]
    public void EntriesAreSortedByServerTimeAndCopiesDropped()
    {
        ResetForTest(5);
        Assert.IsTrue(Add(5, 5, KindTouch, 11, 0, 1, 12.0));
        Assert.IsTrue(Add(5, 5, KindTag, 21, 11, -1, 10.0), "arrived later, happened earlier");
        Assert.IsTrue(Add(5, 5, KindCatch, 22, 0, -1, 11.0));
        Assert.IsFalse(Add(5, 5, KindTouch, 11, 0, 1, 12.0), "the same event again");
        Assert.AreEqual(3, GetCount());
        Assert.AreEqual(KindTag, GetKind(0), "oldest first");
        Assert.AreEqual(KindCatch, GetKind(1));
        Assert.AreEqual(KindTouch, GetKind(2));
        Assert.AreEqual(1, GetDroppedDuplicateCount());
    }

    // Ordered by server time across the wrap (2147483.647 s, then -2147483.648 s) and zero.
    [TsukimiTest]
    public void EntriesAreSortedAcrossTheServerTimeWrap()
    {
        ResetForTest(5);
        Assert.IsTrue(Add(5, 5, KindTouch, 11, 0, 1, -2147483.148));
        Assert.IsTrue(Add(5, 5, KindTag, 21, 11, -1, 2147483.0), "before the wrap");
        Assert.IsTrue(Add(5, 5, KindCatch, 22, 0, -1, 2147483.5));
        Assert.AreEqual(KindTag, GetKind(0), "oldest first");
        Assert.AreEqual(KindCatch, GetKind(1));
        Assert.AreEqual(KindTouch, GetKind(2), "past the wrap: the newest");
        ResetForTest(6);
        Add(6, 6, KindTouch, 11, 0, 1, 0.5);
        Add(6, 6, KindTag, 21, 11, -1, -0.5);
        Assert.AreEqual(KindTag, GetKind(0), "a negative time is before zero");
    }

    [TsukimiTest]
    public void AnEventOfAnotherPlayIsDropped()
    {
        ResetForTest(6);
        Assert.IsFalse(Add(5, 6, KindTouch, 11, 0, 1, 12.0), "a late event of the previous play");
        Assert.IsFalse(Add(6, 7, KindTouch, 11, 0, 1, 12.0), "the log is for play 6 only");
        Assert.AreEqual(0, GetCount());
        Assert.AreEqual(2, GetDroppedOtherPlayCount());
    }

    [TsukimiTest]
    public void TheLogKeepsWhatTheConsoleShows()
    {
        ResetForTest(5);
        SetCapacity(3);
        Add(5, 5, KindTouch, 11, 0, 1, 1.0);
        Add(5, 5, KindTouch, 12, 0, 2, 2.0);
        Add(5, 5, KindTouch, 13, 0, 3, 3.0);
        Assert.IsTrue(Add(5, 5, KindTouch, 14, 0, 0, 4.0), "the oldest goes");
        Assert.AreEqual(3, GetCount());
        Assert.AreEqual(12, GetActor(0));
        Assert.IsFalse(Add(5, 5, KindTouch, 15, 0, 1, 0.5), "older than everything kept");
        Assert.AreEqual(14, GetActor(2));
    }

    [TsukimiTest]
    public void SendsAreDirtyAndNoFasterThanTheInterval()
    {
        VRCPlayerApi owner = Mimic.Join();
        ResetForTest(5);
        sendIntervalSeconds = 0.2f;
        Assert.AreEqual(3f, SendInterval(sendIntervalSeconds), "at least three seconds");
        Assert.IsFalse(FlushAt(10f, false), "nothing changed: nothing is sent");
        Add(5, 5, KindTouch, 11, 0, 1, 1.0);
        _dirty = true;
        Assert.IsTrue(FlushAt(10f, false));
        Assert.AreEqual(1, GetSendCount());
        _dirty = true;
        Assert.IsFalse(FlushAt(10.5f, false), "half a second later: waits");
        Assert.IsFalse(FlushAt(12.9f, false), "the one-second interval of before issue #40 is not enough");
        Assert.IsTrue(IsDirty());
        Assert.IsTrue(FlushAt(13f, false), "three seconds later it goes");
        Assert.AreEqual(2, GetSendCount());
        Mimic.Deliver();
        VRCPlayerApi other = Mimic.Join();
        Mimic.Become(other);
        Assert.AreEqual(1, GetCount(), "everyone gets the log");
        Assert.AreEqual(5, GetPlayId());
    }

    [TsukimiTest]
    public void ANewPlaySetsTheUnsentLogAside()
    {
        VRCPlayerApi owner = Mimic.Join();
        ResetForTest(5);
        Add(5, 5, KindTouch, 11, 0, 1, 1.0);
        Add(5, 5, KindTag, 21, 11, -1, 2.0);
        _dirty = true;
        Assert.IsTrue(FlushAt(1f, false), "sent");
        Add(5, 5, KindCatch, 22, 0, -1, 3.0);
        _dirty = true;
        // PLAY again before the next send: the previous play's last entries are not sent with play 6.
        Assert.IsTrue(FollowPlay(0, 6, 1.2f));
        Assert.AreEqual(6, GetPlayId());
        Assert.AreEqual(0, GetCount(), "the new play shows only its own events");
        Assert.AreEqual(5, GetStashPlayId());
        Assert.AreEqual(3, GetStashCount(), "set aside, not mixed in");
        Assert.IsFalse(Add(5, 6, KindTouch, 11, 0, 2, 4.0), "a late event of play 5 is dropped");
        Assert.IsFalse(FollowPlay(0, 6, 2f), "the same play again changes nothing");
        Assert.IsTrue(FollowPlay(1, 0, 3f), "a match reset clears it");
        Assert.AreEqual(1, GetMatchSerial());
        Assert.AreEqual(0, GetStashCount());
    }

    [TsukimiTest]
    public void ANewLivePlayIsNotSentWithTheLiveStart()
    {
        VRCPlayerApi owner = Mimic.Join();
        ResetForTest(5);
        Assert.IsTrue(FollowPlay(0, 6, 20f), "PLAY: the log starts over");
        Assert.IsTrue(IsDirty());
        Assert.IsFalse(FlushAt(20.1f, false), "the controller's live start goes out alone");
        Assert.IsFalse(FlushAt(22.9f, false), "still within the interval of the live start");
        Assert.IsTrue(FlushAt(23f, false), "an interval after it");
    }

    [TsukimiTest]
    public void ADueSendWaitsWhileTheNetworkIsClogged()
    {
        VRCPlayerApi owner = Mimic.Join();
        ResetForTest(5);
        Add(5, 5, KindTouch, 11, 0, 1, 1.0);
        _dirty = true;
        Assert.IsFalse(FlushAt(10f, true), "clogged: held back");
        Assert.IsTrue(IsDirty());
        Assert.AreEqual(10f, _cloggedSince, "the wait is timed from the first hold");
        Assert.IsFalse(FlushAt(10.25f, true));
        Assert.AreEqual(10f, _cloggedSince);
        Assert.IsTrue(FlushAt(10.5f, false), "sent once the network clears");
        Assert.AreEqual(-1f, _cloggedSince);
        Assert.AreEqual(1, GetSendCount());
    }

    // ---- Play end and packed sync (issue #40, docs/development/match-state.md#packed-sync) ----

    // The play ends within the interval of the last send: its unsent entries go out at once, once.
    [TsukimiTest]
    public void ThePlaysLastEntriesAreSentWhenItEnds()
    {
        VRCPlayerApi owner = Mimic.Join();
        ResetForTest(5);
        FollowPlayEnd(true, 9f);
        Add(5, 5, KindTouch, 11, 0, 1, 1.0);
        _dirty = true;
        Assert.IsTrue(FlushAt(10f, false));
        Add(5, 5, KindCatch, 22, 0, -1, 3.0);
        _dirty = true;
        Assert.IsFalse(FlushAt(10.5f, false), "within the interval: waits");
        FollowPlayEnd(true, 10.6f);
        Assert.IsFalse(FlushAt(10.7f, false), "still live: still waits");
        FollowPlayEnd(false, 11f);
        Assert.IsTrue(FlushAt(11.05f, false), "the play ended: sent without waiting for the interval");
        Assert.AreEqual(2, GetSendCount());
        Assert.IsFalse(IsDirty());
        FollowPlayEnd(false, 11.5f);
        Add(5, 5, KindTouch, 12, 0, 2, 4.0);
        _dirty = true;
        Assert.IsFalse(FlushAt(11.6f, false), "only once: a later entry takes the interval again");
        Assert.IsTrue(FlushAt(14.05f, false));
        // Nothing unsent at the end: nothing is sent.
        FollowPlayEnd(true, 15f);
        FollowPlayEnd(false, 16f);
        Assert.IsFalse(FlushAt(16.05f, false));
        Assert.AreEqual(3, GetSendCount());
    }

    // What one send of this Behaviour weighs by the simulation's estimate
    // (docs/development/clientsim-simulation.md: 4 B per Behaviour, each synced variable by its
    // type's width, an array 2 B and its elements), before the 1.1 factor.
    private int SentBytesForTest()
    {
        return 4 + 3 * 4 + 8 + (2 + _wireAt.Length * 2) + (2 + _wireShort.Length * 2) + (2 + _wireWideAt.Length * 2) + (2 + _wireWide.Length * 4)
            + (2 + _wireTimeAt.Length * 2) + (2 + _wireTime.Length * 4) + (2 + _wireFarAt.Length * 2) + (2 + _wireFar.Length * 8);
    }

    // The same estimate for the tables sent whole, as before issue #40.
    private int UnpackedBytesForTest()
    {
        return 4 + 3 * 4 + 5 * 2 + PackIntCapacity * 4 + PackTimeCapacity * 8;
    }

    // Six entries of a play (touches, a tag, a catch) on a real instance's negative server time.
    private void UsualLogForTest(double start)
    {
        ResetForTest(5);
        Add(5, 5, KindTouch, 11, 0, 1, start + 1.25);
        Add(5, 5, KindRelease, 11, 0, 1, start + 2.5);
        Add(5, 5, KindCatch, 1073741922, 0, -1, start + 3.0);
        Add(5, 5, KindTag, 22, 11, -1, start + 4.75);
        Add(5, 5, KindTouch, 12, 0, 2, start + 5.125);
        Add(5, 5, KindTouch, 13, 0, 0, start + 1200.5);
    }

    // Owner packs, another client unpacks the same entries (times within 0.1 ms, exact when far
    // from the first); a late joiner the same; what was received is sent again unchanged; lists
    // that do not fit are an empty log.
    [TsukimiTest]
    public void ThePackedLogReachesOthersAndLateJoinersAndIsSentAgainUnchanged()
    {
        int[] kinds = new int[MaxEntries];
        int[] actors = new int[MaxEntries];
        int[] targets = new int[MaxEntries];
        int[] bases = new int[MaxEntries];
        double[] times = new double[MaxEntries];
        VRCPlayerApi owner = Mimic.Join();
        VRCPlayerApi other = Mimic.Join();
        UsualLogForTest(-2137381.0);
        Assert.AreEqual(6, CopyEntries(kinds, actors, targets, bases, times));
        RequestSerialization();
        Mimic.Deliver();
        Assert.AreEqual(986, UnpackedBytesForTest(), "the tables sent whole, as before");
        Assert.AreEqual(154, SentBytesForTest(), "bytes of one send (a change here is a change of the sync size)");
        Mimic.Become(other);
        Assert.AreEqual(6, GetCount());
        Assert.AreEqual(5, GetPlayId());
        int differences = 0;
        for (int i = 0; i < 6; i++)
        {
            if (kinds[i] != GetKind(i) || actors[i] != GetActor(i) || targets[i] != GetTarget(i) || bases[i] != GetBase(i)) differences++;
            if (!(System.Math.Abs(times[i] - GetTime(i)) <= 0.0001)) differences++;
        }
        Assert.AreEqual(0, differences, "another client");
        Assert.AreEqual(-2137381.0 + 1.25, GetTime(0), "the first time is the base: exact");
        Assert.AreEqual(-2137381.0 + 1200.5, GetTime(5), "over 1000 s from the base: sent as it is");
        Assert.AreEqual(1073741922, GetActor(2), "an id that does not fit 16 bits");
        Assert.AreEqual(-1, GetBase(2));
        VRCPlayerApi late = Mimic.Join();
        Mimic.Become(late);
        Assert.AreEqual(6, GetCount());
        differences = 0;
        for (int i = 0; i < 6; i++)
        {
            if (kinds[i] != GetKind(i) || actors[i] != GetActor(i) || targets[i] != GetTarget(i) || bases[i] != GetBase(i)) differences++;
            if (!(System.Math.Abs(times[i] - GetTime(i)) <= 0.0001)) differences++;
        }
        Assert.AreEqual(0, differences, "a late joiner");
        Mimic.Become(other);
        CopyEntries(kinds, actors, targets, bases, times);
        PackWire();
        for (int i = 0; i < MaxEntries; i++) { _kinds[i] = 77; _actors[i] = 77; _targets[i] = 77; _bases[i] = 77; _times[i] = 7.0; }
        Assert.IsTrue(UnpackWire());
        differences = 0;
        for (int i = 0; i < 6; i++)
            if (kinds[i] != _kinds[i] || actors[i] != _actors[i] || targets[i] != _targets[i] || bases[i] != _bases[i] || times[i] != _times[i]) differences++;
        for (int i = 6; i < MaxEntries; i++) if (_kinds[i] != 0 || _actors[i] != 0 || _targets[i] != 0 || _bases[i] != 0 || _times[i] != 0.0) differences++;
        Assert.AreEqual(0, differences, "sent again: exactly what it held");
        _wireAt[_wireAt.Length - 1] = (ushort)PackIntCapacity;
        OnDeserialization();
        Assert.AreEqual(0, GetCount(), "lists that do not fit the tables: an empty log");
    }

    // Packing and unpacking a usual log each stay far below 0.5 ms (the limit includes building it).
    [CostLimit(milliseconds: 0.5)]
    [TsukimiTest]
    public void PackingAndUnpackingAUsualLogIsCheap()
    {
        UsualLogForTest(-2137381.0);
        PackWire();
        Assert.IsTrue(UnpackWire());
    }
}
