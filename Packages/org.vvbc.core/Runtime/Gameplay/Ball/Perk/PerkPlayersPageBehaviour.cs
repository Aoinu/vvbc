using TMPro;
using Tsukimi;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.Udon;

// The Players tab of the VVBC Main Menu's Perks category (docs/development/perk-build.md 12;
// docs/development/menu.md): every player's build in force, one card per player in PlayerID
// order (the local player too): the name, the points (earned / spent), and one row of icons, paid
// buffs, then grants, then debuffs (green buffs, red debuffs, the stage under each icon; one dashed frame for a
// player without any). Abilities are not shown. Pressing a card does nothing.
//
// Nothing new is synced: each player's PlayerPerkBehaviour already carries their selection and
// the instance rules, so the effective selection is read from it. The page works only while it is
// shown: it finds the players' perks (PerkLookup.ForPlayer) when shown and on joins and leaves,
// registers for their _OnPerksChanged, and draws on those. A player whose PlayerObject is not there
// yet shows "Loading" and is looked for again once a second (at most 60 times). The cards are made
// by the builder up front; the unused ones are hidden.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class PerkPlayersPageBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "PerkPlayersPageBehaviour", "none" };
    private double[] _vvbcStats = new double[14];
    private int _vvbcDepth;
    private double _vvbcWeight;
    // Counts an outermost call; returns the start time when it is timed (sampled events: one call in 16), else -1.
    private double VvbcBegin(bool sampled)
    {
        _vvbcDepth++;
        if (_vvbcDepth > 1) return -1.0;
        _vvbcStats[8] += 1.0;
        _vvbcWeight = 1.0;
        if (sampled)
        {
            double count = _vvbcStats[13] + 1.0;
            _vvbcStats[13] = count;
            if (((int)count & 15) != 1) return -1.0;
            _vvbcWeight = 16.0;
        }
        return Time.realtimeSinceStartupAsDouble;
    }
    private void VvbcEnd(double start)
    {
        _vvbcDepth--;
        if (start < 0.0) return;
        double now = Time.realtimeSinceStartupAsDouble;
        double elapsed = now - start;
        _vvbcStats[9] += 1.0;
        _vvbcStats[10] += elapsed;
        _vvbcStats[11] += elapsed * _vvbcWeight;
        if (elapsed > _vvbcStats[12]) _vvbcStats[12] = elapsed;
        if (_vvbcStats[1] == 0.0)
        {
            // First period: spread the flushes of Behaviours that start in the same frame.
            _vvbcStats[0] = start;
            _vvbcStats[1] = now + 10.0 + (now * 100000.0) % 10.0;
        }
        else if (now >= _vvbcStats[1])
        {
            // Log one frame later, outside every measured interval.
            _vvbcStats[1] = now + 10.0;
            SendCustomEventDelayedFrames(nameof(_VvbcFlush), 1);
        }
    }
    // Writes one CPU line for the component (and one NET line), then starts the next period.
    public void _VvbcFlush()
    {
        double now = Time.realtimeSinceStartupAsDouble;
        string head = " t0=" + VvbcFixed(_vvbcStats[0], 3) + " t1=" + VvbcFixed(now, 3) + " component=" + _vvbcNames[0]
            + " obj=" + gameObject.name.Replace(' ', '_') + " id=" + gameObject.GetInstanceID();
        double calls = _vvbcStats[8];
        if (calls > 0.0)
        {
            Debug.Log("[VVBC-PROF] type=CPU" + head + " calls=" + (int)calls + " samples=" + (int)_vvbcStats[9]
                + " total_ms=" + VvbcFixed(_vvbcStats[11] * 1000.0, 3)
                + " avg_us=" + VvbcFixed(_vvbcStats[11] / calls * 1000000.0, 1)
                + " max_us=" + VvbcFixed(_vvbcStats[12] * 1000000.0, 1));
            for (int k = 8; k < 13; k++) _vvbcStats[k] = 0.0;
        }
        _vvbcStats[0] = now;
        _vvbcStats[1] = now + 10.0;
    }
    // Culture-independent fixed-point text (a client locale may use a decimal comma).
    private static string VvbcFixed(double value, int digits)
    {
        long scale = digits >= 3 ? 1000L : digits == 2 ? 100L : 10L;
        bool negative = value < 0.0;
        long scaled = (long)((negative ? -value : value) * scale + 0.5);
        long whole = scaled / scale;
        string fraction = ((int)(scaled - whole * scale)).ToString();
        while (fraction.Length < digits) fraction = "0" + fraction;
        return (negative ? "-" : "") + ((int)whole).ToString() + "." + fraction;
    }
#endif
    [Header("Cards (the builder makes them up front, CardIcons icons each)")]
    public GameObject[] cards = new GameObject[0];
    public TextMeshProUGUI[] cardNames = new TextMeshProUGUI[0];
    public TextMeshProUGUI[] cardPoints = new TextMeshProUGUI[0];
    [Tooltip("Icons, card x CardIcons + index.")]
    public Image[] cardIcons = new Image[0];
    [Tooltip("The stage under each icon, card x CardIcons + index.")]
    public TextMeshProUGUI[] cardBadges = new TextMeshProUGUI[0];
    [Tooltip("The icon of each perk card (PerkCards.AllCards order).")]
    public Sprite[] cardSprites = new Sprite[0];
    [Tooltip("The dashed empty frame.")]
    public Sprite emptySprite;

    [Header("Page")]
    public TextMeshProUGUI headerText;
    [Tooltip("The scroll list's content (top pivot): its height follows the cards in use.")]
    public RectTransform listContent;
    [Tooltip("Height of one card with its gap, in the content's units.")]
    public float cardPitch = 142f;
    public string debuffMark = "DOWN";

    [Header("Look")]
    public Color buffColor = new Color(0.45f, 0.88f, 0.52f, 1f);
    public Color debuffColor = new Color(1f, 0.45f, 0.40f, 1f);
    public Color emptyColor = new Color(1f, 1f, 1f, 0.35f);

    public const int CardIcons = 20;
    public const int SearchLimit = 60;

    private VRCPlayerApi[] _buffer = new VRCPlayerApi[0];
    private VRCPlayerApi[] _players = new VRCPlayerApi[0];
    private PlayerPerkBehaviour[] _perks = new PlayerPerkBehaviour[0];
    private int _count;
    private int _shownCards;
    private int[] _seriesCards;
    private int[] _effective = new int[PerkRules.MaxSelected];
    private int[] _row = new int[CardIcons];
    private bool _shown;
    private bool _searchPending;
    private int _searches;

    // ---- Menu (UnifiedMenuNavigationBehaviour) ----

#if VVBC_PROFILING
    public void _OnPageShown()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnPageShown();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnPageShown()
#else
    public void _OnPageShown()
#endif
    {
        _shown = true;
        _searches = 0;
        Rebuild(-1);
        Refresh();
    }

    public void _OnPageHidden()
    {
        _shown = false;
    }

    public bool IsShown() { return _shown; }

    // ---- Players ----

#if VVBC_PROFILING
    public override void OnPlayerJoined(VRCPlayerApi player)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_OnPlayerJoined(player);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_OnPlayerJoined(VRCPlayerApi player)
#else
    public override void OnPlayerJoined(VRCPlayerApi player)
#endif
    {
        if (!_shown) return;
        Rebuild(-1);
        Refresh();
    }

#if VVBC_PROFILING
    public override void OnPlayerLeft(VRCPlayerApi player)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_OnPlayerLeft(player);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_OnPlayerLeft(VRCPlayerApi player)
#else
    public override void OnPlayerLeft(VRCPlayerApi player)
#endif
    {
        if (!_shown) return;
        // The leaving player can still be listed during this event.
        Rebuild(Utilities.IsValid(player) ? player.playerId : -1);
        Refresh();
    }

    // A player's selection or the instance rules changed (PlayerPerkBehaviour).
#if VVBC_PROFILING
    public void _OnPerksChanged()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnPerksChanged();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnPerksChanged()
#else
    public void _OnPerksChanged()
#endif
    {
        Refresh();
    }

    // Looks again for the perks of the players still loading.
#if VVBC_PROFILING
    public void _FindMissing()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_FindMissing();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_FindMissing()
#else
    public void _FindMissing()
#endif
    {
        _searchPending = false;
        if (!_shown) return;
        _searches++;
        bool missing = false;
        for (int i = 0; i < _count; i++)
        {
            if (_perks[i] != null) continue;
            PlayerPerkBehaviour perks = PerkLookup.ForPlayer(_players[i]);
            if (perks != null)
            {
                _perks[i] = perks;
                perks.AddChangeListener((UdonBehaviour)(Component)this);
            }
            else missing = true;
        }
        if (missing) ScheduleSearch();
        Refresh();
    }

    private void ScheduleSearch()
    {
        if (_searchPending || _searches >= SearchLimit) return;
        _searchPending = true;
        SendCustomEventDelayedSeconds(nameof(_FindMissing), 1f);
    }

    // The players in PlayerID order (up to the cards), without `leavingId`, and their perks.
    private void Rebuild(int leavingId)
    {
        int total = VRCPlayerApi.GetPlayerCount();
        if (_buffer.Length < total) _buffer = new VRCPlayerApi[total];
        if (_players.Length != cards.Length)
        {
            _players = new VRCPlayerApi[cards.Length];
            _perks = new PlayerPerkBehaviour[cards.Length];
        }
        VRCPlayerApi.GetPlayers(_buffer);
        int count = 0;
        for (int i = 0; i < total && i < _buffer.Length; i++)
        {
            VRCPlayerApi player = _buffer[i];
            if (!Utilities.IsValid(player) || player.playerId == leavingId) continue;
            int id = player.playerId;
            // Insertion by PlayerID; past the cards the highest ids are left out.
            int at = count;
            while (at > 0 && _players[at - 1].playerId > id) at--;
            if (at >= _players.Length) continue;
            int last = count < _players.Length ? count : _players.Length - 1;
            for (int k = last; k > at; k--) _players[k] = _players[k - 1];
            _players[at] = player;
            if (count < _players.Length) count++;
        }
        _count = count;
        bool missing = false;
        for (int i = 0; i < _perks.Length; i++)
        {
            PlayerPerkBehaviour perks = i < count ? PerkLookup.ForPlayer(_players[i]) : null;
            _perks[i] = perks;
            if (perks != null) perks.AddChangeListener((UdonBehaviour)(Component)this);
            else if (i < count) missing = true;
        }
        for (int i = count; i < _players.Length; i++) _players[i] = null;
        if (missing) ScheduleSearch();
    }

    // ---- Display ----

    public void Refresh()
    {
        if (!_shown) return;
        if (_seriesCards == null)
        {
            int[] table = new int[PerkCards.PageCardMax * PerkCards.SlotCount];
            int cardCount = PerkCards.AllCards(table, null);
            _seriesCards = new int[PerkCards.SeriesMax];
            PerkCards.FillSeriesCards(table, cardCount, _seriesCards);
        }
        if (_shownCards != _count)
        {
            _shownCards = _count;
            _ShowCards();
        }
        if (headerText != null) headerText.text = HeaderText(_count);
        for (int card = 0; card < _count; card++) DrawCard(card);
    }

    // Shows the used cards and hides the rest (SetActive in a method of its own).
    public void _ShowCards()
    {
        for (int i = 0; i < cards.Length; i++)
            if (cards[i] != null && cards[i].activeSelf != (i < _shownCards)) cards[i].SetActive(i < _shownCards);
        if (listContent != null) listContent.sizeDelta = new Vector2(listContent.sizeDelta.x, _shownCards * cardPitch);
    }

    private void DrawCard(int card)
    {
        VRCPlayerApi player = _players[card];
        PlayerPerkBehaviour perks = _perks[card];
        if (card < cardNames.Length && cardNames[card] != null)
            cardNames[card].text = Utilities.IsValid(player) ? player.displayName : "";
        int icons = 0;
        if (perks != null)
        {
            if (card < cardPoints.Length && cardPoints[card] != null)
            {
                int used = perks.GetSpentPoints();
                int available = perks.GetEarnedPoints();
                cardPoints[card].text = PointsText(used, available, perks.IsBuildValid());
                cardPoints[card].color = PerkCards.WithinBudget(used, available) ? buffColor : debuffColor;
            }
            int count = perks.CopyEffective(_effective);
            int paid = perks.GetEffectivePaidCount();
            icons = OrderRow(_effective, count, paid, _row);
        }
        else if (card < cardPoints.Length && cardPoints[card] != null)
        {
            cardPoints[card].text = "Loading";
            cardPoints[card].color = emptyColor;
        }
        int first = card * CardIcons;
        for (int i = 0; i < CardIcons; i++)
        {
            int slot = first + i;
            int id = i < icons ? _row[i] : 0;
            if (slot < cardIcons.Length && cardIcons[slot] != null)
            {
                Image image = cardIcons[slot];
                if (id != 0)
                {
                    int series = PerkCatalog.Series(id);
                    int index = series >= 0 && series < _seriesCards.Length ? _seriesCards[series] : -1;
                    image.sprite = index >= 0 && index < cardSprites.Length ? cardSprites[index] : emptySprite;
                    image.color = PerkCatalog.IsDebuff(id) ? debuffColor : buffColor;
                }
                else
                {
                    image.sprite = emptySprite;
                    image.color = i == 0 && perks != null ? emptyColor : Color.clear;
                }
            }
            if (slot < cardBadges.Length && cardBadges[slot] != null)
            {
                // White, not the icon's green: the stage has to be read at a distance.
                cardBadges[slot].text = StageText(id, debuffMark);
                cardBadges[slot].color = PerkCatalog.IsDebuff(id) ? debuffColor : Color.white;
            }
        }
    }

    // ---- Pure helpers (tested) ----

    // The icon row of an effective selection (paid perks in force first, then grants; an invalid
    // build has grants only): paid
    // buffs, grants, paid debuffs; at most row.Length. Returns the icons written.
    public static int OrderRow(int[] effective, int count, int paid, int[] row)
    {
        if (paid > count) paid = count;
        int written = 0;
        for (int i = 0; i < paid && written < row.Length; i++)
        {
            if (PerkCatalog.IsDebuff(effective[i])) continue;
            row[written] = effective[i];
            written++;
        }
        for (int i = paid; i < count && written < row.Length; i++)
        {
            row[written] = effective[i];
            written++;
        }
        for (int i = 0; i < paid && written < row.Length; i++)
        {
            if (!PerkCatalog.IsDebuff(effective[i])) continue;
            row[written] = effective[i];
            written++;
        }
        for (int i = written; i < row.Length; i++) row[i] = 0;
        return written;
    }

    // The text under an icon: I / II / III, the debuff mark, ON for a perk without stages (so an
    // empty text never leaves the stage in doubt).
    public static string StageText(int id, string debuffMark)
    {
        if (id == 0) return "";
        string badge = PerkCards.BadgeText(id, debuffMark);
        return badge == "" ? "ON" : badge;
    }

    // "27 / 30 pt" (used / available, issue #51), with INVALID in red for a build not in force
    // (its card shows the grants alone, issue #52).
    public static string PointsText(int used, int available, bool valid)
    {
        string text = PerkCards.PointsText(used, available);
        return valid ? text : text + "   " + PerkCards.InvalidColorTag + "INVALID</color>";
    }

    public static string HeaderText(int players)
    {
        return players == 1 ? "1 PLAYER" : players + " PLAYERS";
    }
}
