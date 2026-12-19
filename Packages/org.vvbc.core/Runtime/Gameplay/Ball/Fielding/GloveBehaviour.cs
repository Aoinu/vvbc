using Tsukimi;
using UnityEngine;
using VRC.SDKBase;
using VRC.SDK3.Persistence;
using VRC.Udon;

// One glove per player under the PlayerObject. The owner decides the fitting (synced
// on change and persisted in PlayerData); every client rebuilds the pose from the
// owner's hand bone each frame. The glove also presents a ball held by its owner.
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public partial class GloveBehaviour : TsukimiBehaviour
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
    private string[] _vvbcNames = { "GloveBehaviour", "manual" };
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
    public override void OnPostSerialization(VRC.Udon.Common.SerializationResult result)
    {
        VvbcSerialized(result.success, result.byteCount);
    }
#endif
    public const int HandLeft = 1;
    public const int HandRight = 2;
    public const int BallNone = 0;
    public const int BallInSocket = 1;
    public const int BallInRemoteHand = 2;
    private const string KeyHand = "vvbc.glove.throwHand";
    private const string KeyPosition = "vvbc.glove.position";
    private const string KeyRotation = "vvbc.glove.rotation";
    private const string KeyScale = "vvbc.glove.scale";

    [Header("References")]
    [Tooltip("Follow target written from the glove-hand bone. Parent of the visual, trigger and socket.")]
    [SerializeField] private Transform mount;
    [Tooltip("Ball position while the ball is in this glove.")]
    [SerializeField] private Transform socket;
    [Tooltip("Catch volume: a trigger CapsuleCollider along its local Z whose base hemisphere sits on its pivot. Not under Mount: its base is placed on the glove-hand controller and its axis follows Mount's local X (the fitted glove's fingertips); the glove scale does not change it. Enabled only on the owner's client while worn and not holding the ball.")]
    [SerializeField] private CapsuleCollider catchTrigger;
    [Tooltip("Visual root of the glove worn on the left hand (a right-handed thrower's); hidden while not worn. Also worn on the right hand when Right Hand Visual is empty.")]
    [SerializeField] private GameObject visual;
    [Tooltip("Optional visual root of the glove worn on the right hand (a left-handed thrower's): the mirror image of Visual, with its own pose under Mount. Shown instead of Visual while the glove is on the right hand.")]
    [SerializeField] private GameObject rightHandVisual;
    [Tooltip("Optional Animator with a bool parameter named by closedParameter.")]
    [SerializeField] private Animator animator;
    [Tooltip("Pickup used only during calibration. Not a child of Mount.")]
    [SerializeField] private VRC_Pickup calibrationHandle;
    [Tooltip("Tag region centre (child of Mount, so it follows the calibrated glove). Separate from the catch trigger: it has no collider and is used only while the ball is in this glove.")]
    [SerializeField] private Transform tagSensor;

    [Header("Tag Sensor")]
    [Tooltip("Radius of the tag region, in metres; the glove scale does not change it. Move the TagSensor child to change its offset. Default 0.10.")]
    public float tagSensorRadius = 0.10f;

    [Header("Catch Volume")]
    [Tooltip("Centre of the capsule's base hemisphere relative to the controller, in the hand tracking frame, in metres. Default zero.")]
    public Vector3 catchBaseOffset = Vector3.zero;

    [Header("Defaults")]
    [Tooltip("Throwing hand before calibration: 1 Left, 2 Right. The glove is worn on the other hand.")]
    public int defaultThrowHand = HandRight;
    [Tooltip("Glove position relative to the glove-hand bone before calibration, in metres.")]
    public Vector3 defaultOffsetPosition = Vector3.zero;
    [Tooltip("Glove rotation relative to the glove-hand bone before calibration, in degrees.")]
    public Vector3 defaultOffsetEuler = Vector3.zero;
    [Tooltip("Uniform glove scale before calibration.")]
    public float defaultScale = 1f;

    [Header("Calibration Limits")]
    [Tooltip("Largest allowed distance from the hand bone, in metres. Default 0.30.")]
    public float maxOffsetDistance = 0.3f;
    [Tooltip("Smallest scale. Default 0.8.")] public float minScale = 0.8f;
    [Tooltip("Largest scale. Default 1.2.")] public float maxScale = 1.2f;
    [Tooltip("Scale change per UI step. Default 0.05.")] public float scaleStep = 0.05f;

    [Header("Animation")]
    [Tooltip("Animator bool set while the ball is in this glove.")]
    public string closedParameter = "Closed";

    [Header("Debug (local only)")]
    [Tooltip("Show the catch volume as a translucent capsule to the glove's owner while worn or calibrating. Local, not synced, no effect on catching. Default off.")]
    public bool showCatchVolume = false;
    [Tooltip("Display-only capsule (Unity capsule mesh rotated 90 degrees about X, no collider) under the catch trigger; it is fitted to the trigger's center, radius and height.")]
    [SerializeField] private Transform catchVolumeVisual;
    [Tooltip("Display-only sphere (Unity sphere mesh, no collider) under the catch trigger, shown instead of the capsule for a type that catches with a pocket sphere.")]
    [SerializeField] private Transform catchSphereVisual;

    [Header("Display Settings")]
    [Tooltip("The scene's glove display settings (hide own / others' gloves). Empty = found by name (VVBCGloveDisplay).")]
    [SerializeField] private GloveDisplaySettingsBehaviour display;
    private bool _displaySought;

    // Synced fitting; written only by the owner, sent only on change.
    [UdonSynced, HideInInspector] public bool equipped;
    [UdonSynced, HideInInspector] public int throwHand = HandRight;
    [UdonSynced, HideInInspector] public Vector3 offsetPosition;
    [UdonSynced, HideInInspector] public Quaternion offsetRotation = new Quaternion(0f, 0f, 0f, 1f);
    [UdonSynced, HideInInspector] public float gloveScale = 1f;

    // Read by the local Ball's catch check; valid only on the owner's client. The capsule is the
    // segment catchCenter +- catchHalfAxis grown by catchRadius.
    [HideInInspector] public bool catchReady;
    [HideInInspector] public Vector3 catchCenter;
    [HideInInspector] public Vector3 catchHalfAxis;
    [HideInInspector] public float catchRadius;

    private VRCPlayerApi _owner;
    private bool _isLocalOwner;
    private bool _initialized;
    private bool _received;
    private bool _calibrating;
    private bool _handleHeld;
    private Transform _handleTransform;
    private Transform _catchTransform;

    // Fitting used for the pose: the synced values, or the drafts while calibrating.
    private int _activeHand = HandRight;
    private Vector3 _activePosition;
    private Quaternion _activeRotation = new Quaternion(0f, 0f, 0f, 1f);
    private float _activeScale = 1f;
    private float _appliedScale = -1f;

    private int _ballMode;
    private Transform _ball;
    private Vector3 _ballOffset;
    private bool _closed;
    private GloveLockerBehaviour _listener;
    // Told (_OnGloveEquippedChanged) when the owner's worn state changes; PerkEffectsBehaviour
    // forwards it to Locomotion (a fielder runs without inertia). Ball/ cannot see Locomotion/.
    private UdonBehaviour _equipListener;
    // Automatic equipment (the match roster, RosterGloveEquipmentBehaviour; local, owner only).
    // While active, equipping follows it and the manual paths are refused; unequipping waits while
    // the ball is in the glove or calibration is open (the existing safety rules) and is applied
    // when they end. Calibration may be opened only when the automatic control allows it.
    public const int AutoReasonNone = 0;
    public const int AutoReasonDefense = 1;
    public const int AutoReasonOffense = 2;
    public const int AutoReasonDesignatedHitter = 3;
    public const int AutoReasonNotRegistered = 4;
    private bool _autoActive;
    private bool _autoEquip;
    private bool _autoCalibrationAllowed;
    private int _autoReason;
    private bool _catchVolumeShown;
    private float _catchVolumeRadius = -1f;
    private float _catchVolumeHeight = -1f;
    // Catch radius perk: the capsule's radius and height before any multiplier (-1 until read).
    private float _authoredCatchRadius = -1f;
    private float _authoredCatchHeight = -1f;
    private float _catchRadiusMultiplier = 1f;
    // The trigger's rotation from its Z (the capsule axis) onto Mount's X (+90 degrees about Y),
    // and the distance from the capsule midpoint to either hemisphere centre.
    private Quaternion _catchAxisRotation = new Quaternion(0f, 0.70710677f, 0f, 0.70710677f);
    private float _catchHalfLength;
    // The last mount update had a valid hand pose (the tag sensor is usable).
    private bool _mountValid;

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
        Initialize();
    }

    private void Initialize()
    {
        if (_initialized) return;
        _initialized = true;
        if (calibrationHandle != null) _handleTransform = calibrationHandle.transform;
        if (catchTrigger != null) _catchTransform = catchTrigger.transform;
        InitializeTypes();
        ApplyCatchShape();
        // A scene instance that keeps its own variable table may predate the TagSensor reference.
        if (tagSensor == null && mount != null) tagSensor = mount.Find("TagSensor");
        RefreshOwner();
        // Every client starts from the same prefab defaults; a received fitting wins.
        if (!_received)
        {
            throwHand = ValidHand(defaultThrowHand) ? defaultThrowHand : HandRight;
            offsetPosition = defaultOffsetPosition;
            offsetRotation = Quaternion.Euler(defaultOffsetEuler);
            gloveScale = defaultScale;
        }
        UseSyncedFitting();
        if (calibrationHandle != null)
        {
            calibrationHandle.pickupable = false;
            calibrationHandle.gameObject.SetActive(false);
        }
        _HideAllVisuals();
        ApplyPresentation();
    }

    private void RefreshOwner()
    {
        _owner = Networking.GetOwner(gameObject);
        _isLocalOwner = Utilities.IsValid(_owner) && _owner.isLocal;
    }

    public bool IsLocalOwner()
    {
        Initialize();
        return _isLocalOwner;
    }

    public bool IsCalibrating() { return _calibrating; }
    public bool IsHandleHeld() { return _handleHeld; }
    public bool HoldsBall() { return _ballMode != BallNone; }
    public int DraftThrowHand() { return _activeHand; }
    public float DraftScale() { return _activeScale; }
    public float DraftOffsetDistance() { return _activePosition.magnitude; }

    // The draft differs from the saved fitting (hand, position, rotation or scale).
    // The draft differs from the saved fitting (hand, position, rotation or scale), or from the
    // worn type's saved fine adjustment.
    public bool DraftChanged()
    {
        if (!_calibrating) return false;
        Quaternion a = _activeRotation, b = offsetRotation;
        if (_activeHand != throwHand || _activePosition != offsetPosition || _activeScale != gloveScale ||
            a.x != b.x || a.y != b.y || a.z != b.z || a.w != b.w) return true;
        Quaternion c = _activeTypeRotation, d = typeOffsetRotation;
        return _activeTypePosition != typeOffsetPosition || c.x != d.x || c.y != d.y || c.z != d.z || c.w != d.w;
    }

    public bool DraftValid()
    {
        return FieldingMath.FittingValid(_activePosition, _activeScale, maxOffsetDistance, minScale, maxScale) &&
            FieldingMath.ValidRotation(_activeRotation) && FieldingMath.ValidRotation(_activeTypeRotation) &&
            TypeOffsetValid(_activeTypePosition, _activeTypeRotation, maxTypeOffsetDistance, maxTypeOffsetAngle);
    }

    // ---- Tag sensor (TagContactDetectorBehaviour through the match ball query) ----
    // Usable only while the ball sits in this glove and the glove follows a valid hand pose. The
    // catch trigger is unaffected: it stays off while the ball is in the glove, as before.

    public bool TagSensorReady() { return tagSensor != null && equipped && _ballMode == BallInSocket && _mountValid; }
    public Vector3 TagSensorCenter() { return tagSensor != null ? tagSensor.position : Vector3.zero; }

    // The glove scale does not change the tag region.
    public float TagSensorRadius()
    {
        return tagSensor != null ? tagSensorRadius : 0f;
    }

    public bool IsCatchCollider(Collider other)
    {
        return other != null && other == catchTrigger;
    }

    // ---- Catch volume (owner only) ----
    // A capsule whose base is on the glove-hand controller and whose axis is Mount's local X, the
    // fingertips of the glove as fitted (bone x calibration rotation, the draft while
    // calibrating). The glove scale and the calibration offset never change it.

    // Writes the capsule (authored size x the perk multiplier) to the trigger, with its base
    // hemisphere on the pivot, and publishes the radius. The authored size is read once.
    private void ApplyCatchShape()
    {
        // A pocket-sphere type (catcher's mitt): a sphere on the pocket, the trigger centred on its pivot.
        _catchSphere = TypeHasPocketSphere(_activeType);
        if (catchTrigger == null) return;
        if (_authoredCatchRadius < 0f)
        {
            _authoredCatchRadius = catchTrigger.radius;
            _authoredCatchHeight = catchTrigger.height;
        }
        float radius = CatchRadiusOf(_catchSphere, TypeSphereRadius(_activeType), _authoredCatchRadius, _catchRadiusMultiplier);
        float height = _catchSphere ? 2f * radius : Mathf.Max(_authoredCatchHeight, 2f * _authoredCatchRadius) * _catchRadiusMultiplier;
        catchTrigger.radius = radius;
        catchTrigger.height = height;
        _catchHalfLength = 0.5f * height - radius;
        catchTrigger.center = new Vector3(0f, 0f, _catchHalfLength);
        catchRadius = radius;
    }

    // The catch radius: the type's sphere or the authored capsule, times the Catch Radius perk.
    public static float CatchRadiusOf(bool sphere, float sphereRadius, float capsuleRadius, float multiplier)
    {
        return (sphere ? sphereRadius : capsuleRadius) * multiplier;
    }

    // Publishes the capsule for a controller pose (position and rotation from the tracking data)
    // and the glove's world rotation (Mount).
    public void PlaceCatch(Vector3 position, Quaternion rotation, Quaternion gloveRotation)
    {
        catchHalfAxis = gloveRotation * Vector3.right * _catchHalfLength;
        catchCenter = position + rotation * catchBaseOffset + catchHalfAxis;
    }

    // Owner only, while worn or calibrating: places the capsule on the glove-hand controller.
    // Catching is ready only while worn, not calibrating and with a valid controller pose; an
    // invalid pose keeps the last placement. Mount is not moved while the hand bone pose is
    // invalid, so the axis then keeps the last valid glove direction.
    private void UpdateCatch()
    {
        if (!_isLocalOwner || catchTrigger == null || mount == null) { catchReady = false; return; }
        VRCPlayerApi.TrackingData hand = _owner.GetTrackingData(_activeHand == HandLeft
            ? VRCPlayerApi.TrackingDataType.RightHand : VRCPlayerApi.TrackingDataType.LeftHand);
        Vector3 position = hand.position;
        Quaternion rotation = hand.rotation;
        if (!FieldingMath.ValidPose(position, rotation)) { catchReady = false; return; }
        Quaternion gloveRotation = mount.rotation;
        if (_catchSphere)
        {
            // Centred on the pocket as seen from the hand bone, carried onto the controller.
            if (!_boneKnown) { catchReady = false; return; }
            Vector3 pocket = socket != null ? socket.position : mount.position;
            Vector3 center = PocketSphereCenter(position, pocket, _lastBonePosition);
            catchHalfAxis = Vector3.zero;
            catchCenter = center;
            _catchTransform.SetPositionAndRotation(center, gloveRotation * _catchAxisRotation);
        }
        else
        {
            PlaceCatch(position, rotation, gloveRotation);
            _catchTransform.SetPositionAndRotation(position + rotation * catchBaseOffset, gloveRotation * _catchAxisRotation);
        }
        catchReady = equipped && !_calibrating;
    }

    // The pocket sphere's centre: the controller plus the pocket's offset from the glove-hand bone.
    public static Vector3 PocketSphereCenter(Vector3 controller, Vector3 pocket, Vector3 bone)
    {
        return controller + (pocket - bone);
    }

    // ---- Catch radius modifier (player perks; local, never synced) ----
    // The capsule's authored radius and height times this multiplier; the base stays on the
    // controller, and multiplier 1 is the authored catch. Both catch paths (swept test and
    // trigger) and the debug display follow the trigger.

    public bool SetCatchRadiusMultiplier(float multiplier)
    {
        if (!(multiplier > 0f) || !(multiplier < 100f)) return false;
        if (catchTrigger == null) return false;
        _catchRadiusMultiplier = multiplier;
        ApplyCatchShape();
        return true;
    }

    public float CatchRadiusMultiplier() { return _catchRadiusMultiplier; }

    // Catch radius of this glove at a multiplier, in metres: authored radius x multiplier.
    public float CatchRadiusAt(float multiplier)
    {
        if (catchTrigger == null) return 0f;
        float authored = _authoredCatchRadius >= 0f ? _authoredCatchRadius : catchTrigger.radius;
        return authored * multiplier;
    }

    public void SetListener(GloveLockerBehaviour listener)
    {
        _listener = listener;
    }

    public void SetEquipListener(UdonBehaviour listener)
    {
        _equipListener = listener;
    }

    private void NotifyEquipped()
    {
        if (_equipListener != null) _equipListener.SendCustomEvent("_OnGloveEquippedChanged");
    }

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
        _received = true;
        Initialize();
        if (!_calibrating) UseSyncedFitting();
        ApplyPresentation();
    }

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
        RefreshOwner();
        ApplyPresentation();
    }

    // Presentation is local: visual shown while worn or calibrating; the catch
    // trigger exists only on the owner's client.
    private void ApplyPresentation()
    {
        // The type's visual for the glove hand, unless this client hides it (display settings).
        bool visible = (equipped || _calibrating) && !ViewerHidden();
        GameObject shown = null;
        if (visible)
        {
            // The glove is on the hand other than the throwing hand: a left-handed thrower's is on the right.
            GameObject right = RightVisualOf(_activeType);
            shown = right != null && _activeHand == HandLeft ? right : LeftVisualOf(_activeType);
        }
        if (shown != shownVisual || shownType != _activeType) SwitchVisual(shown);
        ApplyCatchTrigger();
        if (!_isLocalOwner || !equipped || _calibrating) catchReady = false;
        ApplyClosed();
        UpdateCatchVolumeVisual();
    }

    // The trigger is also off while the ball sits in this glove: the ball is then inside
    // it, and the throwing hand's pickup must not compete with it. It follows the glove's
    // ball mode, which every possession change (catch, transfer to the hand, release,
    // reset, abandoned speculation) sets through HoldBall or _ReleaseBall, so no exit event
    // is needed. Turning it back on over a held or resting ball does not catch it again:
    // the Ball accepts a trigger catch only for its own free flight.
    public bool CatchTriggerEnabled()
    {
        return _isLocalOwner && equipped && !_calibrating && _ballMode != BallInSocket;
    }

    private void ApplyCatchTrigger()
    {
        if (catchTrigger != null) catchTrigger.enabled = CatchTriggerEnabled();
    }

    // The catch volume is drawn only for the owner, while the glove is worn or calibrating.
    public bool CatchVolumeVisible()
    {
        return showCatchVolume && _isLocalOwner && (equipped || _calibrating);
    }

    // For a future settings UI; the Inspector field works the same way.
    public void SetCatchVolumeVisible(bool value)
    {
        showCatchVolume = value;
        UpdateCatchVolumeVisual();
    }

    // The visual is a child of the trigger, so it follows the controller through the hierarchy.
    // Only its local fit to the trigger's center, radius and height is written, and only when
    // they change. Nothing runs here while the display is off. A pocket-sphere type shows the sphere.
    private void UpdateCatchVolumeVisual()
    {
        bool show = catchTrigger != null && CatchVolumeVisible();
        bool sphere = show && _catchSphere && catchSphereVisual != null;
        bool capsule = show && !sphere && catchVolumeVisual != null;
        if (capsule != _catchVolumeShown)
        {
            _catchVolumeShown = capsule;
            _catchVolumeRadius = -1f;
            if (catchVolumeVisual != null) catchVolumeVisual.gameObject.SetActive(capsule);
        }
        if (sphere != _catchSphereShown)
        {
            _catchSphereShown = sphere;
            _catchVolumeRadius = -1f;
            if (catchSphereVisual != null) catchSphereVisual.gameObject.SetActive(sphere);
        }
        if (!capsule && !sphere) return;
        float radius = catchTrigger.radius;
        float height = catchTrigger.height;
        if (radius == _catchVolumeRadius && height == _catchVolumeHeight) return;
        _catchVolumeRadius = radius;
        _catchVolumeHeight = height;
        if (sphere)
        {
            float diameter = 2f * radius;
            catchSphereVisual.localPosition = catchTrigger.center;
            catchSphereVisual.localScale = new Vector3(diameter, diameter, diameter);
            return;
        }
        catchVolumeVisual.localPosition = catchTrigger.center;
        catchVolumeVisual.localScale = CatchVolumeLocalScale(radius, height);
    }

    // Unity's capsule mesh is 1 wide and 2 long along its Y (rotated onto the trigger's Z). This
    // scale gives it the trigger's radius and height; its ends are exact for height = 4 radius.
    public static Vector3 CatchVolumeLocalScale(float radius, float height)
    {
        float diameter = 2f * radius;
        return new Vector3(diameter, 0.5f * Mathf.Max(height, diameter), diameter);
    }

    private void ApplyClosed()
    {
        Animator target = _shownAnimator != null ? _shownAnimator : animator;
        if (target == null || string.IsNullOrEmpty(closedParameter)) return;
        if (!target.gameObject.activeInHierarchy) return;
        target.SetBool(closedParameter, _closed);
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
        if (!equipped && !_calibrating && _ballMode == BallNone) return;
        if (!Utilities.IsValid(_owner))
        {
            RefreshOwner();
            if (!Utilities.IsValid(_owner)) { catchReady = false; return; }
        }
        if (equipped || _calibrating || _ballMode == BallInSocket) UpdateMount();
        if (_isLocalOwner && (equipped || _calibrating)) UpdateCatch();
        if (_ball == null) return;
        if (_ballMode == BallInSocket && socket != null) _ball.SetPositionAndRotation(socket.position, socket.rotation);
        else if (_ballMode == BallInRemoteHand) UpdateRemoteHandBall();
    }

    private void UpdateMount()
    {
        if (mount == null) return;
        HumanBodyBones bone = _activeHand == HandLeft ? HumanBodyBones.RightHand : HumanBodyBones.LeftHand;
        Vector3 bonePosition = _owner.GetBonePosition(bone);
        Quaternion boneRotation = _owner.GetBoneRotation(bone);
        bool valid = FieldingMath.ValidPose(bonePosition, boneRotation);
        _mountValid = valid;
        if (valid)
        {
            _lastBonePosition = bonePosition;
            _boneKnown = true;
        }
        if (_calibrating && _handleTransform != null) UpdateCalibration(valid, bonePosition, boneRotation);
        else if (valid) mount.SetPositionAndRotation(bonePosition + boneRotation * _mountPosition, boneRotation * _mountRotation);
        if (_appliedScale != _activeScale)
        {
            _appliedScale = _activeScale;
            mount.localScale = new Vector3(_activeScale, _activeScale, _activeScale);
        }
        // Debug only: picks up the Inspector toggle and trigger edits while the display is on.
        if (showCatchVolume || _catchVolumeShown || _catchSphereShown) UpdateCatchVolumeVisual();
    }

    // While held, the handle owns the glove pose and the draft offset follows it; the
    // glove hand moving does not move the held glove. While free, the handle sits on Mount.
    private void UpdateCalibration(bool valid, Vector3 bonePosition, Quaternion boneRotation)
    {
        bool held = calibrationHandle.IsHeld;
        VRCPlayerApi local = Networking.LocalPlayer;
        if (held && Utilities.IsValid(local) && local.IsUserInVR() &&
            calibrationHandle.currentHand != (_activeHand == HandLeft ? VRC_Pickup.PickupHand.Left : VRC_Pickup.PickupHand.Right))
        {
            calibrationHandle.Drop();
            held = false;
        }
        if (held)
        {
            Vector3 handlePosition = _handleTransform.position;
            Quaternion handleRotation = _handleTransform.rotation;
            mount.SetPositionAndRotation(handlePosition, handleRotation);
            if (valid)
            {
                Quaternion inverse = Quaternion.Inverse(boneRotation);
                Vector3 fullPosition = inverse * (handlePosition - bonePosition);
                Quaternion fullRotation = inverse * handleRotation;
                if (AdjustsBase())
                {
                    _activePosition = fullPosition;
                    _activeRotation = fullRotation;
                }
                else
                {
                    // Another type: only its fine adjustment, in the base glove's frame.
                    Quaternion baseInverse = Quaternion.Inverse(_activeRotation);
                    _activeTypeRotation = baseInverse * fullRotation;
                    _activeTypePosition = (baseInverse * (fullPosition - _activePosition)) / Mathf.Max(_activeScale, 0.01f);
                }
                RecomputeMountOffset();
            }
        }
        else
        {
            if (valid) mount.SetPositionAndRotation(bonePosition + boneRotation * _mountPosition, boneRotation * _mountRotation);
            _handleTransform.SetPositionAndRotation(mount.position, mount.rotation);
        }
        if (held != _handleHeld)
        {
            _handleHeld = held;
            NotifyListener();
        }
    }

    private void UpdateRemoteHandBall()
    {
        HumanBodyBones bone = throwHand == HandLeft ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand;
        Vector3 position = _owner.GetBonePosition(bone);
        Quaternion rotation = _owner.GetBoneRotation(bone);
        if (FieldingMath.ValidPose(position, rotation)) _ball.position = position + rotation * _ballOffset;
    }

    // Called by the Ball. mode is BallInSocket or BallInRemoteHand; offset is in the
    // throwing-hand bone frame for BallInRemoteHand.
    public void HoldBall(Transform ball, int mode, Vector3 offset)
    {
        Initialize();
        _ball = ball;
        _ballMode = ball == null ? BallNone : mode;
        _ballOffset = offset;
        ApplyCatchTrigger();
        SetClosed(_ballMode == BallInSocket);
        NotifyListener();
    }

    public void _ReleaseBall()
    {
        _ball = null;
        _ballMode = BallNone;
        ApplyCatchTrigger();
        SetClosed(false);
        ReapplyAutomatic();
        ApplyResolvedType();
        NotifyListener();
    }

    private void SetClosed(bool closed)
    {
        if (_closed == closed) return;
        _closed = closed;
        ApplyClosed();
    }

    // Manual equipping (the locker). Refused while the automatic equipment is in control.
    public void SetEquipped(bool value)
    {
        if (_autoActive) return;
        ApplyEquipped(value);
    }

    // Unequipping is refused while the ball is in the glove or during calibration (unchanged).
    private bool ApplyEquipped(bool value)
    {
        Initialize();
        if (!_isLocalOwner) return false;
        if (equipped == value) return true;
        if (!value && (_ballMode != BallNone || _calibrating)) return false;
        equipped = value;
        RequestSerialization();
        ApplyPresentation();
        NotifyListener();
        NotifyEquipped();
        return true;
    }

    // ---- Automatic equipment ----

    public bool IsAutomaticEquipment() { return _autoActive; }
    public bool AutomaticEquip() { return _autoEquip; }
    public int AutomaticReason() { return _autoActive ? _autoReason : AutoReasonNone; }
    public bool IsCalibrationAllowed() { return !_autoActive || _autoCalibrationAllowed; }
    // The automatic state is not applied yet (the ball is in the glove, or calibration is open).
    public bool IsAutomaticPending() { return _autoActive && equipped != _autoEquip; }

    // active false gives control back to the manual paths and leaves the glove as it is. A
    // calibration open when it is no longer allowed is cancelled (the saved fitting is kept).
    // role is the fielding role of a fielder of the defense (its glove types), else NoRole.
    public void SetAutomaticEquipment(bool active, bool equip, bool calibrationAllowed, int reason, int role)
    {
        Initialize();
        if (!_isLocalOwner) return;
        int autoRole = active && ValidFieldingRole(role) ? role : NoRole;
        if (_autoActive == active && _autoEquip == equip && _autoCalibrationAllowed == calibrationAllowed
            && _autoReason == (active ? reason : AutoReasonNone) && _autoRole == autoRole
            && (!active || equipped == equip) && !IsTypePending()) return;
        _autoActive = active;
        _autoEquip = equip;
        _autoCalibrationAllowed = calibrationAllowed;
        _autoReason = active ? reason : AutoReasonNone;
        _autoRole = autoRole;
        if (active && _calibrating && !calibrationAllowed) EndCalibration();
        ReapplyAutomatic();
        ApplyResolvedType();
        NotifyListener();
    }

    // Applies the automatic state if it can be now; otherwise it waits for _ReleaseBall or the end
    // of calibration, which call this again.
    private void ReapplyAutomatic()
    {
        if (!_autoActive || equipped == _autoEquip) return;
        ApplyEquipped(_autoEquip);
    }

    public bool _BeginCalibration()
    {
        Initialize();
        if (!_isLocalOwner || _calibrating || _ballMode != BallNone) return false;
        if (_autoActive && !_autoCalibrationAllowed) return false;
        bool wasEquipped = equipped;
        if (!equipped)
        {
            equipped = true;
            RequestSerialization();
        }
        _calibrating = true;
        _handleHeld = false;
        UseSyncedFitting();
        if (calibrationHandle != null)
        {
            calibrationHandle.gameObject.SetActive(true);
            calibrationHandle.pickupable = true;
        }
        ApplyPresentation();
        NotifyListener();
        if (!wasEquipped) NotifyEquipped();
        return true;
    }

    // Switching hands starts the new hand from the defaults: bone frames of the two
    // hands are not mirror images on every avatar.
    // The hand belongs to the base fitting: it changes only while adjusting the base glove.
    public void SetDraftThrowHand(int hand)
    {
        if (!_calibrating || !AdjustsBase() || !ValidHand(hand) || hand == _activeHand) return;
        DropHandle();
        _activeHand = hand;
        _activePosition = defaultOffsetPosition;
        _activeRotation = Quaternion.Euler(defaultOffsetEuler);
        RecomputeMountOffset();
        ApplyPresentation();
        NotifyListener();
    }

    // The size is one value shared by every type, and any worn type can change it: a fielder whose
    // role allows only a mitt could not reach the base glove to change it.
    public void StepDraftScale(int direction)
    {
        if (!_calibrating) return;
        _activeScale = FieldingMath.StepScale(_activeScale, direction, scaleStep, minScale, maxScale);
        RecomputeMountOffset();
        NotifyListener();
    }

    public bool _ConfirmCalibration()
    {
        if (!CommitDraft()) return false;
        SaveFitting();
        return true;
    }

    // Validates and sends the draft, then leaves calibration. PlayerData is written by the caller.
    private bool CommitDraft()
    {
        if (!_calibrating || !_isLocalOwner || !DraftValid()) return false;
        throwHand = _activeHand;
        offsetPosition = _activePosition;
        offsetRotation = Normalize(_activeRotation);
        gloveScale = _activeScale;
        typeOffsetPosition = _activeTypePosition;
        typeOffsetRotation = Normalize(_activeTypeRotation);
        RequestSerialization();
        EndCalibration();
        return true;
    }

#if VVBC_PROFILING
    public void _CancelCalibration()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_CancelCalibration();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_CancelCalibration()
#else
    public void _CancelCalibration()
#endif
    {
        if (!_calibrating) return;
        EndCalibration();
    }

    private void EndCalibration()
    {
        DropHandle();
        _calibrating = false;
        _handleHeld = false;
        if (calibrationHandle != null)
        {
            calibrationHandle.pickupable = false;
            calibrationHandle.gameObject.SetActive(false);
        }
        UseSyncedFitting();
        ApplyPresentation();
        ReapplyAutomatic();
        ApplyResolvedType();
        NotifyListener();
    }

    private void DropHandle()
    {
        if (calibrationHandle != null && calibrationHandle.IsHeld) calibrationHandle.Drop();
    }

    private void UseSyncedFitting()
    {
        _activeHand = ValidHand(throwHand) ? throwHand : HandRight;
        _activePosition = offsetPosition;
        _activeRotation = FieldingMath.ValidRotation(offsetRotation) ? offsetRotation : Quaternion.identity;
        _activeScale = gloveScale;
        _activeType = ClampType(gloveType);
        wornType = _activeType;
        wornTypeName = TypeName(_activeType);
        _activeTypePosition = typeOffsetPosition;
        _activeTypeRotation = FieldingMath.ValidRotation(typeOffsetRotation) ? typeOffsetRotation : Quaternion.identity;
        RecomputeMountOffset();
        ApplyTypeShape();
    }

    private void SaveFitting()
    {
        PlayerData.SetInt(KeyHand, throwHand);
        PlayerData.SetVector3(KeyPosition, offsetPosition);
        PlayerData.SetQuaternion(KeyRotation, offsetRotation);
        PlayerData.SetFloat(KeyScale, gloveScale);
        SaveTypeOffset();
    }

#if VVBC_PROFILING
    public override void OnPlayerRestored(VRCPlayerApi player)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_OnPlayerRestored(player);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_OnPlayerRestored(VRCPlayerApi player)
#else
    public override void OnPlayerRestored(VRCPlayerApi player)
#endif
    {
        if (!Utilities.IsValid(player) || !player.isLocal) return;
        Initialize();
        if (!_isLocalOwner) return;
        RestoreTypeChoices(player);
        int hand = throwHand;
        Vector3 position = offsetPosition;
        Quaternion rotation = offsetRotation;
        float scale = gloveScale;
        bool found = false;
        if (PlayerData.TryGetInt(player, KeyHand, out int storedHand)) { hand = storedHand; found = true; }
        if (PlayerData.TryGetVector3(player, KeyPosition, out Vector3 storedPosition)) { position = storedPosition; found = true; }
        if (PlayerData.TryGetQuaternion(player, KeyRotation, out Quaternion storedRotation)) { rotation = storedRotation; found = true; }
        if (PlayerData.TryGetFloat(player, KeyScale, out float storedScale)) { scale = storedScale; found = true; }
        if (found && !RestoreFitting(hand, position, rotation, scale))
            Debug.LogWarning("Glove: ignored a stored fitting outside the calibration limits");
        ReloadWornType();
        NotifyListener();
    }

    // Applies a restored fitting; sends it only when it differs from the current one.
    public bool RestoreFitting(int hand, Vector3 position, Quaternion rotation, float scale)
    {
        if (!ValidHand(hand) || !FieldingMath.ValidRotation(rotation) ||
            !FieldingMath.FittingValid(position, scale, maxOffsetDistance, minScale, maxScale)) return false;
        rotation = Normalize(rotation);
        if (hand == throwHand && position == offsetPosition && rotation == offsetRotation && scale == gloveScale) return true;
        throwHand = hand;
        offsetPosition = position;
        offsetRotation = rotation;
        gloveScale = scale;
        RequestSerialization();
        if (!_calibrating)
        {
            UseSyncedFitting();
            ApplyPresentation();
        }
        NotifyListener();
        return true;
    }

    private void NotifyListener()
    {
        if (_listener != null) _listener.OnGloveChanged();
    }

    private bool ValidHand(int hand)
    {
        return hand == HandLeft || hand == HandRight;
    }

    private Quaternion Normalize(Quaternion rotation)
    {
        float length = Mathf.Sqrt(rotation.x * rotation.x + rotation.y * rotation.y + rotation.z * rotation.z + rotation.w * rotation.w);
        if (!(length > 0.000001f)) return Quaternion.identity;
        return new Quaternion(rotation.x / length, rotation.y / length, rotation.z / length, rotation.w / length);
    }
}
