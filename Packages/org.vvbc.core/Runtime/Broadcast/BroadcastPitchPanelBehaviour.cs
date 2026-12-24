using TMPro;
using Tsukimi;
using UnityEngine;
using UnityEngine.UI;

// The pitches of the plate appearance, at the bottom left of the center camera's picture
// (docs/development/broadcast-camera.md#pitch-panel): their marks on the strike zone (colour and
// shape = pitch type, number = order) and the list with type and speed. A new pitch draws its path,
// its mark and a gold tile, which turns dark after FreshSeconds.
//
// Kept on the streamer's client only, from the pitches it saw since the broadcast started; drawn
// when a pitch comes, never every frame. The Animator runs only during a motion.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class BroadcastPitchPanelBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "BroadcastPitchPanelBehaviour", "none" };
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
    // The marks drawn at most: pitch n uses place (n - 1) % Capacity.
    public const int Capacity = 12;
    // The list: the last pitch on its tile and up to this many before it.
    public const int RowCount = 5;
    public const float FreshSeconds = 4f;
    // Longer than the longest motion (BroadcastGraphicsBuilder).
    public const float MotionSeconds = 1.1f;
    private const float Early = 0.05f;
    private const float MarkSize = 30f, LastSize = 38f;
    private const float RowHeight = 34f, TileHeight = 88f;
    private const int Dark = 0, Gold = 1;
    private static readonly Color Ink = new Color(0.039216f, 0.074510f, 0.105882f, 1f);
    private static readonly Color Clear = new Color(1f, 1f, 1f, 0f);

    public BroadcastSourceBehaviour source;
    public BroadcastPitchSourceBehaviour pitches;

    [Header("Panel")]
    public GameObject body;
    [Tooltip("States In, First, Pitch and Settle.")] public Animator motion;
    public Image zone;
    [Tooltip("Batter on the left: away, home; on the right: away, home.")] public Sprite[] zoneSprites = new Sprite[0];

    [Header("Marks (sprites in the order of PitchType, then the unknown type)")]
    public Sprite[] markSprites = new Sprite[0];
    public Sprite[] lastSprites = new Sprite[0];
    public Sprite[] darkSprites = new Sprite[0];
    public Sprite[] goldSprites = new Sprite[0];
    public RectTransform[] marks = new RectTransform[0];
    public Image[] markImages = new Image[0];
    public TextMeshProUGUI[] markNumbers = new TextMeshProUGUI[0];
    public RectTransform last;
    public Image lastImage;
    public TextMeshProUGUI lastNumber;
    public RectTransform[] dots = new RectTransform[0];

    [Header("List (row 0 next to the tile)")]
    public GameObject list;
    public RectTransform listShadow;
    public GameObject[] rows = new GameObject[0];
    public Image[] rowPlates = new Image[0];
    [Tooltip("The topmost row, the odd ones, the even ones below it.")] public Sprite[] rowSprites = new Sprite[0];
    public Image[] rowMarks = new Image[0];
    public TextMeshProUGUI[] rowNumbers = new TextMeshProUGUI[0];
    public TextMeshProUGUI[] rowNames = new TextMeshProUGUI[0];
    public TextMeshProUGUI[] rowSpeeds = new TextMeshProUGUI[0];

    [Header("Tiles (dark, gold)")]
    public GameObject darkTile;
    public Image[] tilePlates = new Image[0];
    [Tooltip("Dark, dark with the cut corner, gold, gold with the cut corner.")] public Sprite[] tileSprites = new Sprite[0];
    public RectTransform[] tileMarks = new RectTransform[0];
    public Image[] tileMarkImages = new Image[0];
    public TextMeshProUGUI[] tileNumbers = new TextMeshProUGUI[0];
    public TextMeshProUGUI[] tileNames = new TextMeshProUGUI[0];
    public TextMeshProUGUI[] tileSpeeds = new TextMeshProUGUI[0];
    public TextMeshProUGUI[] tileUnits = new TextMeshProUGUI[0];

    [HideInInspector] public bool running;
    [HideInInspector] public bool shown;
    // The pitches of the plate appearance `plateAppearance`.
    [HideInInspector] public int count;
    [HideInInspector] public int plateAppearance;

    private int[] _types = new int[Capacity];
    private int[] _speeds = new int[Capacity];
    private bool[] _left = new bool[Capacity];
    private bool[] _located = new bool[Capacity];
    private Vector2[] _spots = new Vector2[Capacity];
    private bool _listening;
    private bool _batsLeft;
    // A pitch is in the air; its result is shown gold; the plate appearance it belongs to is over.
    private bool _coming;
    private bool _fresh;
    private bool _over;
    private float _freshUntil;
    private float _motionUntil;

#if VVBC_PROFILING
    private void Start() { double vvbcStart = VvbcBegin(false); VvbcBody_Start(); VvbcEnd(vvbcStart); }
    private void VvbcBody_Start()
#else
    private void Start()
#endif
    {
        ShowBody(false);
    }

    public void Begin()
    {
        running = true;
        Forget();
        VRC.Udon.UdonBehaviour self = (VRC.Udon.UdonBehaviour)(Component)this;
        if (!_listening && source != null)
        {
            _listening = true;
            source.RegisterMatchListener(self);
        }
        plateAppearance = source != null ? source.plateAppearance : 0;
        if (pitches != null) pitches.Begin(self);
    }

    public void End()
    {
        running = false;
        SetShown(false);
        if (pitches != null) pitches.End();
    }

    // From the graphics: the center camera is on air (or not any more).
    public void SetShown(bool value)
    {
        if (value == shown) return;
        shown = value;
        if (!value)
        {
            ShowBody(false);
            _fresh = false;
            if (_over) Forget();
            return;
        }
        ReadSide();
        DrawAll();
        ShowBody(true);
        Play("In", Time.time);
    }

    public void ShowBody(bool value)
    {
        if (body != null && body.activeSelf != value) body.SetActive(value);
    }

#if VVBC_PROFILING
    public void _OnBroadcastMatchChanged() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnBroadcastMatchChanged(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_OnBroadcastMatchChanged()
#else
    public void _OnBroadcastMatchChanged()
#endif
    {
        if (!running || source == null) return;
        MatchStep(source.matchReady, source.plateAppearance);
        if (shown) DrawZone();
    }

    // The next plate appearance: its first pitch finds an empty zone. A pitch still shown gold (a
    // third strike, a fourth ball) stays until its time is over or the camera leaves.
    public void MatchStep(bool ready, int pa)
    {
        if (ready && pa == plateAppearance) return;
        plateAppearance = pa;
        if (ready && shown && (_fresh || _coming)) _over = true;
        else StartOver();
    }

#if VVBC_PROFILING
    public void _OnBroadcastPitchThrown() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnBroadcastPitchThrown(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_OnBroadcastPitchThrown()
#else
    public void _OnBroadcastPitchThrown()
#endif
    {
        if (!running || source == null) return;
        // The pitches between plays do not count.
        _coming = source.matchReady && source.live;
        if (!_coming) return;
        ReadSide();
        if (_over) StartOver();
        if (shown) DrawZone();
    }

#if VVBC_PROFILING
    public void _OnBroadcastPitchPlaced() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnBroadcastPitchPlaced(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_OnBroadcastPitchPlaced()
#else
    public void _OnBroadcastPitchPlaced()
#endif
    {
        if (!running || !_coming || pitches == null) return;
        _coming = false;
        Add(pitches.type, pitches.kmh, pitches.leftHanded, pitches.located, pitches.spot);
        if (!shown) return;
        _fresh = true;
        _freshUntil = Time.time + FreshSeconds;
        DrawNew();
        Play(count > 1 ? "Pitch" : "First", Time.time);
        SendCustomEventDelayedSeconds(nameof(_Settle), FreshSeconds);
    }

#if VVBC_PROFILING
    public void _Settle() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Settle(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_Settle()
#else
    public void _Settle()
#endif
    {
        if (!_fresh || Time.time < _freshUntil - Early) return;
        if (_over)
        {
            StartOver();
            return;
        }
        // The newest pitch has been seen: its tile turns dark, its path goes.
        _fresh = false;
        DrawTile(Dark, count);
        ShowList();
        Play("Settle", Time.time);
    }

    private void StartOver()
    {
        Forget();
        if (shown) DrawAll();
    }

    private void Forget()
    {
        count = 0;
        _fresh = false;
        _over = false;
    }

    public void Add(int type, int kmh, bool leftHanded, bool located, Vector2 spot)
    {
        int i = count % Capacity;
        count++;
        _types[i] = type;
        _speeds[i] = kmh;
        _left[i] = leftHanded;
        _located[i] = located;
        _spots[i] = spot;
    }

    // ---- Motion ----

    public void Play(string state, float now)
    {
        if (motion == null) return;
        _motionUntil = now + MotionSeconds;
        motion.enabled = true;
        motion.Play(state, 0, 0f);
        // Its first frame now: this may run after the Animators of this frame.
        motion.Update(0f);
        SendCustomEventDelayedSeconds(nameof(_Rest), MotionSeconds);
    }

#if VVBC_PROFILING
    public void _Rest() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Rest(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_Rest()
#else
    public void _Rest()
#endif
    {
        if (motion != null && Time.time >= _motionUntil - Early) motion.enabled = false;
    }

    // ---- Drawing ----

    // The batter's side of the plate, kept while nobody stands in the box.
    public void ReadSide()
    {
        int id = source != null ? source.BatterInBox() : 0;
        if (id <= 0) return;
        VRC.SDKBase.VRCPlayerApi player = VRC.SDKBase.VRCPlayerApi.GetPlayerById(id);
        if (VRC.SDKBase.Utilities.IsValid(player)) _batsLeft = BroadcastRules.BatsLeft(player.GetPosition());
    }

    private void DrawAll()
    {
        DrawZone();
        for (int i = 0; i < marks.Length; i++) DrawMark(i, 0);
        for (int n = Mathf.Max(1, count - Capacity + 1); n < count; n++) DrawMark((n - 1) % Capacity, n);
        DrawLast();
        DrawRows();
        DrawTile(Dark, count);
        ShowList();
    }

    // The newest pitch: the one before it becomes a plain mark and the list's first row. The dark
    // tile keeps the pitch before it until the gold one has covered it (Settle draws the newest).
    private void DrawNew()
    {
        DrawMark((count - 1) % Capacity, 0);
        if (count > 1) DrawMark((count - 2) % Capacity, count - 1);
        DrawLast();
        DrawTrail();
        DrawRows();
        DrawTile(Dark, count - 1);
        DrawTile(Gold, count);
        ShowList();
    }

    private void DrawZone()
    {
        if (zone == null || source == null || zoneSprites.Length < 4) return;
        zone.sprite = zoneSprites[(_batsLeft ? 0 : 2) + (source.half == BroadcastRules.HalfTop ? 0 : 1)];
    }

    // Place `i` shows pitch `number`, or nothing (0, or a pitch whose place is unknown).
    private void DrawMark(int i, int number)
    {
        if (i >= marks.Length) return;
        bool visible = number > 0 && _located[i];
        markImages[i].color = visible ? Color.white : Clear;
        markNumbers[i].text = visible ? number.ToString() : "";
        if (!visible) return;
        int type = _types[i];
        bool left = _left[i];
        Vector2 at = BroadcastRules.MarkPosition(_spots[i], type, left, MarkSize);
        marks[i].anchoredPosition = new Vector2(at.x, -at.y);
        DrawShape(markImages[i], markSprites, type, left);
        markNumbers[i].color = BroadcastRules.DarkNumber(type) ? Ink : Color.white;
    }

    private void DrawLast()
    {
        int i = (count + Capacity - 1) % Capacity;
        bool visible = count > 0 && _located[i];
        lastImage.color = visible ? Color.white : Clear;
        lastNumber.text = visible ? count.ToString() : "";
        if (!visible) return;
        int type = _types[i];
        bool left = _left[i];
        Vector2 at = BroadcastRules.MarkPosition(_spots[i], type, left, LastSize);
        last.anchoredPosition = new Vector2(at.x, -at.y);
        DrawShape(lastImage, lastSprites, type, left);
        lastNumber.color = BroadcastRules.DarkNumber(type) ? Ink : Color.white;
    }

    // The dots of the newest pitch's path; the ones under its mark and, for a pitch at the top, over
    // the plate's edge are left out. The motion fades them in and out, so a dot is hidden by its size.
    private void DrawTrail()
    {
        int i = (count - 1) % Capacity;
        bool visible = _located[i];
        int type = _types[i];
        bool left = _left[i];
        Vector2 mark = BroadcastRules.MarkPosition(_spots[i], type, left, LastSize);
        for (int d = 0; d < dots.Length; d++)
        {
            Vector2 at = BroadcastRules.TrailPoint(d, mark, type, left);
            dots[d].anchoredPosition = new Vector2(at.x, -at.y);
            dots[d].localScale = visible && at.y >= 10f && (at - mark).magnitude >= 24f ? Vector3.one : Vector3.zero;
        }
    }

    // Marks are drawn for a right-hander and turned round for a left-hander.
    private static void DrawShape(Image image, Sprite[] sprites, int type, bool left)
    {
        image.sprite = sprites[BroadcastRules.PitchIndex(type)];
        ((Component)image).transform.localScale = new Vector3(left ? -1f : 1f, 1f, 1f);
    }

    private void DrawRows()
    {
        int used = Mathf.Clamp(count - 1, 0, rows.Length);
        for (int r = 0; r < used; r++)
        {
            int number = count - 1 - r;
            int i = (number - 1) % Capacity;
            int type = _types[i];
            int below = used - 1 - r;
            rowPlates[r].sprite = rowSprites[below == 0 ? 0 : (below & 1) == 1 ? 1 : 2];
            DrawShape(rowMarks[r], goldSprites, type, _left[i]);
            rowNumbers[r].text = number.ToString();
            rowNumbers[r].color = BroadcastRules.DarkNumber(type) ? Ink : Color.white;
            FitLine(rowNames[r], BroadcastRules.PitchName(type), 88f, 22f);
            rowSpeeds[r].text = BroadcastRules.Digits(_speeds[i]);
        }
    }

    private void DrawTile(int tile, int number)
    {
        if (tile >= tilePlates.Length || number <= 0) return;
        bool gold = tile == Gold;
        int i = (number - 1) % Capacity;
        int type = _types[i];
        bool left = _left[i];
        string pitch = BroadcastRules.PitchName(type);
        tilePlates[tile].sprite = tileSprites[(gold ? 2 : 0) + (count > 1 ? 0 : 1)];
        tileMarks[tile].anchoredPosition = new Vector2(BroadcastRules.TipSide(type, left) < 0.1f ? 38f : 33f, -44f);
        DrawShape(tileMarkImages[tile], gold ? goldSprites : darkSprites, type, left);
        tileNumbers[tile].text = number.ToString();
        tileNumbers[tile].color = BroadcastRules.DarkNumber(type) ? Ink : Color.white;
        tileNames[tile].text = pitch;
        // Without a type the speed stands alone in the middle.
        bool named = pitch.Length > 0;
        int kmh = _speeds[i];
        tileSpeeds[tile].text = BroadcastRules.Digits(kmh);
        // The labels stand on their base line (BroadcastGraphicsBuilder.Label).
        RectTransform speed = (RectTransform)((Component)tileSpeeds[tile]).transform;
        RectTransform unit = (RectTransform)((Component)tileUnits[tile]).transform;
        speed.anchoredPosition = new Vector2(73f, named ? -78.2f : -63.2f);
        unit.anchoredPosition = new Vector2(kmh < 100 ? 123f : 148f, named ? -73.8f : -58.8f);
    }

    private static void FitLine(TextMeshProUGUI label, string line, float box, float size)
    {
        float needed = BroadcastRules.TextWidth(line) * size;
        label.fontSize = size * BroadcastRules.FitSize(needed, box);
        // Through Component: TextMeshPro's own rectTransform is another one to T# than to Unity (TUKI0309).
        ((Component)label).transform.localScale = new Vector3(BroadcastRules.FitScale(needed, box), 1f, 1f);
        label.text = line;
    }

    // Public with its loop counter only: SetActive can run other code.
    public void ShowList()
    {
        if (list == null) return;
        listShadow.sizeDelta = new Vector2(listShadow.sizeDelta.x, Mathf.Clamp(count - 1, 0, RowCount) * RowHeight + TileHeight - 8f);
        for (int r = 0; r < rows.Length; r++) rows[r].SetActive(r < count - 1);
        // Nothing is under the gold tile of a first pitch.
        darkTile.SetActive(count > 1 || !_fresh);
        list.SetActive(count > 0);
    }
}
