using UnityEngine;

// A short local record of the accepted states this client has seen (docs/development/player-event-collector.md,
// tag hold verification). Read-only for the match: the MatchManager Owner checks a tag against the
// possession that was accepted when the tag was made, also after the ball has moved on. Nothing of
// it is synced or sent; it records every accepted change (any kind, so the end of a possession is
// known) and keeps the last PossessionHistoryCapacity of them. A state this client never received
// (an intermediate snapshot overwritten before it arrived, a client that joined later) is simply
// not in it: a reader must treat a missing entry as unknown, never as the current state.
//
// The automatic umpire (docs/development/automatic-umpire.md) reads the same record for the
// pitch, the hit and the catches of a play: every entry also keeps the kind of the state, its
// PitchLineage (pitcher, number), the batter of a hit and the position the state was published
// with. Still local: nothing more is synced.
public partial class BallBehaviour
{
    public const int PossessionHistoryCapacity = 16;
    public const int PossessionHistoryStride = 9;
    public const int HistorySequence = 0;
    public const int HistoryPublisher = 1;
    public const int HistoryIsPossession = 2;   // 1 when the state is a possession
    public const int HistoryHold = 3;           // HoldGlove / HoldHand (possession only)
    public const int HistoryHolder = 4;
    public const int HistoryKind = 5;           // HistoryKind* below
    public const int HistoryPitcher = 6;        // PitchLineage of the state (0 = none)
    public const int HistoryPitchNumber = 7;
    public const int HistoryBatter = 8;         // the batter of a hit (0 otherwise)

    // Kinds of an accepted state (the synced kind's numbers).
    public const int HistoryKindStage = 1;
    public const int HistoryKindPitch = 2;      // a batting-pitcher pitch (no lineage)
    public const int HistoryKindHit = 3;
    public const int HistoryKindThrow = 4;
    public const int HistoryKindPossession = 5;
    public const int HistoryKindHandPitch = 6;  // a manual pitch (with its lineage)

    private readonly int[] _possessionHistory = new int[PossessionHistoryCapacity * PossessionHistoryStride];
    private readonly double[] _possessionHistoryTimes = new double[PossessionHistoryCapacity];
    private readonly Vector3[] _possessionHistoryPositions = new Vector3[PossessionHistoryCapacity];
    private int _possessionHistoryNext;
    private int _possessionHistoryCount;
    // Counts every recorded entry: a reader copies the history again only when it changed.
    private int _possessionHistoryRevision;

    // The publisher of the confirmed hold (sequences are compared only within one publisher).
    public int ConfirmedHoldPublisher() { return HasConfirmedHold() ? _acceptedPublisherId : 0; }

    public int GetPossessionHistoryCount() { return _possessionHistoryCount; }
    public int GetPossessionHistoryRevision() { return _possessionHistoryRevision; }

    // The whole history in one call, entry 0 the newest accepted state: fields (stride
    // PossessionHistoryStride), times and (when given) positions. As many entries as times holds
    // are copied; returns how many.
#if VVBC_PROFILING
    public int CopyPossessionHistory(int[] fields, double[] times, Vector3[] positions)
    {
        double vvbcStart = VvbcBegin(105, false);
        int vvbcResult = VvbcBody_CopyPossessionHistory(fields, times, positions);
        VvbcEnd(105, vvbcStart);
        return vvbcResult;
    }
    private int VvbcBody_CopyPossessionHistory(int[] fields, double[] times, Vector3[] positions)
#else
    public int CopyPossessionHistory(int[] fields, double[] times, Vector3[] positions)
#endif
    {
        if (fields == null || times == null) return 0;
        int count = _possessionHistoryCount;
        if (count > times.Length) count = times.Length;
        if (count * PossessionHistoryStride > fields.Length) count = fields.Length / PossessionHistoryStride;
        if (positions != null && count > positions.Length) count = positions.Length;
        for (int entry = 0; entry < count; entry++)
        {
            int index = PossessionHistoryIndex(entry);
            System.Array.Copy(_possessionHistory, index * PossessionHistoryStride, fields, entry * PossessionHistoryStride, PossessionHistoryStride);
            times[entry] = _possessionHistoryTimes[index];
            if (positions != null) positions[entry] = _possessionHistoryPositions[index];
        }
        return count;
    }

    // The lineage of the flight this client simulates now (the batter's pitch result names it).
    public int CurrentLineagePitcher() { return _lineage.pitcher; }
    public int CurrentLineageNumber() { return _lineage.number; }

    private int PossessionHistoryIndex(int entry)
    {
        return (_possessionHistoryNext - 1 - entry + PossessionHistoryCapacity * 2) % PossessionHistoryCapacity;
    }

    // After every change of the accepted state. The same state again (a repeated receive) is
    // recorded once.
#if VVBC_PROFILING
    private void RecordAcceptedHistory()
    {
        double vvbcStart = VvbcBegin(106, false);
        VvbcBody_RecordAcceptedHistory();
        VvbcEnd(106, vvbcStart);
    }
    private void VvbcBody_RecordAcceptedHistory()
#else
    private void RecordAcceptedHistory()
#endif
    {
        if (localOnly || _acceptedSequence <= 0) return;
        if (_possessionHistoryCount > 0)
        {
            int last = PossessionHistoryIndex(0) * PossessionHistoryStride;
            if (_possessionHistory[last + HistorySequence] == _acceptedSequence && _possessionHistory[last + HistoryPublisher] == _acceptedPublisherId) return;
        }
        bool possession = _acceptedKind == PossessionState;
        int at = _possessionHistoryNext * PossessionHistoryStride;
        _possessionHistory[at + HistorySequence] = _acceptedSequence;
        _possessionHistory[at + HistoryPublisher] = _acceptedPublisherId;
        _possessionHistory[at + HistoryIsPossession] = possession ? 1 : 0;
        _possessionHistory[at + HistoryHold] = possession ? _acceptedHold : HoldFree;
        _possessionHistory[at + HistoryHolder] = possession ? _acceptedHolderId : 0;
        _possessionHistory[at + HistoryKind] = _acceptedKind;
        _possessionHistory[at + HistoryPitcher] = _acceptedLineage.pitcher;
        _possessionHistory[at + HistoryPitchNumber] = _acceptedLineage.number;
        _possessionHistory[at + HistoryBatter] = _acceptedKind == HitState ? _acceptedBatterId : 0;
        _possessionHistoryTimes[_possessionHistoryNext] = _acceptedServerTime;
        _possessionHistoryPositions[_possessionHistoryNext] = _acceptedPosition;
        _possessionHistoryNext = (_possessionHistoryNext + 1) % PossessionHistoryCapacity;
        if (_possessionHistoryCount < PossessionHistoryCapacity) _possessionHistoryCount++;
        _possessionHistoryRevision++;
    }
}
