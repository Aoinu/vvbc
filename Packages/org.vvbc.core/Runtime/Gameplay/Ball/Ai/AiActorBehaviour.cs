using TMPro;
using Tsukimi;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

// One AI body (docs/development/ai-fielders.md): it reproduces the plan the director hands it,
// stands on the ground, presents a held ball and drives the Animator hooks. Nothing is synced:
// the director's plan table is, and every client computes the same motion from it.
//
// The scene places any avatar (a child with an Animator) under this object as a prefab variant;
// the core prefab has no renderer. The body's own object stays active (an UdonBehaviour that was
// never active takes no call); while its slot fields nothing its children are inactive and it
// does not update. It updates only while it moves, turns or holds the ball.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class AiActorBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "AiActorBehaviour", "none" };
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
    [Header("Body")]
    [Tooltip("Where a held ball is shown in the throwing hand. Empty = the avatar's right hand bone (a humanoid Animator below this object), else a child named BallSocket, else 1.2 m above the feet.")]
    public Transform ballSocket;
    [Tooltip("Where a caught ball is shown until the throwing hand takes it (the glove's pocket). Empty = the avatar's left hand bone, else the ball socket.")]
    public Transform gloveSocket;
    [Tooltip("Time into a throw at which the ball goes from the glove to the throwing hand, in seconds. Default 0.25.")]
    public float handOverSeconds = 0.25f;
    [Tooltip("The avatar's Animator. Empty = the first Animator below this object.")]
    public Animator animator;
    [Tooltip("Surfaces the body stands on (the surfaces the ball bounces on, mound included).")]
    public LayerMask groundLayers;
    [Tooltip("Height above the plan's ground reference the ground ray starts from, in metres. Default 3.")]
    public float groundProbeHeight = 3f;
    [Tooltip("Turn rate toward the direction it faces, in degrees per second. Default 540.")]
    public float turnDegreesPerSecond = 540f;

    [Header("Glove (docs/development/glove-variants.md)")]
    [Tooltip("Glove model of each fielding role (P, C, 1B, 2B, 3B, SS, LF, CF, RF), placed under the avatar's glove-hand bone. Only the model of this body's role is shown. Empty = Default Glove.")]
    public GameObject[] roleGloves = new GameObject[0];
    [Tooltip("Pocket of each role's glove: where a caught ball is shown. Empty = Default Glove Pocket.")]
    public Transform[] roleGlovePockets = new Transform[0];
    [Tooltip("Glove model of a role without its own (and before the role is known). Empty = none (a glove built into the avatar stays as it is).")]
    public GameObject defaultGlove;
    [Tooltip("Pocket of the default glove. Empty = Glove Socket.")]
    public Transform defaultGlovePocket;
    // Written by the glove display settings (hide others' gloves) before _ApplyGloveVisibility.
    [HideInInspector] public bool gloveHidden;

    [Header("Animator hooks (empty name = not driven)")]
    [Tooltip("Float parameter: horizontal speed in m/s.")]
    public string speedParameter = "";
    [Tooltip("Int parameter: the plan kind (AiPlanRules.Kind*).")]
    public string actionParameter = "";
    [Tooltip("Bool parameter: the body holds the ball.")]
    public string hasBallParameter = "";
    [Tooltip("Trigger parameter set when the body catches the ball.")]
    public string catchTrigger = "";
    [Tooltip("Float parameter: height of the ball above the feet where it was caught, in metres (written before the catch trigger).")]
    public string catchHeightParameter = "";
    [Tooltip("Trigger parameter set when the body throws the ball.")]
    public string throwTrigger = "";
    [Tooltip("Trigger parameter set when the throwing motion starts: throwWindupSeconds before the plan's release time, or at once when less is left.")]
    public string throwStartTrigger = "";
    [Tooltip("Time from the start of the throwing motion to its release, in seconds (the throw clip's release time). Default 0.7.")]
    public float throwWindupSeconds = 0.7f;
    [Tooltip("Optional listener: receives OnAiAction after aiActionKind was written to it (catch = -1, throw = -2, else the new plan kind).")]
    public UdonBehaviour actionListener;

    [Header("Overhead icon (shown to the defense only; empty = none)")]
    [Tooltip("A TextMeshPro on a direct child of this object (about 2.3 m above the feet, with a VRCBillboard): the text that stands for the icons. Its object is shown only while there is something to show.")]
    public TextMeshPro iconText;
    [Tooltip("Text for the ball icon.")] public string iconBallLabel = "(O)";
    [Tooltip("Text for the arrow between the ball and a throw's target.")] public string iconArrowLabel = " > ";
    [Tooltip("Text for the clock between the ball and the pitcher.")] public string iconWaitLabel = " .. ";

    public const int ActionCatch = -1;
    public const int ActionThrow = -2;

    // ---- The plan, written by the director before _ApplyPlan (public fields: no call per value) ----
    [HideInInspector] public Vector3 planFrom;        // world, on the ground reference plane
    [HideInInspector] public Vector3 planTo;
    [HideInInspector] public Vector3 planFace;        // faced once arrived
    [HideInInspector] public double planStartLocal;   // Time.timeAsDouble of the segment's start
    [HideInInspector] public float planStartSpeed;
    [HideInInspector] public float planMaxSpeed = 8f;
    [HideInInspector] public float planAcceleration = 6.24f;
    [HideInInspector] public int planKind;
    [HideInInspector] public int planArg;
    [HideInInspector] public bool planAction;         // the plan has an action time (a throw's release)
    [HideInInspector] public double planActionLocal;  // Time.timeAsDouble of that action
    [HideInInspector] public bool iconEnabled;        // this client's player is on the defense and icons are on
    // Shared with the director and the Ball: feet positions by slot (the director's array).
    [HideInInspector] public Vector3[] sharedFeet;
    [HideInInspector] public int slot = -1;

    private Vector3 _direction;
    private float _length;
    private Vector3 _feet;
    private float _groundHeight;
    private bool _groundKnown;
    private Vector3 _groundedAt;
    private Transform _ball;
    private bool _resolved;
    private bool _arrived;
    private int _shownKind = -1;
    private bool _shown = true;
    // The ball is in the throwing hand (a throw past its hand-over time), else in the glove.
    private bool _inHand;
    // The throwing motion of the plan's throw was started (once per release time), and when.
    private bool _windupSent;
    private bool _windupKnown;
    private double _windupRelease;
    private double _windupAt;
    private string _iconShown = "";
    // The role whose glove is shown (-2 = not chosen yet), the glove shown, the socket before any role pocket.
    private int _gloveRole = -2;
    private GameObject _shownGlove;
    private Transform _baseGloveSocket;
    private bool _gloveDisplaySought;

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
        Resolve();
        if (iconText != null) iconText.gameObject.SetActive(false);
        // Nothing to show or do until the director hands over a plan.
        if (planKind == 0)
        {
            ShowChildren(false);
            if (_ball == null) enabled = false;
        }
    }

    // Holds only its loop counter: SetActive can run other code on the spot.
    public void ShowChildren(bool shown)
    {
        if (_shown == shown) return;
        _shown = shown;
        for (int i = 0; i < transform.childCount; i++)
        {
            // The icon is switched by what it shows (_RefreshIcon).
            if (iconText != null && transform.GetChild(i) == ((Component)iconText).transform) continue;
            transform.GetChild(i).gameObject.SetActive(shown);
        }
    }

    private void Resolve()
    {
        if (_resolved) return;
        _resolved = true;
        if (animator == null) animator = GetComponentInChildren<Animator>(true);
        if (ballSocket == null && animator != null && animator.isHuman) ballSocket = animator.GetBoneTransform(HumanBodyBones.RightHand);
        if (ballSocket == null) ballSocket = transform.Find("BallSocket");
        if (gloveSocket == null && animator != null && animator.isHuman) gloveSocket = animator.GetBoneTransform(HumanBodyBones.LeftHand);
        _baseGloveSocket = gloveSocket;
        RegisterGloveDisplay();
        ApplyGlove();
    }

    // ---- Glove (the model of this body's role; hidden by the display settings) ----

    // Registers with the glove display settings (found by name; Ball/Ai cannot see its type) and
    // reads whether others' gloves are hidden.
    private void RegisterGloveDisplay()
    {
        if (_gloveDisplaySought) return;
        _gloveDisplaySought = true;
        GameObject found = GameObject.Find(GloveDisplayName);
        if (found == null) return;
        UdonBehaviour settings = (UdonBehaviour)found.GetComponent(typeof(UdonBehaviour));
        if (settings == null) return;
        settings.SetProgramVariable("pendingAiBody", (UdonBehaviour)(Component)this);
        settings.SendCustomEvent("_RegisterPendingAiBody");
        object hidden = settings.GetProgramVariable("hideOthers");
        if (hidden != null) gloveHidden = (bool)hidden;
    }

    public const string GloveDisplayName = "VVBCGloveDisplay";

    public int GloveRole() { return slot >= 0 ? AiPlanRules.RoleOfSlot(slot) : -1; }

    // The glove of the role (or the default), with its pocket as the glove socket.
    public GameObject GloveOfRole(int role)
    {
        if (role >= 0 && role < roleGloves.Length && roleGloves[role] != null) return roleGloves[role];
        return defaultGlove;
    }

    public Transform PocketOfRole(int role)
    {
        if (role >= 0 && role < roleGlovePockets.Length && roleGlovePockets[role] != null) return roleGlovePockets[role];
        return defaultGlovePocket != null ? defaultGlovePocket : _baseGloveSocket;
    }

    // Shows the role's glove unless hidden; every other glove model stays off. Runs when the role
    // or the setting changes, never per frame.
    private void ApplyGlove()
    {
        int role = GloveRole();
        if (role != _gloveRole)
        {
            _gloveRole = role;
            gloveSocket = PocketOfRole(role);
            _HideGloves();
        }
        GameObject glove = gloveHidden ? null : GloveOfRole(role);
        if (glove == _shownGlove) return;
        if (_shownGlove != null) _shownGlove.SetActive(false);
        _shownGlove = glove;
        if (glove != null) glove.SetActive(true);
    }

    // Every glove model off. Holds only its loop counter (SetActive).
    public void _HideGloves()
    {
        for (int i = 0; i < roleGloves.Length; i++) if (roleGloves[i] != null) roleGloves[i].SetActive(false);
        if (defaultGlove != null) defaultGlove.SetActive(false);
        _shownGlove = null;
    }

    public void _ApplyGloveVisibility()
    {
        Resolve();
        ApplyGlove();
    }

    // The director wrote plan*: start the segment where the plan says, at the time it says.
#if VVBC_PROFILING
    public void _ApplyPlan()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_ApplyPlan();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_ApplyPlan()
#else
    public void _ApplyPlan()
#endif
    {
        Resolve();
        if (_gloveRole != GloveRole()) ApplyGlove();
        ShowChildren(true);
        Vector3 d = planTo - planFrom;
        d.y = 0f;
        _length = d.magnitude;
        _direction = _length > 0.0001f ? d / _length : Vector3.zero;
        _arrived = false;
        // A new release time is a new throw: its motion starts once.
        bool throwing = planKind == AiPlanRules.KindThrow && planAction;
        double moved = planActionLocal - _windupRelease;
        if (!throwing || !_windupKnown || moved > 0.05 || moved < -0.05)
        {
            _windupSent = false;
            _windupKnown = throwing;
            _windupRelease = planActionLocal;
        }
        _RefreshIcon();
        if (_shownKind != planKind)
        {
            _shownKind = planKind;
            if (animator != null && actionParameter != "") animator.SetInteger(actionParameter, planKind);
            NotifyAction(planKind);
        }
        enabled = true;
        Step();
    }

    // The body leaves the field (its slot fields nothing now).
#if VVBC_PROFILING
    public void _Deactivate()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_Deactivate();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_Deactivate()
#else
    public void _Deactivate()
#endif
    {
        planKind = 0;
        _shownKind = -1;
        _groundKnown = false;
        _windupSent = false;
        _windupKnown = false;
        _RefreshIcon();
        ShowChildren(false);
        if (_ball == null) enabled = false;
    }

#if VVBC_PROFILING
    private void Update()
    {
        double vvbcStart = VvbcBegin(true);
        VvbcBody_Update();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_Update()
#else
    private void Update()
#endif
    {
        Step();
    }

    private void Step()
    {
        float elapsed = (float)(Time.timeAsDouble - planStartLocal);
        float along = AiPlanRules.Along(elapsed, _length, planMaxSpeed, planAcceleration, planStartSpeed);
        bool arrived = along >= _length;
        bool running = OnTheRun(elapsed, along);
        Vector3 feet = planFrom + _direction * along;
        // The ground under the body, looked up only when it moved.
        float moved = (feet.x - _groundedAt.x) * (feet.x - _groundedAt.x) + (feet.z - _groundedAt.z) * (feet.z - _groundedAt.z);
        if (!_groundKnown || moved > 0.0001f)
        {
            _groundedAt = feet;
            RaycastHit hit;
            Vector3 probe = new Vector3(feet.x, planFrom.y + groundProbeHeight, feet.z);
            if (Physics.Raycast(probe, Vector3.down, out hit, groundProbeHeight * 2f, groundLayers, QueryTriggerInteraction.Ignore))
            {
                _groundHeight = hit.point.y;
                _groundKnown = true;
            }
            else if (!_groundKnown) _groundHeight = planFrom.y;
        }
        feet.y = _groundHeight;
        _feet = feet;
        if (sharedFeet != null && slot >= 0) sharedFeet[slot] = feet;
        Vector3 face = running ? _direction : planFace - feet;
        face.y = 0f;
        Quaternion rotation = transform.rotation;
        if (face.sqrMagnitude > 0.0001f)
            rotation = Quaternion.RotateTowards(rotation, Quaternion.LookRotation(face, Vector3.up), turnDegreesPerSecond * Time.deltaTime);
        transform.SetPositionAndRotation(feet, rotation);
        if (animator != null && speedParameter != "")
            animator.SetFloat(speedParameter, running ? AiPlanRules.RunSpeed(elapsed, planMaxSpeed, planAcceleration, planStartSpeed) : 0f);
        double nowLocal = Time.timeAsDouble;
        if (ThrowStartDue(nowLocal))
        {
            if (animator != null && throwStartTrigger != "") animator.SetTrigger(throwStartTrigger);
        }
        if (_ball != null)
        {
            _inHand = _windupSent && nowLocal - _windupAt >= handOverSeconds;
            _ball.position = SocketPosition();
        }
        if (arrived)
        {
            // Turned to its facing, holding nothing and with no throw to start: nothing changes until the next plan.
            if (_arrived && _ball == null && !(_windupKnown && !_windupSent) && (face.sqrMagnitude <= 0.0001f || Quaternion.Angle(rotation, Quaternion.LookRotation(face, Vector3.up)) < 0.5f))
                enabled = false;
            _arrived = true;
        }
    }

    // Whether the body runs, `elapsed` seconds after its plan's start and `along` metres on its
    // way. Before the start (the reaction time) it stands as it does after its arrival: no
    // running animation and no turn toward the run.
    public bool OnTheRun(float elapsed, float along) { return elapsed >= 0f && along < _length; }

    // Whether the throwing motion starts now: once per throw, throwWindupSeconds before the
    // plan's release time (at once when less is left).
    public bool ThrowStartDue(double nowLocal)
    {
        if (_windupSent || !_windupKnown || planKind != AiPlanRules.KindThrow || !planAction) return false;
        if (nowLocal < planActionLocal - throwWindupSeconds) return false;
        _windupSent = true;
        _windupAt = nowLocal;
        return true;
    }

    // ---- Overhead icon ----

    // What the plan shows above the body on this client ("" = nothing).
    public string IconText()
    {
        if (!iconEnabled) return "";
        int state = AiPlanRules.IconState(planKind, planArg);
        if (state == AiPlanRules.IconNone) return "";
        if (state == AiPlanRules.IconBall) return iconBallLabel;
        if (state == AiPlanRules.IconWait) return iconBallLabel + iconWaitLabel + AiPlanRules.IconLabel(7);
        return iconBallLabel + iconArrowLabel + AiPlanRules.IconLabel(AiPlanRules.IconTargetCell(planArg));
    }

    // Public and small: SetActive can run other code on the spot.
    public void _RefreshIcon()
    {
        if (iconText == null) return;
        string text = IconText();
        if (text == _iconShown) return;
        _iconShown = text;
        if (text != "") iconText.text = text;
        iconText.gameObject.SetActive(text != "");
    }

    public Vector3 SocketPosition()
    {
        Transform socket = _inHand || gloveSocket == null ? ballSocket : gloveSocket;
        return socket != null ? socket.position : _feet + new Vector3(0f, 1.2f, 0f);
    }

    // ---- Ball (called by the Ball on every client) ----

    public void HoldBall(Transform ball)
    {
        Resolve();
        bool caught = _ball == null && ball != null;
        _ball = ball;
        if (caught)
        {
            // Where the ball was caught, before it is shown in the glove.
            _inHand = false;
            if (animator != null && catchHeightParameter != "") animator.SetFloat(catchHeightParameter, ball.position.y - _feet.y);
        }
        if (ball != null) ball.position = SocketPosition();
        if (animator != null && hasBallParameter != "") animator.SetBool(hasBallParameter, ball != null);
        if (caught)
        {
            if (animator != null && catchTrigger != "") animator.SetTrigger(catchTrigger);
            NotifyAction(ActionCatch);
        }
        if (ball != null) enabled = true;
    }

    // thrown: the ball left as a throw (a drop or a lost possession plays nothing).
    public void ReleaseBall(bool thrown)
    {
        if (_ball == null) return;
        _ball = null;
        if (animator != null && hasBallParameter != "") animator.SetBool(hasBallParameter, false);
        if (!thrown) return;
        if (animator != null && throwTrigger != "") animator.SetTrigger(throwTrigger);
        NotifyAction(ActionThrow);
    }

    public bool HoldsBall() { return _ball != null; }
    public Vector3 Feet() { return _feet; }

    private void NotifyAction(int action)
    {
        if (actionListener == null) return;
        actionListener.SetProgramVariable("aiActionKind", action);
        actionListener.SendCustomEvent("OnAiAction");
    }
}
