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
        Assert.AreEqual(1f, SendInterval(sendIntervalSeconds), "at least one second");
        Assert.IsFalse(FlushAt(10f, false), "nothing changed: nothing is sent");
        Add(5, 5, KindTouch, 11, 0, 1, 1.0);
        _dirty = true;
        Assert.IsTrue(FlushAt(10f, false));
        Assert.AreEqual(1, GetSendCount());
        _dirty = true;
        Assert.IsFalse(FlushAt(10.5f, false), "half a second later: waits");
        Assert.IsTrue(IsDirty());
        Assert.IsTrue(FlushAt(11f, false), "a second later it goes");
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
        Assert.IsFalse(FlushAt(20.9f, false), "still within a second of the live start");
        Assert.IsTrue(FlushAt(21f, false), "a second after it");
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
}
