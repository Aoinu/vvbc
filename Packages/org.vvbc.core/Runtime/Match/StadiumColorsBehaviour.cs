using Tsukimi;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Rendering;
using VRC.SDKBase;
using VRC.Udon;

// The team colours on this client's screens (docs/development/team-colors.md). It follows the synced patterns
// of MatchTeamMetadataBehaviour and sends nothing. When a pattern changes it writes the colours of both teams
// once into the shaders' global table and tells the boards; nothing runs in between.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class StadiumColorsBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "StadiumColorsBehaviour", "none" };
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
    public const string ChangedEventName = "_OnTeamColorsChanged";
    // float4[TeamCount * RoleCount], team * RoleCount + role: the colour as it is seen (sRGB), w = 1.
    // w = 0 (never written): the shaders keep their own colours.
    public const string TableGlobal = "_UdonTeamColors";

    [Tooltip("The synced patterns. Unset = the first colours of a new instance.")]
    public MatchTeamMetadataBehaviour teamNames;
    [Tooltip("Surfaces in the home team's dark colour (the stadium's name on the boards).")]
    public Image[] homePanels = new Image[0];

    [Tooltip("Pattern * RoleCount + role (TeamColorRules). Written by Tools/VVBC.TeamColors/team_colors.js.")]
    [HideInInspector] public int[] table =
    {
        // <team colours> surface, stripe, on surface, panel, side, on side, accent, row, quiet row, band dark, peak, word, cloth, on it, dark cloth, on it
        0xf97709, 0xfa8d30, 0x0e1618, 0x733302, 0xb95605, 0xffffff, 0xffd21f, 0xb95605, 0x6d3303, 0x0c0806, 0xb15304, 0xffd21f, 0xf97709, 0x1e1b19, 0x1e1b19, 0xf97709,   // 0 ORANGE
        0xfce300, 0xfce729, 0x0e1618, 0x1f1c05, 0xfce300, 0x0e1618, 0xfce300, 0x8f6e00, 0x544100, 0x060606, 0x624a00, 0xfce300, 0xfce300, 0x1c1c1c, 0x1c1c1c, 0xfce300,   // 1 YELLOW
        0xe70012, 0xeb2938, 0xffffff, 0x910007, 0xe70012, 0xffffff, 0xffffff, 0xe70012, 0x88000b, 0x250000, 0xde0011, 0xffffff, 0xe70012, 0xffffff, 0x331111, 0xffffff,   // 2 RED
        0x7e001a, 0x93293f, 0xffffff, 0x7d001a, 0x90001f, 0xffffff, 0xf8b500, 0x90001f, 0x550012, 0x250003, 0x7e001a, 0xf8b500, 0x7d001a, 0xffffff, 0x331113, 0xf8b500,   // 3 CRIMSON
        0xc7004e, 0xd0296a, 0xffffff, 0x8e0035, 0xc7004e, 0xffffff, 0xffc2d8, 0xc7004e, 0x75002e, 0x160309, 0xc7004e, 0xffc2d8, 0xc7004e, 0xffffff, 0x29171d, 0xffc2d8,   // 4 PINK
        0x5f259f, 0x7948ae, 0xffffff, 0x5d249c, 0x5f259f, 0xffffff, 0xc4ced4, 0x5f259f, 0x38165e, 0x150429, 0x5f259f, 0xc4ced4, 0x5f259f, 0xffffff, 0x241437, 0xc4ced4,   // 5 PURPLE
        0x003982, 0x295996, 0xffffff, 0x003377, 0x004295, 0xffffff, 0x8db8ff, 0x004295, 0x002758, 0x000c27, 0x003982, 0x8db8ff, 0x00357b, 0xffffff, 0x0f1b34, 0x8db8ff,   // 6 BLUE
        0x004583, 0x296397, 0xffffff, 0x004583, 0x004684, 0xffffff, 0xecb819, 0x004684, 0x00294e, 0x000d21, 0x004583, 0xecb819, 0x004583, 0xffffff, 0x0f1c2e, 0xecb819,   // 7 NAVY GOLD
        0x033a7b, 0x2b5a90, 0xffffff, 0x022f66, 0x04438c, 0xffffff, 0xff6f62, 0x04438c, 0x022853, 0x000c24, 0x033a7b, 0xff6f62, 0x023774, 0xffffff, 0x0f1b31, 0xff6f62,   // 8 NAVY RED
        0x016299, 0x2a7ba9, 0xffffff, 0x014974, 0x016299, 0xffffff, 0x7fd0ff, 0x016299, 0x013a5a, 0x000e1c, 0x016299, 0x7fd0ff, 0x016299, 0xffffff, 0x111e2b, 0x7fd0ff,   // 9 OCEAN
        0x6cace4, 0x84b9e8, 0x0e1618, 0x163150, 0x6cace4, 0x0e1618, 0xf5d130, 0x49779f, 0x2b465e, 0x0c2340, 0x30506d, 0xf5d130, 0x6cace4, 0x0c2340, 0x0c2340, 0x6cace4,   // 10 SKY
        0x008489, 0x29989c, 0xffffff, 0x004e51, 0x008084, 0xffffff, 0x30ced8, 0x008084, 0x004c4e, 0x001011, 0x007a7f, 0xffffff, 0x008489, 0xffffff, 0x0f1e1f, 0x30ced8,   // 11 TEAL
        0x00a051, 0x17a961, 0xffffff, 0x005126, 0x008442, 0xffffff, 0xfff100, 0x008442, 0x004e27, 0x0f1350, 0x007f3f, 0xfff100, 0x00a051, 0xffffff, 0x0f1350, 0x00a051,   // 12 GREEN
        0x00443c, 0x29625b, 0xffffff, 0x003831, 0x004f46, 0xffffff, 0xefb21e, 0x004f46, 0x002f29, 0x00100d, 0x00443c, 0xefb21e, 0x004039, 0xffffff, 0x0f1e1c, 0xefb21e,   // 13 FOREST
        0xa27b0a, 0xb08f2f, 0xffffff, 0x623e03, 0x9e6709, 0xffffff, 0xe6c35a, 0x9e6709, 0x5d3d05, 0x000019, 0x986309, 0xffffff, 0xa27b0a, 0xffffff, 0x1a1a30, 0xe6c35a,   // 14 GOLD
        0x49392a, 0x66594c, 0xffffff, 0x473729, 0x544232, 0xffffff, 0xffc425, 0x544232, 0x32271d, 0x17110d, 0x49392a, 0xffc425, 0x473729, 0xffffff, 0x201b17, 0xffc425,   // 15 BROWN
        0x1b1b1d, 0x3f3f41, 0xffffff, 0x1b1b1d, 0x303033, 0xffffff, 0xff4a45, 0x454549, 0x29292b, 0x050505, 0x29292b, 0xff4a45, 0x26262a, 0xffffff, 0x1c1c1c, 0xff4a45,   // 16 BLACK
        0xe5e1e6, 0xe9e6ea, 0x0e1618, 0x252c34, 0xe5e1e6, 0x0e1618, 0xffffff, 0x747275, 0x444345, 0x101820, 0x4e4d4f, 0xffffff, 0xe5e1e6, 0x151d24, 0x151d24, 0xe5e1e6,   // 17 WHITE
        // </team colours>
    };

    // Both teams' colours now: team * RoleCount + role. Read only for everyone else; valid after AddChangeListener.
    [System.NonSerialized] public Color[] shown = new Color[RosterRules.TeamCount * TeamColorRules.RoleCount];

    private readonly Vector4[] _global = new Vector4[RosterRules.TeamCount * TeamColorRules.RoleCount];
    private int _away = -1;
    private int _home = -1;
    private int _tableId;
    private bool _tableIdKnown;
    private bool _listening;
    private UdonBehaviour[] _listeners = new UdonBehaviour[0];

    public int GetPattern(int team) { return team == RosterRules.TeamHome ? _home : _away; }

#if VVBC_PROFILING
    void Start()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_Start();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_Start()
#else
    void Start()
#endif
    {
        Prepare();
    }

    // Whoever asks first: a board can start before this Behaviour does.
    public void Prepare()
    {
        if (!_listening && teamNames != null)
        {
            _listening = true;
            teamNames.AddChangeListener((UdonBehaviour)(Component)this);
        }
        if (_away < 0) _OnTeamNamesChanged();
    }

    // listener gets _OnTeamColorsChanged after every change; the colours are ready when this returns.
    public void AddChangeListener(UdonBehaviour listener)
    {
        Prepare();
        if (listener == null) return;
        int count = _listeners.Length;
        for (int i = 0; i < count; i++) if (_listeners[i] == listener) return;
        UdonBehaviour[] next = new UdonBehaviour[count + 1];
        for (int i = 0; i < count; i++) next[i] = _listeners[i];
        next[count] = listener;
        _listeners = next;
    }

    // The names or the patterns changed.
#if VVBC_PROFILING
    public void _OnTeamNamesChanged()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnTeamNamesChanged();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnTeamNamesChanged()
#else
    public void _OnTeamNamesChanged()
#endif
    {
        int away = teamNames != null ? teamNames.GetTeamColor(RosterRules.TeamAway) : TeamColorRules.DefaultAway;
        int home = teamNames != null ? teamNames.GetTeamColor(RosterRules.TeamHome) : TeamColorRules.DefaultHome;
        if (Take(away, home)) Publish();
    }

    // Looks both teams' colours up; false = they are the ones shown already.
    public bool Take(int away, int home)
    {
        if (!TeamColorRules.ValidPattern(away) || !TeamColorRules.ValidPattern(home)) return false;
        if (away == _away && home == _home) return false;
        _away = away;
        _home = home;
        for (int i = 0; i < TeamColorRules.RoleCount; i++)
        {
            Color seen = ColorOf(table[away * TeamColorRules.RoleCount + i]);
            shown[i] = seen;
            _global[i] = new Vector4(seen.r, seen.g, seen.b, 1f);
            seen = ColorOf(table[home * TeamColorRules.RoleCount + i]);
            shown[TeamColorRules.RoleCount + i] = seen;
            _global[TeamColorRules.RoleCount + i] = new Vector4(seen.r, seen.g, seen.b, 1f);
        }
        return true;
    }

    public static Color ColorOf(int rgb)
    {
        return new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, 1f);
    }

    // Kept small: these calls can run other code.
    public void Publish()
    {
        if (!_tableIdKnown)
        {
            _tableIdKnown = true;
            _tableId = VRCShader.PropertyToID(TableGlobal);
        }
        VRCShader.SetGlobalVectorArray(_tableId, _global);
        for (int i = 0; i < homePanels.Length; i++)
            if (homePanels[i] != null) homePanels[i].color = shown[TeamColorRules.RoleCount + TeamColorRules.RolePanel];
        for (int i = 0; i < _listeners.Length; i++)
            if (_listeners[i] != null) _listeners[i].SendCustomEvent(ChangedEventName);
    }
}
