using UnityEngine;
using VRC.SDKBase;

public partial class UmpirePitchReporterBehaviour
{
    // Allocate only on a batter's first pitch, never for spectators or dry swings.
    // 4 independent slots: one recording, and the last three pitches, waiting to be written or kept
    // for the play record (UmpirePitchReporterBehaviour.Record.cs).
    public const int Frames = 640, Banks = 4, Columns = 14;
    private const int Chunk = 4;
    private int[] _frameData;
    private Vector3[] _positions;
    private Quaternion[] _rotations;
    private Vector3[] _angles;
    private readonly int[] _sizes = new int[Banks];
    private readonly int[] _ids = new int[Banks];
    private readonly int[] _pitchers = new int[Banks];
    private readonly int[] _numbers = new int[Banks];
    private readonly double[] _servers = new double[Banks];
    private int _write, _head, _queued, _sent, _traceId, _seen, _valid, _slot, _frameId, _observer;
    private int _invalid, _arbiterPlay, _traceMatch, _soundFirst, _skipStart;
    private bool _tail, _practiceTrace;
    private double _maxGap, _sealedAt, _traceLast;
    private int _endReason, _beforePhase, _passFrame, _lastPassFrame;
    private Vector3 _zoneOrigin, _zoneSize;
    private double _releaseFixed;
    private bool _previousHeld;

    private void BeginTrace()
    {
        if (_frameData == null)
        {
            _frameData = new int[Banks * Frames * Columns];
            _positions = new Vector3[Banks * Frames * 3];
            _rotations = new Quaternion[Banks * Frames * 3];
            _angles = new Vector3[Banks * Frames];
            ShareTrace();
        }
        if (_queued == Banks)
        {
            EndChunk("Backlog");
            AdvanceQueue();
        }
        _write = (_head + _queued) % Banks;
        _sizes[_write] = 0;
        _ids[_write] = ++_traceId;
        _pitchers[_write] = _waitPitcher;
        _numbers[_write] = _waitNumber;
        _servers[_write] = _releaseServer;
        _seen = _valid = _invalid = _endReason = 0;
        _slot = _frameId = -1;
        _maxGap = 0;
        _traceLast = _release;
        _observer = Networking.LocalPlayer.playerId;
        _traceMatch = match.GetMatchSerial();
        _practiceTrace = match.IsPracticeActive();
        _arbiterPlay = match.AdjPlayId();
        _soundFirst = _stroke.serial;
        _skipStart = _motion != null ? _motion.contactSkippedPoses : 0;
        _beforePhase = _stroke.phase;
        _passFrame = _lastPassFrame = -1;
        _previousHeld = false;
        _releaseFixed = Time.fixedTimeAsDouble;
        _zoneOrigin = strikeZone.snapshotOrigin;
        _zoneSize = new Vector3(strikeZone.snapshotWidth, strikeZone.snapshotBottom, strikeZone.snapshotTop);
        WriteHead(false);
    }

    // Microseconds since the release, -1 for a time not observed. A cast past the int range (35 minutes)
    // stops the Behaviour, so a time that cannot belong to this pitch is not observed either.
    private int Offset(double time)
    {
        double offset = (time - _release) * 1000000.0 + 0.5;
        return time < 0 || offset <= int.MinValue || offset >= int.MaxValue ? -1 : (int)offset;
    }

    // Called from Update (or the release event), filled in PostLateUpdate. A
    // failed solve, an idle Bat or a missing hand still has a row, never a fake pose.
    private void PrepareFrame(double now)
    {
        int frame = Time.frameCount;
        if (_frameId == frame) return;
        if (_slot >= 0 && _frameData[_slot * Columns + 2] == 0 && _previousHeld)
        {
            _missing = true;
            _invalid++;
        }
        _frameId = frame;
        double gap = now - _traceLast;
        if (gap > _maxGap) _maxGap = gap;
        _traceLast = now;
        _seen++;
        _slot = -1;
        bool held = _motion != null && _motion.IsLocallyHeld();
        if (_previousHeld && !held)
        {
            if (_stroke.phase == SwingStroke.Deep) _missing = true;
            _stroke.BreakTrack();
        }
        _previousHeld = held;
        if (held) _held = true;
        if (_motion == null) _missing = true;
        if (_sizes[_write] >= Frames) return;
        _slot = _write * Frames + _sizes[_write]++;
        int at = _slot * Columns;
        _frameData[at] = frame;
        _frameData[at + 1] = Offset(now);
        _frameData[at + 2] = 0;
        _frameData[at + 3] = held ? -1 : 0;
        _frameData[at + 4] = _motion == null ? -1 : _motion.contactHistoryRevision;
        _frameData[at + 5] = 0;
        _frameData[at + 6] = 0;
        _frameData[at + 7] = _stroke.serial;
        _frameData[at + 8] = held ? SwingStroke.Broken : 0;
        _frameData[at + 9] = _side;
        _frameData[at + 10] = 0;
        _frameData[at + 11] = 0;
        _frameData[at + 12] = _sounds;
        _frameData[at + 13] = (int)(gap * 1000000 + 0.5);
        _angles[_slot] = Vector3.zero;
        if (held) return;
        VRCPlayerApi local = Networking.LocalPlayer;
        if (!Utilities.IsValid(local)) return;
        VRCPlayerApi.TrackingData left = local.GetTrackingData(VRCPlayerApi.TrackingDataType.LeftHand);
        VRCPlayerApi.TrackingData right = local.GetTrackingData(VRCPlayerApi.TrackingDataType.RightHand);
        int p = _slot * 3;
        if (ValidHand(left.position, left.rotation))
        {
            _positions[p + 1] = left.position;
            _rotations[p + 1] = left.rotation;
            _frameData[at + 2] |= 2;
        }
        if (ValidHand(right.position, right.rotation))
        {
            _positions[p + 2] = right.position;
            _rotations[p + 2] = right.rotation;
            _frameData[at + 2] |= 4;
        }
    }

    private static bool ValidHand(Vector3 point, Quaternion rotation)
    {
        float norm = Quaternion.Dot(rotation, rotation);
        return norm > 0.0001f && norm < float.MaxValue && point.sqrMagnitude < float.MaxValue;
    }

    private void RecordFrame(double time)
    {
        if (_frameId != Time.frameCount) PrepareFrame(time);
        NoteSample(time);
        if (_slot < 0) return;
        int at = _slot * Columns;
        int p = _slot * 3;
        _frameData[at + 1] = Offset(time);
        _frameData[at + 2] = 1 | (_motion.swingHands << 1);
        _frameData[at + 3] = _grip;
        _frameData[at + 4] = _revision;
        _frameData[at + 5] = _stroke.phase;
        _frameData[at + 6] = _stroke.pass;
        _frameData[at + 7] = _stroke.serial;
        _frameData[at + 8] = _stroke.reason;
        _frameData[at + 9] = _side;
        _frameData[at + 10] = (_stroke.readyAt == time ? 1 : 0) | (_stroke.motionAt == time ? 2 : 0)
            | (_stroke.startedAt == time ? 4 : 0) | (_stroke.passAt == time ? 8 : 0)
            | (_stroke.deepAt == time ? 16 : 0) | (_stroke.reason == SwingStroke.Through ? 32 : 0);
        _frameData[at + 11] = Mathf.RoundToInt(_length * 10000f);
        _frameData[at + 12] = _sounds;
        if (_stroke.passAt == time) _lastPassFrame = _seen - 1;
        _positions[p] = _motion.swingRoot;
        _rotations[p] = _motion.swingRotation;
        _positions[p + 1] = _motion.swingLeft;
        _rotations[p + 1] = _motion.swingLeftRotation;
        _positions[p + 2] = _motion.swingRight;
        _rotations[p + 2] = _motion.swingRightRotation;
        _angles[_slot] = new Vector3(_stroke.angle, _stroke.forward, _stroke.retreat);
    }

    // What a solved pose means to the pitch being judged, whether or not its trace row is kept.
    private void NoteSample(double time)
    {
        _held = true;
        _observed = true;
        _lastSample = time;
        if (_stroke.reason == SwingStroke.Broken || _stroke.reason == SwingStroke.Inconclusive) _missing = true;
        if (_stroke.reason != SwingStroke.Normal && _stroke.reason != SwingStroke.Upright) _endReason = _stroke.reason;
        _valid++;
    }

    private void SealTrace()
    {
        _tail = false;
        // The box as it is now (_OnSwingAccess left it to the pitch): out of it, the stream ends;
        // in it, the plate side it was entered on and the stream.
        if (!_inBox) UnbindSwing();
        else
        {
            int side = _side;
            PreparePlate();
            if (side != _side) _stroke.BreakTrack();
            BindSwing();
        }
        if (_slot >= 0 && _frameData[_slot * Columns + 2] == 0 && _previousHeld) _invalid++;
        _sealedAt = Time.timeAsDouble;
        _queued++;
        WriteHead(true);
        if (_evtOn) LogSwing();
        ScheduleTick();
    }

    private static string Triple(Vector3 v, float scale)
    {
        return Mathf.RoundToInt(v.x * scale) + "," + Mathf.RoundToInt(v.y * scale) + "," + Mathf.RoundToInt(v.z * scale);
    }

    private void LogSwing()
    {
        string identity = "\"id\":" + _traceId + ",\"pitcher\":" + _waitPitcher + ",\"pitch\":" + _waitNumber
            + ",\"match\":" + _traceMatch + ",\"practice\":" + (_practiceTrace ? 1 : 0)
            + ",\"playAtRelease\":" + _arbiterPlay + ",\"play\":" + match.AdjPlayId() + ",\"releaseSt\":" + EvtFixed(_releaseSt)
            + ",\"viewSt\":" + EvtFixed(_releaseServer) + ",\"viewLocal\":" + EvtFixed(_release)
            + ",\"viewFixed\":" + EvtFixed(_releaseFixed) + ",\"batter\":" + _observer + ",\"main\":" + (practiceField ? 1 : 0)
            + ",\"plateOrigin\":[" + Triple(_origin, 10000f) + "]";
        string timing = ",\"groundUs\":" + Offset(_ground) + ",\"plateUs\":" + Offset(_plate) + ",\"caughtUs\":" + Offset(_caught)
            + ",\"closeUs\":" + Offset(_close)
            + ",\"motionUs\":" + Offset(_onset) + ",\"startUs\":" + Offset(_start) + ",\"finishUs\":" + Offset(_finish)
            + ",\"contactUs\":" + Offset(_contactAt) + ",\"decisionUs\":" + Offset(_decision)
            + ",\"readyUs\":" + Offset(_ready) + ",\"passUs\":" + Offset(_passAt) + ",\"deepUs\":" + Offset(_deepAt)
            + ",\"passFrame\":" + _passFrame + ",\"initialPhase\":" + _beforePhase + ",\"samplePoint\":[" + Triple(_waitPosition, 10000f) + "]";
        string geometry = ",\"zoneOrigin\":[" + Triple(_zoneOrigin, 10000f) + "],\"zone\":[" + Triple(_zoneSize, 10000f) + "],\"forward\":[" + Triple(_forward, 100000f)
            + "],\"side\":" + _side + ",\"plateSize\":[" + EvtFixed(plateWidth) + "," + EvtFixed(_depth)
            + "],\"bat\":[" + EvtFixed(_length) + "," + EvtFixed(_barrel.x) + "," + EvtFixed(_barrel.y) + "," + EvtFixed(_sweetFraction) + "," + EvtFixed(_batScale) + "]"
            + ",\"rules\":2,\"bounceWait\":" + EvtFixed(bouncePlateTimeoutSeconds)
            + ",\"peaks\":[" + EvtFixed(_peakSpeed) + "," + EvtFixed(_peakAngular) + "]";
        string result = ",\"swing\":\"" + SwingName(_lastSwing) + "\",\"offer\":" + (_offer ? 1 : 0) + ",\"reason\":" + _endReason + ",\"pass\":" + _proof
            + ",\"swingSeq\":" + _proofSeq + ",\"seqAtRelease\":" + _soundFirst + ",\"sounds\":" + _sounds
            + ",\"flags\":" + SwingFlags(_waitFlags | (_contact ? ContactRules.PitchFlagContact : 0), _lastSwing)
            + ",\"miss\":" + (_miss ? 1 : 0) + ",\"frames\":" + _seen + ",\"valid\":" + _valid + ",\"invalid\":" + _invalid
            + ",\"maxGapUs\":" + (int)(_maxGap * 1000000) + ",\"dropped\":" + (_seen - _sizes[_write])
            + ",\"skippedPoses\":" + (_motion != null ? Mathf.Max(0, _motion.contactSkippedPoses - _skipStart) : -1);
        Evt("pitch", "swing", identity + timing + geometry + result + HitText());
    }

    // The confirmed contact of this pitch on the plate's Bat Contact, or null.
    private string HitText()
    {
        BatContactBehaviour hit = _feedback != null ? _feedback.contact : null;
        if (!_contact || hit == null || !hit.contactValid || hit.contactTime < _release) return ",\"hit\":null";
        Vector3 exit = hit.resultVelocity;
        float exitSpeed = exit.magnitude;
        float launch = exitSpeed > 0.0001f ? Mathf.Asin(Mathf.Clamp(exit.y / exitSpeed, -1f, 1f)) * Mathf.Rad2Deg : 0f;
        float cap = hit.snapshotPowerCap;
        return ",\"hit\":{\"us\":" + Offset(hit.contactTime) + ",\"speed\":" + EvtFixed(hit.snapshotReferenceSpeed)
            + ",\"angular\":" + EvtFixed(hit.snapshotBatAngularVelocity.magnitude * Mathf.Rad2Deg)
            + ",\"raw\":" + EvtFixed(hit.snapshotRawPower) + ",\"cap\":" + EvtFixed(cap)
            + ",\"capReason\":\"" + (cap < 1f ? CapReasonName(hit.snapshotPowerCapReason) : "none") + "\""
            + ",\"capped\":" + (cap < hit.snapshotRawPower ? 1 : 0)
            + ",\"bunt\":" + (hit.contactIsBunt ? 1 : 0) + ",\"buntCap\":" + EvtFixed(hit.snapshotBuntPowerCap)
            + ",\"pulled\":" + (hit.snapshotPulled ? 1 : 0) + ",\"final\":" + EvtFixed(hit.finalBatPower)
            + ",\"quality\":" + EvtFixed(hit.contactQuality) + ",\"nx\":" + EvtFixed(hit.snapshotNormalizedX)
            + ",\"ny\":" + EvtFixed(hit.snapshotNormalizedY) + ",\"band\":" + EvtFixed(hit.snapshotExtensionFraction)
            + ",\"tauMs\":" + EvtFixed(hit.snapshotTimingOffset * 1000f)
            + ",\"hands\":" + hit.snapshotHeldHands
            + ",\"extrapolated\":" + ((hit.batSampleExtrapolated ? 1 : 0) | (hit.ballSampleExtrapolated ? 2 : 0))
            + ",\"exitKmh\":" + EvtFixed(exitSpeed * 3.6f) + ",\"launchDeg\":" + EvtFixed(launch)
            + ",\"exit\":[" + Triple(exit, 100f) + "],\"spinRpm\":" + EvtFixed(hit.resultSpin.magnitude * 30f / Mathf.PI) + "}";
    }

    // BatMotion.contactPowerCapReason: 1 one-hand, 2 wrist, 3 push, 4 tracking spike.
    public static string CapReasonName(int reason)
    {
        if (reason == 1) return "oneHand";
        if (reason == 2) return "wrist";
        if (reason == 3) return "push";
        if (reason == 4) return "spike";
        return "unknown";
    }

    private string PoseText(int index)
    {
        Quaternion q = _rotations[index];
        return ",[" + Triple(_positions[index], 10000f) + "," + Mathf.RoundToInt(q.x * 100000f) + ","
            + Mathf.RoundToInt(q.y * 100000f) + "," + Mathf.RoundToInt(q.z * 100000f) + "," + Mathf.RoundToInt(q.w * 100000f) + "]";
    }

    private string FrameText(int index)
    {
        int at = index * Columns;
        string row = "[" + _frameData[at];
        for (int i = 1; i < Columns; i++) row += "," + _frameData[at + i];
        Vector3 values = _angles[index];
        row += "," + Mathf.RoundToInt(values.x * 100f) + "," + Mathf.RoundToInt(values.y * 10000f) + "," + Mathf.RoundToInt(values.z * 100f);
        int mask = _frameData[at + 2];
        for (int j = 0; j < 3; j++) row += (mask & (1 << j)) == 0 ? ",null" : PoseText(index * 3 + j);
        return row + "]";
    }

    private void DrainTrace(double now)
    {
        if (now <= _sealedAt || Time.deltaTime > 0.06f ||
            (_inBox && StillSwinging(now) && now - _stroke.lastAt < 0.16)) return;
        int size = _sizes[_head];
        int n = Mathf.Min(Chunk, size - _sent);
        if (n > 0)
        {
            string rows = FrameText(_head * Frames + _sent);
            for (int i = 1; i < n; i++) rows += "," + FrameText(_head * Frames + _sent + i);
            Debug.Log("[VVBC-TLM] {\"fmt\":2,\"comp\":\"batting\",\"metric\":\"swingTrace\",\"sv\":1,\"src\":\"local\",\"obs\":" + _observer
                + ",\"id\":" + _ids[_head] + ",\"pitcher\":" + _pitchers[_head] + ",\"pitch\":" + _numbers[_head]
                + ",\"st\":" + EvtFixed(_servers[_head]) + ",\"rt\":" + EvtFixed(Time.realtimeSinceStartupAsDouble)
                + ",\"part\":" + _sent / Chunk + ",\"parts\":" + (size + Chunk - 1) / Chunk
                + ",\"firstFrame\":" + _sent + ",\"n\":" + n + ",\"frames\":[" + rows + "]}");
            _sent += n;
            return;
        }
        EndChunk("Complete");
        AdvanceQueue();
    }

    private void EndChunk(string reason)
    {
        Evt("pitch", "traceEnd", "\"id\":" + _ids[_head] + ",\"pitcher\":" + _pitchers[_head] + ",\"pitch\":" + _numbers[_head]
            + ",\"expected\":" + _sizes[_head] + ",\"written\":" + _sent + ",\"dropped\":" + (_sizes[_head] - _sent)
            + ",\"firstMissing\":" + (_sent < _sizes[_head] ? _sent : -1) + ",\"reason\":\"" + reason + "\"");
    }

    private void AdvanceQueue()
    {
        _head = (_head + 1) % Banks;
        _queued--;
        _sent = 0;
    }
}
