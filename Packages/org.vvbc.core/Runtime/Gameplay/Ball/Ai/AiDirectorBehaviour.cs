using Tsukimi;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon.Common;

// The AI actors' director (docs/development/ai-fielders.md), on MatchManager/AiDirector.
// It syncs one thing, the plan table: who does what from where to where since when. Every
// client applies the table to the bodies (AiActorBehaviour), which reproduce the motion.
// The host (the Owner of this object and of the MatchManager root) decides the table from the
// game view the root adapter writes into the public fields, and from the ball through the
// source. A plan is a value: applying it twice changes nothing, and a new host decides again
// from the same table.
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public partial class AiDirectorBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    // Manual Sync Behaviours also write each send into the send history of the scene's FrameRateProfilerBehaviour
    // (its sendLog and sendObjects arrays, read once; no call crosses Behaviours per send) for the CLOG lines.
    private string[] _vvbcNames = { "AiDirectorBehaviour", "manual" };
    private double[] _vvbcStats = new double[14];
    private int _vvbcDepth;
    private double _vvbcWeight;
    private VRC.Udon.UdonBehaviour _vvbcSink;
    private bool _vvbcSinkSought;
    private double[] _vvbcSendLog;
    private int _vvbcSendSource;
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
    private void VvbcSerialized(bool success, int bytes)
    {
        _vvbcStats[3] += 1.0;
        if (success) _vvbcStats[4] += 1.0; else _vvbcStats[5] += 1.0;
        _vvbcStats[6] += bytes;
        if (bytes > _vvbcStats[7]) _vvbcStats[7] = bytes;
        if (!_vvbcSinkSought) VvbcFindSink();
        if (_vvbcSendLog == null || bytes <= 0) return;
        VvbcLogSend(Time.realtimeSinceStartupAsDouble, bytes);
        if (VRC.SDKBase.Networking.IsClogged) _vvbcSink.SendCustomEventDelayedFrames("_VvbcClogged", 0);
    }
    // Looks the profiler up once (it is absent outside development scenes) and registers this GameObject as a sender.
    private void VvbcFindSink()
    {
        _vvbcSinkSought = true;
        GameObject vvbcSink = GameObject.Find("VVBC Frame Rate Profiler");
        if (vvbcSink == null) return;
        _vvbcSink = (VRC.Udon.UdonBehaviour)vvbcSink.GetComponent(typeof(VRC.Udon.UdonBehaviour));
        if (_vvbcSink == null) return;
        double[] vvbcLog = (double[])_vvbcSink.GetProgramVariable("sendLog");
        GameObject[] vvbcSenders = (GameObject[])_vvbcSink.GetProgramVariable("sendObjects");
        if (vvbcLog == null || vvbcSenders == null) return;
        int vvbcCount = (int)vvbcLog[2];
        int vvbcSource = 0;
        while (vvbcSource < vvbcCount && vvbcSenders[vvbcSource] != gameObject) vvbcSource++;
        if (vvbcSource == vvbcCount)
        {
            if (vvbcCount < vvbcSenders.Length)
            {
                vvbcSenders[vvbcCount] = gameObject;
                vvbcLog[2] = vvbcCount + 1;
            }
            else vvbcSource = vvbcSenders.Length - 1;
        }
        _vvbcSendSource = vvbcSource;
        _vvbcSendLog = vvbcLog;
    }
    // sendLog: [0] next slot, [1] sends written, [2] senders registered, then per slot: time, bytes, sender index.
    private void VvbcLogSend(double now, int bytes)
    {
        int vvbcAt = 3 + 3 * (int)_vvbcSendLog[0];
        _vvbcSendLog[vvbcAt] = now;
        _vvbcSendLog[vvbcAt + 1] = bytes;
        _vvbcSendLog[vvbcAt + 2] = _vvbcSendSource;
        _vvbcSendLog[0] = vvbcAt + 3 < _vvbcSendLog.Length ? vvbcAt / 3 : 0;
        _vvbcSendLog[1] += 1.0;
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
        if (_vvbcStats[2] > 0.0 || _vvbcStats[3] > 0.0)
        {
            Debug.Log("[VVBC-PROF] type=NET" + head + " sync=" + _vvbcNames[1] + " requests=" + (int)_vvbcStats[2]
                + " serializations=" + (int)_vvbcStats[3] + " successes=" + (int)_vvbcStats[4]
                + " failures=" + (int)_vvbcStats[5] + " bytes=" + (int)_vvbcStats[6]
                + " avg_bytes=" + (_vvbcStats[3] > 0.0 ? VvbcFixed(_vvbcStats[6] / _vvbcStats[3], 1) : "0.0")
                + " max_bytes=" + (int)_vvbcStats[7]);
            for (int k = 2; k < 8; k++) _vvbcStats[k] = 0.0;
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
    private new void RequestSerialization()
    {
        _vvbcStats[2] += 1.0;
        base.RequestSerialization();
    }
#endif
#if VVBC_PROFILING
    public override void OnPostSerialization(SerializationResult result)
    {
        VvbcSerialized(result.success, result.byteCount);
    }
#endif
    [Header("References")]
    [Tooltip("The MatchManager root: this client is the host only while it owns that object too. Empty = this object's Owner alone.")]
    public GameObject hostRoot;
    [Tooltip("The scene's AiAdapter (the game source).")]
    public AiGameSourceBehaviour source;
    [Tooltip("The bodies by slot (team * 10 + role): Away P, C, 1B, 2B, 3B, SS, LF, CF, RF, DH, then Home. Empty entries field nothing.")]
    public AiActorBehaviour[] bodies;
    [Tooltip("Standard positions by role (P, C, 1B, 2B, 3B, SS, LF, CF, RF, DH). P is the mound: where the ball is returned to.")]
    public Transform[] stations;
    [Tooltip("Bag points on the ground: Home, 1B, 2B, 3B.")]
    public Transform[] bases;

    [Header("Ability (docs/development/fielding-balance.md)")]
    [Tooltip("Maximum running speed, in m/s. Default 7.2 (90% of a player).")] public float maximumSpeed = 7.2f;
    [Tooltip("Acceleration at rest, in m/s². Default 6.24.")] public float acceleration = 6.24f;
    [Tooltip("Speed a run starts with, in m/s. Default 3.")] public float initialSpeed = 3f;
    [Tooltip("Time from a batted ball to the first step, in seconds. Default 0.45.")] public float reactionSeconds = 0.45f;
    [Tooltip("The same for the outfielders (LF, CF, RF), in seconds; not less than reactionSeconds. Default 0.65.")] public float outfieldReactionSeconds = 0.65f;
    [Tooltip("Catch range around the body, in metres. Default 1.")] public float catchRadius = 1f;
    [Tooltip("Height up to which the catch range is a cylinder; a hemisphere above it. Default 1.5.")] public float catchShoulder = 1.5f;
    [Tooltip("Time from a catch to the release of a throw, in seconds. Default 0.8.")] public float transferSeconds = 0.8f;
    [Tooltip("Time from a catch to giving the ball back when no play is left, in seconds. Default 0.5.")] public float returnSeconds = 0.5f;
    [Tooltip("Match: time from the moment the ball can go back (no play left, the holder in the infield, the pitcher on the mound) to the throw, in seconds; counted again when the pitcher leaves the mound. Default 2.")] public float playReturnSeconds = 2f;
    [Tooltip("Throw speed up to the near distance, in km/h. Default 80.")] public float throwSlowKmh = 80f;
    [Tooltip("Throw speed from the far distance, in km/h. Default 140.")] public float throwFastKmh = 140f;
    [Tooltip("Distance up to which a throw is slow, in metres. Default 10.")] public float throwNearDistance = 10f;
    [Tooltip("Distance from which a throw is fast, in metres. Default 40.")] public float throwFarDistance = 40f;
    [Tooltip("Height a throw leaves from and is aimed at, above the feet, in metres. Default 1.5.")] public float throwHeight = 1.5f;
    [Tooltip("Top speed of a runner without Max Speed perks, in m/s, taken as reached at once; a runner's perk factor scales it. Default 8.0.")] public float runnerSpeed = 8f;
    [Tooltip("Height above the pitcher's feet the return throw is aimed at, in metres. Default 1.6.")] public float returnThrowHeight = 1.6f;
    [Tooltip("Distance behind the plate's origin of the plane the catcher catches a pitch on, in metres. Default 1.9.")] public float catcherCatchDepth = 1.9f;
    [Tooltip("Distance behind the plate's origin of the catcher's station (the back line of the catcher's box), in metres. 0 = the C station object. Default 2.44.")] public float catcherStationDepth = 2.44f;
    [Tooltip("Time from a batted ball until the catcher goes to cover home, in seconds. Default 1.5.")] public float catcherCoverSeconds = 1.5f;
    [Tooltip("Time from a batted ball until the catcher goes for it itself, in seconds. Default 0.6.")] public float catcherReactionSeconds = 0.6f;
    [Tooltip("A player this close to the P station takes the returned ball, in metres. Default 3.")] public float moundRadius = 3f;
    [Tooltip("A player this close to a base receives a throw there, in metres. Default 2.5.")] public float receiverRadius = 2.5f;
    [Tooltip("How often a loose ball is planned again, in seconds. Default 0.3.")] public float replanSeconds = 0.3f;
    [Tooltip("An infielder steps toward a batted ball that passes at most this far beyond where it can get in time, in metres. 0 = never. Default 3.")] public float attemptRange = 3f;
    [Tooltip("A fly is left to a player who gets under it at least this long before it comes down, in seconds. Default 0.7.")] public float yieldSeconds = 0.7f;
    [Tooltip("How often a fly left to a player is checked again, in seconds; an AI goes for it once the player would be too late. Default 0.5.")] public float yieldCheckSeconds = 0.5f;

    [Header("Tags, relays, back-ups")]
    [Tooltip("A runner this close to the feet of the AI that holds the ball is tagged, in metres. Default 0.9.")] public float tagReach = 0.9f;
    [Tooltip("An AI does not tag before it has held the ball this long, in seconds; a runner in reach at that moment is tagged then. Default 0.3.")] public float tagWaitSeconds = 0.3f;
    [Tooltip("The holder goes at a runner off their base who is this close, in metres. Default 4.")] public float chaseDistance = 4f;
    [Tooltip("The infield: within this distance of the P station, in metres. A ball held farther out is thrown in at once. Default 29.")] public float infieldRadius = 29f;
    [Tooltip("A ball played in the outfield farther than this from the base a throw is expected at gets a relay man, and an outfielder's throw longer than this goes to him, in metres. 0 = never. Default 30.")] public float relayDistance = 30f;
    [Tooltip("The relay man stands no farther than this from the ball, in metres. Default 40.")] public float relayMaxLeg = 40f;
    [Tooltip("An outfielder who holds the ball this much deeper than its station throws to the relay man, in metres. Default 3.")] public float relayDeep = 3f;
    [Tooltip("Longest time from the catch an outfielder waits for the relay man, in seconds. Default 2.")] public float relayWaitSeconds = 2f;
    [Tooltip("A ball played farther than this from home is backed up by an outfielder, in metres. Default 50.")] public float backupFrom = 50f;
    [Tooltip("How far behind the ball or the base a back-up stands, in metres. 0 = no back-ups. Default 6.")] public float backupDistance = 6f;

    [Header("Fences")]
    [Tooltip("Colliders an AI may not run through (the fences, walls and backstop the ball bounces off). 0 = no check.")] public LayerMask fenceLayers;
    [Tooltip("Height above the ground of the line that is tested against the fences, in metres. Default 1.")] public float fenceProbeHeight = 1f;
    [Tooltip("How far short of a fence a run ends, in metres. Default 0.5.")] public float fenceMargin = 0.5f;

    [Header("Overhead icons")]
    [Tooltip("Show what an AI holder is about to do above it, to the players of the defense. Default on.")] public bool showIcons = true;

    // ---- Read by the Ball's catch gate (host only; 0 / -1 everywhere else) ----
    [HideInInspector] public int catchCount;
    [HideInInspector] public int[] catchSlots = new int[8];
    [HideInInspector] public Vector3[] actorFeet = new Vector3[AiPlanRules.SlotCount];
    [HideInInspector] public int pitchCatchSlot = -1;
    [HideInInspector] public Vector3 pitchCatchPoint;
    [HideInInspector] public Vector3 pitchCatchNormal;

    // ---- The game view, written by the adapter before _OnGameViewChanged ----
    [HideInInspector] public bool viewPending;      // the match changed and the view below is not rebuilt yet
    [HideInInspector] public bool viewReady;        // the match state is known
    [HideInInspector] public bool viewActive;       // plays are made: a live play of a match, or practice mode
    [HideInInspector] public bool viewPractice;
    [HideInInspector] public int viewOuts;
    // Who fields each role of the defense: 0 nobody, a playerId, or an AI actor id.
    [HideInInspector] public int[] viewFielders = new int[AiPlanRules.RoleCount];
    // Runners (the batter-runner included): the player (-1: a virtual runner), the base they
    // hold or left (0 = home, the batter-runner) and whether they are forced to the next.
    [HideInInspector] public int viewRunnerCount;
    [HideInInspector] public int[] viewRunnerPlayer = new int[4];
    [HideInInspector] public int[] viewRunnerBase = new int[4];
    [HideInInspector] public bool[] viewRunnerForced = new bool[4];
    // Each runner's Max Speed perk factor (1 without perks; 0 or less counts as 1).
    [HideInInspector] public float[] viewRunnerSpeedFactor = new float[4];
    // The batter up (a playerId, 0 = none), and whether this client's player fields (every client).
    [HideInInspector] public int viewBatter;
    [HideInInspector] public bool viewLocalDefends;

    // ---- Synced: the plan table ----
    [UdonSynced] private int _revision;
    [UdonSynced] private int[] _rows = new int[AiPlanRules.Rows];
    [UdonSynced] private float[] _rowFloats = new float[AiPlanRules.Rows * AiPlanRules.FloatsPerRow];
    [UdonSynced] private double[] _rowStart = new double[AiPlanRules.Rows];

    // What this client applied to the bodies.
    private int[] _appliedRows = new int[AiPlanRules.Rows];
    private double[] _appliedStart = new double[AiPlanRules.Rows];
    private float[] _appliedFloats = new float[AiPlanRules.Rows * AiPlanRules.FloatsPerRow];
    private int[] _slotRow = new int[AiPlanRules.SlotCount];   // row + 1 of a slot, 0 = none
    private bool _started;
    // The field, read once: the stations and bases do not move in play.
    private Vector3[] _stationPoints = new Vector3[AiPlanRules.RoleCount];
    private Vector3[] _basePoints = new Vector3[AiPlanRules.BaseCount];
    private float _ground;
    // fenceLayers as a mask (read once at Start).
    private int _fenceMask;

#if VVBC_PROFILING
    private void Start()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_Start();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_Start()
#else
    private void Start()
#endif
    {
        _started = true;
        _evtOn = true;
        _fenceMask = fenceLayers.value;
        LoadField();
        if (bodies != null)
            for (int i = 0; i < bodies.Length && i < AiPlanRules.SlotCount; i++)
            {
                if (bodies[i] == null) continue;
                bodies[i].sharedFeet = actorFeet;
                bodies[i].slot = i;
            }
        _iconsOn = showIcons && viewLocalDefends;
        _ApplyRows();
        QueueDecide();
    }

    // Where a row's actor stands at server time `now`, on the ground reference plane: the same
    // closed form the bodies run, so the host decides from the table alone.
    private Vector3 RowFeet(int r, double now)
    {
        int at = r * AiPlanRules.FloatsPerRow;
        float fromX = _rowFloats[at + AiPlanRules.FFromX];
        float fromZ = _rowFloats[at + AiPlanRules.FFromZ];
        float x = _rowFloats[at + AiPlanRules.FToX] - fromX;
        float z = _rowFloats[at + AiPlanRules.FToZ] - fromZ;
        float length = Mathf.Sqrt(x * x + z * z);
        float along = AiPlanRules.Along((float)AiPlanRules.Delta(_rowStart[r], now), length, maximumSpeed, acceleration, _rowFloats[at + AiPlanRules.FStartSpeed]);
        float k = length > 0.0001f ? along / length : 0f;
        return new Vector3(fromX + x * k, GroundReference(), fromZ + z * k);
    }

    public bool IsHost()
    {
        return Networking.IsOwner(gameObject) && (hostRoot == null || Networking.IsOwner(hostRoot));
    }

    public int GetRevision() { return _revision; }
    public int GetRow(int row) { return row >= 0 && row < AiPlanRules.Rows ? _rows[row] : 0; }
    public double GetRowStart(int row) { return row >= 0 && row < AiPlanRules.Rows ? _rowStart[row] : 0.0; }
    public float GetRowFloat(int row, int field)
    {
        return row >= 0 && row < AiPlanRules.Rows && field >= 0 && field < AiPlanRules.FloatsPerRow ? _rowFloats[row * AiPlanRules.FloatsPerRow + field] : 0f;
    }
    // The row + 1 this client applied for a slot (0 = the slot fields nothing).
    public int GetSlotRow(int slot) { return slot >= 0 && slot < AiPlanRules.SlotCount ? _slotRow[slot] : 0; }
    // Where a role's station is (the catcher's is behind the plate by catcherStationDepth).
    public Vector3 GetStation(int role) { return role >= 0 && role < AiPlanRules.RoleCount ? _stationPoints[role] : Vector3.zero; }

    // ---- Every client: the icons ----

    private bool _iconsOn;

    // The icons follow whether this client's player fields. Holds only its loop counter: the
    // calls into the bodies can run other code on the spot.
    public void _ApplyIcons()
    {
        _iconsOn = showIcons && viewLocalDefends;
        if (bodies == null) return;
        for (int i = 0; i < bodies.Length; i++)
        {
            if (bodies[i] == null) continue;
            bodies[i].iconEnabled = _iconsOn;
            bodies[i]._RefreshIcon();
        }
    }

    // ---- Every client: the table onto the bodies ----

#if VVBC_PROFILING
    public override void OnDeserialization(DeserializationResult result)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_OnDeserialization(result);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_OnDeserialization(DeserializationResult result)
#else
    public override void OnDeserialization(DeserializationResult result)
#endif
    {
        _ApplyRows();
    }

    private bool RowsSane()
    {
        if (_rows == null || _rows.Length != AiPlanRules.Rows || _rowStart == null || _rowStart.Length != AiPlanRules.Rows ||
            _rowFloats == null || _rowFloats.Length != AiPlanRules.Rows * AiPlanRules.FloatsPerRow) return false;
        for (int r = 0; r < AiPlanRules.Rows; r++)
        {
            if (!AiPlanRules.ValidRow(_rows[r])) return false;
            if (_rows[r] == 0) continue;
            double start = _rowStart[r];
            if (!(start >= -AiPlanRules.HalfPeriod && start < AiPlanRules.HalfPeriod)) return false;
            for (int f = 0; f < AiPlanRules.FloatsPerRow; f++)
            {
                float v = _rowFloats[r * AiPlanRules.FloatsPerRow + f];
                if (!(v > -100000f && v < 100000f)) return false;
            }
        }
        return true;
    }

    // Holds only its loop counters: the calls into the bodies can run other code on the spot.
#if VVBC_PROFILING
    public void _ApplyRows()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_ApplyRows();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_ApplyRows()
#else
    public void _ApplyRows()
#endif
    {
        if (!_started) return;
        _applyLocal = Time.timeAsDouble;
        _applyNow = Networking.GetServerTimeInSeconds();
        ApplyRowsNow();
    }

    private void ApplyRowsNow()
    {
        if (!RowsSane()) return;
        for (int r = 0; r < AiPlanRules.Rows; r++)
        {
            if (RowApplied(r)) continue;
            ApplyRow(r);
        }
    }

    // The clocks of the apply pass (Time.timeAsDouble and the server time), read once.
    private double _applyLocal;
    private double _applyNow;

    private bool RowApplied(int r)
    {
        if (_appliedRows[r] != _rows[r]) return false;
        if (_rows[r] == 0) return true;
        if (_appliedStart[r] != _rowStart[r]) return false;
        int at = r * AiPlanRules.FloatsPerRow;
        for (int f = 0; f < AiPlanRules.FloatsPerRow; f++) if (_appliedFloats[at + f] != _rowFloats[at + f]) return false;
        return true;
    }

    private void ApplyRow(int r)
    {
        int packed = _rows[r];
        int before = AiPlanRules.RowSlot(_appliedRows[r]);
        int slot = AiPlanRules.RowSlot(packed);
        int at = r * AiPlanRules.FloatsPerRow;
        _appliedRows[r] = packed;
        _appliedStart[r] = _rowStart[r];
        for (int f = 0; f < AiPlanRules.FloatsPerRow; f++) _appliedFloats[at + f] = _rowFloats[at + f];
        // The row's previous actor leaves unless another row took it over.
        if (before >= 0 && before != slot && _slotRow[before] == r + 1)
        {
            _slotRow[before] = 0;
            EndContacts(AiPlanRules.ActorId(before), _applyNow);
            if (bodies != null && before < bodies.Length && bodies[before] != null) bodies[before]._Deactivate();
        }
        if (slot < 0) return;
        _slotRow[slot] = r + 1;
        double since = AiPlanRules.Delta(_rowStart[r], _applyNow) < 0.0 ? _applyNow : _rowStart[r];
        EndContacts(AiPlanRules.ActorId(slot), since);
        AddContacts(r, AiPlanRules.ActorId(slot), since);
        if (bodies == null || slot >= bodies.Length || bodies[slot] == null) return;
        AiActorBehaviour body = bodies[slot];
        float ground = GroundReference();
        int kind = AiPlanRules.RowKind(packed);
        Vector3 from = new Vector3(_rowFloats[at + AiPlanRules.FFromX], ground, _rowFloats[at + AiPlanRules.FFromZ]);
        Vector3 to = new Vector3(_rowFloats[at + AiPlanRules.FToX], ground, _rowFloats[at + AiPlanRules.FToZ]);
        body.planFrom = from;
        body.planTo = to;
        body.planFace = FacePoint(kind, AiPlanRules.RowArg(packed), AiPlanRules.RoleOfSlot(slot), to);
        body.planStartLocal = _applyLocal - AiPlanRules.Delta(_rowStart[r], _applyNow);
        body.planStartSpeed = _rowFloats[at + AiPlanRules.FStartSpeed];
        body.planMaxSpeed = maximumSpeed;
        body.planAcceleration = acceleration;
        body.planKind = kind;
        body.planArg = AiPlanRules.RowArg(packed);
        body.planAction = AiPlanRules.RowHasAction(packed);
        body.planActionLocal = body.planStartLocal + _rowFloats[at + AiPlanRules.FActionDelay];
        body.iconEnabled = _iconsOn;
        body._ApplyPlan();
    }

    private void LoadField()
    {
        Vector3 here = transform.position;
        _ground = bases != null && bases.Length > 0 && bases[0] != null ? bases[0].position.y : here.y;
        for (int i = 0; i < AiPlanRules.BaseCount; i++)
            _basePoints[i] = bases != null && i < bases.Length && bases[i] != null ? bases[i].position : here;
        for (int i = 0; i < AiPlanRules.RoleCount; i++)
            _stationPoints[i] = stations != null && i < stations.Length && stations[i] != null ? stations[i].position : here;
        if (catcherStationDepth > 0f && bases != null && bases.Length > AiPlanRules.Base2 && bases[AiPlanRules.BaseHome] != null && bases[AiPlanRules.Base2] != null)
            _stationPoints[AiPlanRules.RoleC] = AiPlanRules.BehindPlate(_basePoints[AiPlanRules.BaseHome], _basePoints[AiPlanRules.Base2], catcherStationDepth);
    }

    private float GroundReference() { return _ground; }
    private Vector3 BasePoint(int index) { return _basePoints[index & 3]; }
    private Vector3 StationPoint(int role) { return _stationPoints[role]; }

    // Where an arrived body looks: its throw's target, second base for the catcher, else home.
    private Vector3 FacePoint(int kind, int arg, int role, Vector3 to)
    {
        if (kind == AiPlanRules.KindThrow || kind == AiPlanRules.KindCarry)
        {
            if (arg == AiPlanRules.ThrowToPitcher) return StationPoint(AiPlanRules.RoleP);
            if (arg < AiPlanRules.ThrowToRole) return BasePoint(arg);
            // The relay man: where its row takes it.
            int relay = (arg - AiPlanRules.ThrowToRole - AiPlanRules.RoleC) * AiPlanRules.FloatsPerRow;
            if (relay < 0 || relay >= _rowFloats.Length) return BasePoint(AiPlanRules.BaseHome);
            return new Vector3(_rowFloats[relay + AiPlanRules.FToX], to.y, _rowFloats[relay + AiPlanRules.FToZ]);
        }
        if (role == AiPlanRules.RoleC && kind == AiPlanRules.KindStation) return BasePoint(AiPlanRules.Base2);
        // A relay man looks away from its base, at the ball; a back-up at its base.
        if (kind == AiPlanRules.KindRelay) return to + (to - BasePoint(arg));
        if (kind == AiPlanRules.KindBackup && arg != AiPlanRules.NoBase) return BasePoint(arg);
        return BasePoint(AiPlanRules.BaseHome);
    }
}
