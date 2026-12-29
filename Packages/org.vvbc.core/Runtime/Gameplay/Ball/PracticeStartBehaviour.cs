using TMPro;
using Tsukimi;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.Udon;

// Where a practice is held, and the start, stop and move buttons of the menu's three practice pages
// (docs/development/menu.md#practice). One press shows the equipment, starts it, puts the glove on
// where it is needed, takes the player there and closes the menu.
//
// The place is the bullpen the player stands in or the main field, else the nearest bullpen; a
// place chosen by hand stays until the player walks to another one. A bullpen is the player's own
// (docs/development/local-practice-lane.md). The main field is shared: a start that would stop
// somebody else's practice asks for a second press. Local only, nothing synced: the machines, the
// knock and the lanes keep every state.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class PracticeStartBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "PracticeStartBehaviour", "none" };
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
    public const int Batting = 0;
    public const int Pitching = 1;
    public const int Fielding = 2;
    public const int KindCount = 3;
    // A place: a bullpen's index, or the main field.
    public const int MainField = 100;

    [Header("Practice (wired by the menu's Connect)")]
    public AutomaticKnockSetBehaviour knockSet;
    public LocalLaneBehaviour[] localLanes = new LocalLaneBehaviour[0];
    [Tooltip("The main field's mound.")]
    public ManualPitchBehaviour mound;
    [Tooltip("The menu's Batting page: shows the machine of the chosen place.")]
    public PitchSettingsBehaviour pitchSettings;
    [Tooltip("The menu's Fielding page: its position is where the fielder goes.")]
    public AutomaticKnockPanelBehaviour knockPanel;
    [Tooltip("The positions of the field: P, C, 1B, 2B, 3B, SS, LF, CF, RF.")]
    public Transform[] fieldPoints = new Transform[0];
    public GloveLockerBehaviour gloveLocker;
    [Tooltip("Sent _Close after a move (the VVBC Main Menu).")]
    public UdonBehaviour mainMenu;
    [Tooltip("Sent _LocalTeleported after a move (the scene's Dugout Voice). Optional.")]
    public UdonBehaviour teleportListener;

    [Header("Place (bullpen, main field; batting page first, then pitching)")]
    public Button[] placeButtons = new Button[0];
    public Image[] placeImages = new Image[0];
    [Tooltip("The bullpen's number on each page.")]
    public TextMeshProUGUI[] bullpenTexts = new TextMeshProUGUI[0];
    [Tooltip("The chosen place, wherever else it is named (the Home page's cards).")]
    public TextMeshProUGUI[] placeTexts = new TextMeshProUGUI[0];
    [Tooltip("Beside the place: that the player is there, or who uses it.")]
    public TextMeshProUGUI[] noteTexts = new TextMeshProUGUI[0];

    [Tooltip("Shown with the note that the player is there.")]
    public GameObject[] herePins = new GameObject[0];

    [Header("Buttons (by practice)")]
    [Tooltip("Start or stop.")]
    public Button[] mainButtons = new Button[0];
    public Image[] mainImages = new Image[0];
    public TextMeshProUGUI[] mainTexts = new TextMeshProUGUI[0];
    [Tooltip("Start without moving, or move there while it runs.")]
    public Button[] sideButtons = new Button[0];
    public TextMeshProUGUI[] sideTexts = new TextMeshProUGUI[0];
    [Tooltip("Calls the mound's Ball back.")]
    public Button callButton;
    [Tooltip("Shown on a desktop, which cannot pitch.")]
    public GameObject vrOnly;

    [Header("Look")]
    public float confirmSeconds = 4f;
    [Tooltip("How far from the line between a bullpen's plate and mound still counts as being in it, in metres.")]
    public float laneReach = 4f;
    public Color chosenColor = new Color(0.090f, 0.388f, 0.435f, 1f);
    public Color idleColor = new Color(0.086f, 0.102f, 0.129f, 1f);
    public Color startColor = new Color(0.169f, 0.671f, 0.761f, 1f);
    public Color stopColor = new Color(0.639f, 0.204f, 0.204f, 1f);
    public Color startTextColor = new Color(0.031f, 0.094f, 0.110f, 1f);
    public Color stopTextColor = new Color(0.929f, 0.949f, 0.957f, 1f);
    public Color noteColor = new Color(0.663f, 0.718f, 0.749f, 1f);
    public Color warnColor = new Color(1f, 0.827f, 0.427f, 1f);

    private bool _visible;
    private bool _listening;
    private int _place = MainField;
    // The nearest bullpen (the choice offered beside the field), and where the player stood.
    private int _bullpen;
    private int _here = -1;
    private int _placedFrom = -2;
    // The practice whose start waits for its second press (-1 = none), and how many waits run.
    private int _confirmKind = -1;
    private int _confirmWaits;

    public int Place() { return _place; }

    // ---- Menu pages ----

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
        _visible = true;
        Listen();
        ChoosePlace();
        Refresh();
    }

#if VVBC_PROFILING
    public void _OnPageHidden()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnPageHidden();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnPageHidden()
#else
    public void _OnPageHidden()
#endif
    {
        _visible = false;
        _confirmKind = -1;
    }

#if VVBC_PROFILING
    public void _OnTextsChanged() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnTextsChanged(); VvbcEnd(vvbcStart); } private void VvbcBodyU_OnTextsChanged() { Refresh(); }
#else
    public void _OnTextsChanged() { Refresh(); }
#endif
#if VVBC_PROFILING
    public void _OnPitcherStateChanged() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnPitcherStateChanged(); VvbcEnd(vvbcStart); } private void VvbcBodyU_OnPitcherStateChanged() { Refresh(); }
#else
    public void _OnPitcherStateChanged() { Refresh(); }
#endif
#if VVBC_PROFILING
    public void _OnKnockStateChanged() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnKnockStateChanged(); VvbcEnd(vvbcStart); } private void VvbcBodyU_OnKnockStateChanged() { Refresh(); }
#else
    public void _OnKnockStateChanged() { Refresh(); }
#endif
#if VVBC_PROFILING
    public void _OnPracticeDisplayChanged() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnPracticeDisplayChanged(); VvbcEnd(vvbcStart); } private void VvbcBodyU_OnPracticeDisplayChanged() { Refresh(); }
#else
    public void _OnPracticeDisplayChanged() { Refresh(); }
#endif

    // The lanes make their machines at Start, so the listeners are added when a page is first shown.
    private void Listen()
    {
        if (_listening) return;
        _listening = true;
        UdonBehaviour self = (UdonBehaviour)(Component)this;
        if (knockSet != null)
        {
            knockSet.RegisterDisplayListener(self);
            if (knockSet.knock != null) knockSet.knock.RegisterStateListener(self);
            if (knockSet.lane != null && knockSet.lane.sharedPitcher != null) knockSet.lane.sharedPitcher.RegisterSettingsListener(self);
        }
        for (int i = 0; i < localLanes.Length; i++)
            if (localLanes[i] != null && localLanes[i].pitcher != null) localLanes[i].pitcher.RegisterSettingsListener(self);
    }

    // ---- The place ----

    // A practice of the player's own keeps its place. Else the place follows the player each time
    // they are found somewhere else; standing where they were keeps the choice made by hand.
    private void ChoosePlace()
    {
        int practising = PractisingLane();
        _here = FindPlayer();
        if (practising >= 0)
        {
            _bullpen = practising;
            _place = practising;
            _placedFrom = _here;
            return;
        }
        if (IsMine(MachineOwner())) _place = MainField;
        else if (_here != _placedFrom) _place = _here >= 0 ? _here : _bullpen;
        if (_place != MainField) _bullpen = _place;
        else if (IsMatch() && localLanes.Length > 0) _place = _bullpen;
        _placedFrom = _here;
    }

    // The bullpen the player stands in, the main field, or -1. Keeps the nearest bullpen.
    private int FindPlayer()
    {
        VRCPlayerApi local = Networking.LocalPlayer;
        if (!Utilities.IsValid(local)) return -1;
        Vector3 at = local.GetPosition();
        float nearest = float.MaxValue;
        for (int i = 0; i < localLanes.Length; i++)
        {
            LocalLaneBehaviour lane = localLanes[i];
            if (lane == null || lane.homePlate == null || lane.mound == null) continue;
            float distance = SegmentDistance(at, lane.homePlate.transform.position, lane.mound.transform.position);
            if (distance >= nearest) continue;
            nearest = distance;
            _bullpen = i;
        }
        if (nearest <= laneReach) return _bullpen;
        StrikeZoneBehaviour plate = FieldPlate();
        if (plate == null) return -1;
        return OnField(plate.transform.InverseTransformPoint(at)) ? MainField : -1;
    }

    // Distance on the ground from a point to the line between two others.
    public static float SegmentDistance(Vector3 point, Vector3 from, Vector3 to)
    {
        Vector3 line = to - from, offset = point - from;
        line.y = 0f;
        offset.y = 0f;
        float length = line.sqrMagnitude;
        float along = length > 0f ? Mathf.Clamp01(Vector3.Dot(offset, line) / length) : 0f;
        return (offset - line * along).magnitude;
    }

    // The playing field with its foul ground, seen from home plate (z toward the mound).
    public static bool OnField(Vector3 fromPlate)
    {
        if (fromPlate.z < -20f || fromPlate.z > 130f) return false;
        return Mathf.Abs(fromPlate.x) < 20f + Mathf.Max(0f, fromPlate.z);
    }

    private StrikeZoneBehaviour FieldPlate()
    {
        return knockSet != null && knockSet.lane != null ? knockSet.lane.sharedHomePlate : null;
    }

    private bool IsMatch() { return knockSet != null && knockSet.IsMatchMode(); }

#if VVBC_PROFILING
    public void _PlaceBullpen() { double vvbcStart = VvbcBegin(false); VvbcBodyU_PlaceBullpen(); VvbcEnd(vvbcStart); } private void VvbcBodyU_PlaceBullpen() { SelectPlace(_bullpen); }
#else
    public void _PlaceBullpen() { SelectPlace(_bullpen); }
#endif
#if VVBC_PROFILING
    public void _PlaceField() { double vvbcStart = VvbcBegin(false); VvbcBodyU_PlaceField(); VvbcEnd(vvbcStart); } private void VvbcBodyU_PlaceField() { SelectPlace(MainField); }
#else
    public void _PlaceField() { SelectPlace(MainField); }
#endif

    private void SelectPlace(int place)
    {
        if (place == MainField && IsMatch()) return;
        _place = place;
        _confirmKind = -1;
        Refresh();
    }

    private LocalLaneBehaviour ChosenLane()
    {
        return _place >= 0 && _place < localLanes.Length ? localLanes[_place] : null;
    }

    // ---- What runs ----

    private int PractisingLane()
    {
        for (int i = 0; i < localLanes.Length; i++)
            if (localLanes[i] != null && localLanes[i].State() != LocalLaneBehaviour.StateOff) return i;
        return -1;
    }

    // Whose machine (or knock) runs on the main field: the player who started it last, or null.
    private VRCPlayerApi MachineOwner()
    {
        if (knockSet == null || knockSet.lane == null || knockSet.lane.sharedPitcher == null) return null;
        return knockSet.lane.sharedPitcher.IsRunning() ? Networking.GetOwner(knockSet.lane.gameObject) : null;
    }

    private VRCPlayerApi KnockOwner()
    {
        if (knockSet == null || knockSet.knock == null) return null;
        return knockSet.knock.IsRunning() ? Networking.GetOwner(knockSet.knock.gameObject) : null;
    }

    private static bool IsMine(VRCPlayerApi player) { return Utilities.IsValid(player) && player.isLocal; }

    // Another player's practice on the main field, which a start there would stop, or null.
    private VRCPlayerApi OtherOnField()
    {
        VRCPlayerApi player = MachineOwner();
        if (Utilities.IsValid(player) && !player.isLocal) return player;
        player = KnockOwner();
        return Utilities.IsValid(player) && !player.isLocal ? player : null;
    }

    // The player's own practice of this kind at the chosen place.
    private bool Running(int kind)
    {
        if (kind == Fielding) return IsMine(KnockOwner());
        LocalLaneBehaviour lane = ChosenLane();
        if (kind == Pitching) return lane != null && lane.IsPitching();
        if (lane != null) return lane.IsBatting() && lane.pitcher != null && lane.pitcher.IsRunning();
        return IsMine(MachineOwner());
    }

    // ---- Buttons ----

#if VVBC_PROFILING
    public void _MainBatting() { double vvbcStart = VvbcBegin(false); VvbcBodyU_MainBatting(); VvbcEnd(vvbcStart); } private void VvbcBodyU_MainBatting() { Press(Batting, true); }
#else
    public void _MainBatting() { Press(Batting, true); }
#endif
#if VVBC_PROFILING
    public void _MainPitching() { double vvbcStart = VvbcBegin(false); VvbcBodyU_MainPitching(); VvbcEnd(vvbcStart); } private void VvbcBodyU_MainPitching() { Press(Pitching, true); }
#else
    public void _MainPitching() { Press(Pitching, true); }
#endif
#if VVBC_PROFILING
    public void _MainFielding() { double vvbcStart = VvbcBegin(false); VvbcBodyU_MainFielding(); VvbcEnd(vvbcStart); } private void VvbcBodyU_MainFielding() { Press(Fielding, true); }
#else
    public void _MainFielding() { Press(Fielding, true); }
#endif
#if VVBC_PROFILING
    public void _SideBatting() { double vvbcStart = VvbcBegin(false); VvbcBodyU_SideBatting(); VvbcEnd(vvbcStart); } private void VvbcBodyU_SideBatting() { Press(Batting, false); }
#else
    public void _SideBatting() { Press(Batting, false); }
#endif
#if VVBC_PROFILING
    public void _SidePitching() { double vvbcStart = VvbcBegin(false); VvbcBodyU_SidePitching(); VvbcEnd(vvbcStart); } private void VvbcBodyU_SidePitching() { Press(Pitching, false); }
#else
    public void _SidePitching() { Press(Pitching, false); }
#endif
#if VVBC_PROFILING
    public void _SideFielding() { double vvbcStart = VvbcBegin(false); VvbcBodyU_SideFielding(); VvbcEnd(vvbcStart); } private void VvbcBodyU_SideFielding() { Press(Fielding, false); }
#else
    public void _SideFielding() { Press(Fielding, false); }
#endif

    // The main button starts and moves, or stops; the side button starts without moving, or moves.
    private void Press(int kind, bool main)
    {
        if (Running(kind))
        {
            _confirmKind = -1;
            if (main) StopPractice(kind);
            else Move(kind);
            Refresh();
            return;
        }
        if (kind == Pitching && !LocalInVr()) return;
        bool field = kind == Fielding || _place == MainField;
        if (field && IsMatch()) return;
        if (field && kind != Pitching && OtherOnField() != null && _confirmKind != kind)
        {
            _confirmKind = kind;
            _confirmWaits++;
            SendCustomEventDelayedSeconds(nameof(_EndConfirm), confirmSeconds);
            Refresh();
            return;
        }
        _confirmKind = -1;
        StartPractice(kind);
        if (main) Move(kind);
        Refresh();
    }

#if VVBC_PROFILING
    public void _EndConfirm()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_EndConfirm();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_EndConfirm()
#else
    public void _EndConfirm()
#endif
    {
        _confirmWaits--;
        if (_confirmWaits > 0 || _confirmKind < 0) return;
        _confirmKind = -1;
        Refresh();
    }

    private void StartPractice(int kind)
    {
        LocalLaneBehaviour lane = kind == Fielding ? null : ChosenLane();
        if (lane != null) StartLane(lane, kind == Batting ? LocalLaneBehaviour.StateBatting : LocalLaneBehaviour.StatePitching);
        else if (kind == Batting) StartMachine();
        else if (kind == Fielding) StartKnock();
        if (kind != Batting && gloveLocker != null) gloveLocker._Wear();
    }

    // A bullpen has one state at a time, and the player one bullpen.
    public void StartLane(LocalLaneBehaviour lane, int state)
    {
        for (int i = 0; i < localLanes.Length; i++)
            if (localLanes[i] != null && localLanes[i] != lane && localLanes[i].State() != LocalLaneBehaviour.StateOff)
                localLanes[i].RequestState(localLanes[i].State());
        if (lane.State() != state) lane.RequestState(state);
        if (state == LocalLaneBehaviour.StateBatting) lane.RequestMachineRunning(true);
    }

    public void StartMachine()
    {
        if (knockSet == null || knockSet.lane == null) return;
        knockSet.RequestPitcherShown(true);
        knockSet.lane.RequestMachineRunning(true);
    }

    public void StartKnock()
    {
        if (knockSet == null || knockSet.knock == null) return;
        if (knockPanel != null) knockPanel._EnsurePreset();
        knockSet.RequestKnockShown(true);
        knockSet.knock.RequestRunning(true);
    }

    private void StopPractice(int kind)
    {
        LocalLaneBehaviour lane = kind == Fielding ? null : ChosenLane();
        // Asking for the state it is in turns a lane off.
        if (lane != null) lane.RequestState(lane.State());
        else if (kind == Batting) knockSet.RequestPitcherShown(false);
        else if (kind == Fielding) StopKnock();
    }

    public void StopKnock()
    {
        knockSet.knock.RequestRunning(false);
        knockSet.RequestKnockShown(false);
    }

    // The chosen mound's Ball, back to the player (the mound decides).
#if VVBC_PROFILING
    public void _CallBall()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_CallBall();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_CallBall()
#else
    public void _CallBall()
#endif
    {
        LocalLaneBehaviour lane = ChosenLane();
        ManualPitchBehaviour target = lane != null ? lane.mound : mound;
        if (target != null) target.RecallBall();
    }

    // ---- Moving ----

    // To the right-handed box, the mound or the chosen position, looking at the play. A batter who
    // is in a box already stays there.
    private void Move(int kind)
    {
        LocalLaneBehaviour lane = ChosenLane();
        StrikeZoneBehaviour plate = lane != null && kind != Fielding ? lane.homePlate : FieldPlate();
        if (kind == Fielding)
        {
            Transform point = knockPanel != null && knockPanel.position >= 0 && knockPanel.position < fieldPoints.Length ? fieldPoints[knockPanel.position] : null;
            if (point != null) Teleport(point.position, point.rotation);
            return;
        }
        if (plate == null) return;
        Transform home = plate.transform;
        if (kind == Batting)
        {
            if (!plate.IsLocalOccupant()) Teleport(home.TransformPoint(new Vector3(-0.95f, 0f, 0.22f)), Flat(home.forward));
            else CloseMenu();
            return;
        }
        ManualPitchBehaviour target = lane != null ? lane.mound : mound;
        if (target == null) return;
        Vector3 centre = (target.moundCenter != null ? target.moundCenter : target.transform).position;
        Teleport(centre, Flat(home.position - centre));
    }

    private static Quaternion Flat(Vector3 direction)
    {
        direction.y = 0f;
        return direction.sqrMagnitude > 0.0001f ? Quaternion.LookRotation(direction) : Quaternion.identity;
    }

    public void Teleport(Vector3 position, Quaternion rotation)
    {
        VRCPlayerApi local = Networking.LocalPlayer;
        if (!Utilities.IsValid(local)) return;
        local.TeleportTo(position, rotation);
        if (teleportListener != null) teleportListener.SendCustomEvent("_LocalTeleported");
        CloseMenu();
    }

    public void CloseMenu()
    {
        if (mainMenu != null) mainMenu.SendCustomEvent("_Close");
    }

    private static bool LocalInVr()
    {
        VRCPlayerApi local = Networking.LocalPlayer;
        return Utilities.IsValid(local) && local.IsUserInVR();
    }

    // ---- Drawing ----

    private void Refresh()
    {
        if (!_visible) return;
        bool match = IsMatch();
        if (match && _place == MainField && localLanes.Length > 0) _place = _bullpen;
        ShowChosenMachine();
        bool field = _place == MainField;
        string bullpen = string.Format(texts[TextBullpen], _bullpen + 1);
        for (int i = 0; i < placeTexts.Length; i++)
            if (placeTexts[i] != null) placeTexts[i].text = field ? texts[TextField] : bullpen;
        for (int i = 0; i < bullpenTexts.Length; i++)
            if (bullpenTexts[i] != null) bullpenTexts[i].text = bullpen;
        for (int i = 0; i < placeImages.Length; i++)
        {
            bool fieldButton = (i & 1) == 1;
            if (placeImages[i] != null) placeImages[i].color = fieldButton == field ? chosenColor : idleColor;
            if (i < placeButtons.Length && placeButtons[i] != null) placeButtons[i].interactable = !fieldButton || !match;
        }
        VRCPlayerApi other = OtherOnField();
        string otherName = other != null ? other.displayName : "";
        bool vr = LocalInVr();
        for (int kind = 0; kind < KindCount; kind++)
        {
            bool onField = field || kind == Fielding;
            bool running = Running(kind);
            ShowNote(kind, running, onField, otherName);
            bool allowed = running || ((!onField || !match) && (kind != Pitching || vr));
            ShowButtons(kind, running, allowed, onField, _confirmKind == kind ? otherName : "");
        }
        ShowHere();
        if (vrOnly != null) vrOnly.SetActive(!vr);
        if (callButton != null) callButton.gameObject.SetActive(vr && (field || Running(Pitching)));
    }

    // Public so that it stays a small method of its own: the Batting page draws itself on the spot.
    public void ShowChosenMachine()
    {
        if (pitchSettings == null) return;
        LocalLaneBehaviour lane = ChosenLane();
        if (lane != null) pitchSettings.ShowMachine(lane.pitcher, null, lane);
        else if (knockSet != null && knockSet.lane != null) pitchSettings.ShowMachine(knockSet.lane.sharedPitcher, knockSet.lane, null);
    }

    public void ShowHere()
    {
        for (int i = 0; i < herePins.Length; i++)
            if (herePins[i] != null) herePins[i].SetActive(noteTexts[i].text == texts[TextHere]);
    }

    // The machine's own progress takes the note's place while the player's batting practice runs.
    private void ShowNote(int kind, bool running, bool onField, string otherName)
    {
        if (kind >= noteTexts.Length || noteTexts[kind] == null) return;
        bool used = onField && kind != Pitching && otherName != "";
        noteTexts[kind].color = used ? warnColor : noteColor;
        noteTexts[kind].text = running && kind != Pitching ? "" : used ? string.Format(texts[TextInUse], otherName) :
            kind != Fielding && _here == _place ? texts[TextHere] :
            kind != Fielding && IsMatch() ? texts[TextInMatch] : "";
    }

    private void ShowButtons(int kind, bool running, bool allowed, bool onField, string stopsName)
    {
        if (kind < mainTexts.Length && mainTexts[kind] != null)
        {
            mainTexts[kind].text = stopsName != "" ? string.Format(texts[TextTakeOver], stopsName) : texts[running ? TextStop : TextStart];
            mainTexts[kind].color = running ? stopTextColor : startTextColor;
        }
        if (kind < mainImages.Length && mainImages[kind] != null) mainImages[kind].color = stopsName != "" ? warnColor : running ? stopColor : startColor;
        if (kind < mainButtons.Length && mainButtons[kind] != null) mainButtons[kind].interactable = allowed;
        if (kind < sideTexts.Length && sideTexts[kind] != null)
            sideTexts[kind].text = !running ? texts[TextStartHere] : kind == Batting ? texts[TextToBox] : kind == Pitching ? texts[TextToMound] :
                string.Format(texts[TextToSpot], knockPanel != null && knockPanel.position >= 0 ? KnockMath.PositionName(knockPanel.position) : "");
        // Nothing starts by itself on the main field's mound: its Ball is called back instead.
        bool side = allowed && !(kind == Pitching && onField);
        if (kind < sideButtons.Length && sideButtons[kind] != null) sideButtons[kind].gameObject.SetActive(side);
    }
}
