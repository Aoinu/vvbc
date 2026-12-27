using Tsukimi;
using UnityEngine;

public partial class PlayRecordBehaviour
{
    // ---- The binary form, read back as play_record.py does ----

    private static int High(int word) { return word >> 16; }
    private static int Low(int word) { return (word << 16) >> 16; }

    private static Vector3 PosePosition(int[] words, int at)
    {
        return new Vector3(High(words[at]), Low(words[at]), High(words[at + 1])) / PlayRecordRules.PoseScale;
    }

    private static Quaternion PoseRotation(int[] words, int at)
    {
        float a = ((words[at + 1] << 16) >> 17) / 23169f;
        float b = (words[at + 2] >> 17) / 23169f;
        float c = ((words[at + 2] << 15) >> 17) / 23169f;
        int index = (words[at + 1] & 1) | ((words[at + 2] & 1) << 1);
        float d = Mathf.Sqrt(Mathf.Max(0f, 1f - a * a - b * b - c * c));
        if (index == 0) return new Quaternion(d, a, b, c);
        if (index == 1) return new Quaternion(a, d, b, c);
        if (index == 2) return new Quaternion(a, b, d, c);
        return new Quaternion(a, b, c, d);
    }

    // What is wrong with the pose read back, "" nothing (only a test itself can assert).
    private static string PoseError(Vector3 p, Quaternion q)
    {
        int[] words = new int[5];
        PlayRecordRules.WritePose(words, 1, p, q);
        Vector3 back = PosePosition(words, 1);
        if (Mathf.Abs(back.x - p.x) > 0.00011f || Mathf.Abs(back.y - p.y) > 0.00011f || Mathf.Abs(back.z - p.z) > 0.00011f) return "position off by over 0.1 mm";
        Quaternion r = PoseRotation(words, 1);
        // The angle between them: 2 * |the vector part of r * conjugate(q)|, to 0.01 degrees.
        float sign = r.x * q.x + r.y * q.y + r.z * q.z + r.w * q.w < 0f ? -1f : 1f;
        float dx = r.x - q.x * sign, dy = r.y - q.y * sign, dz = r.z - q.z * sign, dw = r.w - q.w * sign;
        if (2f * Mathf.Sqrt(dx * dx + dy * dy + dz * dz + dw * dw) >= 0.000175f) return "rotation off by over 0.01 degrees";
        return words[0] == 0 && words[4] == 0 ? "" : "written outside its place";
    }

    [TsukimiTest]
    public void APoseComesBackWithinItsPrecision()
    {
        Assert.AreEqual("", PoseError(new Vector3(0.1234f, 1.0567f, -0.4321f), new Quaternion(0f, 0f, 0f, 1f)));
        Assert.AreEqual("", PoseError(new Vector3(-6.4999f, 6.4999f, -0.00004f), new Quaternion(0.5f, -0.5f, 0.5f, -0.5f)));
        Assert.AreEqual("", PoseError(new Vector3(1f, 0f, 2.5f), new Quaternion(-0.8f, 0f, 0.6f, 0f)));
        Assert.AreEqual("", PoseError(Vector3.zero, new Quaternion(0.48f, -0.6f, 0f, 0.64f)));
        Assert.AreEqual("", PoseError(Vector3.one, new Quaternion(0.36f, 0.48f, -0.8f, 0f)));
        Assert.AreEqual("", PoseError(-Vector3.one, new Quaternion(0f, 0.70710678f, 0f, 0.70710678f)));
    }

    [TsukimiTest]
    public void AValueThatDoesNotFitIsMarkedNotCast()
    {
        Assert.AreEqual(12346, PlayRecordRules.Scaled(1.23456f, 10000f));
        Assert.AreEqual(int.MinValue, PlayRecordRules.Scaled(1000000f, 10000f));
        Assert.AreEqual(int.MinValue, PlayRecordRules.Scaled(float.NaN, 1f));
        Assert.AreEqual(1500, PlayRecordRules.Milliseconds(1.5));
        Assert.AreEqual(int.MinValue, PlayRecordRules.Milliseconds(1e13));
        Assert.AreEqual(2147483000, PlayRecordRules.Milliseconds(2147483.6479), "the end of the server clock's range");
        Assert.IsFalse(PlayRecordRules.PoseFits(new Vector3(0f, 0f, 7f)));
    }

    [TsukimiTest]
    public void ALongTraceKeepsTheRowsAroundThePass()
    {
        Assert.AreEqual(0, PlayRecordRules.FirstRow(300, 299));
        Assert.AreEqual(0, PlayRecordRules.FirstRow(640, 100));
        Assert.AreEqual(150, PlayRecordRules.FirstRow(640, 300));
        Assert.AreEqual(340, PlayRecordRules.FirstRow(640, 600), "no rows after the last");
        Assert.AreEqual(340, PlayRecordRules.FirstRow(640, -1), "no pass: the end");
    }

    // ---- Which pitch ----

    [TsukimiTest]
    public void ACorrectionMeansTheLastPitchThatWasJudged()
    {
        NotePitch(3, 10, 100.0, 7);
        NotePitch(3, 11, 112.0, 7);
        NotePitch(3, 11, 112.0, 7);
        Assert.AreEqual(-1, PlayRecordRules.CorrectedPitch(_pitchTimes, _pitchNumbers, 101.0), "just thrown, none before it");
        Assert.AreEqual(0, PlayRecordRules.CorrectedPitch(_pitchTimes, _pitchNumbers, 113.0), "pressed right after the next release");
        Assert.AreEqual(1, PlayRecordRules.CorrectedPitch(_pitchTimes, _pitchNumbers, 113.6));
        Assert.AreEqual(2, _pitchNext, "the same pitch is noted once");
        NotePitch(3, 12, 120.0, 7);
        NotePitch(3, 13, 130.0, 7);
        NotePitch(3, 14, 140.0, 8);
        Assert.AreEqual(14, _pitchNumbers[PlayRecordRules.CorrectedPitch(_pitchTimes, _pitchNumbers, 150.0)], "the oldest is replaced");
        NotePitch(0, 0, 160.0, 8);
        Assert.AreEqual(14, _pitchNumbers[PlayRecordRules.CorrectedPitch(_pitchTimes, _pitchNumbers, 170.0)], "a machine's pitch has no number");
    }

    [TsukimiTest]
    public void ThePitchIsFoundAcrossTheServerClockWrap()
    {
        NotePitch(3, 1, 2147483.0, 7);
        NotePitch(3, 2, -2147480.0, 7);
        Assert.AreEqual(0, PlayRecordRules.CorrectedPitch(_pitchTimes, _pitchNumbers, -2147479.0));
        Assert.AreEqual(1, PlayRecordRules.CorrectedPitch(_pitchTimes, _pitchNumbers, -2147470.0));
    }

    [TsukimiTest]
    public void OnlyAPitchTheJudgeDidNotNoticeMeansItStopped()
    {
        Assert.IsFalse(MissedPitch(3, 11, 3, 11));
        Assert.IsTrue(MissedPitch(3, 10, 3, 11));
        Assert.IsTrue(MissedPitch(4, 11, 3, 11), "another pitcher's pitch of that number");
        Assert.IsFalse(MissedPitch(3, 10, 0, 0), "a machine's pitch");
    }

    [TsukimiTest]
    public void AStoppedPlayerIsListedOnce()
    {
        NoteStopped(5);
        NoteStopped(5);
        Assert.AreEqual(1, stoppedCount);
        for (int id = 6; id < 14; id++) NoteStopped(id);
        Assert.AreEqual(8, stoppedCount);
        Assert.AreEqual(6, stoppedIds[0], "the oldest makes room");
        Assert.AreEqual(13, stoppedIds[7]);
    }

    // ---- The collection ----

    private void Ask(int first, int second)
    {
        BeginTargets();
        AddTarget(first);
        AddTarget(second);
        _request = 4;
        collectState = StateCollecting;
    }

    [TsukimiTest]
    public void EachClientIsAskedOnce()
    {
        BeginTargets();
        AddTarget(7);
        AddTarget(3);
        AddTarget(7);
        AddTarget(0);
        AddTarget(-1);
        AddTarget(AiActorRules.ActorId(0, RosterRules.RoleC));
        AddTarget(PitchLineage.MachineBase + 1);
        Assert.AreEqual(2, collectTargets, "no empty role, no AI actor");
    }

    [TsukimiTest]
    public void OnlyTheAskedPlayersPartsAreTaken()
    {
        Ask(7, 3);
        int[] words = new int[2];
        Assert.IsFalse(TakePart(8, 4, 0, 2, words), "never asked");
        Assert.IsFalse(TakePart(7, 3, 0, 2, words), "another request");
        Assert.IsFalse(TakePart(7, 4, 2, 2, words), "no such part");
        Assert.IsFalse(TakePart(7, 4, 0, 31, words), "too many parts");
        Assert.IsFalse(TakePart(7, 4, 0, 2, null));
        Assert.IsFalse(TakePart(7, 4, 0, 2, new int[PlayRecordRules.PartWords + 1]), "too large");
        Assert.IsTrue(TakePart(7, 4, 0, 2, words));
        Assert.IsFalse(TakePart(7, 4, 0, 2, words), "the same part again");
        Assert.IsFalse(TakePart(7, 4, 1, 3, words), "another number of parts");
        Assert.AreEqual(0, collectComplete);
        Assert.IsTrue(TakePart(7, 4, 1, 2, words));
        Assert.AreEqual(1, collectComplete);
        Assert.AreEqual("[3,-1,0]", Missing(), "the player who never answered");
        collectState = StateDone;
        Assert.IsFalse(TakePart(3, 4, 0, 1, words), "after the end");
    }

    [TsukimiTest]
    public void ARefusalAndAMissingPartAreReported()
    {
        Ask(7, 3);
        int[] words = new int[1];
        words[0] = RefusedBusy;
        Assert.IsTrue(TakePart(7, 4, 0, 0, words));
        Assert.IsFalse(TakePart(7, 4, 0, 0, words));
        Assert.AreEqual(1, collectRefused);
        Assert.IsTrue(TakePart(3, 4, 0, 3, words));
        Assert.IsTrue(TakePart(3, 4, 2, 3, words));
        Assert.AreEqual("[7,0,1],[3,3,5]", Missing());
    }

    // ---- The answer ----

    [TsukimiTest]
    public void OneAnswerAtATimeAndNotTooOften()
    {
        Assert.AreEqual(0, Refusal(10f));
        _answering = true;
        _replyAt = 10f;
        Assert.AreEqual(RefusedBusy, Refusal(100f));
        _answering = false;
        Assert.AreEqual(RefusedTooSoon, Refusal(14f));
        Assert.AreEqual(0, Refusal(15.1f));
    }

    [TsukimiTest]
    public void TheNewestTraceOfThePitchIsSent()
    {
        int[] pitchers = new int[4], numbers = new int[4], ids = new int[4];
        Assert.AreEqual(-1, FindBank(pitchers, numbers, ids, 0, 0), "unused slots");
        pitchers[1] = 3; numbers[1] = 9; ids[1] = 5;
        pitchers[2] = 3; numbers[2] = 9; ids[2] = 6;
        pitchers[3] = 3; numbers[3] = 10; ids[3] = 7;
        Assert.AreEqual(2, FindBank(pitchers, numbers, ids, 3, 9));
        Assert.AreEqual(-1, FindBank(pitchers, numbers, ids, 4, 9));
        Assert.AreEqual(-1, FindBank(null, null, null, 3, 9), "never at bat");
    }

    [TsukimiTest]
    public void ARecordWithoutATraceHasTheHeaderAndTheEvents()
    {
        _judge = null;
        judgeStopped = true;
        BeginRecord(3, 9);
        Assert.AreEqual(PlayRecordRules.Format | (PlayRecordRules.FlagJudgeStopped << 8), _out[0]);
        Assert.AreEqual(PlayRecordRules.HeaderWords, _outSize);
        double[] seen = new double[PlayRecordEvents.Capacity];
        double[] servers = new double[PlayRecordEvents.Capacity];
        Vector3[] points = new Vector3[PlayRecordEvents.Capacity];
        int[] data = new int[PlayRecordEvents.Capacity * PlayRecordEvents.Stride];
        // 66 events, one a second: the ring holds 2 .. 65.
        for (int i = 0; i < 66; i++)
        {
            int at = i % PlayRecordEvents.Capacity;
            seen[at] = i;
            servers[at] = i == 65 ? 1064.5 : 0.0;
            points[at] = new Vector3(i, -1.5f, 0.25f);
            data[at * PlayRecordEvents.Stride] = PlayRecordEvents.PitchShown;
            data[at * PlayRecordEvents.Stride + 1] = 3;
            data[at * PlayRecordEvents.Stride + 2] = i;
            data[at * PlayRecordEvents.Stride + 3] = -1;
        }
        _eventsFrom = 1064.0;
        EncodeEvents(66, seen, servers, points, data, 70.0, 1070.0);
        Assert.AreEqual(2, _out[3], "the events since the given time");
        int o = PlayRecordRules.HeaderWords + PlayRecordRules.EventWords;
        Assert.AreEqual(1065000, _out[o]);
        Assert.AreEqual(PlayRecordEvents.PitchShown, _out[o + 1] & 255);
        Assert.AreEqual(-1, _out[o + 1] >> 8);
        Assert.AreEqual(3, _out[o + 2]);
        Assert.AreEqual(65, _out[o + 3]);
        Assert.AreEqual(6500, High(_out[o + 4]));
        Assert.AreEqual(-150, Low(_out[o + 4]));
        Assert.AreEqual(25, High(_out[o + 5]));
        Assert.AreEqual(50, Low(_out[o + 5]), "seen 0.5 s after it happened");
        Assert.AreEqual(PlayRecordRules.AgeUnknown, Low(_out[o + 5 - PlayRecordRules.EventWords]));
    }

    [TsukimiTest]
    public void ARowKeepsItsStatesAndPoses()
    {
        int columns = UmpirePitchReporterBehaviour.Columns;
        _judge.traceRows = new int[2 * columns];
        _judge.tracePositions = new Vector3[6];
        _judge.traceRotations = new Quaternion[6];
        _judge.traceAngles = new Vector3[2];
        int[] rows = _judge.traceRows;
        rows[columns] = 1027;           // frame
        rows[columns + 1] = 1234567;    // us
        rows[columns + 2] = 7;
        rows[columns + 3] = 2;          // grip
        rows[columns + 4] = 258;        // revision
        rows[columns + 5] = 3;          // phase
        rows[columns + 6] = 1;          // pass
        rows[columns + 7] = 5;          // swing
        rows[columns + 8] = 4;          // reason
        rows[columns + 9] = -1;         // side
        rows[columns + 10] = 33;        // milestones
        rows[columns + 12] = 2;         // sounds
        _judge.tracePositions[3] = new Vector3(10.5f, 1f, 20f);
        _judge.tracePositions[4] = new Vector3(10f, 1f, 30f);
        for (int i = 3; i < 6; i++) _judge.traceRotations[i] = Quaternion.identity;
        _judge.tracePositions[5] = new Vector3(9f, 0.5f, 19f);
        _judge.traceAngles[1] = new Vector3(-45.25f, 0.4321f, 90f);
        _out = new int[64];
        _outSize = 8;
        EncodeRow(1, new Vector3(10f, 0f, 20f));
        Assert.AreEqual(8 + PlayRecordRules.FrameWords, _outSize);
        Assert.AreEqual(123456, _out[8] & 0x3FFFFF);
        Assert.AreEqual(3, (_out[8] >> 22) & 1023);
        Assert.AreEqual(5, _out[9] & 7, "a hand 10 m away does not fit");
        Assert.AreEqual(3, (_out[9] >> 3) & 15);
        Assert.AreEqual(1, (_out[9] >> 7) & 15);
        Assert.AreEqual(4, (_out[9] >> 11) & 15);
        Assert.AreEqual(0, (_out[9] >> 15) & 3);
        Assert.AreEqual(33, (_out[9] >> 17) & 63);
        Assert.AreEqual(3, (_out[9] >> 23) & 15);
        Assert.AreEqual(2, (_out[9] >> 27) & 31);
        Assert.AreEqual(2, (_out[10] >> 24) & 255);
        Assert.AreEqual(5, (_out[10] >> 16) & 255);
        Assert.AreEqual(4321, Low(_out[10]));
        Assert.AreEqual(-4525, High(_out[11]));
        Assert.AreEqual(9000, Low(_out[11]));
        Assert.AreEqual(2500, High(_out[12]));
        Assert.AreEqual(0, _out[15], "no pose for the hand left out");
        Assert.AreEqual(-5000, High(_out[18]));
    }

    [TsukimiTest]
    public void PartsCoverTheWholeRecord()
    {
        Assert.AreEqual(1, Parts(1));
        Assert.AreEqual(1, Parts(PlayRecordRules.PartWords));
        Assert.AreEqual(2, Parts(PlayRecordRules.PartWords + 1));
        Assert.IsTrue(Parts(MaxWords) <= PlayRecordRules.MaxParts, "the largest record");
    }
}
