using UnityEngine;

// What the play record (docs/development/play-record.md) reads of the swing judge: its trace of the
// last pitches, as public fields, so PlayRecordBehaviour can send a trace also after this Behaviour
// has stopped with an exception. Written here only. The arrays are the trace's own (Trace.cs), null
// before the first pitch at bat.
public partial class UmpirePitchReporterBehaviour
{
    // The values of the `pitch.swing` log line of each slot, in the order written by WriteHead and
    // read back by play_record.py (HEAD).
    public const int HeadWords = 90;

    // The last pitch this Behaviour was told of.
    [HideInInspector] public int noticedPitcher, noticedNumber;
    [HideInInspector] public int[] traceRows;
    [HideInInspector] public Vector3[] tracePositions;
    [HideInInspector] public Quaternion[] traceRotations;
    [HideInInspector] public Vector3[] traceAngles;
    [HideInInspector] public int[] traceSizes;
    [HideInInspector] public int[] tracePitchers;
    [HideInInspector] public int[] traceNumbers;
    [HideInInspector] public int[] traceIds;
    [HideInInspector] public int[] traceHeads;
    // The row to keep when a trace is too long to send: the passing of the bat, -1 none.
    [HideInInspector] public int[] tracePassRows;
    [HideInInspector] public Vector3[] traceOrigins;

    private void ShareTrace()
    {
        traceRows = _frameData;
        tracePositions = _positions;
        traceRotations = _rotations;
        traceAngles = _angles;
        traceSizes = _sizes;
        tracePitchers = _pitchers;
        traceNumbers = _numbers;
        traceIds = _ids;
        traceHeads = new int[Banks * HeadWords];
        tracePassRows = new int[Banks];
        traceOrigins = new Vector3[Banks];
    }

    private int WriteTriple(int at, Vector3 v, float scale)
    {
        traceHeads[at] = PlayRecordRules.Scaled(v.x, scale);
        traceHeads[at + 1] = PlayRecordRules.Scaled(v.y, scale);
        traceHeads[at + 2] = PlayRecordRules.Scaled(v.z, scale);
        return at + 3;
    }

    // At the release (sealed false: what is known then, the rest 0) and when the trace is complete.
    private void WriteHead(bool complete)
    {
        int[] h = traceHeads;
        int start = _write * HeadWords;
        for (int k = start; k < start + HeadWords; k++) h[k] = 0;
        traceOrigins[_write] = _origin;
        tracePassRows[_write] = complete ? _passFrame : -1;
        int i = start;
        h[i++] = complete ? 1 : 0;
        h[i++] = _traceId;
        h[i++] = _waitPitcher;
        h[i++] = _waitNumber;
        h[i++] = _traceMatch;
        h[i++] = _practiceTrace ? 1 : 0;
        h[i++] = _arbiterPlay;
        h[i++] = PlayRecordRules.Milliseconds(_releaseSt);
        h[i++] = PlayRecordRules.Milliseconds(_releaseServer);
        h[i++] = Offset(_releaseFixed);
        h[i++] = practiceField ? 1 : 0;
        h[i++] = _side;
        i = WriteTriple(i, _origin, 10000f);
        i = WriteTriple(i, _forward, 100000f);
        i = WriteTriple(i, _zoneOrigin, 10000f);
        i = WriteTriple(i, _zoneSize, 10000f);
        h[i++] = PlayRecordRules.Scaled(plateWidth, 10000f);
        h[i++] = PlayRecordRules.Scaled(_depth, 10000f);
        h[i++] = PlayRecordRules.Scaled(bouncePlateTimeoutSeconds, 1000f);
        h[i++] = _beforePhase;
        h[i++] = _soundFirst;
        if (!complete) return;
        h[i++] = Offset(_ground);
        h[i++] = Offset(_plate);
        h[i++] = Offset(_caught);
        h[i++] = Offset(_close);
        h[i++] = Offset(_onset);
        h[i++] = Offset(_start);
        h[i++] = Offset(_finish);
        h[i++] = Offset(_contactAt);
        h[i++] = Offset(_decision);
        h[i++] = Offset(_ready);
        h[i++] = Offset(_passAt);
        h[i++] = Offset(_deepAt);
        h[i++] = _passFrame;
        i = WriteTriple(i, _waitPosition, 10000f);
        h[i++] = PlayRecordRules.Scaled(_length, 10000f);
        h[i++] = PlayRecordRules.Scaled(_barrel.x, 10000f);
        h[i++] = PlayRecordRules.Scaled(_barrel.y, 10000f);
        h[i++] = PlayRecordRules.Scaled(_sweetFraction, 10000f);
        h[i++] = PlayRecordRules.Scaled(_batScale, 10000f);
        h[i++] = PlayRecordRules.Scaled(_peakSpeed, 1000f);
        h[i++] = PlayRecordRules.Scaled(_peakAngular, 1000f);
        h[i++] = _lastSwing;
        h[i++] = _offer ? 1 : 0;
        h[i++] = _endReason;
        h[i++] = _proof;
        h[i++] = _proofSeq;
        h[i++] = _sounds;
        h[i++] = SwingFlags(_waitFlags | (_contact ? ContactRules.PitchFlagContact : 0), _lastSwing);
        h[i++] = _miss ? 1 : 0;
        h[i++] = _seen;
        h[i++] = _valid;
        h[i++] = _invalid;
        h[i++] = PlayRecordRules.Scaled((float)_maxGap, 1000000f);
        h[i++] = _seen - _sizes[_write];
        h[i++] = _motion != null ? Mathf.Max(0, _motion.contactSkippedPoses - _skipStart) : -1;
        WriteHit(i);
    }

    // The confirmed contact of this pitch on the plate's Bat Contact; the first word 0 = none.
    private void WriteHit(int i)
    {
        BatContactBehaviour hit = _feedback != null ? _feedback.contact : null;
        if (!_contact || hit == null || !hit.contactValid || hit.contactTime < _release) return;
        int[] h = traceHeads;
        h[i++] = 1;
        h[i++] = Offset(hit.contactTime);
        h[i++] = PlayRecordRules.Scaled(hit.snapshotReferenceSpeed, 1000f);
        h[i++] = PlayRecordRules.Scaled(hit.snapshotBatAngularVelocity.magnitude * Mathf.Rad2Deg, 10f);
        h[i++] = PlayRecordRules.Scaled(hit.snapshotRawPower, 1000f);
        h[i++] = PlayRecordRules.Scaled(hit.snapshotPowerCap, 1000f);
        h[i++] = hit.snapshotPowerCapReason;
        h[i++] = hit.contactIsBunt ? 1 : 0;
        h[i++] = PlayRecordRules.Scaled(hit.snapshotBuntPowerCap, 1000f);
        h[i++] = hit.snapshotPulled ? 1 : 0;
        h[i++] = PlayRecordRules.Scaled(hit.finalBatPower, 1000f);
        h[i++] = PlayRecordRules.Scaled(hit.contactQuality, 1000f);
        h[i++] = PlayRecordRules.Scaled(hit.snapshotNormalizedX, 1000f);
        h[i++] = PlayRecordRules.Scaled(hit.snapshotNormalizedY, 1000f);
        h[i++] = PlayRecordRules.Scaled(hit.snapshotExtensionFraction, 1000f);
        h[i++] = PlayRecordRules.Scaled(hit.snapshotTimingOffset, 1000000f);
        h[i++] = hit.snapshotHeldHands;
        h[i++] = (hit.batSampleExtrapolated ? 1 : 0) | (hit.ballSampleExtrapolated ? 2 : 0);
        i = WriteTriple(i, hit.resultVelocity, 100f);
        WriteTriple(i, hit.resultSpin, 100f);
    }
}
