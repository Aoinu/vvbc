// Pitch type repertoire of the Pitch Repertoire perk (docs/development/player-perks.md): the
// ordered pitch types of a pitcher, up to MaxSlots, packed from slot 1. The first types up to the
// slot count of their stage are usable on a mound; the rest are kept, locked (issue #53). The
// 4-Seam is always slot 1 and counts as one type; no type is held twice.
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
    // Version written at the start of a saved repertoire (Encode).
    public const string SaveVersion = "1";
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

    // The two letters of a type, the same in every language.
    public static string ShortName(int type)
    {
        switch (type)
        {
            case 0: return "FF";
            case 1: return "FT";
            case 2: return "SI";
            case 3: return "FC";
            case 4: return "SL";
            case 5: return "ST";
            case 6: return "CU";
            case 7: return "FS";
            case 8: return "CH";
            case 9: return "KN";
        }
        return "";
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
    // PitchSlotsFull (all MaxSlots hold a type). A type can go into a locked slot. Nothing is changed.
    public static int CheckAdd(int[] types, int count, int type)
    {
        if (!IsValidType(type)) return PerkRules.UnknownPitchType;
        if (IndexOf(types, count, type) >= 0) return PerkRules.PitchTypeDuplicate;
        if (count >= MaxSlots || count >= types.Length) return PerkRules.PitchSlotsFull;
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

    // The saved form of a repertoire (PlayerData, issue #53): "1|0,4,6" = version, the held types
    // in order, locked ones included.
    public static string Encode(int[] types, int count)
    {
        string text = SaveVersion + "|";
        for (int i = 0; i < count && i < types.Length; i++) text += (i == 0 ? "" : ",") + types[i];
        return text;
    }

    // The types of a saved repertoire into `into` (unchecked: Sanitize them). Another version or a
    // broken form gives no types. Returns the count.
    public static int Decode(string text, int[] into)
    {
        if (text == null || text == "") return 0;
        string[] parts = text.Split('|');
        if (parts.Length != 2 || parts[0] != SaveVersion || parts[1] == "") return 0;
        string[] items = parts[1].Split(',');
        int count = 0;
        for (int i = 0; i < items.Length && count < into.Length; i++)
        {
            int type;
            if (!int.TryParse(items[i], out type)) continue;
            into[count] = type;
            count++;
        }
        return count;
    }

    // "4-Seam, Slider" for status lines.
    public static string ListText(int[] types, int count)
    {
        string text = "";
        for (int i = 0; i < count; i++) text += (i == 0 ? "" : ", ") + TypeName(types[i]);
        return text;
    }
}
