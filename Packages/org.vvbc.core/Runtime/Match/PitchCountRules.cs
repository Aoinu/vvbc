// Pitch counts per pitcher (docs/development/umpire-console.md#pitch-counts).
//
// A fixed table of MaxPitchers entries (player id, pitches, the highest pitch number counted).
// A manual pitch is counted once by its PitchLineage (pitcher player id, pitch number): the
// pitch numbers of one pitcher only grow, so a number at or below the highest one counted is a
// copy of a pitch already counted (a resend, a new Owner seeing the same history). The umpire's
// adjustment changes only the count. The table belongs to one match: a match reset clears it.
public static class PitchCountRules
{
    public const int MaxPitchers = 16;
    public const int Stride = 3;
    public const int Player = 0;
    public const int Count = 1;
    public const int LastNumber = 2;
    public const int Length = MaxPitchers * Stride;
    public const int MaxCount = 999;

    public static int Find(int[] table, int player)
    {
        if (player <= 0) return -1;
        for (int i = 0; i < MaxPitchers; i++) if (table[i * Stride + Player] == player) return i;
        return -1;
    }

    private static int FindOrAdd(int[] table, int player)
    {
        int found = Find(table, player);
        if (found >= 0) return found;
        for (int i = 0; i < MaxPitchers; i++)
        {
            if (table[i * Stride + Player] != 0) continue;
            table[i * Stride + Player] = player;
            table[i * Stride + Count] = 0;
            table[i * Stride + LastNumber] = 0;
            return i;
        }
        return -1;
    }

    public static int Get(int[] table, int player)
    {
        int i = Find(table, player);
        return i < 0 ? 0 : table[i * Stride + Count];
    }

    // Counts the pitch (pitcher, number) once. False for a copy, an invalid pitch or a full table.
    public static bool Record(int[] table, int pitcher, int number)
    {
        if (pitcher <= 0 || number <= 0) return false;
        int i = FindOrAdd(table, pitcher);
        if (i < 0) return false;
        int at = i * Stride;
        if (number <= table[at + LastNumber]) return false;
        table[at + LastNumber] = number;
        if (table[at + Count] < MaxCount) table[at + Count]++;
        return true;
    }

    // The umpire's correction by one pitch. False when nothing changed (below zero, full table).
    public static bool Adjust(int[] table, int player, int delta)
    {
        if (player <= 0 || (delta != 1 && delta != -1)) return false;
        int i = delta > 0 ? FindOrAdd(table, player) : Find(table, player);
        if (i < 0) return false;
        int at = i * Stride;
        int next = table[at + Count] + delta;
        if (next < 0 || next > MaxCount) return false;
        table[at + Count] = next;
        return true;
    }

    public static void Clear(int[] table)
    {
        for (int i = 0; i < Length; i++) table[i] = 0;
    }

    // 0 when well formed: ids unique and not negative, counts and numbers in range, empty
    // entries all zero.
    public static int FindViolation(int[] table)
    {
        if (table == null || table.Length != Length) return 1;
        for (int i = 0; i < MaxPitchers; i++)
        {
            int at = i * Stride;
            int player = table[at + Player];
            if (player < 0) return 2;
            if (player == 0)
            {
                if (table[at + Count] != 0 || table[at + LastNumber] != 0) return 3;
                continue;
            }
            if (table[at + Count] < 0 || table[at + Count] > MaxCount || table[at + LastNumber] < 0) return 4;
            for (int j = 0; j < i; j++) if (table[j * Stride + Player] == player) return 5;
        }
        return 0;
    }
}
