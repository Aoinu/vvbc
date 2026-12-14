// Selection rules of the player perks (docs/development/player-perks.md,
// docs/development/perk-build.md). A selection is a list of perk ids, `count` entries used, with no
// duplicates, in selection order. The rules:
//   1. a perk cannot be selected twice;
//   2. two stages of one series exclude each other (PerkCatalog.Group);
//   3. a buff and a debuff of the same ability exclude each other (per effect, so a perk with
//      several abilities conflicts on any of them);
//   4. a perk banned by the instance rules cannot be selected;
//   5. at most SlotLimit buffs (debuffs use no slot);
//   6. the points (PerkCatalog.Points: debuffs earn, buffs spend) never go below 0.
// Granted perks (instance rules) are not part of a paid selection: they cost no point and no slot
// and are added on every client by Effective. MaxSelected is only the array size.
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
    // perk-build.md 2.5. Nothing is changed.
    public static int CheckAdd(int[] selected, int count, int id, int[] banned)
    {
        if (!PerkCatalog.IsKnown(id)) return UnknownPerk;
        if (!PerkCatalog.IsImplemented(id)) return NotImplemented;
        if (Contains(banned, id)) return Banned;
        int result = CheckCombine(selected, count, id);
        if (result != Ok) return result;
        if (!PerkCatalog.IsDebuff(id) && BuffCount(selected, count) >= SlotLimit) return SlotsFull;
        if (!PerkCatalog.IsDebuff(id) && Balance(selected, count) + PerkCatalog.Points(id) < 0) return InsufficientPoints;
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

    // Result of removing `id`: NotSelected, InsufficientPoints (a debuff whose points are spent)
    // or Ok. Nothing is changed.
    public static int CheckRemove(int[] selected, int count, int id)
    {
        if (IndexOf(selected, count, id) < 0) return NotSelected;
        if (Balance(selected, count) - PerkCatalog.Points(id) < 0) return InsufficientPoints;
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

    // ---- Rebuilding selections ----

    // Rebuilds a received selection into `into` with the combination rules only (rules 1-3, in
    // order): unknown, unimplemented, duplicate and conflicting ids are dropped. Returns the count.
    public static int Sanitize(int[] source, int[] into)
    {
        int count = 0;
        if (source == null) return 0;
        for (int i = 0; i < source.Length; i++)
        {
            int id = source[i];
            if (!PerkCatalog.IsKnown(id) || !PerkCatalog.IsImplemented(id)) continue;
            if (CheckCombine(into, count, id) != Ok) continue;
            into[count] = id;
            count++;
        }
        return count;
    }

    // Applies rules 4-6 to a selection in place (perk-build.md 3 step 1 and 11.3): drops the
    // banned ids, then (with `slots`) the buffs past the slot limit, then buffs from the end while
    // the balance is negative. Debuffs other than banned ones are always kept. Returns the count.
    public static int Limit(int[] selected, int count, int[] banned, bool slots)
    {
        int kept = 0;
        int buffs = 0;
        for (int i = 0; i < count; i++)
        {
            int id = selected[i];
            if (Contains(banned, id)) continue;
            if (!PerkCatalog.IsDebuff(id))
            {
                if (slots && buffs >= SlotLimit) continue;
                buffs++;
            }
            selected[kept] = id;
            kept++;
        }
        for (int i = kept; i < count; i++) selected[i] = 0;
        int balance = Balance(selected, kept);
        int end = kept - 1;
        while (balance < 0 && end >= 0)
        {
            int id = selected[end];
            if (!PerkCatalog.IsDebuff(id))
            {
                balance -= PerkCatalog.Points(id);
                for (int i = end; i < kept - 1; i++) selected[i] = selected[i + 1];
                kept--;
                selected[kept] = 0;
            }
            end--;
        }
        return kept;
    }

    // A saved build rebuilt with the current rules (perk-build.md 11.3): Sanitize, then Limit.
    public static int SanitizeBuild(int[] source, int[] banned, int[] into)
    {
        int count = Sanitize(source, into);
        return Limit(into, count, banned, true);
    }

    // Whether a paid selection obeys rules 1-3, 5 and 6 (used by tests and after receiving).
    public static bool IsValidSelection(int[] selected, int count)
    {
        if (count < 0 || count > selected.Length) return false;
        for (int i = 0; i < count; i++)
        {
            int id = selected[i];
            if (!PerkCatalog.IsKnown(id) || !PerkCatalog.IsImplemented(id)) return false;
            for (int j = i + 1; j < count; j++)
            {
                if (selected[j] == id) return false;
                if (PerkCatalog.Group(selected[j]) == PerkCatalog.Group(id)) return false;
                if (OppositeOnSameAbility(selected[j], id)) return false;
            }
        }
        return BuffCount(selected, count) <= SlotLimit && Balance(selected, count) >= 0;
    }

    // ---- Effective selection (perk-build.md 3) ----

    // Step 1: the paid selection without the banned perks, buffs dropped from the end while the
    // balance is negative, written into `into`. Returns the count.
    public static int EffectivePaid(int[] paid, int paidCount, int[] banned, int[] into)
    {
        int count = 0;
        for (int i = 0; i < paidCount && count < into.Length; i++)
        {
            into[count] = paid[i];
            count++;
        }
        return Limit(into, count, banned, false);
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

    // The paid perk ids of a build string into `into` (unchecked; SanitizeBuild them). A string of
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
            case InsufficientPoints:
                if (PerkCatalog.IsDebuff(id)) return "Cannot remove " + name + ": the balance would be " + (other - PerkCatalog.Points(id)) + " pt.";
                return "Cannot add " + name + ": needs " + (-PerkCatalog.Points(id)) + " pt, " + other + " pt left.";
            case NotRestored: return "Loading saved builds.";
            case UnknownBuild: return "Unknown build " + (id + 1) + ".";
            case UnknownSeries: return "Unknown perk series.";
            case NothingChanged: return "";
        }
        return "Rejected (" + result + ").";
    }
}
