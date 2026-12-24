using TMPro;
using Tsukimi;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;

// The Debug / FPS page of the VVBC Main Menu (docs/development/fps-page.md): every player's
// platform, average and lowest frame rate, one row per player in PlayerID order. The graph above
// the list is a shader's work alone (VVBC/Fps History, VVBC/Fps Graph) and needs nothing here.
//
// The page works only while it is shown. One event a second then reads each player's syncedFps
// (a field), draws the rows that changed, looks for PlayerObjects that were not there yet, and
// renews the measurement request every RequestSeconds (PlayerFpsBehaviour's lease is longer).
// The rows are made by the builder up front; the unused ones are hidden.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class FpsPageBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "FpsPageBehaviour", "none" };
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
    public const float RequestSeconds = 10f;
    // Reopening the page asks again at once, except right after a request (the lease still runs).
    public const float ReopenSeconds = 3f;
    // The bar is full, and green, at this rate.
    public const float FullBarFps = 90f;

    [Header("Rows (one per player, made by the builder)")]
    public GameObject[] rows = new GameObject[0];
    public TextMeshProUGUI[] rowNames = new TextMeshProUGUI[0];
    public TextMeshProUGUI[] rowPlatforms = new TextMeshProUGUI[0];
    public TextMeshProUGUI[] rowAverages = new TextMeshProUGUI[0];
    public TextMeshProUGUI[] rowLowests = new TextMeshProUGUI[0];
    public Image[] rowBars = new Image[0];
    [Tooltip("Width of a full bar (canvas units).")]
    public float barWidth = 400f;

    [Header("List")]
    public TextMeshProUGUI headerText;
    public RectTransform listContent;
    public float rowPitch = 60f;

    private VRCPlayerApi[] _buffer = new VRCPlayerApi[0];
    private VRCPlayerApi[] _players = new VRCPlayerApi[0];
    private PlayerFpsBehaviour[] _fps = new PlayerFpsBehaviour[0];
    // The value each row shows (-1: draw it).
    private int[] _drawn = new int[0];
    private int _count;
    private bool _shown;
    private bool _tickPending;
    private float _lastRequest = -1000f;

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
        Rebuild(-1);
        Request(ReopenSeconds);
        Draw();
        ScheduleTick();
    }

    public void _OnPageHidden()
    {
        _shown = false;
    }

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
        Draw();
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
        Draw();
    }

    // The players in PlayerID order (up to the rows), without `leavingId`.
    private void Rebuild(int leavingId)
    {
        int total = VRCPlayerApi.GetPlayerCount();
        if (_buffer.Length < total) _buffer = new VRCPlayerApi[total];
        if (_players.Length != rows.Length)
        {
            _players = new VRCPlayerApi[rows.Length];
            _fps = new PlayerFpsBehaviour[rows.Length];
            _drawn = new int[rows.Length];
        }
        VRCPlayerApi.GetPlayers(_buffer);
        int count = 0;
        for (int i = 0; i < total && i < _buffer.Length; i++)
        {
            VRCPlayerApi player = _buffer[i];
            if (!Utilities.IsValid(player) || player.playerId == leavingId) continue;
            int id = player.playerId;
            // Insertion by PlayerID; past the rows the highest ids are left out.
            int at = count;
            while (at > 0 && _players[at - 1].playerId > id) at--;
            if (at >= _players.Length) continue;
            int last = count < _players.Length ? count : _players.Length - 1;
            for (int k = last; k > at; k--) _players[k] = _players[k - 1];
            _players[at] = player;
            if (count < _players.Length) count++;
        }
        _count = count;
        for (int i = 0; i < _players.Length; i++)
        {
            _drawn[i] = -1;
            _fps[i] = null;
            if (i >= count) _players[i] = null;
            else if (i < rowNames.Length && rowNames[i] != null) rowNames[i].text = _players[i].displayName;
        }
        FindMissing();
        if (headerText != null) headerText.text = HeaderText(count);
        _ShowRows();
    }

    // A player who has just joined has no PlayerObject yet: looked for again on every tick.
    private void FindMissing()
    {
        for (int i = 0; i < _count; i++)
            if (_fps[i] == null) _fps[i] = PlayerFpsRules.ForPlayer(_players[i]);
    }

    // Shows the used rows and hides the rest (SetActive in a method of its own).
    public void _ShowRows()
    {
        for (int i = 0; i < rows.Length; i++)
            if (rows[i] != null && rows[i].activeSelf != (i < _count)) rows[i].SetActive(i < _count);
        if (listContent != null) listContent.sizeDelta = new Vector2(listContent.sizeDelta.x, _count * rowPitch);
    }

    // ---- Tick (only while shown) ----

    private void ScheduleTick()
    {
        if (_tickPending || !_shown) return;
        _tickPending = true;
        SendCustomEventDelayedSeconds(nameof(_Tick), 1f);
    }

#if VVBC_PROFILING
    public void _Tick()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_Tick();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_Tick()
#else
    public void _Tick()
#endif
    {
        _tickPending = false;
        if (!_shown) return;
        FindMissing();
        Request(RequestSeconds);
        Draw();
        ScheduleTick();
    }

    // Asks every client to measure, unless the last request is younger than `seconds`.
    private void Request(float seconds)
    {
        float now = Time.realtimeSinceStartup;
        if (!RequestDue(now, _lastRequest, seconds)) return;
        PlayerFpsBehaviour own = PlayerFpsRules.ForPlayer(Networking.LocalPlayer);
        if (own == null) return;
        _lastRequest = now;
        own._SendRequest();
    }

    // ---- Display ----

    private void Draw()
    {
        for (int i = 0; i < _count; i++)
        {
            int value = _fps[i] != null ? _fps[i].syncedFps : 0;
            if (value != _drawn[i]) DrawRow(i, value);
        }
    }

    private void DrawRow(int row, int value)
    {
        _drawn[row] = value;
        int average = PlayerFpsRules.Average(value);
        if (row < rowPlatforms.Length && rowPlatforms[row] != null)
            rowPlatforms[row].text = value == 0 ? "Measuring..." : PlayerFpsRules.PlatformName(PlayerFpsRules.Platform(value));
        if (row < rowAverages.Length && rowAverages[row] != null) rowAverages[row].text = RateText(value, average);
        if (row < rowLowests.Length && rowLowests[row] != null) rowLowests[row].text = RateText(value, PlayerFpsRules.Lowest(value));
        if (row >= rowBars.Length || rowBars[row] == null) return;
        float fill = BarFill(average);
        RectTransform bar = rowBars[row].rectTransform;
        bar.sizeDelta = new Vector2(barWidth * fill, bar.sizeDelta.y);
        rowBars[row].color = new Color(BarRed(fill), BarGreen(fill), 0.25f, 1f);
    }

    // ---- Pure helpers (tested) ----

    public static bool RequestDue(float now, float last, float seconds) { return now - last >= seconds; }

    public static string RateText(int value, int rate) { return value == 0 ? "-" : rate.ToString(); }

    public static float BarFill(int average)
    {
        float fill = average / FullBarFps;
        return fill > 1f ? 1f : fill;
    }

    // Red when empty, yellow at half, green when full.
    public static float BarRed(float fill) { return fill < 0.5f ? 1f : 2f - 2f * fill; }
    public static float BarGreen(float fill) { return fill < 0.5f ? 2f * fill : 1f; }

    public static string HeaderText(int players)
    {
        return players == 1 ? "1 PLAYER" : players + " PLAYERS";
    }
}
