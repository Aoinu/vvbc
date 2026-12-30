using TMPro;
using Tsukimi;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

// The introduction of a batter or a pitcher on the lower screen in centre field (docs/development/back-screen-movies.md#introductions):
// his picture, name, position, day and career. It only writes the texts and picks the parts; BackScreenMovieBehaviour
// decides when it is shown. A part without anything to say is off: no picture, no numbers of the day, no career.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class BackScreenIntroBehaviour : BackScreenIntroSourceBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "BackScreenIntroBehaviour", "none" };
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
    // The parts of each introduction, "+ PartCount" for the pitcher's.
    public const int PartPicture = 0;
    public const int PartPlain = 1;      // without a picture: the team's colour with the order or P
    public const int PartCareer = 2;
    public const int PartWide = 3;       // the name's place without a career
    public const int PartToday = 4;      // the batter's day; the pitcher's fastest pitch
    public const int PartCount = 5;

    // The texts, "+ plain" and "+ career" where a part has its own.
    public const int LabelPosition = 0;  // + plain
    public const int LabelOrder = 2;     // + plain
    public const int LabelName = 4;      // + career
    public const int LabelResults = 6;
    public const int LabelAverage = 7;
    public const int LabelTotals = 8;
    public const int LabelPitcherName = 9;   // + career
    public const int LabelPitcherNumbers = 11;   // pitches, strikeouts, walks, hits, runs
    public const int NumberCount = 5;
    public const int LabelTopSpeed = 16;
    public const int LabelCareerCaption = 17;    // + pitcher * 4 + place
    public const int LabelCareerValue = 25;
    public const int LabelCount = 33;

    // The row of results, in the movie's units.
    public const float TileLeft = 478f;
    public const float TileRight = 1694f;
    public const float TileTop = 326f;
    public const float TileHeight = 72f;
    public const float TileSize = 46f;
    private const float TileGap = 12f;
    private const float TilePad = 18f;
    private const float NumberSize = 0.62f;
    private const float NumberGap = 0.28f;
    private const float HalfWidth = 862f;
    private const float HalfHeight = 215f;

    public MatchControllerBehaviour match;
    public RosterManagerBehaviour roster;
    public TodayRecordBehaviour record;
    [Tooltip("The players' pictures. Unset = none.")]
    public PlayerPicturesBehaviour pictures;
    [Tooltip("Career statistics. Unset = none are shown.")]
    public CareerStatsSourceBehaviour career;

    [Header("Drawn by VVBC > Match > Build Back Screen Movies")]
    public GameObject[] parts = new GameObject[0];
    public TextMeshPro[] labels = new TextMeshPro[0];
    [Tooltip("The batter's and the pitcher's picture.")]
    public MeshRenderer[] pictureViews = new MeshRenderer[0];
    [Tooltip("The plates behind the results, TodayRecordBehaviour.MaxTiles rectangles.")]
    public MeshFilter tiles;

    private int _player;
    private int _shownPicture = -1;
    private Mesh _tileMesh;
    private Vector3[] _corners;
    private Color32[] _colors;

#if VVBC_PROFILING
void Start() { double vvbcStart = VvbcBegin(false); VvbcBody_Start(); VvbcEnd(vvbcStart); }
    private void VvbcBody_Start()
#else
void Start()
#endif
    {
        if (pictures != null) pictures.AddChangeListener((UdonBehaviour)(Component)this);
    }

    // A picture that comes while its player is shown waits for the next time; one that is gone goes at once.
#if VVBC_PROFILING
    public void _OnPlayerPicturesChanged() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnPlayerPicturesChanged(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_OnPlayerPicturesChanged()
#else
    public void _OnPlayerPicturesChanged()
#endif
    {
        if (_shownPicture < 0 || pictures.PictureOf(_player) != null) return;
        int at = _shownPicture;
        _shownPicture = -1;
        SetPicture(at, null);
    }

    public override bool Show(int player, bool pitching, int matchSerial)
    {
        string name = NameOf(player);
        if (name.Length == 0) return false;
        _player = player;
        int order = roster != null ? roster.GetOrderOfPlayer(player) : 0;
        int role = roster != null ? roster.GetRoleOfPlayer(player) : -1;
        bool known = record != null && record.Knows(matchSerial);
        Texture picture = pictures != null ? pictures.PictureOf(player) : null;
        int values = 0;
        if (career != null)
        {
            career.Fill(player, pitching);
            values = Mathf.Clamp(career.valueCount, 0, CareerStatsSourceBehaviour.MaxValues);
        }
        WriteCareer(pitching, values, values > 0 ? career.captions : null, values > 0 ? career.values : null);
        Write(pitching, name, order, role, known ? record.PersonOf(player) : 0, known, pitching && match != null ? match.GetPitchCount(player) : -1, picture);
        return true;
    }

    // Shared with the Editor's stills (BackScreenMovieBuilder): all but the career.
    public void Write(bool pitching, string name, int order, int role, int person, bool known, int pitches, Texture picture)
    {
        int first = pitching ? PartCount : 0;
        int nameAt = pitching ? LabelPitcherName : LabelName;
        SetText(nameAt, name);
        SetText(nameAt + 1, name);
        if (pitching) WritePitcher(person, known, pitches);
        else WriteBatter(order, role, person, known);
        SetPart(first + PartToday, known && (!pitching || record.topKmh > 0));
        SetPicture(first, picture);
        _shownPicture = picture != null ? first : -1;
    }

    private void WriteBatter(int order, int role, int person, bool known)
    {
        string place = order >= RosterRules.FirstOrder && order <= RosterRules.LastOrder ? order.ToString() : "";
        string position = role >= 0 && role < RosterRules.RoleCount ? BroadcastRules.PositionName(RosterRules.RoleName(role)) : "";
        SetText(LabelPosition, position);
        SetText(LabelPosition + 1, position);
        SetText(LabelOrder, place);
        SetText(LabelOrder + 1, place);
        if (!known)
        {
            WriteResults(0);
            return;
        }
        record.FillBatter(person);
        SetText(LabelAverage, record.tileCount > 0 ? record.average : "0-0");
        SetText(LabelTotals, record.secondTotal.Length > 0 ? record.firstTotal + "   " + record.secondTotal : record.firstTotal);
        WriteResults(record.tileCount);
        if (record.tileCount == 0) SetText(LabelResults, "FIRST AT-BAT");
    }

    // The day's results in a row, a hit on yellow: the plates are one mesh, the words one text. A row that is too long
    // becomes smaller.
    private void WriteResults(int count)
    {
        if (tiles == null) return;
        if (_tileMesh == null)
        {
            _tileMesh = tiles.mesh;
            _corners = new Vector3[TodayRecordBehaviour.MaxTiles * 4];
            _colors = new Color32[TodayRecordBehaviour.MaxTiles * 4];
        }
        float needed = 0f;
        for (int i = 0; i < count; i++) needed += TileWidth(record.tiles[i]) + TileGap;
        float scale = Mathf.Min(1f, (TileRight - TileLeft + TileGap) / Mathf.Max(needed, 1f));
        float size = TileSize * scale;
        float y = HalfHeight - TileTop - TileHeight * 0.5f;
        float half = TileHeight * 0.5f * scale;
        float x = 0f;
        string text = count > 0 ? "<size=" + (scale * 100f).ToString("0") + "%>" : "";
        for (int i = 0; i < TodayRecordBehaviour.MaxTiles; i++)
        {
            float width = 0f;
            Color32 plate = new Color32(0x22, 0x34, 0x3A, 0xFF);
            if (i < count)
            {
                int result = record.tiles[i];
                bool hit = BroadcastRules.IsHit(result);
                width = TileWidth(result) * scale;
                if (hit) plate = new Color32(0xF5, 0xCC, 0x55, 0xFF);
                string number = (record.firstTile + i).ToString();
                text += "<pos=" + (x + TilePad * scale).ToString("0") + "><color=" + (hit ? "#091315" : "#93A5A9") + "><size=" + (scale * NumberSize * 100f).ToString("0") + "%>"
                    + number + "<size=" + (scale * 100f).ToString("0") + "%><color=" + (hit ? "#091315" : "#FFFFFF") + "><pos="
                    + (x + TilePad * scale + (BroadcastRules.TextWidth(number) * NumberSize + NumberGap) * size).ToString("0") + ">" + BroadcastRules.ResultText(result);
            }
            float left = TileLeft - HalfWidth + x;
            int at = i * 4;
            _corners[at] = new Vector3(left, y + half, 0f);
            _corners[at + 1] = new Vector3(left + width, y + half, 0f);
            _corners[at + 2] = new Vector3(left + width, y - half, 0f);
            _corners[at + 3] = new Vector3(left, y - half, 0f);
            for (int k = 0; k < 4; k++) _colors[at + k] = plate;
            x += width + TileGap * scale;
        }
        _tileMesh.vertices = _corners;
        _tileMesh.colors32 = _colors;
        SetText(LabelResults, text);
    }

    private float TileWidth(int result)
    {
        return (BroadcastRules.TextWidth(BroadcastRules.ResultText(result)) + 0.55f * NumberSize + NumberGap) * TileSize + TilePad * 2f;
    }

    private void WritePitcher(int person, bool known, int pitches)
    {
        if (known) record.FillPitcher(person);
        SetNumber(0, pitches);
        SetNumber(1, known ? record.strikeouts : -1);
        SetNumber(2, known ? record.walks : -1);
        SetNumber(3, known ? record.hits : -1);
        SetNumber(4, known ? record.runsAllowed : -1);
        if (known) SetText(LabelTopSpeed, record.topKmh.ToString());
    }

    private void SetNumber(int i, int value) { SetText(LabelPitcherNumbers + i, value >= 0 ? value.ToString() : "-"); }

    // Up to MaxValues career values; without any the name has their place.
    public void WriteCareer(bool pitching, int count, string[] captions, string[] values)
    {
        int first = pitching ? CareerStatsSourceBehaviour.MaxValues : 0;
        for (int i = 0; i < CareerStatsSourceBehaviour.MaxValues; i++)
        {
            SetText(LabelCareerCaption + first + i, i < count ? captions[i] : "");
            SetText(LabelCareerValue + first + i, i < count ? values[i] : "");
        }
        int part = pitching ? PartCount : 0;
        SetPart(part + PartCareer, count > 0);
        SetPart(part + PartWide, count == 0);
    }

    // With a picture or without: `first` is the first part of the introduction.
    public void SetPicture(int first, Texture picture)
    {
        MeshRenderer view = pictureViews[first / PartCount];
        if (picture != null) view.material.SetTexture("_MainTex", picture);
        SetPart(first + PartPicture, picture != null);
        SetPart(first + PartPlain, picture == null);
    }

    private void SetPart(int part, bool on)
    {
        GameObject found = parts[part];
        if (found != null && found.activeSelf != on) found.SetActive(on);
    }

    private void SetText(int label, string value)
    {
        if (labels[label] != null) labels[label].text = value;
    }

    private static string NameOf(int player)
    {
        VRCPlayerApi api = VRCPlayerApi.GetPlayerById(player);
        return Utilities.IsValid(api) ? api.displayName : "";
    }
}
