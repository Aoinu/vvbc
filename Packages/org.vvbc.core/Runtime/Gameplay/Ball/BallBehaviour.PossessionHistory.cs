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
    public const int PossessionHistoryStride = 11;
    public const int HistorySequence = 0;
    public const int HistoryPublisher = 1;
    public const int HistoryIsPossession = 2;   // 1 when the state is a possession
    public const int HistoryHold = 3;           // HoldGlove / HoldHand (possession only)
    public const int HistoryHolder = 4;
    public const int HistoryKind = 5;           // HistoryKind* below
    public const int HistoryPitcher = 6;        // PitchLineage of the state (0 = none)
    public const int HistoryPitchNumber = 7;
    public const int HistoryBatter = 8;         // the batter of a hit (0 otherwise)
    public const int HistoryBunt = 9;           // 1 when the hit is a bunt (0 otherwise)
    public const int HistoryCatch = 10;         // CatchCode of a possession or throw (0 otherwise)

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
    // Whether each entry is a pitch catch (Possession or Throw of the pitch flight itself).
    private readonly bool[] _possessionHistoryFromPitch = new bool[PossessionHistoryCapacity];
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
    public int CopyPossessionHistory(int[] fields, double[] times, Vector3[] positions)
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
    private void RecordAcceptedHistory()
    {
        if (localOnly || _acceptedSequence <= 0) return;
        if (_possessionHistoryCount > 0)
        {
            int last = PossessionHistoryIndex(0) * PossessionHistoryStride;
            if (_possessionHistory[last + HistorySequence] == _acceptedSequence && _possessionHistory[last + HistoryPublisher] == _acceptedPublisherId) return;
        }
        if (_acceptedKind == HitState && _acceptedLineage.IsPitch()) RecordReleaseOfHitPitch();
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
        _possessionHistory[at + HistoryBunt] = _acceptedKind == HitState && HitSoundCodeIsBunt(_acceptedHitStrength) ? 1 : 0;
        _possessionHistory[at + HistoryCatch] = CatchCode(_acceptedFromPitch, _acceptedGrounded);
        _possessionHistoryTimes[_possessionHistoryNext] = _acceptedServerTime;
        _possessionHistoryPositions[_possessionHistoryNext] = _acceptedPosition;
        _possessionHistoryFromPitch[_possessionHistoryNext] = _acceptedFromPitch;
        _possessionHistoryNext = (_possessionHistoryNext + 1) % PossessionHistoryCapacity;
        if (_possessionHistoryCount < PossessionHistoryCapacity) _possessionHistoryCount++;
        _possessionHistoryRevision++;
        RecordAccepted();
        if (_acceptedKind == HitState && _acceptedLineage.IsPitch())
        {
            NoteHit(_acceptedLineage, _acceptedServerTime);
            WithdrawCatchesOfHitPitch();
        }
    }

    // A Hit accepted before the Pitch state of its pitch (#115): the batter struck a machine pitch
    // shown from the schedule and owns the ball now, so the Pitch state on its way is dropped. The
    // release this client launched from is recorded first; without it the practice umpire has no
    // pitch to begin its play with. No state was accepted for it: its sequence and publisher are 0.
    private void RecordReleaseOfHitPitch()
    {
        if (!_acceptedLineage.SamePitch(releasedPitchPitcher, releasedPitchNumber)) return;
        for (int entry = 0; entry < _possessionHistoryCount; entry++)
        {
            int known = PossessionHistoryIndex(entry) * PossessionHistoryStride;
            int kind = _possessionHistory[known + HistoryKind];
            if ((kind == HistoryKindPitch || kind == HistoryKindHandPitch) &&
                _acceptedLineage.SamePitch(_possessionHistory[known + HistoryPitcher], _possessionHistory[known + HistoryPitchNumber])) return;
        }
        int at = _possessionHistoryNext * PossessionHistoryStride;
        System.Array.Clear(_possessionHistory, at, PossessionHistoryStride);
        _possessionHistory[at + HistoryKind] = releasedPitchPitcher >= PitchLineage.MachineBase ? HistoryKindPitch : HistoryKindHandPitch;
        _possessionHistory[at + HistoryPitcher] = releasedPitchPitcher;
        _possessionHistory[at + HistoryPitchNumber] = releasedPitchNumber;
        _possessionHistoryTimes[_possessionHistoryNext] = releasedPitchServerTime;
        _possessionHistoryPositions[_possessionHistoryNext] = releasedPitchPosition;
        _possessionHistoryFromPitch[_possessionHistoryNext] = false;
        _possessionHistoryNext = (_possessionHistoryNext + 1) % PossessionHistoryCapacity;
        if (_possessionHistoryCount < PossessionHistoryCapacity) _possessionHistoryCount++;
    }

    // A Hit of a pitch withdraws the catches of that pitch's flight (accepted here before the Hit
    // arrived): they never happened, so no reader may take them for a catch.
    private void WithdrawCatchesOfHitPitch()
    {
        int count = _possessionHistoryCount;
        int removed = 0;
        for (int entry = 0; entry < count; entry++)
            if (CatchOfHitPitchEntry(PossessionHistoryIndex(entry))) removed++;
        if (removed == 0) return;
        Record(PlayRecordEvents.CatchWithdrawn, _acceptedLineage.pitcher, _acceptedLineage.number, removed, _acceptedServerTime, _acceptedPosition);
        int[] fields = new int[_possessionHistory.Length];
        double[] times = new double[PossessionHistoryCapacity];
        Vector3[] positions = new Vector3[PossessionHistoryCapacity];
        bool[] fromPitch = new bool[PossessionHistoryCapacity];
        int kept = 0;
        // Oldest first, so the kept entries stay in the order they were accepted.
        for (int entry = count - 1; entry >= 0; entry--)
        {
            int index = PossessionHistoryIndex(entry);
            if (CatchOfHitPitchEntry(index)) continue;
            System.Array.Copy(_possessionHistory, index * PossessionHistoryStride, fields, kept * PossessionHistoryStride, PossessionHistoryStride);
            times[kept] = _possessionHistoryTimes[index];
            positions[kept] = _possessionHistoryPositions[index];
            fromPitch[kept] = _possessionHistoryFromPitch[index];
            kept++;
        }
        System.Array.Copy(fields, _possessionHistory, fields.Length);
        System.Array.Copy(times, _possessionHistoryTimes, PossessionHistoryCapacity);
        System.Array.Copy(positions, _possessionHistoryPositions, PossessionHistoryCapacity);
        System.Array.Copy(fromPitch, _possessionHistoryFromPitch, PossessionHistoryCapacity);
        _possessionHistoryCount = kept;
        _possessionHistoryNext = kept % PossessionHistoryCapacity;
        _possessionHistoryRevision++;
    }

    private bool CatchOfHitPitchEntry(int index)
    {
        int at = index * PossessionHistoryStride;
        PitchLineage lineage = new PitchLineage();
        lineage.pitcher = _possessionHistory[at + HistoryPitcher];
        lineage.number = _possessionHistory[at + HistoryPitchNumber];
        return CatchOfAHitPitch(_possessionHistory[at + HistoryKind], _possessionHistoryFromPitch[index], lineage);
    }
}
