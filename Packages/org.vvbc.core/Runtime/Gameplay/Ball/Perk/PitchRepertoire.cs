// Pitch type repertoire of the Pitch Repertoire perk (docs/development/player-perks.md): the
// ordered pitch types a pitcher may select on a mound, at most the slot count of their stage.
// The 4-Seam is always slot 1 and counts as one type; no type is held twice; slots may be empty.
//
// The perk module cannot see Ball/PitchType (a program sees its own folder and below), so the
// type ids and names are repeated here; ManualPitchBehaviour.Perks.Tests checks that they match.
// Switches only, no lookup arrays (a static readonly array is copied into every program).
public static class PitchRepertoire
{
    // PitchType ids used here (same values as PitchType).
    public const int FourSeam = 0;
    public const int Slider = 4;
    public const int TypeCount = 10;

    // Largest slot count of any stage (Pitch Repertoire III), the array size of a repertoire.
    public const int MaxSlots = 6;
    // Slots without a Pitch Repertoire perk.
    public const int StandardSlots = 2;

    public static bool IsValidType(int type) { return type >= 0 && type < TypeCount; }

    // Same names as PitchType.Name.
    public static string TypeName(int type)
    {
        switch (type)
        {
            case 0: return "4-Seam";
            case 1: return "2-Seam";
            case 2: return "Sinker";
            case 3: return "Cutter";
            case 4: return "Slider";
            case 5: return "Sweeper";
            case 6: return "Curve";
            case 7: return "Split";
            case 8: return "Change";
            case 9: return "Knuckle";
        }
        return "Unknown";
    }

    // The slot count of a Pitch Repertoire value (the selected stage's effect value, or none).
    public static int SlotsFor(bool hasPerk, float value)
    {
        if (!hasPerk || !(value >= 1f) || !(value <= MaxSlots)) return StandardSlots;
        int slots = (int)(value + 0.5f);
        return slots < 1 ? 1 : slots > MaxSlots ? MaxSlots : slots;
    }

    // Writes the initial repertoire (4-Seam, Slider) into `into`; returns its count.
    public static int Initial(int[] into)
    {
        for (int i = 0; i < into.Length; i++) into[i] = 0;
        into[0] = FourSeam;
        into[1] = Slider;
        return 2;
    }

    public static int IndexOf(int[] types, int count, int type)
    {
        for (int i = 0; i < count; i++)
            if (types[i] == type) return i;
        return -1;
    }

    // Result of adding `type` (PerkRules codes): Ok, UnknownPitchType, PitchTypeDuplicate or
    // PitchSlotsFull. Nothing is changed.
    public static int CheckAdd(int[] types, int count, int slots, int type)
    {
        if (!IsValidType(type)) return PerkRules.UnknownPitchType;
        if (IndexOf(types, count, type) >= 0) return PerkRules.PitchTypeDuplicate;
        if (count >= slots || count >= types.Length) return PerkRules.PitchSlotsFull;
        return PerkRules.Ok;
    }

    // Result of removing `type`: Ok, PitchTypeFixed (the 4-Seam) or PitchTypeNotSelected.
    public static int CheckRemove(int[] types, int count, int type)
    {
        if (type == FourSeam) return PerkRules.PitchTypeFixed;
        if (IndexOf(types, count, type) < 0) return PerkRules.PitchTypeNotSelected;
        return PerkRules.Ok;
    }

    // Rebuilds a received or trimmed repertoire into `into` (at least one entry long): the
    // 4-Seam first, then the source's other valid types in order, no duplicates, at most `slots`.
    // Returns the count (at least 1).
    public static int Sanitize(int[] source, int sourceCount, int slots, int[] into)
    {
        int limit = slots < 1 ? 1 : slots > into.Length ? into.Length : slots;
        for (int i = 0; i < into.Length; i++) into[i] = 0;
        into[0] = FourSeam;
        int count = 1;
        if (source == null) return count;
        int length = sourceCount < source.Length ? sourceCount : source.Length;
        for (int i = 0; i < length && count < limit; i++)
        {
            int type = source[i];
            if (!IsValidType(type) || IndexOf(into, count, type) >= 0) continue;
            into[count] = type;
            count++;
        }
        return count;
    }

    // The next type in a repertoire after `current` (step +1 next, -1 previous, wrapping). A
    // current type that is not in it starts from the 4-Seam (slot 1).
    public static int Step(int[] types, int count, int current, int step)
    {
        if (types == null || count <= 0) return FourSeam;
        int index = IndexOf(types, count, current);
        if (index < 0) return types[0];
        int next = (index + step) % count;
        if (next < 0) next += count;
        return types[next];
    }

    // "4-Seam, Slider" for status lines.
    public static string ListText(int[] types, int count)
    {
        string text = "";
        for (int i = 0; i < count; i++) text += (i == 0 ? "" : ", ") + TypeName(types[i]);
        return text;
    }
}
