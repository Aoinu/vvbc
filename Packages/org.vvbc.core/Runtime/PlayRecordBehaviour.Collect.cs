using UnityEngine;
using VRC.SDK3.UdonNetworkCalling;
using VRC.SDKBase;
using VRC.Udon.Common.Interfaces;

// The collection, on the umpire's client (docs/development/play-record.md#4-収集の流れ). Every part is
// written to the log as it comes ([VVBC-REC], read back by play_record.py); the last line names what
// did not come.
public partial class PlayRecordBehaviour
{
    private int _request;
    private bool _collectPending;
    private int[] _targets;
    private int[] _targetParts;     // parts of the answer: -1 none came, 0 refused
    private int[] _targetGot;       // one bit per part
    private int _asked;
    private float _collectEnd, _collectStart = -1000f;
    private double _collectFrom;
    private int _doneNumber, _donePitcher;

    // A correction made on this client was applied (MatchControllerBehaviour.correctionListener).
#if VVBC_PROFILING
    public void _OnCorrectionApplied()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnCorrectionApplied();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnCorrectionApplied()
#else
    public void _OnCorrectionApplied()
#endif
    {
        int pitch = PlayRecordRules.CorrectedPitch(_pitchTimes, _pitchNumbers, _match.correctionPressedAt);
        // One collection per pitch, however often its call is corrected.
        if (pitch < 0 || (_pitchPitchers[pitch] == _donePitcher && _pitchNumbers[pitch] == _doneNumber)) return;
        if (Collecting())
        {
            _collectPending = true;
            return;
        }
        BeginTargets();
        AddTarget(_pitchBatters[pitch]);
        AddTarget(_pitchPitchers[pitch]);
        if (_match.roster != null) AddTarget(_match.roster.GetPlayerAtRole(_match.AdjDefenseTeam(), RosterRules.RoleC));
        VRCPlayerApi owner = Networking.GetOwner(_match.gameObject);
        if (Utilities.IsValid(owner)) AddTarget(owner.playerId);
        BeginCollection(false, pitch, ServerTimeRules.Add(_pitchTimes[pitch], -PlayRecordRules.EventsBefore));
    }

    // The Record page's COLLECT LAST PLAY: everyone, with the last pitch when there is a recent one.
    public void _CollectManually()
    {
        if (!IsLocalUmpire() || Collecting()) return;
        double now = Networking.GetServerTimeInSeconds();
        int pitch = PlayRecordRules.CorrectedPitch(_pitchTimes, _pitchNumbers, now);
        double from = ServerTimeRules.Add(now, -PlayRecordRules.EventsBack);
        if (pitch >= 0)
        {
            if (ServerTimeRules.Delta(_pitchTimes[pitch], now) > PlayRecordRules.ManualPitchAge) pitch = -1;
            else from = ServerTimeRules.Earlier(from, ServerTimeRules.Add(_pitchTimes[pitch], -PlayRecordRules.EventsBefore));
        }
        BeginTargets();
        VRCPlayerApi[] players = VRCPlayerApi.GetPlayers(new VRCPlayerApi[VRCPlayerApi.GetPlayerCount()]);
        for (int i = 0; i < players.Length; i++)
            if (Utilities.IsValid(players[i])) AddTarget(players[i].playerId);
        BeginCollection(true, pitch, from);
    }

    public bool IsLocalUmpire() { return _match != null && _match.IsLocalUmpire(); }
    public bool Collecting() { return collectState == StateCollecting; }

    private void BeginTargets()
    {
        if (_targets == null)
        {
            _targets = new int[MaxTargets];
            _targetParts = new int[MaxTargets];
            _targetGot = new int[MaxTargets];
        }
        collectTargets = collectComplete = collectRefused = 0;
    }

    // Each player once; an empty role, an AI actor and a pitching machine have no client.
    private void AddTarget(int id)
    {
        if (!AiActorRules.IsPlayerId(id) || collectTargets >= MaxTargets) return;
        for (int i = 0; i < collectTargets; i++) if (_targets[i] == id) return;
        _targets[collectTargets] = id;
        _targetParts[collectTargets] = -1;
        _targetGot[collectTargets] = 0;
        collectTargets++;
    }

    private void BeginCollection(bool manual, int pitch, double from)
    {
        _request++;
        _asked = 0;
        _collectFrom = from;
        _collectStart = Time.realtimeSinceStartup;
        _collectEnd = _collectStart + CollectSeconds;
        collectManual = manual;
        collectPitcher = pitch >= 0 ? _pitchPitchers[pitch] : 0;
        collectNumber = pitch >= 0 ? _pitchNumbers[pitch] : 0;
        if (pitch >= 0)
        {
            _donePitcher = collectPitcher;
            _doneNumber = collectNumber;
        }
        collectState = StateCollecting;
        LogRequest();
        _CollectTick();
    }

    // One player is asked every AskSpacingSeconds, so the answers of a full instance do not all come
    // at once; then this only waits for the end.
#if VVBC_PROFILING
    public void _CollectTick()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_CollectTick();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_CollectTick()
#else
    public void _CollectTick()
#endif
    {
        if (!Collecting()) return;
        float now = Time.realtimeSinceStartup;
        if (_asked < collectTargets)
        {
            _collectEnd = now + CollectSeconds;
            _asked++;
            _Ask(_targets[_asked - 1]);
        }
        if (!Collecting()) return;
        if (now >= _collectEnd) { EndCollection(); return; }
        SendCustomEventDelayedSeconds(nameof(_CollectTick), AskSpacingSeconds);
    }

    public void _Ask(int id)
    {
        PlayRecordBehaviour record = PlayRecordRules.ForPlayer(VRCPlayerApi.GetPlayerById(id));
        if (record != null)
            record.SendCustomNetworkEvent(NetworkEventTarget.Owner, nameof(RequestRecord), _request, collectPitcher, collectNumber, _collectFrom);
    }

    // From a player who was asked: one part of the record, or parts 0 with the reason of a refusal.
    [NetworkCallable(maxEventsPerSecond: 10)]
#if VVBC_PROFILING
    public void ReceiveRecord(int request, int part, int parts, int[] words)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_ReceiveRecord(request, part, parts, words);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_ReceiveRecord(int request, int part, int parts, int[] words)
#else
    public void ReceiveRecord(int request, int part, int parts, int[] words)
#endif
    {
        VRCPlayerApi caller = NetworkCalling.CallingPlayer;
        int from = Utilities.IsValid(caller) ? caller.playerId : 0;
        if (!TakePart(from, request, part, parts, words)) return;
        if (parts > 0) LogPart(from, part, parts, words);
        if (_asked >= collectTargets && collectComplete + collectRefused >= collectTargets) EndCollection();
    }

    // Whether the part belongs to this collection and is new; counts it.
    private bool TakePart(int from, int request, int part, int parts, int[] words)
    {
        if (!Collecting() || request != _request || words == null || words.Length == 0 || words.Length > PlayRecordRules.PartWords) return false;
        int target = -1;
        for (int i = 0; i < collectTargets; i++) if (_targets[i] == from) target = i;
        if (target < 0 || _targetParts[target] == 0) return false;
        if (parts == 0)
        {
            if (_targetParts[target] > 0) return false;
            _targetParts[target] = 0;
            _targetGot[target] = words[0];
            collectRefused++;
            return true;
        }
        if (parts < 0 || parts > PlayRecordRules.MaxParts || part < 0 || part >= parts) return false;
        if (_targetParts[target] > 0 && _targetParts[target] != parts) return false;
        if ((_targetGot[target] & (1 << part)) != 0) return false;
        _targetParts[target] = parts;
        _targetGot[target] |= 1 << part;
        if (_targetGot[target] == (1 << parts) - 1) collectComplete++;
        return true;
    }

    private void EndCollection()
    {
        collectState = StateDone;
        LogEnd();
        if (!_collectPending) return;
        _collectPending = false;
        // A player answers once in AnswerEverySeconds.
        SendCustomEventDelayedSeconds(nameof(_OnCorrectionApplied), Mathf.Max(0.1f, _collectStart + AnswerEverySeconds + 1f - Time.realtimeSinceStartup));
    }

    // ---- Log ----

    private string RecordLine(string ev)
    {
        return "[VVBC-REC] {\"fmt\":1,\"ev\":\"" + ev + "\",\"obs\":" + LocalId() + ",\"req\":" + _request;
    }

    private void LogRequest()
    {
        string targets = "";
        for (int i = 0; i < collectTargets; i++) targets += (i > 0 ? "," : "") + _targets[i];
        Debug.Log(RecordLine("request") + ",\"manual\":" + (collectManual ? 1 : 0) + ",\"pitcher\":" + collectPitcher + ",\"pitch\":" + collectNumber +
            ",\"fromMs\":" + PlayRecordRules.Milliseconds(_collectFrom) + ",\"targets\":[" + targets + "]}");
    }

    private void LogPart(int from, int part, int parts, int[] words)
    {
        byte[] bytes = new byte[words.Length * 4];
        System.Buffer.BlockCopy(words, 0, bytes, 0, bytes.Length);
        Debug.Log(RecordLine("part") + ",\"from\":" + from + ",\"pitcher\":" + collectPitcher + ",\"pitch\":" + collectNumber +
            ",\"part\":" + part + ",\"parts\":" + parts + ",\"data\":\"" + System.Convert.ToBase64String(bytes) + "\"}");
    }

    private void LogEnd()
    {
        Debug.Log(RecordLine("end") + ",\"targets\":" + collectTargets + ",\"complete\":" + collectComplete + ",\"missing\":[" + Missing() + "]}");
    }

    // [player, parts, parts received as bits] of every answer that is not whole: parts -1 none
    // came, 0 refused (the third value is the reason).
    private string Missing()
    {
        string text = "";
        for (int i = 0; i < collectTargets; i++)
        {
            int parts = _targetParts[i];
            if (parts > 0 && _targetGot[i] == (1 << parts) - 1) continue;
            text += (text.Length > 0 ? "," : "") + "[" + _targets[i] + "," + parts + "," + _targetGot[i] + "]";
        }
        return text;
    }
}
