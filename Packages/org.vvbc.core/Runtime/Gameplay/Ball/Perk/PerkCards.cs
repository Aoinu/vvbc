// The perk cards every perk page lays out the same way (docs/development/perk-build.md 6): one card
// per series, categories in order (Batting .. Visual Aids), series in PerkCatalog's listing order,
// and five stage slots per card (DEBUFF, STD, I, II, III). The builder makes the cards with these
// helpers and the pages read their table with them, so a card index means the same on every page.
public static class PerkCards
{
    public const int SlotCount = 5;
    public const int SlotDebuff = 0;
    public const int SlotStandard = 1;
    public const int SlotI = 2;
    public const int SlotII = 3;
    public const int SlotIII = 4;
    // Cards of every category (17 now) and the series ids (PerkCatalog groups) a table covers.
    public const int PageCardMax = 24;
    public const int SeriesMax = 64;

    // Stage slot of a perk: the debuff, I-III, or SlotI for a single-stage perk.
    public static int SlotOf(int id)
    {
        if (PerkCatalog.IsDebuff(id)) return SlotDebuff;
        int tier = PerkCatalog.Tier(id);
        if (tier == 2) return SlotII;
        if (tier == 3) return SlotIII;
        return SlotI;
    }

    public static string StageLabel(int slot)
    {
        if (slot == SlotDebuff) return "DEBUFF";
        if (slot == SlotStandard) return "STD";
        if (slot == SlotI) return "I";
        if (slot == SlotII) return "II";
        if (slot == SlotIII) return "III";
        return "";
    }

    // Cards of one category.
    public static int CardCount(int category)
    {
        int cards = 0;
        string last = "";
        for (int i = 0; i < PerkCatalog.PerkCount; i++)
        {
            int id = PerkCatalog.IdAt(i);
            if (PerkCatalog.Category(id) != category) continue;
            string series = PerkCatalog.SeriesName(id);
            if (series == last) continue;
            last = series;
            cards++;
        }
        return cards;
    }

    // The first card of a category (its section starts there).
    public static int FirstCardOf(int category)
    {
        int first = 0;
        for (int c = 0; c < category && c < PerkCatalog.CategoryCount; c++) first += CardCount(c);
        return first;
    }

    // Every card: table[card x SlotCount + slot] = the perk of that stage, 0 where the series has
    // none (always 0 for STD; an on/off perk sits in SlotI). categories[card] gets the card's
    // category when given. Returns the card count; cards past the table are left out.
    public static int AllCards(int[] table, int[] categories)
    {
        for (int i = 0; i < table.Length; i++) table[i] = 0;
        int cards = 0;
        for (int category = 0; category < PerkCatalog.CategoryCount; category++)
        {
            string last = "";
            for (int i = 0; i < PerkCatalog.PerkCount; i++)
            {
                int id = PerkCatalog.IdAt(i);
                if (PerkCatalog.Category(id) != category) continue;
                string series = PerkCatalog.SeriesName(id);
                if (series != last)
                {
                    last = series;
                    if (categories != null && cards < categories.Length) categories[cards] = category;
                    cards++;
                }
                int index = (cards - 1) * SlotCount + SlotOf(id);
                if (index < table.Length) table[index] = id;
            }
        }
        return cards;
    }

    // seriesCards[PerkCatalog.Series(id)] = the card of that series (-1 for none), from AllCards.
    public static void FillSeriesCards(int[] table, int cards, int[] seriesCards)
    {
        for (int i = 0; i < seriesCards.Length; i++) seriesCards[i] = -1;
        for (int card = 0; card < cards; card++)
        {
            for (int slot = 0; slot < SlotCount; slot++)
            {
                int index = card * SlotCount + slot;
                if (index >= table.Length) return;
                int id = table[index];
                if (id == 0) continue;
                int series = PerkCatalog.Series(id);
                if (series >= 0 && series < seriesCards.Length) seriesCards[series] = card;
            }
        }
    }

    // A stage toggle's label: the stage and what it costs or earns ("II\n-14", "DEBUFF\n+4"),
    // BAN for a banned stage and FREE for the instance's grant (perk-build.md 6.1).
    public static string StageText(int slot, int id, bool banned, bool granted)
    {
        string label = StageLabel(slot);
        if (id == 0) return label;
        if (banned) return label + "\nBAN";
        if (granted) return label + "\nFREE";
        int points = PerkCatalog.Points(id);
        return label + "\n" + (points > 0 ? "+" : "") + points;
    }

    // The stage badge on an icon: I / II / III, the debuff mark, nothing for an on/off perk.
    public static string BadgeText(int id, string debuffMark)
    {
        if (id == 0) return "";
        if (PerkCatalog.IsDebuff(id)) return debuffMark;
        int tier = PerkCatalog.Tier(id);
        return tier == 0 ? "" : PerkCatalog.StageText(id);
    }

    // Points as "used / available pt" (issue #51): used = what the buffs spend, available = what
    // the debuffs earn.
    public static string PointsText(int used, int available)
    {
        return used + " / " + available + " pt";
    }

    // Within the budget (shown green), else over it (red).
    public static bool WithinBudget(int used, int available)
    {
        return used <= available;
    }

    // Rich-text colour of a BUILD INVALID note, the debuff red of the pages.
    public const string InvalidColorTag = "<color=#FF7366>";

    // The instance's grant of a series in the lists as read (granted first match, never banned).
    public static int GrantIn(int[] grants, int[] bans, int series)
    {
        if (grants == null) return 0;
        for (int i = 0; i < grants.Length; i++)
        {
            int id = grants[i];
            if (PerkCatalog.IsKnown(id) && !PerkCatalog.IsDebuff(id) && PerkCatalog.Series(id) == series && !PerkRules.Contains(bans, id)) return id;
        }
        return 0;
    }
}
