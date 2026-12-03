// Which pitch a ball state comes from: the pitcher and pitch number (the pitch ID). A HandPitch
// starts a lineage with the pitching player's ID; a batting pitcher's pitch starts one with a
// machine pitcher ID (MachineBase + slot * MachineSlotStride + the schedule owner's player ID,
// so two machines, or one machine under two owners, never share an ID) and the schedule's
// synced pitch number. A hit, catch or throw keeps the lineage of the flight it came from; a
// Stage or a recall starts none (all zero). The official umpire takes the defense P's manual
// pitches only; the practice umpire takes both kinds.
public struct PitchLineage
{
    public const int MachineBase = 1000000000;
    public const int MachineSlotStride = 100000;

    public int pitcher;
    public int number;

    public bool IsPitch()
    {
        return pitcher > 0 && number > 0;
    }

    public bool SamePitch(int otherPitcher, int otherNumber)
    {
        return pitcher > 0 && pitcher == otherPitcher && number == otherNumber;
    }
}
