using UnityEngine;

// What this client saw of the ball, for the play record (PlayRecordEvents,
// docs/development/play-record.md). Written here only; PlayRecordBehaviour reads the fields. No
// server clock is read: `recordSeen` is local time, converted by the reader.
public partial class BallBehaviour
{
    [HideInInspector] public double[] recordSeen;     // Time.timeAsDouble when this client saw it
    [HideInInspector] public double[] recordServer;   // the event's own server time, 0 = none
    [HideInInspector] public Vector3[] recordPoints;
    [HideInInspector] public int[] recordData;        // PlayRecordEvents.Stride per event
    [HideInInspector] public int recordCount;         // events ever written; the next goes to recordCount % Capacity

    private void Record(int kind, int actor, int number, int value, double server, Vector3 point)
    {
        if (localOnly) return;
        if (recordSeen == null || recordSeen.Length == 0)
        {
            recordSeen = new double[PlayRecordEvents.Capacity];
            recordServer = new double[PlayRecordEvents.Capacity];
            recordPoints = new Vector3[PlayRecordEvents.Capacity];
            recordData = new int[PlayRecordEvents.Capacity * PlayRecordEvents.Stride];
        }
        int at = recordCount % PlayRecordEvents.Capacity;
        recordSeen[at] = Time.timeAsDouble;
        recordServer[at] = server;
        recordPoints[at] = point;
        int data = at * PlayRecordEvents.Stride;
        recordData[data] = kind;
        recordData[data + 1] = actor;
        recordData[data + 2] = number;
        recordData[data + 3] = value;
        recordCount++;
    }

    // Speed in 0.1 m/s; a speed no ball has (or NaN) is -1, so the cast cannot stop the Behaviour.
    private static int RecordSpeed(Vector3 velocity)
    {
        float speed = velocity.magnitude * 10f;
        return speed >= 0f && speed < 100000f ? (int)speed : -1;
    }

    private void RecordAccepted()
    {
        int actor = _acceptedKind == PossessionState ? _acceptedHolderId : _acceptedKind == HitState ? _acceptedBatterId : _acceptedLineage.pitcher;
        if (_acceptedKind == ThrowState) actor = _acceptedPublisherId;
        Record(_acceptedKind, actor, _acceptedKind == HistoryKindHandPitch ? _acceptedLineage.number : _acceptedSequence,
            _acceptedKind == PossessionState ? _acceptedHold | (CatchCode(_acceptedFromPitch, _acceptedGrounded) << 4) : RecordSpeed(_acceptedVelocity),
            _acceptedServerTime, _acceptedPosition);
    }
}
