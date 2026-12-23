using TMPro;
using Tsukimi;
using UnityEngine;
using VRC.SDK3.UdonNetworkCalling;
using VRC.SDKBase;
using VRC.Udon;
using VRC.Udon.Common;
using VRC.Udon.Common.Interfaces;

// Catcher lead on the main mound (docs/development/catcher-lead.md): the defense's catcher points
// a course with the glove-hand controller and picks a type with the right stick, and the glove-hand
// trigger sends both to the pitcher, whose mound locks on them if it is free. The pitcher keeps the
// last word: the lock is the mound's own, changed or released as any other.
//
// The pitcher in pitcher mode who came first holds the lead's authority (Owner, occupied bit) until
// they leave pitcher mode; they publish the lead state (FREE or LOCKED, course and type) in one
// synced int whenever their mound changes. The catcher sends one network event per lead and shows
// it LOCKED at once; the published state corrects that view. Only the pitcher and the catcher near
// the plate see anything.
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public partial class CatcherLeadBehaviour : TsukimiBehaviour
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
    private string[] _vvbcNames = { "CatcherLeadBehaviour", "manual" };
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
    [Header("References")]
    [Tooltip("The main mound's ManualPitchBehaviour. Its StrikeZone gives the plate, the course plane and the ball.")]
    public ManualPitchBehaviour manualPitch;
    [Tooltip("The defense's catcher (the scene's CatcherAdapter). Only that player may lead.")]
    public CatcherSourceBehaviour catcherSource;
    [Tooltip("Cursor root (a copy of the mound cursor), shown to the catcher only.")]
    public Transform cursor;
    [Tooltip("Reticle renderer under the cursor; coloured with a MaterialPropertyBlock.")]
    public MeshRenderer cursorRenderer;
    [Tooltip("Type tooltip root under the cursor (a copy of the mound cursor's). When empty, the cursor's child TypeTooltip is used.")]
    public Transform typeTooltip;
    [Tooltip("The type code or REJECTED. When empty, TypeTooltip/Text is used.")]
    public TextMeshPro typeTooltipText;
    [Tooltip("Panel fill quad. When empty, TypeTooltip/Fill is used.")]
    public MeshRenderer typeTooltipFill;
    [Tooltip("Panel frame quad. When empty, TypeTooltip/Border is used.")]
    public MeshRenderer typeTooltipBorder;
    [Tooltip("Padlock quad, shown while locked. When empty, TypeTooltip/Lock is used.")]
    public MeshRenderer typeTooltipLock;

    [Header("Catcher (behind the main home plate, VR, glove worn)")]
    [Tooltip("Farthest a catcher may stand behind the plate's rear tip, in metres. Default 3.")]
    public float catcherMaxBehind = 3f;
    [Tooltip("Farthest a catcher may stand in front of the plate's rear tip, in metres. Default 0.5.")]
    public float catcherMaxFront = 0.5f;
    [Tooltip("Farthest a catcher may stand to either side of the plate's centre line, in metres. Default 1.5.")]
    public float catcherMaxSide = 1.5f;
    [Tooltip("Seconds between the checks of who may lead, while a pitcher holds the authority. Default 0.5.")]
    public float catcherCheckSeconds = 0.5f;
    [Tooltip("Stick deflection (right stick up and down, 0..1) that switches the type once. Default 0.5.")]
    public float typeSelectDeadZone = 0.5f;
    [Tooltip("Stick deflection the stick must come back within before the next switch. Default 0.2.")]
    public float typeSelectNeutral = 0.2f;
    [Tooltip("Off: up selects the previous type, down the next. On: the other way.")]
    public bool invertTypeSelect;

    [Header("Display")]
    public float cursorSize = 0.12f;
    [Tooltip("Offset of the cursor from the course plane toward its viewer, in metres.")]
    public float cursorOffset = 0.02f;
    public Color cursorColor = new Color(1f, 1f, 1f, 0.9f);
    public Color lockedCursorColor = new Color(1f, 0.85f, 0.2f, 1f);
    [Tooltip("Tooltip fill of the preview (no lock); a lock uses lockedCursorColor.")]
    public Color tooltipFillColor = new Color(0.055f, 0.07f, 0.10f, 0.84f);
    [Tooltip("Tooltip fill while REJECTED is shown.")]
    public Color rejectedColor = new Color(0.78f, 0.16f, 0.16f, 1f);
    [Tooltip("Width of the tooltip panel while REJECTED is shown, as a multiple of its prefab width. Default 1.5.")]
    public float rejectedPanelWidth = 1.5f;
    [Tooltip("Seconds REJECTED stays shown to the catcher after the pitcher changes or releases their lead. Default 1.5.")]
    public float rejectedSeconds = 1.5f;

    // True while this client uses the right stick for a lead (catcher mode); the Main Menu summon
    // reads it and ignores the stick meanwhile.
    [HideInInspector] public bool rightStickInUse;

    // ---- The lead state, one int (also the lead event's payload) ----
    // bit 0 occupied (a pitcher holds the authority), 1 locked, 2 the lock is the catcher's lead,
    // 3 the last lock ended with a release, 4..7 type, 8..16 course h, 17..24 course v,
    // 25..30 lead number. The course is quantized to 1 cm from CourseHMin and 0.
    public const int OccupiedBit = 1;
    public const int LockedBit = 2;
    public const int FromCatcherBit = 4;
    public const int FreedBit = 8;
    // In a lead event's payload only: the catcher takes back their lead of that number.
    public const int CancelBit = 1;
    private const int TypeShift = 4;
    private const int TypeMask = 15;
    private const int HShift = 8;
    private const int HMask = 511;
    private const int VShift = 17;
    private const int VMask = 255;
    private const int LeadShift = 25;
    public const int LeadMask = 63;
    public const float CourseStep = 0.01f;
    public const float CourseHMin = -2.55f;

    [UdonSynced] private int _state;

    // Registered on the mound at Start: only then does a report count.
    private bool _attached;
    // Pitcher side: this client's mound in pitcher mode, its last report, the lead it locked on.
    private bool _pitcherActive;
    private bool _pitcherLocked;
    private int _pitcherType;
    private float _pitcherH, _pitcherV;
    private bool _releaseFreed;
    private bool _leadApplied;
    private int _leadCourse;
    private int _leadNumber;

    // Catcher side.
    private bool _vr;
    private bool _checkScheduled;
    private bool _viewer;
    private bool _catcherMode;
    private int _gloveHand;
    private int _catcherType = PitchType.FourSeam;
    private bool _selectArmed = true;
    // The lead-holding pitcher's repertoire (Pitch Repertoire perk), read from their synced Perks
    // when the holder changes and on each of its changes. Inactive (no perk system, no holder's
    // Perks found): every type.
    private PlayerPerkBehaviour _leadPerks;
    private int _leadPerksOwner = -1;
    private bool _leadRepertoireActive;
    private int[] _leadRepertoire = new int[PitchRepertoire.MaxSlots];
    private int _leadRepertoireCount;
    private bool _hasCursor, _rayValid;
    private float _cursorH, _cursorV;
    private bool _optimistic;
    private int _optimisticLead;
    private int _sentLead = -1;
    // A cancel of _sentLead was sent and the lock it ends is still the published state.
    private bool _cancelSent;
    // The glove-hand trigger press waiting out the click window, and a click that came first.
    private const int NoFrame = -1000;
    private const int ClickWindowFrames = 2;
    private int _pressFrame = NoFrame;
    private int _clickFrame = NoFrame;
    private int _rejectedLead = -1;
    private float _rejectedUntil;
    private int _seenState;
    private GloveBehaviour _glove;
    private float _nextGloveSearch;

    // The plate and its course plane (the mound's), resolved once a plate is known.
    private Transform _plate;
    private BallBehaviour _ball;
    private float _plateDepth = 0.4318f;
    // The mound's course rectangle and cursor smoothing (its defaults until a plate is known).
    private float _hMin = -1.70f, _hMax = 1.70f, _vMin = 0f, _vMax = 2.50f, _smoothing = 0.08f;
    private MaterialPropertyBlock _cursorBlock;
    // The tooltip's last written look (type, locked, REJECTED; -1 never written), its panel's
    // prefab widths and its fixed colours.
    private int _tooltipKey = -1;
    private MaterialPropertyBlock _tooltipBlock;
    private Vector3 _fillScale = Vector3.one, _borderScale = Vector3.one;
    // The text area of the prefab (right of the padlock); REJECTED takes the widened panel's
    // width, centred.
    private Vector2 _textSize = Vector2.zero;
    private Vector3 _textPosition = Vector3.zero;
    private Color _tooltipFreeBorder = new Color(1f, 1f, 1f, 0.75f);
    private Color _tooltipLockedBorder = new Color(1f, 0.95f, 0.69f, 1f);
    private Color _tooltipRejectedBorder = new Color(1f, 0.7f, 0.7f, 1f);
    private Color _tooltipLockedText = new Color(0.10f, 0.08f, 0.03f, 1f);

#if VVBC_PROFILING
    private void Start() { double vvbcStart = VvbcBegin(false); VvbcBody_Start(); VvbcEnd(vvbcStart); } private void VvbcBody_Start()
#else
    private void Start()
#endif
    {
        VRCPlayerApi player = Networking.LocalPlayer;
        _vr = Utilities.IsValid(player) && player.IsUserInVR();
        if (manualPitch != null)
        {
            manualPitch.AttachLead(this);
            _attached = true;
        }
        _evtOn = true;
        FindTypeTooltip();
        Hide();
    }

    // The tooltip is part of the cursor copy; a scene table without these fields finds it there.
    private void FindTypeTooltip()
    {
        if (typeTooltip == null && cursor != null) typeTooltip = cursor.Find("TypeTooltip");
        if (typeTooltip == null) return;
        if (typeTooltipText == null)
        {
            Transform text = typeTooltip.Find("Text");
            if (text != null) typeTooltipText = text.GetComponent<TextMeshPro>();
        }
        if (typeTooltipFill == null) typeTooltipFill = TooltipRenderer("Fill");
        if (typeTooltipBorder == null) typeTooltipBorder = TooltipRenderer("Border");
        if (typeTooltipLock == null) typeTooltipLock = TooltipRenderer("Lock");
        if (typeTooltipFill != null) _fillScale = typeTooltipFill.transform.localScale;
        if (typeTooltipBorder != null) _borderScale = typeTooltipBorder.transform.localScale;
        if (typeTooltipText != null)
        {
            _textSize = ((RectTransform)((Component)typeTooltipText).transform).sizeDelta;
            _textPosition = ((Component)typeTooltipText).transform.localPosition;
        }
    }

    private MeshRenderer TooltipRenderer(string name)
    {
        Transform child = typeTooltip.Find(name);
        return child != null ? child.GetComponent<MeshRenderer>() : null;
    }

    // ---- Packing ----

    public static int Pack(int flags, int type, int h, int v, int lead)
    {
        return (flags & 15) | ((type & TypeMask) << TypeShift) | ((h & HMask) << HShift) | ((v & VMask) << VShift) |
            ((lead & LeadMask) << LeadShift);
    }

    public static bool Occupied(int state) { return (state & OccupiedBit) != 0; }
    public static bool Locked(int state) { return (state & LockedBit) != 0; }
    public static int TypeOf(int state) { return PitchType.Safe((state >> TypeShift) & TypeMask); }
    public static int HIndex(int state) { return (state >> HShift) & HMask; }
    public static int VIndex(int state) { return (state >> VShift) & VMask; }
    public static int LeadOf(int state) { return (state >> LeadShift) & LeadMask; }
    // The course of a state (h and v indices only), to compare two courses.
    public static int CourseOf(int state) { return state & ((HMask << HShift) | (VMask << VShift)); }

    public static int HToIndex(float h) { return Mathf.Clamp(Mathf.RoundToInt((h - CourseHMin) / CourseStep), 0, HMask); }
    public static int VToIndex(float v) { return Mathf.Clamp(Mathf.RoundToInt(v / CourseStep), 0, VMask); }
    public static float HOf(int state) { return CourseHMin + HIndex(state) * CourseStep; }
    public static float VOf(int state) { return VIndex(state) * CourseStep; }

    // ---- Pitcher side (the mound reports every change) ----

#if VVBC_PROFILING
    public void PitcherChanged(bool active, bool locked, int type, float h, float v) { double vvbcStart = VvbcBegin(false); VvbcBody_PitcherChanged(active, locked, type, h, v); VvbcEnd(vvbcStart); } private void VvbcBody_PitcherChanged(bool active, bool locked, int type, float h, float v)
#else
    public void PitcherChanged(bool active, bool locked, int type, float h, float v)
#endif
    {
        if (!_attached) return;
        _pitcherLocked = locked;
        _pitcherType = type;
        _pitcherH = h;
        _pitcherV = v;
        if (active != _pitcherActive)
        {
            _pitcherActive = active;
            if (active) TakeAuthority();
            else LeaveAuthority();
        }
        if (_pitcherActive && HoldsAuthority()) Publish(PitcherState());
    }

    // The mound released the ball (a pitch or any other throw): the lock it ends is no rejection.
    // The number goes up so that the FREE state after every release differs from the one before
    // and is sent: it ends a catcher's unanswered lead and starts their next choice.
    public void _PitcherReleased()
    {
        _releaseFreed = true;
        _leadNumber = (_leadNumber + 1) & LeadMask;
    }

    // The first pitcher keeps the authority: a second one waits until it is free (OnDeserialization).
    private void TakeAuthority()
    {
        if (Occupied(_state) && !Networking.IsOwner(gameObject)) return;
        VRCPlayerApi player = Networking.LocalPlayer;
        if (!Utilities.IsValid(player)) return;
        if (!Networking.IsOwner(gameObject)) Networking.SetOwner(player, gameObject);
        // A new pitcher starts FREE, with no lead of the previous one.
        _leadApplied = false;
        _releaseFreed = false;
        _state = OccupiedBit;
        RequestSerialization();
    }

    private void LeaveAuthority()
    {
        _leadApplied = false;
        if (!HoldsAuthority()) return;
        Publish(0);
    }

    private bool HoldsAuthority() { return Occupied(_state) && Networking.IsOwner(gameObject); }

    private int PitcherState()
    {
        return StateOf(_pitcherLocked, _pitcherType, _pitcherH, _pitcherV, _leadApplied, _leadCourse, _leadNumber, _releaseFreed);
    }

    // The published state of a mound: locked (its lock solving or ready) with its course, the
    // selected type, and whether the lock is still exactly the catcher's lead.
    public static int StateOf(bool locked, int type, float h, float v, bool leadApplied, int leadCourse, int leadNumber, bool releaseFreed)
    {
        if (!locked) return Pack(OccupiedBit | (releaseFreed ? FreedBit : 0), type, 0, 0, leadNumber);
        int state = Pack(OccupiedBit | LockedBit, type, HToIndex(h), VToIndex(v), leadNumber);
        if (leadApplied && LeadKey(state) == leadCourse) state |= FromCatcherBit;
        return state;
    }

    // The course and type of a state or a lead, to compare the two.
    public static int LeadKey(int state) { return CourseOf(state) | (TypeOf(state) << TypeShift); }

    private void Publish(int state)
    {
        if (Locked(state)) _releaseFreed = false;
        // A lock that ends uses up the lead it came from (the lead's own type switch, just before
        // its lock, is no end).
        else if (Locked(_state)) _leadApplied = false;
        if (state == _state) return;
        _state = state;
        RequestSerialization();
        if (_evtOn) Evt("lead", "state", "\"action\":\"publish\"," + StateFields(state));
        Show();
    }

    // ---- The lead (catcher to the pitcher's client) ----

    [NetworkCallable(maxEventsPerSecond: 5)]
#if VVBC_PROFILING
    public void Lead(int lead)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_Lead(lead);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_Lead(int lead)
#else
    public void Lead(int lead)
#endif
    {
        VRCPlayerApi caller = NetworkCalling.CallingPlayer;
        int callerId = Utilities.IsValid(caller) ? caller.playerId : 0;
        int catcherId = catcherSource != null && HoldsAuthority() ? catcherSource.CatcherPlayerId() : 0;
        bool accepted;
        if ((lead & CancelBit) != 0)
        {
            // The catcher takes back their own lead, at any time (a pitching motion included):
            // the mound unlocks and reports FREE. A lock the pitcher changed is not theirs.
            accepted = manualPitch != null && CancelAcceptable(callerId, catcherId, _state, HoldsAuthority(), LeadOf(lead));
            if (_evtOn) Evt("lead", "cancel", "\"action\":\"" + (accepted ? "accept" : "refuse") + "\",\"by\":" + callerId + ",\"n\":" + LeadOf(lead) + "," + StateFields(_state));
            if (accepted) manualPitch.UnlockLead();
            else RequestSerialization();
            return;
        }
        // Refused: the state as it is goes out again, which corrects the catcher's optimistic view.
        accepted = LeadAcceptable(callerId, catcherId, _state, HoldsAuthority()) && ApplyLead(lead);
        if (_evtOn) Evt("lead", "lead", "\"action\":\"" + (accepted ? "accept" : "refuse") + "\",\"by\":" + callerId + ",\"n\":" + LeadOf(lead) + ",\"type\":" + TypeOf(lead) + "," + StateFields(_state));
        if (!accepted) RequestSerialization();
    }

    // Only the defense's catcher, only the lock that is still exactly their lead of that number.
    public static bool CancelAcceptable(int callerId, int catcherId, int state, bool authority, int number)
    {
        return authority && callerId > 0 && callerId == catcherId && HoldsLead(state, number);
    }

    // Only the defense's catcher, while a pitcher holds the authority and is FREE.
    public static bool LeadAcceptable(int callerId, int catcherId, int state, bool authority)
    {
        return authority && callerId > 0 && callerId == catcherId && Occupied(state) && !Locked(state);
    }

    private bool ApplyLead(int lead)
    {
        if (manualPitch == null) return false;
        bool previous = _leadApplied;
        int previousCourse = _leadCourse;
        int previousNumber = _leadNumber;
        // Set first: the mound reports the lock (PitcherChanged) from inside LockToLead.
        _leadApplied = true;
        _leadCourse = LeadKey(lead);
        _leadNumber = LeadOf(lead);
        if (manualPitch.LockToLead(HOf(lead), VOf(lead), TypeOf(lead))) return true;
        _leadApplied = previous;
        _leadCourse = previousCourse;
        _leadNumber = previousNumber;
        return false;
    }

    // ---- Sync ----

#if VVBC_PROFILING
    public override void OnDeserialization()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_OnDeserialization();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_OnDeserialization()
#else
    public override void OnDeserialization()
#endif
    {
        int previous = _seenState;
        _seenState = _state;
        _optimistic = false;
        if (_cancelSent && !HoldsLead(_state, _sentLead)) _cancelSent = false;
        // Every pitch starts the catcher's choice from 4-Seam again.
        if (ReleaseSeen(previous, _state)) _catcherType = PitchType.FourSeam;
        if (_evtOn && (_viewer || _sentLead >= 0)) Evt("lead", "state", "\"action\":\"seen\"," + StateFields(_state));
        if (_sentLead >= 0 && _rejectedLead != _sentLead && LeadRejected(previous, _state, _sentLead))
        {
            _rejectedLead = _sentLead;
            _rejectedUntil = Time.time + Mathf.Max(0f, rejectedSeconds);
            if (!_catcherMode) SendCustomEventDelayedSeconds(nameof(_Redraw), Mathf.Max(0.05f, rejectedSeconds));
        }
        // A waiting pitcher takes the authority once it is free.
        if (_pitcherActive && !Occupied(_state))
        {
            TakeAuthority();
            Publish(PitcherState());
        }
        if (Occupied(_state)) ScheduleCheck();
        else CheckCatcher();
        Show();
    }

    // The pitcher changed or released the catcher's lead by their own hand (a release does not
    // count, nor the pitcher leaving).
    public static bool LeadRejected(int previous, int current, int lead)
    {
        if (!HoldsLead(previous, lead) || !Occupied(current) || HoldsLead(current, lead)) return false;
        return Locked(current) || (current & FreedBit) == 0;
    }

    private static bool HoldsLead(int state, int lead)
    {
        return Occupied(state) && Locked(state) && (state & FromCatcherBit) != 0 && LeadOf(state) == lead;
    }

    // A release as the other clients see it: FREE after a release, under a new number
    // (_PitcherReleased). The pitcher switching the type while FREE keeps the number.
    public static bool ReleaseSeen(int previous, int current)
    {
        return Occupied(current) && !Locked(current) && (current & FreedBit) != 0 && LeadOf(current) != LeadOf(previous);
    }

#if VVBC_PROFILING
    public override void OnPostSerialization(SerializationResult result)
    {
        VvbcSerialized(result.success, result.byteCount);
    }
#endif

#if VVBC_PROFILING
    public override void OnOwnershipTransferred(VRCPlayerApi player)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_OnOwnershipTransferred(player);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_OnOwnershipTransferred(VRCPlayerApi player)
#else
    public override void OnOwnershipTransferred(VRCPlayerApi player)
#endif
    {
        if (!Networking.IsOwner(gameObject))
        {
            Show();
            return;
        }
        // The authority came to this client (its holder left): kept by a pitcher, freed otherwise.
        if (_pitcherActive)
        {
            if (!Occupied(_state)) TakeAuthority();
            Publish(PitcherState());
        }
        else if (Occupied(_state)) Publish(0);
    }

    // ---- Catcher side ----

    private void ScheduleCheck()
    {
        if (_checkScheduled) return;
        _checkScheduled = true;
        SendCustomEventDelayedSeconds(nameof(_CheckCatcher), Mathf.Max(0.1f, catcherCheckSeconds));
    }

#if VVBC_PROFILING
    public void _CheckCatcher() { double vvbcStart = VvbcBegin(false); VvbcBodyU_CheckCatcher(); VvbcEnd(vvbcStart); } private void VvbcBodyU_CheckCatcher()
#else
    public void _CheckCatcher()
#endif
    {
        _checkScheduled = false;
        CheckCatcher();
        // Only while a pitcher holds the authority: without one nobody leads or sees a lead.
        if (Occupied(_state)) ScheduleCheck();
    }

    // Who this client is now: the catcher near the plate (sees the lead), and in VR with the glove
    // worn (leads).
    private void CheckCatcher()
    {
        bool viewer = false;
        GloveBehaviour glove = null;
        VRCPlayerApi player = Networking.LocalPlayer;
        if (Occupied(_state) && !Networking.IsOwner(gameObject) && catcherSource != null && ResolvePlate() &&
            Utilities.IsValid(player) && catcherSource.CatcherPlayerId() == player.playerId)
        {
            Vector3 forward = StrikeZoneGeometry.Forward(_plate.forward);
            viewer = InCatcherArea(player.GetPosition() - _plate.position, forward, catcherMaxBehind, catcherMaxFront, catcherMaxSide);
            if (viewer && _vr) glove = LocalGlove();
        }
        bool mode = viewer && glove != null && glove.equipped;
        if (mode) _gloveHand = glove.throwHand == GloveBehaviour.HandLeft ? GloveBehaviour.HandRight : GloveBehaviour.HandLeft;
        if (mode) BindLeadPerks();
        if (viewer == _viewer && mode == _catcherMode) return;
        _viewer = viewer;
        if (mode != _catcherMode)
        {
            _catcherMode = mode;
            rightStickInUse = mode;
            _hasCursor = false;
            _rayValid = false;
            _selectArmed = true;
            // A lead left unanswered before does not hold the new catcher mode.
            _optimistic = false;
            _cancelSent = false;
            _pressFrame = NoFrame;
        }
        Show();
    }

    // Behind the plate's rear tip (offset from it), within the given reach.
    public static bool InCatcherArea(Vector3 offset, Vector3 forward, float maxBehind, float maxFront, float maxSide)
    {
        float along = Vector3.Dot(offset, forward);
        float side = Vector3.Dot(offset, StrikeZoneGeometry.Right(forward));
        return along >= -maxBehind && along <= maxFront && Mathf.Abs(side) <= maxSide;
    }

    private bool ResolvePlate()
    {
        if (_plate != null) return true;
        if (manualPitch == null || manualPitch.strikeZone == null) return false;
        StrikeZoneBehaviour zone = manualPitch.strikeZone;
        _plate = zone.PlateTransform();
        _ball = zone.ball;
        _plateDepth = zone.plateDepth;
        _hMin = manualPitch.horizontalMin;
        _hMax = manualPitch.horizontalMax;
        _vMin = manualPitch.verticalMin;
        _vMax = manualPitch.verticalMax;
        _smoothing = manualPitch.cursorSmoothingSeconds;
        return _plate != null;
    }

    private GloveBehaviour LocalGlove()
    {
        if (_glove != null) return _glove;
        if (Time.time < _nextGloveSearch) return null;
        _nextGloveSearch = Time.time + 2f;
        VRCPlayerApi player = Networking.LocalPlayer;
        if (!Utilities.IsValid(player)) return null;
        GameObject[] objects = Networking.GetPlayerObjects(player);
        if (objects == null) return null;
        for (int i = 0; i < objects.Length; i++)
        {
            if (objects[i] == null) continue;
            GloveBehaviour candidate = objects[i].GetComponentInChildren<GloveBehaviour>(true);
            if (candidate != null) { _glove = candidate; break; }
        }
        return _glove;
    }

#if VVBC_PROFILING
    public override void PostLateUpdate()
    {
        double vvbcStart = VvbcBegin(true);
        VvbcBody_PostLateUpdate();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_PostLateUpdate()
#else
    public override void PostLateUpdate()
#endif
    {
        if (!_catcherMode) return;
        VRCPlayerApi player = Networking.LocalPlayer;
        if (!Utilities.IsValid(player) || !ResolvePlate()) return;
        VRCPlayerApi.TrackingData hand = player.GetTrackingData(_gloveHand == GloveBehaviour.HandLeft
            ? VRCPlayerApi.TrackingDataType.LeftHand : VRCPlayerApi.TrackingDataType.RightHand);
        Vector3 forward = StrikeZoneGeometry.Forward(_plate.forward);
        // The controller's fingertip direction is its tracking X axis, on either hand.
        UpdateCursor(hand.position, hand.rotation * Vector3.right, PlanePoint(forward), forward, Time.deltaTime);
        Show();
    }

    private Vector3 PlanePoint(Vector3 forward)
    {
        return _plate.position + forward * _plateDepth;
    }

    // The mound cursor's rule: the ray meets the plane, the course rectangle clamps it, and the
    // same smoothing steadies it. Without a hit the last cursor stays, but no lead is sent.
    public bool UpdateCursor(Vector3 origin, Vector3 direction, Vector3 planePoint, Vector3 planeNormal, float dt)
    {
        float t = ManualPitchMath.RayPlane(origin, direction, planePoint, planeNormal, 0.05f);
        _rayValid = t > 0f;
        if (!_rayValid) return false;
        Vector3 hit = origin + direction * t;
        Vector3 right = StrikeZoneGeometry.Right(planeNormal);
        float h = Mathf.Clamp(Vector3.Dot(hit - planePoint, right), _hMin, _hMax);
        float v = Mathf.Clamp(hit.y - planePoint.y, _vMin, _vMax);
        if (!_hasCursor)
        {
            _cursorH = h;
            _cursorV = v;
            _hasCursor = true;
            return true;
        }
        float k = ManualPitchMath.SmoothingFactor(dt, _smoothing);
        _cursorH += (h - _cursorH) * k;
        _cursorV += (v - _cursorV) * k;
        return true;
    }

#if VVBC_PROFILING
    public override void InputLookVertical(float value, UdonInputEventArgs args)
    {
        double vvbcStart = VvbcBegin(true);
        VvbcBody_InputLookVertical(value, args);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_InputLookVertical(float value, UdonInputEventArgs args)
#else
    public override void InputLookVertical(float value, UdonInputEventArgs args)
#endif
    {
        if (_catcherMode) TypeSelectInput(value);
    }

    // One switch per deflection, as on the mound: up the previous type, down the next, wrapping;
    // the stick must come back within neutral first. The selection stays on this client.
    public bool TypeSelectInput(float value)
    {
        if (!ManualPitchMath.Finite(value)) return false;
        float dead = Mathf.Clamp(ManualPitchMath.Finite(typeSelectDeadZone) ? typeSelectDeadZone : 0.5f, 0.05f, 1f);
        float neutral = Mathf.Clamp(ManualPitchMath.Finite(typeSelectNeutral) ? typeSelectNeutral : 0.2f, 0f, dead);
        float size = Mathf.Abs(value);
        if (size <= neutral)
        {
            _selectArmed = true;
            return false;
        }
        if (!_selectArmed || size < dead) return false;
        _selectArmed = false;
        int step = value > 0f ? -1 : 1;
        if (invertTypeSelect) step = -step;
        int next = _leadRepertoireActive ? PitchRepertoire.Step(_leadRepertoire, _leadRepertoireCount, _catcherType, step)
            : (_catcherType + step + PitchType.Count) % PitchType.Count;
        if (next == _catcherType) return false;
        _catcherType = next;
        return true;
    }

    public int CatcherType() { return _catcherType; }

    // ---- The lead-holding pitcher's repertoire ----

    // Finds the Perks of the CatcherLead's Owner (the pitcher holding the lead) when the Owner
    // changed, and follows its changes; not found yet: tried again at the next check.
    private void BindLeadPerks()
    {
        VRCPlayerApi owner = Networking.GetOwner(gameObject);
        int id = Utilities.IsValid(owner) ? owner.playerId : -1;
        if (id == _leadPerksOwner) return;
        _leadPerks = PerkLookup.ForPlayer(owner);
        _leadPerksOwner = _leadPerks != null ? id : -1;
        if (_leadPerks != null) _leadPerks.AddChangeListener((UdonBehaviour)(Component)this);
        ReadLeadRepertoire();
    }

    private void ReadLeadRepertoire()
    {
        if (_leadPerks == null)
        {
            _leadRepertoireActive = false;
            return;
        }
        _leadRepertoireCount = _leadPerks.CopyRepertoire(_leadRepertoire);
        _leadRepertoireActive = _leadRepertoireCount > 0;
        KeepCatcherTypeInRepertoire();
    }

    // The holder's Perks changed (any Perks this Behaviour listens to: the current holder's is
    // read again).
#if VVBC_PROFILING
    public void _OnPerksChanged() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnPerksChanged(); VvbcEnd(vvbcStart); } private void VvbcBodyU_OnPerksChanged()
#else
    public void _OnPerksChanged()
#endif
    {
        if (_leadPerks == null) return;
        ReadLeadRepertoire();
        Show();
    }

    // The repertoire the catcher's stick cycles through (tests; read from the holder's Perks).
    public void SetLeadRepertoire(int[] types, int count)
    {
        _leadRepertoireActive = true;
        _leadRepertoireCount = PitchRepertoire.Sanitize(types, count, PitchRepertoire.MaxSlots, _leadRepertoire);
        KeepCatcherTypeInRepertoire();
    }

    // A selected type the pitcher no longer has goes back to the 4-Seam (always in it).
    private void KeepCatcherTypeInRepertoire()
    {
        if (!_leadRepertoireActive || PitchRepertoire.IndexOf(_leadRepertoire, _leadRepertoireCount, _catcherType) >= 0) return;
        _catcherType = PitchType.FourSeam;
    }

#if VVBC_PROFILING
    public override void InputUse(bool value, UdonInputEventArgs args)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_InputUse(value, args);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_InputUse(bool value, UdonInputEventArgs args)
#else
    public override void InputUse(bool value, UdonInputEventArgs args)
#endif
    {
        if (!value || !_catcherMode) return;
        int hand = args.handType == HandType.LEFT ? GloveBehaviour.HandLeft : GloveBehaviour.HandRight;
        if (hand != _gloveHand) return;
        // The press acts after the click window: a menu click it made takes it back first.
        if (PressDown(Time.frameCount)) SendCustomEventDelayedFrames(nameof(_ApplyPress), ClickWindowFrames + 1);
    }

    // The glove-hand trigger went down in this frame. False: a click of this frame used it up.
    public bool PressDown(int frame)
    {
        if (_clickFrame == frame)
        {
            _clickFrame = NoFrame;
            return false;
        }
        _pressFrame = frame;
        return true;
    }

    // A menu button was clicked (the mound forwards its CancelTriggerPress): the trigger press
    // that made the click, just before it or later in this frame, sends nothing.
    public void _CancelTriggerPress() { CancelPressAt(Time.frameCount); }

    public void CancelPressAt(int frame)
    {
        if (_pressFrame != NoFrame && _pressFrame <= frame && frame - _pressFrame <= ClickWindowFrames) _pressFrame = NoFrame;
        else _clickFrame = frame;
    }

    public bool PressPending() { return _pressFrame != NoFrame; }

#if VVBC_PROFILING
    public void _ApplyPress()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_ApplyPress();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_ApplyPress()
#else
    public void _ApplyPress()
#endif
    {
        if (_pressFrame == NoFrame) return;
        _pressFrame = NoFrame;
        if (!_catcherMode || HoldsBall()) return;
        // Their own lead, locked or still unanswered: the trigger takes it back. Else it leads.
        int cancel = NextCancel();
        int lead = cancel >= 0 ? cancel : NextLead();
        if (lead < 0) return;
        if (_evtOn) Evt("lead", cancel >= 0 ? "cancel" : "lead", "\"action\":\"send\",\"n\":" + LeadOf(lead) + ",\"type\":" + TypeOf(lead) + "," + StateFields(_state));
        SendCustomNetworkEvent(NetworkEventTarget.Owner, nameof(Lead), lead);
        Show();
    }

    // The cancel the trigger sends now (-1: none): this client's last lead while it is the
    // published lock or still unanswered. The catcher sees the preview again at once and no
    // REJECTED for it; a cancel that was lost is sent again by the next press.
    private int NextCancel()
    {
        if (!CancelAllowed(_state, _sentLead, _optimistic)) return -1;
        _optimistic = false;
        _cancelSent = true;
        _rejectedLead = _sentLead;
        _rejectedUntil = 0f;
        return Pack(CancelBit, 0, 0, 0, _sentLead);
    }

    public static bool CancelAllowed(int state, int sentLead, bool optimistic)
    {
        return sentLead >= 0 && Occupied(state) && (optimistic || HoldsLead(state, sentLead));
    }

    // The lead the glove-hand trigger sends now (-1: none): only to a FREE pitcher, with a valid
    // ray this frame and no lead of this client still unanswered. The catcher sees it LOCKED at once.
    private int NextLead()
    {
        if (!Occupied(_state) || Locked(_state) || _optimistic || !_rayValid || !_hasCursor) return -1;
        int number = ((_sentLead < 0 ? 0 : _sentLead) + 1) & LeadMask;
        int lead = Pack(0, _catcherType, HToIndex(_cursorH), VToIndex(_cursorV), number);
        _sentLead = number;
        _cancelSent = false;
        _optimistic = true;
        _optimisticLead = lead;
        // A new lead clears the last REJECTED.
        _rejectedUntil = 0f;
        return lead;
    }

    private bool HoldsBall()
    {
        VRCPlayerApi player = Networking.LocalPlayer;
        return _ball != null && Utilities.IsValid(player) && _ball.LocalHoldState() != BallBehaviour.HoldFree &&
            _ball.LocalHolderId() == player.playerId;
    }

    // ---- Display (local) ----

#if VVBC_PROFILING
    public void _Redraw() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Redraw(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Redraw()
#else
    public void _Redraw()
#endif
    {
        Show();
    }

    // The catcher near the plate sees the lead LOCKED (or their own optimistic one), else in
    // catcher mode their preview. The pitcher sees nothing of it here: a lead's lock is the
    // mound's lock, shown by the mound's own cursor and tooltip.
    private void Show()
    {
        bool pitcher = _pitcherActive && HoldsAuthority();
        // A lead this client took back shows FREE until the pitcher's state says so.
        int shown = _optimistic ? (_optimisticLead | LockedBit | OccupiedBit)
            : _cancelSent && HoldsLead(_state, _sentLead) ? (_state & ~(LockedBit | FromCatcherBit)) : _state;
        bool locked = Occupied(shown) && Locked(shown);
        if (pitcher || !(_viewer && (locked || _catcherMode && _hasCursor)) || !ResolvePlate())
        {
            Hide();
            return;
        }
        Vector3 forward = StrikeZoneGeometry.Forward(_plate.forward);
        float h = locked ? HOf(shown) : _cursorH;
        float v = locked ? VOf(shown) : _cursorV;
        Vector3 position = PlanePoint(forward) + StrikeZoneGeometry.Right(forward) * h + Vector3.up * v;
        // The catcher is behind the plane.
        PlaceCursor(position, -forward, locked);
        int key = 64 | (locked ? TypeOf(shown) : _catcherType) | (locked ? 16 : 0) | (Time.time < _rejectedUntil ? 32 : 0);
        if (key == _tooltipKey) return;
        _tooltipKey = key;
        _ApplyTypeTooltip();
    }

    // The tooltip's text and colours for _tooltipKey, written only when it changed. It moves,
    // turns and hides with the cursor (its child).
#if VVBC_PROFILING
    public void _ApplyTypeTooltip() { double vvbcStart = VvbcBegin(false); VvbcBodyU_ApplyTypeTooltip(); VvbcEnd(vvbcStart); } private void VvbcBodyU_ApplyTypeTooltip()
#else
    public void _ApplyTypeTooltip()
#endif
    {
        bool locked = (_tooltipKey & 16) != 0;
        bool rejected = (_tooltipKey & 32) != 0;
        if (_tooltipBlock == null) _tooltipBlock = new MaterialPropertyBlock();
        if (typeTooltipFill != null)
        {
            _tooltipBlock.SetColor("_Color", rejected ? rejectedColor : locked ? lockedCursorColor : tooltipFillColor);
            typeTooltipFill.SetPropertyBlock(_tooltipBlock);
            typeTooltipFill.transform.localScale = TooltipScale(_fillScale, rejected);
        }
        if (typeTooltipBorder != null)
        {
            _tooltipBlock.SetColor("_Color", rejected ? _tooltipRejectedBorder : locked ? _tooltipLockedBorder : _tooltipFreeBorder);
            typeTooltipBorder.SetPropertyBlock(_tooltipBlock);
            typeTooltipBorder.transform.localScale = TooltipScale(_borderScale, rejected);
        }
        bool padlock = locked && !rejected;
        Color text = padlock ? _tooltipLockedText : Color.white;
        if (typeTooltipLock != null)
        {
            _tooltipBlock.SetColor("_Color", text);
            typeTooltipLock.SetPropertyBlock(_tooltipBlock);
            if (typeTooltipLock.gameObject.activeSelf != padlock) typeTooltipLock.gameObject.SetActive(padlock);
        }
        if (typeTooltipText != null)
        {
            typeTooltipText.text = rejected ? "REJECTED" : PitchType.Code(_tooltipKey & 15);
            typeTooltipText.color = text;
            ((RectTransform)((Component)typeTooltipText).transform).sizeDelta = rejected
                ? new Vector2(RejectedTextWidth(TooltipScale(_fillScale, true).x), _textSize.y) : _textSize;
            ((Component)typeTooltipText).transform.localPosition = rejected ? new Vector3(0f, _textPosition.y, _textPosition.z) : _textPosition;
        }
    }

    private Vector3 TooltipScale(Vector3 prefab, bool rejected)
    {
        float width = rejected && ManualPitchMath.Finite(rejectedPanelWidth) ? Mathf.Max(1f, rejectedPanelWidth) : 1f;
        return new Vector3(prefab.x * width, prefab.y, prefab.z);
    }

    // REJECTED's text area: the widened panel less a margin on each side.
    private static float RejectedTextWidth(float panelWidth) { return Mathf.Max(0f, panelWidth - 0.1f); }

    // The text the catcher's tooltip shows now (tests): the code, or REJECTED.
    public string TooltipText() { return (_tooltipKey & 32) != 0 ? "REJECTED" : PitchType.Code(_tooltipKey & 15); }
    public bool TooltipLocked() { return (_tooltipKey & 16) != 0; }

    private void PlaceCursor(Vector3 position, Vector3 toViewer, bool locked)
    {
        if (cursor == null) return;
        SetActive(cursor, true);
        // The reticle's visible side is -Z.
        cursor.SetPositionAndRotation(position + toViewer * cursorOffset, Quaternion.LookRotation(-toViewer, Vector3.up));
        cursor.localScale = Vector3.one * Mathf.Max(0.001f, cursorSize);
        if (cursorRenderer == null) return;
        if (_cursorBlock == null) _cursorBlock = new MaterialPropertyBlock();
        _cursorBlock.SetColor("_Color", locked ? lockedCursorColor : cursorColor);
        cursorRenderer.SetPropertyBlock(_cursorBlock);
    }

    // The tooltip is the cursor's child and hides with it.
    private void Hide()
    {
        SetActive(cursor, false);
    }

    private static void SetActive(Transform target, bool active)
    {
        if (target != null && target.gameObject.activeSelf != active) target.gameObject.SetActive(active);
    }

    public int State() { return _state; }

    // ---- Diagnostic log (docs/development/diagnostic-logging.md) ----
    // Written only after Start (Udon runs Start before any other event), so a test that never runs
    // Start reads no clock. The same block is in each logging Behaviour (no shared helper types).

    private bool _evtOn;

    public static string StateFields(int state)
    {
        return "\"occ\":" + (Occupied(state) ? 1 : 0) + ",\"locked\":" + (Locked(state) ? 1 : 0) + ",\"fromC\":" + ((state & FromCatcherBit) != 0 ? 1 : 0)
            + ",\"freed\":" + ((state & FreedBit) != 0 ? 1 : 0) + ",\"stType\":" + TypeOf(state) + ",\"h\":" + HIndex(state) + ",\"v\":" + VIndex(state)
            + ",\"stN\":" + LeadOf(state);
    }

    private void Evt(string component, string ev, string fields)
    {
        if (!_evtOn) return;
        VRCPlayerApi local = Networking.LocalPlayer;
        Debug.Log("[VVBC-EVT] {\"fmt\":1,\"comp\":\"" + component + "\",\"ev\":\"" + component + "." + ev
            + "\",\"sv\":1,\"rt\":" + EvtFixed(Time.realtimeSinceStartupAsDouble) + ",\"st\":" + EvtFixed(Networking.GetServerTimeInSeconds())
            + ",\"obs\":" + (Utilities.IsValid(local) ? local.playerId : 0) + (fields.Length > 0 ? "," + fields : "") + "}");
    }

    // Culture-independent fixed point with three decimals.
    private static string EvtFixed(double value)
    {
        bool negative = value < 0.0;
        long scaled = (long)((negative ? -value : value) * 1000.0 + 0.5);
        long whole = scaled / 1000L;
        string fraction = ((int)(scaled - whole * 1000L)).ToString();
        while (fraction.Length < 3) fraction = "0" + fraction;
        return (negative ? "-" : "") + ((int)whole).ToString() + "." + fraction;
    }
}
