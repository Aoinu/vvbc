// Selection rules of the player perks (docs/development/player-perks.md,
// docs/development/perk-build.md). A selection is a list of perk ids, `count` entries used, with no
// duplicates, in selection order. The rules:
//   1. a perk cannot be selected twice;
//   2. two stages of one series exclude each other (PerkCatalog.Group);
//   3. a buff and a debuff of the same ability exclude each other (per effect, so a perk with
//      several abilities conflicts on any of them);
//   4. a perk banned by the instance rules cannot be selected;
//   5. at most SlotLimit buffs (debuffs use no slot);
//   6. the points (PerkCatalog.Points: debuffs earn, buffs spend) do not go below 0.
// Rules 1-5 are checked when a perk is added; the points are not (issue #52: a buff may be chosen
// before the debuffs that pay for it). Every client judges a whole selection with Validate (rules
// first, then the player's selection, then this check): a selection that breaks any rule is
// invalid, and in force is then only what the instance grants. A selection is never rewritten
// by the rules. Granted perks are not part of a paid selection: they cost no point and no slot
// and are added on every client by AddGrants. MaxSelected is only the array size.
public static class PerkRules
{
    public const int Ok = 0;
    public const int UnknownPerk = 1;
    public const int NotImplemented = 2;
    public const int Duplicate = 3;
    public const int SeriesConflict = 4;
    public const int BuffDebuffConflict = 5;
    public const int NotEditable = 6;
    public const int NotSelected = 7;
    public const int Full = 8;
    // Pitch Repertoire (PitchRepertoire): the repertoire's own results.
    public const int PitchTypeFixed = 9;
    public const int PitchTypeDuplicate = 10;
    public const int PitchSlotsFull = 11;
    public const int UnknownPitchType = 12;
    public const int PitchTypeNotSelected = 13;
    // Perk build (perk-build.md 2.5).
    public const int Banned = 14;
    public const int SlotsFull = 15;
    public const int InsufficientPoints = 16;
    // Builds (perk-build.md 11): not loaded from PlayerData yet, or no such build.
    public const int NotRestored = 17;
    public const int UnknownBuild = 18;
    // Opt-outs (perk-build.md 5.2): not a series, or already in that state.
    public const int UnknownSeries = 19;
    public const int NothingChanged = 20;

    // Technical array size, not a game rule (more than one perk per series is never allowed).
    public const int MaxSelected = 32;
    // Buff slots, the same everywhere (not an instance setting; perk-build.md 2.1).
    public const int SlotLimit = 4;
    // Technical size of an opt-out list (one entry per series at most).
    public const int MaxOptOut = 32;
    // Version written at the start of a build string (perk-build.md 11.4).
    public const string BuildVersion = "1";

    public static int IndexOf(int[] selected, int count, int id)
    {
        for (int i = 0; i < count; i++)
            if (selected[i] == id) return i;
        return -1;
    }

    // ---- Points and slots ----

    // Earned minus spent points of a selection.
    public static int Balance(int[] selected, int count)
    {
        int sum = 0;
        for (int i = 0; i < count; i++) sum += PerkCatalog.Points(selected[i]);
        return sum;
    }

    // Points the selection's debuffs earn.
    public static int Earned(int[] selected, int count)
    {
        int sum = 0;
        for (int i = 0; i < count; i++)
        {
            int points = PerkCatalog.Points(selected[i]);
            if (points > 0) sum += points;
        }
        return sum;
    }

    // Points the selection's buffs spend (a positive number).
    public static int Spent(int[] selected, int count)
    {
        int sum = 0;
        for (int i = 0; i < count; i++)
        {
            int points = PerkCatalog.Points(selected[i]);
            if (points < 0) sum -= points;
        }
        return sum;
    }

    // Buff slots used.
    public static int BuffCount(int[] selected, int count)
    {
        int buffs = 0;
        for (int i = 0; i < count; i++)
            if (!PerkCatalog.IsDebuff(selected[i])) buffs++;
        return buffs;
    }

    // Whether `id` is in an instance list (banned or granted ids, the whole array used; null: none).
    public static bool Contains(int[] list, int id)
    {
        if (list == null) return false;
        for (int i = 0; i < list.Length; i++)
            if (list[i] == id) return true;
        return false;
    }

    // ---- Adding and removing ----

    // Result of adding `id` without instance rules.
    public static int CheckAdd(int[] selected, int count, int id)
    {
        return CheckAdd(selected, count, id, null);
    }

    // Result of adding `id` to a paid selection under the banned ids (null: none), in the order of
    // perk-build.md 2.5. The points are not checked: going over the budget makes the selection
    // invalid (Validate) instead. Nothing is changed.
    public static int CheckAdd(int[] selected, int count, int id, int[] banned)
    {
        if (!PerkCatalog.IsKnown(id)) return UnknownPerk;
        if (!PerkCatalog.IsImplemented(id)) return NotImplemented;
        if (Contains(banned, id)) return Banned;
        int result = CheckCombine(selected, count, id);
        if (result != Ok) return result;
        if (!PerkCatalog.IsDebuff(id) && BuffCount(selected, count) >= SlotLimit) return SlotsFull;
        return Ok;
    }

    // Duplicate, SeriesConflict, BuffDebuffConflict or Full; Ok otherwise.
    private static int CheckCombine(int[] selected, int count, int id)
    {
        if (IndexOf(selected, count, id) >= 0) return Duplicate;
        int group = PerkCatalog.Group(id);
        for (int i = 0; i < count; i++)
            if (PerkCatalog.Group(selected[i]) == group) return SeriesConflict;
        for (int i = 0; i < count; i++)
            if (OppositeOnSameAbility(selected[i], id)) return BuffDebuffConflict;
        if (count >= selected.Length) return Full;
        return Ok;
    }

    // Result of removing `id`: NotSelected or Ok (removing a debuff whose points are spent is
    // allowed; the selection is then invalid until it fits again). Nothing is changed.
    public static int CheckRemove(int[] selected, int count, int id)
    {
        if (IndexOf(selected, count, id) < 0) return NotSelected;
        return Ok;
    }

    // The selected perk that a SeriesConflict or BuffDebuffConflict of `id` is with; 0 for none.
    public static int ConflictingPerk(int[] selected, int count, int id)
    {
        int group = PerkCatalog.Group(id);
        for (int i = 0; i < count; i++)
            if (selected[i] != id && PerkCatalog.Group(selected[i]) == group) return selected[i];
        for (int i = 0; i < count; i++)
            if (OppositeOnSameAbility(selected[i], id)) return selected[i];
        return 0;
    }

    // True when the two perks change one ability in opposite directions.
    public static bool OppositeOnSameAbility(int a, int b)
    {
        if (PerkCatalog.Sign(a) == PerkCatalog.Sign(b)) return false;
        int countA = PerkCatalog.EffectCount(a);
        int countB = PerkCatalog.EffectCount(b);
        for (int i = 0; i < countA; i++)
        {
            int ability = PerkCatalog.EffectAbility(a, i);
            for (int j = 0; j < countB; j++)
                if (PerkCatalog.EffectAbility(b, j) == ability) return true;
        }
        return false;
    }

    // ---- Validity (issue #52) ----

    // The selection as received or loaded, unchecked except for its form: at most `into`'s length,
    // in order. Unknown ids, duplicates and conflicts stay: Validate judges them. Returns the count.
    public static int CopyIds(int[] source, int sourceCount, int[] into)
    {
        int count = 0;
        if (source != null)
        {
            int length = sourceCount < source.Length ? sourceCount : source.Length;
            for (int i = 0; i < length && count < into.Length; i++)
            {
                into[count] = source[i];
                count++;
            }
        }
        for (int i = count; i < into.Length; i++) into[i] = 0;
        return count;
    }

    // Whether a paid selection may be in force under the banned ids (null: none): Ok, or the first
    // rule it breaks, in this order: UnknownPerk, NotImplemented, Duplicate, SeriesConflict,
    // BuffDebuffConflict, Banned, SlotsFull, InsufficientPoints (over budget), Full (a count past
    // the array). Grants play no part. The same pure function on every client.
    public static int Validate(int[] selected, int count, int[] banned)
    {
        if (count < 0 || count > selected.Length) return Full;
        for (int i = 0; i < count; i++)
        {
            int id = selected[i];
            if (!PerkCatalog.IsKnown(id)) return UnknownPerk;
            if (!PerkCatalog.IsImplemented(id)) return NotImplemented;
        }
        for (int i = 0; i < count; i++)
        {
            int id = selected[i];
            int group = PerkCatalog.Group(id);
            for (int j = 0; j < i; j++)
            {
                if (selected[j] == id) return Duplicate;
                if (PerkCatalog.Group(selected[j]) == group) return SeriesConflict;
                if (OppositeOnSameAbility(selected[j], id)) return BuffDebuffConflict;
            }
        }
        for (int i = 0; i < count; i++)
            if (Contains(banned, selected[i])) return Banned;
        if (BuffCount(selected, count) > SlotLimit) return SlotsFull;
        if (Balance(selected, count) < 0) return InsufficientPoints;
        return Ok;
    }

    // The perk a Validate result names (the first unknown, unimplemented or banned one, or the
    // later of a duplicate or conflicting pair); 0 for a result without one.
    public static int InvalidPerk(int[] selected, int count, int[] banned, int result)
    {
        if (count < 0 || count > selected.Length) return 0;
        for (int i = 0; i < count; i++)
        {
            int id = selected[i];
            if (result == UnknownPerk && !PerkCatalog.IsKnown(id)) return id;
            if (result == NotImplemented && PerkCatalog.IsKnown(id) && !PerkCatalog.IsImplemented(id)) return id;
            if (result == Banned && Contains(banned, id)) return id;
            if (result != Duplicate && result != SeriesConflict && result != BuffDebuffConflict) continue;
            for (int j = 0; j < i; j++)
            {
                if (result == Duplicate && selected[j] == id) return id;
                if (result == SeriesConflict && selected[j] != id && PerkCatalog.Group(selected[j]) == PerkCatalog.Group(id)) return id;
                if (result == BuffDebuffConflict && OppositeOnSameAbility(selected[j], id)) return id;
            }
        }
        return 0;
    }

    // Whether a paid selection obeys every rule but the bans (tests and builds without rules).
    public static bool IsValidSelection(int[] selected, int count)
    {
        return Validate(selected, count, null) == Ok;
    }

    // ---- Effective selection (perk-build.md 3) ----

    // Step 1: the paid selection when it is valid under the banned ids, else nothing (the build
    // falls back to the grants alone), written into `into`. Returns the count.
    public static int EffectivePaid(int[] paid, int paidCount, int[] banned, int[] into)
    {
        int count = 0;
        if (Validate(paid, paidCount, banned) == Ok)
            for (int i = 0; i < paidCount && count < into.Length; i++)
            {
                into[count] = paid[i];
                count++;
            }
        for (int i = count; i < into.Length; i++) into[i] = 0;
        return count;
    }

    // Step 2: appends the granted perks after the first `count` entries of `into` (the effective
    // paid perks) and returns the new count. A grant is left out when it is unknown, a debuff or
    // banned, when its series is opted out, or when an entry already has its series (a paid stage
    // or debuff, or an earlier grant) or the opposite sign on one of its abilities.
    public static int AddGrants(int[] into, int count, int[] optOut, int optOutCount, int[] banned, int[] granted)
    {
        if (granted == null) return count;
        for (int g = 0; g < granted.Length; g++)
        {
            int id = granted[g];
            if (!PerkCatalog.IsKnown(id) || !PerkCatalog.IsImplemented(id) || PerkCatalog.IsDebuff(id)) continue;
            if (Contains(banned, id)) continue;
            int series = PerkCatalog.Series(id);
            if (IndexOf(optOut, optOutCount, series) >= 0) continue;
            bool skip = count >= into.Length;
            for (int i = 0; i < count && !skip; i++)
                if (PerkCatalog.Series(into[i]) == series || OppositeOnSameAbility(into[i], id)) skip = true;
            if (skip) continue;
            into[count] = id;
            count++;
        }
        return count;
    }

    // ---- Opt-outs (perk-build.md 5.2) ----

    // Rebuilds a received opt-out list: known series, no duplicates. Returns the count.
    public static int SanitizeOptOut(int[] source, int sourceCount, int[] into)
    {
        int count = 0;
        if (source == null) return 0;
        int length = sourceCount < source.Length ? sourceCount : source.Length;
        for (int i = 0; i < length && count < into.Length; i++)
        {
            int series = source[i];
            if (!PerkCatalog.IsSeries(series) || IndexOf(into, count, series) >= 0) continue;
            into[count] = series;
            count++;
        }
        return count;
    }

    // ---- Build strings (perk-build.md 11.4): "1|1011,3013|4010" ----

    public static string EncodeBuild(int[] ids, int count, int[] optOut, int optOutCount)
    {
        return BuildVersion + "|" + JoinIds(ids, count) + "|" + JoinIds(optOut, optOutCount);
    }

    private static string JoinIds(int[] ids, int count)
    {
        string text = "";
        for (int i = 0; i < count; i++) text += (i == 0 ? "" : ",") + ids[i];
        return text;
    }

    // The paid perk ids of a build string into `into` (unchecked: Validate judges them). A string of
    // another version or of a broken form is an empty build. Returns the count.
    public static int DecodeBuildPerks(string text, int[] into)
    {
        return DecodeField(text, 1, into);
    }

    // The opted-out series of a build string into `into` (unchecked; SanitizeOptOut them).
    public static int DecodeBuildOptOuts(string text, int[] into)
    {
        return DecodeField(text, 2, into);
    }

    private static int DecodeField(string text, int field, int[] into)
    {
        if (text == null || text == "") return 0;
        string[] parts = text.Split('|');
        if (parts.Length != 3 || parts[0] != BuildVersion) return 0;
        string value = parts[field];
        if (value == "") return 0;
        string[] items = value.Split(',');
        int count = 0;
        for (int i = 0; i < items.Length && count < into.Length; i++)
        {
            int id;
            if (!int.TryParse(items[i], out id)) continue;
            into[count] = id;
            count++;
        }
        return count;
    }

    // ---- Messages ----

    // `other`: the conflicting perk (SeriesConflict, BuffDebuffConflict), or the points balance the
    // change starts from (InsufficientPoints; for a replace, the balance without the old perk).
    public static string ResultText(int result, int id, int other)
    {
        string name = PerkCatalog.Name(id);
        switch (result)
        {
            case Ok: return "";
            case UnknownPerk: return "Unknown perk id " + id + ".";
            case NotImplemented: return name + " is not implemented yet.";
            case Duplicate: return name + " is already selected.";
            case SeriesConflict: return "Cannot add " + name + ": it conflicts with " + PerkCatalog.Name(other) + " (same series).";
            case BuffDebuffConflict: return "Cannot add " + name + ": it conflicts with " + PerkCatalog.Name(other) + " (buff and debuff of the same ability).";
            case NotEditable: return "Only the player who owns these perks can change them.";
            case NotSelected: return name + " is not selected.";
            case Full: return "The selection array is full.";
            case PitchTypeFixed: return "The 4-Seam is always in the repertoire.";
            case PitchTypeDuplicate: return PitchRepertoire.TypeName(id) + " is already in the repertoire.";
            case PitchSlotsFull: return "Pitch slots are full: remove a type first or raise Pitch Repertoire.";
            case UnknownPitchType: return "Unknown pitch type " + id + ".";
            case PitchTypeNotSelected: return PitchRepertoire.TypeName(id) + " is not in the repertoire.";
            case Banned: return name + " is banned in this instance.";
            case SlotsFull: return "Cannot add " + name + ": all " + SlotLimit + " buff slots are used.";
            case InsufficientPoints: return "Not enough points for " + name + ".";
            case NotRestored: return "Loading saved data.";
            case UnknownBuild: return "Unknown build " + (id + 1) + ".";
            case UnknownSeries: return "Unknown perk series.";
            case NothingChanged: return "";
        }
        return "Rejected (" + result + ").";
    }

    // Why a selection is not in force (Validate result, InvalidPerk, Balance); "" when it is.
    // "BUILD INVALID: over budget by 5 pt", "BUILD INVALID: Pitch Speed II is banned".
    public static string InvalidText(int result, int id, int balance)
    {
        string head = "BUILD INVALID: ";
        string name = PerkCatalog.Name(id);
        switch (result)
        {
            case Ok: return "";
            case InsufficientPoints: return head + "over budget by " + (-balance) + " pt";
            case Banned: return head + name + " is banned";
            case SlotsFull: return head + "more than " + SlotLimit + " buffs";
            case UnknownPerk: return head + "unknown perk " + id;
            case NotImplemented: return head + name + " is not implemented";
            case Duplicate: return head + name + " is selected twice";
            case SeriesConflict: return head + name + " conflicts with another stage of its series";
            case BuffDebuffConflict: return head + name + " conflicts with a perk of the same ability";
        }
        return head + "rejected (" + result + ")";
    }
}
