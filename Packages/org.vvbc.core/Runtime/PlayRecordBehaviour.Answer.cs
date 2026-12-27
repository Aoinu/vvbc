using UnityEngine;
using VRC.SDK3.UdonNetworkCalling;
using VRC.SDKBase;
using VRC.Udon.Common.Interfaces;

// The answer to a request (docs/development/play-record.md#4-収集の流れ): one at a time, encoded over
// several frames and sent in parts to the player who asked.
public partial class PlayRecordBehaviour
{
    // Room for the largest record: header, head, MaxFrames rows and three rings of events.
    private const int MaxWords = PlayRecordRules.HeaderWords + UmpirePitchReporterBehaviour.HeadWords +
        PlayRecordRules.MaxFrames * PlayRecordRules.FrameWords + 3 * PlayRecordEvents.Capacity * PlayRecordRules.EventWords;

    private PlayRecordBehaviour _replyTo;
    private bool _answering;
    private int _replyRequest;
    private float _replyAt = -1000f;
    private int[] _out;
    private int _outSize, _outSent;
    // The trace being encoded.
    private int _bank, _bankId, _row, _rowEnd;
    private double _eventsFrom;

    // From the umpire's client to this player: the record of the pitch (number 0: no pitch, events
    // only) with the events since `from` (server time).
    [NetworkCallable(maxEventsPerSecond: 5)]
#if VVBC_PROFILING
    public void RequestRecord(int request, int pitcher, int number, double from)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_RequestRecord(request, pitcher, number, from);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_RequestRecord(int request, int pitcher, int number, double from)
#else
    public void RequestRecord(int request, int pitcher, int number, double from)
#endif
    {
        VRCPlayerApi caller = NetworkCalling.CallingPlayer;
        if (!Utilities.IsValid(caller) || _match == null || !_match.IsUmpire(caller.playerId))
        {
            LogDenied(Utilities.IsValid(caller) ? caller.playerId : 0);
            return;
        }
        PlayRecordBehaviour asker = PlayRecordRules.ForPlayer(caller);
        if (asker == null) return;
        int refusal = Refusal(Time.realtimeSinceStartup);
        if (refusal != 0)
        {
            int[] reason = new int[1];
            reason[0] = refusal;
            asker.SendCustomNetworkEvent(NetworkEventTarget.Owner, nameof(ReceiveRecord), request, 0, 0, reason);
            return;
        }
        _replyTo = asker;
        _replyRequest = request;
        _replyAt = Time.realtimeSinceStartup;
        _answering = true;
        _eventsFrom = from;
        BeginRecord(pitcher, number);
        SendCustomEventDelayedFrames(nameof(_Encode), 1);
    }

    private int Refusal(float now)
    {
        if (_answering) return RefusedBusy;
        return now - _replyAt < AnswerEverySeconds ? RefusedTooSoon : 0;
    }

    private void LogDenied(int by)
    {
        Debug.LogWarning("[VVBC-EVT] {\"fmt\":1,\"comp\":\"record\",\"ev\":\"record.denied\",\"sv\":1,\"obs\":" + LocalId() + ",\"by\":" + by + "}");
    }

    // The header, the trace's head and which rows follow. The judge's fields only, never a call: it
    // may have stopped.
    private void BeginRecord(int pitcher, int number)
    {
        if (_out == null) _out = new int[MaxWords];
        _outSize = PlayRecordRules.HeaderWords;
        _outSent = 0;
        _row = _rowEnd = 0;
        _bank = number > 0 && _judge != null ? FindBank(_judge.tracePitchers, _judge.traceNumbers, _judge.traceIds, pitcher, number) : -1;
        int flags = judgeStopped ? PlayRecordRules.FlagJudgeStopped : 0;
        int first = 0, rows = 0;
        if (_bank >= 0)
        {
            flags |= PlayRecordRules.FlagSwing;
            _bankId = _judge.traceIds[_bank];
            int words = UmpirePitchReporterBehaviour.HeadWords;
            System.Array.Copy(_judge.traceHeads, _bank * words, _out, _outSize, words);
            _out[1] = words;
            _outSize += words;
            rows = _judge.traceSizes[_bank];
            first = PlayRecordRules.FirstRow(rows, _judge.tracePassRows[_bank]);
            _row = first;
            _rowEnd = Mathf.Min(rows, first + PlayRecordRules.MaxFrames);
        }
        else _out[1] = 0;
        _out[0] = PlayRecordRules.Format | (flags << 8);
        _out[2] = PlayRecordRules.Pair(first, _rowEnd - first);
        _out[3] = 0;
        _out[5] = rows;
    }

    // The slot with that pitch, the newest one when it is there twice; -1 none.
    private static int FindBank(int[] pitchers, int[] numbers, int[] ids, int pitcher, int number)
    {
        if (pitchers == null || pitchers.Length == 0) return -1;
        int found = -1;
        for (int i = 0; i < pitchers.Length; i++)
            if (ids[i] > 0 && pitchers[i] == pitcher && numbers[i] == number && (found < 0 || ids[i] > ids[found])) found = i;
        return found;
    }

#if VVBC_PROFILING
    public void _Encode()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_Encode();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_Encode()
#else
    public void _Encode()
#endif
    {
        if (_row < _rowEnd)
        {
            int end = Mathf.Min(_rowEnd, _row + RowsPerFrame);
            for (; _row < end; _row++) EncodeRow(_bank * UmpirePitchReporterBehaviour.Frames + _row, _judge.traceOrigins[_bank]);
            if (_row >= _rowEnd && _judge.traceIds[_bank] != _bankId) _out[0] |= PlayRecordRules.FlagOverwritten << 8;
            SendCustomEventDelayedFrames(nameof(_Encode), 1);
            return;
        }
        double now = Time.timeAsDouble;
        double server = Networking.GetServerTimeInSeconds();
        if (_ball != null) EncodeEvents(_ball.recordCount, _ball.recordSeen, _ball.recordServer, _ball.recordPoints, _ball.recordData, now, server);
        AutomaticKnockBehaviour knock = Knock();
        if (knock != null) EncodeEvents(knock.recordCount, knock.recordSeen, null, null, knock.recordData, now, server);
        EncodeEvents(_ownCount, _ownSeen, null, null, _ownData, now, server);
        _out[4] = PlayRecordRules.Milliseconds(server);
        if (Networking.IsClogged) _out[0] |= PlayRecordRules.FlagClogged << 8;
        _SendPart();
    }

    // One row of the trace (UmpirePitchReporterBehaviour.Trace.cs: 14 columns, 3 poses, 3 values).
    private void EncodeRow(int slot, Vector3 origin)
    {
        int[] rows = _judge.traceRows;
        int c = slot * UmpirePitchReporterBehaviour.Columns;
        int o = _outSize;
        int valid = rows[c + 2];
        int p = slot * 3;
        for (int j = 0; j < 3; j++)
        {
            int at = o + 4 + j * 3;
            Vector3 position = (valid & (1 << j)) != 0 ? _judge.tracePositions[p + j] - origin : Vector3.zero;
            if ((valid & (1 << j)) != 0 && PlayRecordRules.PoseFits(position))
                PlayRecordRules.WritePose(_out, at, position, _judge.traceRotations[p + j]);
            else
            {
                valid &= ~(1 << j);
                _out[at] = _out[at + 1] = _out[at + 2] = 0;
            }
        }
        // 10 us steps up to 41 s; the low bits of the frame number show a frame without a row.
        _out[o] = ((rows[c + 1] / 10) & 0x3FFFFF) | (rows[c] << 22);
        // valid 3, phase 4, pass 4, reason 4, side 2 (+ 1), milestones 6, grip 4 (+ 1), sounds 5.
        _out[o + 1] = (valid & 7) | ((rows[c + 5] & 15) << 3) | ((rows[c + 6] & 15) << 7) | ((rows[c + 8] & 15) << 11)
            | (((rows[c + 9] + 1) & 3) << 15) | ((rows[c + 10] & 63) << 17) | (((rows[c + 3] + 1) & 15) << 23) | (rows[c + 12] << 27);
        Vector3 values = _judge.traceAngles[slot];
        _out[o + 2] = PlayRecordRules.Pair(((rows[c + 4] & 255) << 8) | (rows[c + 7] & 255), PlayRecordRules.Shorts(0f, values.y * 10000f));
        _out[o + 3] = PlayRecordRules.Shorts(values.x * 100f, values.z * 100f);
        _outSize = o + PlayRecordRules.FrameWords;
    }

    // The ring's events since _eventsFrom, oldest first. servers and points null: none are kept.
    private void EncodeEvents(int count, double[] seen, double[] servers, Vector3[] points, int[] data, double now, double server)
    {
        if (seen == null || seen.Length == 0) return;
        int first = count > PlayRecordEvents.Capacity ? count - PlayRecordEvents.Capacity : 0;
        for (int i = first; i < count; i++)
        {
            int at = i % PlayRecordEvents.Capacity;
            double when = ServerTimeRules.Add(server, seen[at] - now);
            if (ServerTimeRules.Before(when, _eventsFrom)) continue;
            int d = at * PlayRecordEvents.Stride;
            int o = _outSize;
            _out[o] = PlayRecordRules.Milliseconds(when);
            _out[o + 1] = (data[d] & 255) | (data[d + 3] << 8);
            _out[o + 2] = data[d + 1];
            _out[o + 3] = data[d + 2];
            Vector3 point = points != null ? points[at] : Vector3.zero;
            _out[o + 4] = PlayRecordRules.Shorts(point.x * 100f, point.y * 100f);
            // How long after the event this client saw it, in 10 ms.
            float age = servers != null && servers[at] != 0.0 ? (float)ServerTimeRules.Delta(servers[at], when) * 100f : PlayRecordRules.AgeUnknown;
            _out[o + 5] = PlayRecordRules.Shorts(point.z * 100f, age);
            _outSize = o + PlayRecordRules.EventWords;
            _out[3]++;
        }
    }

    // ---- Sending ----

#if VVBC_PROFILING
    public void _SendPart()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_SendPart();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_SendPart()
#else
    public void _SendPart()
#endif
    {
        if (!_answering) return;
        float waited = Time.realtimeSinceStartup - _replyAt;
        if (_replyTo == null || waited > AnswerGiveUpSeconds)
        {
            _answering = false;
            return;
        }
        bool wait = Networking.IsClogged;
        if (!wait && _outSent == 0 && waited < OwnerWaitSeconds && Networking.IsOwner(_match.gameObject)) wait = _match.IsLive();
        if (!wait) _SendNow();
        if (_answering) SendCustomEventDelayedSeconds(nameof(_SendPart), PartSpacingSeconds);
    }

    // The next part; the last one ends the answer.
    public void _SendNow()
    {
        int size = Mathf.Min(PlayRecordRules.PartWords, _outSize - _outSent);
        int[] words = new int[size];
        System.Array.Copy(_out, _outSent, words, 0, size);
        int part = _outSent / PlayRecordRules.PartWords;
        _outSent += size;
        _answering = _outSent < _outSize;
        _replyTo.SendCustomNetworkEvent(NetworkEventTarget.Owner, nameof(ReceiveRecord), _replyRequest, part, Parts(_outSize), words);
    }

    private static int Parts(int words) { return (words + PlayRecordRules.PartWords - 1) / PlayRecordRules.PartWords; }
}
