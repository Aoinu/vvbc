using TMPro;
using Tsukimi;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.Udon;
using VRC.Udon.Common;

// Local-only aim markers and release computation. Its GameObject is active only while
// the local player holds the ball in the throwing hand, and while the optional release
// feedback is shown; the Ball activates it and calls BeginHold, reads the release values
// once, and calls EndHold, after which it deactivates itself. While the glove hand's Grip is held
// (VR only) it offers the players who wear a glove instead of the fixed targets
// (docs/development/fielding-system.md#player-targets).
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class ThrowAimBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "ThrowAimBehaviour", "none" };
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
    public const int NoTarget = -1;
    // releaseReach values (see FieldingMath.SolveLaunchElevation).
    public const int ReachNoTarget = FieldingMath.ReachNoTarget;
    public const int ReachExact = FieldingMath.ReachExact;
    public const int ReachShortAtLimit = FieldingMath.ReachShortAtLimit;
    public const int ReachHighAtLimit = FieldingMath.ReachHighAtLimit;
    public const int ReachApproximate = FieldingMath.ReachApproximate;
    private const int Capacity = 16;

    [Header("Targets")]
    [Tooltip("Throw targets: one TargetBehaviour per target (on the target's own object, for example Targets/FirstBase), holding its point, marker and selection settings. Any number (bases, relay points). An empty entry is skipped. Read once, at the first hold.")]
    public TargetBehaviour[] targets = new TargetBehaviour[0];

    [Header("Player Targets")]
    [Tooltip("Marker Root template of a player target (Reticle and Label children), inactive, under Tracker. Copied locally when more players wear a glove than copies exist; the copies are reused and never synced. Empty: player targets are selectable but show no marker.")]
    public Transform receiverMarkerTemplate;
    [Tooltip("Reticle colour of the player targets.")]
    public Color receiverMarkerColor = new Color(0.2f, 0.85f, 1f, 0.95f);
    [Tooltip("Set only for the tutorial's own ThrowAim (docs/development/tutorial.md): the feet of the partner, who is then the one player target instead of the players in the world.")]
    public Transform partner;
    // Names the defense's catcher, who is not offered in pitcher mode. Set by CatcherAdapterBehaviour
    // at its Start; unset: nobody is left out.
    [HideInInspector] public CatcherSourceBehaviour catcherSource;

    // Throw balance values (docs/development/config-system.md#fielding-settings): read from the
    // scene's VVBCConfigRoot at the first hold (LoadConfig); these initializers are the package
    // defaults, kept when the scene has no root.
    // Aim markers: distance from the eye point (m), largest elevation (deg), gain on the no-drag
    // elevation, and its reference speed (km/h).
    private float aimDistance = 1.5f;
    private float maxAimElevation = 30f;
    private float aimElevationGain = 1.5f;
    private float referenceSpeedKmh = 110f;
    // Throw speed (km/h) at or below the slow arm speed and at or above the fast one (m/s); the
    // top is replaced by the thrower's Ball Speed perk when one is given.
    private float minThrowSpeedKmh = 90f;
    private float maxThrowSpeedKmh = 120f;
    private float slowArmSpeed = 5f;
    private float fastArmSpeed = 20f;
    // Below this corrected arm speed (m/s) a measured release is not a throw: the ball leaves
    // with the arm's own velocity (docs/development/fielding-system.md#release).
    private float minThrowArmSpeed = 2.5f;
    // Largest launch elevation and depression (deg), and the throw's backspin (rpm).
    private float maxLaunchElevation = 30f;
    private float throwSpinRpm = 1500f;
    // Control error: arm-ray miss (m) giving the smallest and the largest cone (deg).
    private float perfectAimRadius = 0.15f;
    private float wildAimRadius = 1f;
    private float minErrorDegrees = 0f;
    private float maxErrorDegrees = 0f;
    // Arm tracking: the longest sample gap still joined into one motion (s), and the corrected
    // arm speed below which the aim ray uses the head direction (m/s).
    private float maxSampleGapSeconds = 0.1f;
    private float minDirectionSpeed = 1f;
    // Player targets: height of the aimed point above the receiver's feet (m).
    private float receiverHeight = 1.5f;
    private bool _configLoaded;
    private const string ConfigRootName = "VVBCConfigRoot";

    [Header("Release Feedback (debug, local only)")]
    [Tooltip("After each release, show the input aim point, the selected target, the final launch direction and the solver result. Local, not synced. Default off.")]
    public bool showReleaseFeedback = false;
    [Tooltip("How long the release feedback stays visible, in seconds. Default 3.")]
    public float releaseFeedbackSeconds = 3f;
    [Tooltip("Marker placed where the arm (input) ray crossed the marker sphere. Inactive until shown.")]
    public Transform aimPointMarker;
    [Tooltip("Marker placed where the final launch direction crosses the marker sphere. Inactive until shown.")]
    public Transform launchDirectionMarker;
    [Tooltip("Highlight placed on the selected target's marker. Inactive until shown.")]
    public Transform selectedHighlight;
    [Tooltip("Text naming the selected target and the aim errors.")]
    public Text feedbackLabel;
    [Tooltip("Transform moved next to the feedback and turned toward the player (the label's world-space canvas).")]
    public Transform feedbackLabelRoot;

    // Release result, read once by the Ball.
    // True for a throw; false for a drop in place (corrected arm speed below minThrowArmSpeed).
    [HideInInspector] public bool releaseThrown = true;
    [HideInInspector] public int selectedTarget = NoTarget;
    [HideInInspector] public Vector3 releaseVelocity;
    [HideInInspector] public Vector3 releaseSpin;
    // Perpendicular distance from the arm ray to the selected marker; drives the control error.
    [HideInInspector] public float releaseMiss;
    // The corrected arm speed (player movement removed), m/s.
    [HideInInspector] public float releaseArmSpeed;
    // The releasing player's throw speed limit (km/h) from the Ball Speed perk, given by the Ball
    // for each throw; 0 or less: maxThrowSpeedKmh (no perk system).
    [HideInInspector] public float perkMaxThrowSpeedKmh;
    // The limits the last throw used, km/h.
    [HideInInspector] public float releaseMinSpeedKmh, releaseMaxSpeedKmh;
    // Where the arm ray left the marker sphere (centre: the marker origin, radius: aimDistance).
    // Recorded for feedback only; it never affects the throw.
    [HideInInspector] public bool releaseAimValid;
    [HideInInspector] public Vector3 releaseAimPoint;
    // Distance on that sphere from the aim point to the selected marker; -1 without a crossing or a target.
    [HideInInspector] public float releaseAimError = -1f;
    // Where the final launch velocity (target choice, elevation and control error applied)
    // leaves the same sphere. A direction, not where the curved flight arrives.
    [HideInInspector] public bool releaseDirectionValid;
    [HideInInspector] public Vector3 releaseDirectionPoint;
    // Elevation solver result for the selected target (before the control error).
    [HideInInspector] public int releaseReach = ReachNoTarget;
    [HideInInspector] public float releaseDistance;
    [HideInInspector] public float releaseElevation;
    [HideInInspector] public float releasePredictedHeight;
    [HideInInspector] public float releaseHeightError;
    [HideInInspector] public int releaseSolverEvaluations;

    private readonly double[] _times = new double[Capacity];
    private readonly Vector3[] _positions = new Vector3[Capacity];
    // The player's own velocity (VRCPlayerApi.GetVelocity) at each sample, same ring index.
    private readonly Vector3[] _frameVelocities = new Vector3[Capacity];
    // { next, count } of the ring above (FieldingMath.Motion*): throwing-controller positions.
    private readonly int[] _sampleState = new int[FieldingMath.MotionStateLength];
    private Transform _ball;
    // The hand holding the ball (GloveBehaviour.HandLeft / HandRight); its controller is sampled.
    private int _hand = GloveBehaviour.HandRight;
    private float _eyeHeight = 1.5f;
    private Vector3 _origin;
    private bool _hasOrigin;
    // Per-target runtime data, read from targets once (EnsureTargets), so no call into a
    // TargetBehaviour is made per frame.
    private int _targetCount = -1;
    private Transform[] _targetPoints = new Transform[0];
    private Transform[] _markers = new Transform[0];
    private string[] _targetNames = new string[0];
    private bool[] _allowDuringPitcherMode = new bool[0];
    private Vector3[] _markerPositions = new Vector3[0];
    private Vector3[] _markerDirections = new Vector3[0];
    private Vector3[] _targetPositions = new Vector3[0];
    // A target exists (Target Point set, enabled, valid range) and its position is known.
    private bool[] _targetPresent = new bool[0];
    // Shown and selectable: present, allowed in the current mode and inside its distance
    // range. One flag for both, so a hidden target can never be chosen.
    private bool[] _markerValid = new bool[0];
    // Enabled with a valid distance range (the mode is applied separately).
    private bool[] _targetUsable = new bool[0];
    private float[] _minDistanceSquared = new float[0];
    private float[] _maxDistanceSquared = new float[0];
    private bool _feedbackVisible;
    private float _feedbackHideTime;
    // Local pitcher mode, set by the Ball from its mound; not synced. A change marks the
    // markers stale so they are placed again even if the eye point did not move.
    private bool _pitcherMode;
    private bool _markersStale;
    // Player mode: the glove hand's Grip is held (InputGrab, VR only, while the ball is in the
    // throwing hand), or not held when invertTargetMode is on. Local, not synced; off at every
    // release; at every VR hold set from the glove hand's grip axis (BeginHold), off on desktop.
    private bool _vr;
    private bool _playerMode;
    // The local player's fielding settings (FieldingPlayerSettingsBehaviour writes them; not synced).
    // invertTargetMode: the grip aims at the fixed targets and no grip at the players (VR only).
    // triggerReleaseDisabled: the Ball does not release on Pickup Use (VR only; read by the Ball).
    [HideInInspector] public bool invertTargetMode;
    [HideInInspector] public bool triggerReleaseDisabled;
    // The receivers are listed again (CollectReceivers) at the next placement.
    private bool _receiversStale;
    // Receivers: other players who wore a glove when player mode started. Selection indices of
    // receiver j are TargetCount() + j.
    private int _receiverCount;
    private int _catcherId;
    private int[] _receiverIds = new int[0];
    private VRCPlayerApi[] _receiverPlayers = new VRCPlayerApi[0];
    private GloveBehaviour[] _receiverGloves = new GloveBehaviour[0];
    private string[] _receiverNames = new string[0];
    private Vector3[] _receiverPositions = new Vector3[0];
    private Vector3[] _receiverPlacedPositions = new Vector3[0];
    private Vector3[] _receiverMarkerPositions = new Vector3[0];
    private Vector3[] _receiverMarkerDirections = new Vector3[0];
    // Present: still here and still wearing the glove. Valid: present, allowed in the mode and
    // far enough to have a direction; shown and selectable, as _markerValid for fixed targets.
    private bool[] _receiverPresent = new bool[0];
    private bool[] _receiverValid = new bool[0];
    // Local copies of receiverMarkerTemplate, kept and reused.
    private int _receiverMarkerCount;
    private Transform[] _receiverMarkers = new Transform[0];
    private TextMeshPro[] _receiverLabels = new TextMeshPro[0];
    private const float MinReceiverDistance = 1f;
    // A receiver who moved more than 5 cm since the markers were placed places them again.
    private const float ReceiverMoveSquared = 0.0025f;

    // Called by the Ball before each hold, whenever its mound enters or leaves pitcher mode
    // during a hold, and before each release.
    // The throw's top speed: the perk's limit when one is given (its absolute design value, not a
    // ratio of the Inspector's), else the Inspector maximum. Non-finite or non-positive: none.
    public static float ThrowMaxSpeedKmh(float inspectorMax, float perkMax)
    {
        return perkMax > 0f && perkMax < 1000f ? perkMax : inspectorMax;
    }

    public void SetPitcherMode(bool pitcherMode)
    {
        if (pitcherMode == _pitcherMode) return;
        _pitcherMode = pitcherMode;
        _markersStale = true;
    }

    public bool PitcherMode() { return _pitcherMode; }

    // hand is the throwing hand holding the ball: the arm motion is read from its controller
    // (VRChat tracking data), never from the ball's Transform.
    public void BeginHold(Transform ball, int hand)
    {
        LoadConfig();
        HideReleaseFeedback();
        EnsureTargets();
        _ball = ball;
        _hand = hand;
        _playerMode = false;
        _receiversStale = false;
        ResetSamples();
        _hasOrigin = false;
        VRCPlayerApi player = Networking.LocalPlayer;
        _vr = false;
        if (Utilities.IsValid(player))
        {
            _vr = player.IsUserInVR();
            float height = player.GetTrackingData(VRCPlayerApi.TrackingDataType.Head).position.y - player.GetPosition().y;
            _eyeHeight = height > 0.3f && height < 3f ? height : 1.5f;
        }
        if (_vr) ApplyGloveGripAtHold(Input.GetAxisRaw(hand == GloveBehaviour.HandLeft ? RightGripAxis : LeftGripAxis));
        UpdateMarkers();
    }

    // The glove hand's grip axis is read once, when the ball enters the throwing hand, because a
    // Grip pressed earlier (for example while catching) sent its InputGrab to the inactive object.
    // Later presses and releases arrive as InputGrab. The threshold is high: a grip VRChat did not
    // count as held would send no release, and the mode would stay until the next press.
    private const string LeftGripAxis = "Oculus_CrossPlatform_PrimaryHandTrigger";
    private const string RightGripAxis = "Oculus_CrossPlatform_SecondaryHandTrigger";
    private const float GripHeldAxis = 0.75f;

    // gloveAxis: the glove hand's grip axis (0..1) at the start of a VR hold.
    private void ApplyGloveGripAtHold(float gloveAxis)
    {
        ApplyGloveGrip(gloveAxis >= GripHeldAxis, _hand == GloveBehaviour.HandLeft ? GloveBehaviour.HandRight : GloveBehaviour.HandLeft);
    }

    // The aim stops; the object stays active only while release feedback is shown.
    public void EndHold()
    {
        _ball = null;
        _playerMode = false;
        if (!_feedbackVisible) gameObject.SetActive(false);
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
        if (_ball == null) return;
        SampleController(Time.timeAsDouble);
        UpdateMarkers();
    }

    // The glove hand's Grip switches player mode while the ball is in the throwing hand. The
    // object is active only then; a grip already held when the ball was taken is read at BeginHold.
#if VVBC_PROFILING
    public override void InputGrab(bool value, UdonInputEventArgs args)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_InputGrab(value, args);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_InputGrab(bool value, UdonInputEventArgs args)
#else
    public override void InputGrab(bool value, UdonInputEventArgs args)
#endif
    {
        ApplyGloveGrip(value, args.handType == HandType.LEFT ? GloveBehaviour.HandLeft : GloveBehaviour.HandRight);
    }

    // hand: GloveBehaviour.HandLeft / HandRight. Only the hand that does not hold the ball counts,
    // only in VR and only during a hold. The markers change at the next placement. Inverted, the
    // grip held means the fixed targets.
    public void ApplyGloveGrip(bool down, int hand)
    {
        if (_ball == null || !_vr || hand == _hand) return;
        bool playerMode = down != invertTargetMode;
        if (playerMode == _playerMode) return;
        _playerMode = playerMode;
        _markersStale = true;
        if (playerMode) _receiversStale = true;
    }

    public bool PlayerMode() { return _playerMode; }

    private void UpdateMarkers()
    {
        VRCPlayerApi player = Networking.LocalPlayer;
        if (!Utilities.IsValid(player)) return;
        PlaceMarkers(player.GetPosition() + Vector3.up * _eyeHeight, false);
    }

    // Brings markers, target positions and distance culling up to date immediately before a release.
    public void RefreshMarkers()
    {
        VRCPlayerApi player = Networking.LocalPlayer;
        if (!Utilities.IsValid(player)) return;
        PlaceMarkers(player.GetPosition() + Vector3.up * _eyeHeight, true);
    }

    // Recomputed only when the eye point moved more than 2 cm, a mode changed or, in player mode,
    // a receiver moved more than 5 cm, left or took the glove off.
    public void PlaceMarkers(Vector3 origin, bool force)
    {
        bool receiversChanged = false;
        if (_playerMode)
        {
            if (_receiversStale) CollectReceivers();
            receiversChanged = ReadReceiverPositions();
        }
        if (!force && !_markersStale && !receiversChanged && _hasOrigin && (origin - _origin).sqrMagnitude < 0.0004f) return;
        EnsureTargets();
        ReadTargetPositions();
        PlaceMarkersAt(origin);
    }

    // Reads the targets' settings into the per-target data, validates them and applies the
    // label texts and reticle colours. Runs once; the array is not resized while playing. A
    // missing (null) array is read as empty, so an incomplete setup still throws without targets.
    public void EnsureTargets()
    {
        int count = targets != null ? targets.Length : 0;
        if (count == _targetCount) return;
        if (targets == null) targets = new TargetBehaviour[0];
        AllocateTargets(count);
        MaterialPropertyBlock block = null;
        for (int i = 0; i < count; i++)
        {
            TargetBehaviour target = targets[i];
            if (target == null)
            {
                ConfigureTarget(i, null, "", null, false, false, 0f, 0f);
                continue;
            }
            ConfigureTarget(i, target.targetPoint, target.displayName, target.marker, target.targetEnabled,
                target.allowDuringPitcherMode, target.minDistance, target.maxDistance);
            TextMeshPro label = target.labelText;
            if (label != null) label.text = _targetNames[i];
            MeshRenderer reticle = target.reticleRenderer;
            if (reticle != null)
            {
                if (block == null) block = new MaterialPropertyBlock();
                block.SetColor("_Color", target.markerColor);
                reticle.SetPropertyBlock(block);
            }
        }
    }

    private void AllocateTargets(int count)
    {
        _targetCount = count;
        _targetPoints = new Transform[count];
        _markers = new Transform[count];
        _targetNames = new string[count];
        _allowDuringPitcherMode = new bool[count];
        _markerPositions = new Vector3[count];
        _markerDirections = new Vector3[count];
        _targetPositions = new Vector3[count];
        _targetPresent = new bool[count];
        _markerValid = new bool[count];
        _targetUsable = new bool[count];
        _minDistanceSquared = new float[count];
        _maxDistanceSquared = new float[count];
        _markersStale = true;
    }

    // One target's settings. An invalid distance range disables it with a warning; an empty
    // entry or Target Point is skipped.
    private void ConfigureTarget(int index, Transform point, string displayName, Transform marker, bool enabled,
        bool allowDuringPitcherMode, float rawMin, float rawMax)
    {
        float min = DistanceLimit(rawMin);
        float max = DistanceLimit(rawMax);
        if (min != rawMin || max != rawMax)
            Debug.LogWarning("ThrowAim: target " + index + " has a negative or invalid distance; it is treated as no limit.");
        if (!DistanceRangeValid(min, max))
        {
            Debug.LogWarning("ThrowAim: target " + index + " has maxDistance below minDistance; it is disabled.");
            enabled = false;
        }
        _targetPoints[index] = point;
        _markers[index] = marker;
        _targetNames[index] = !string.IsNullOrEmpty(displayName) ? displayName : point != null ? point.name : "Target" + index;
        _targetUsable[index] = enabled;
        _allowDuringPitcherMode[index] = allowDuringPitcherMode;
        _minDistanceSquared[index] = min * min;
        _maxDistanceSquared[index] = max > 0f ? max * max : -1f;
    }

    // Whether a present target may be shown and chosen in the current mode.
    private bool TargetAllowed(int index)
    {
        return _targetPresent[index] && FieldingMath.TargetUsable(_targetUsable[index], _allowDuringPitcherMode[index], _pitcherMode);
    }

    // A distance limit in metres; 0 means none, and a negative or non-finite value is read as 0.
    public static float DistanceLimit(float value)
    {
        return value > 0f && FieldingMath.Finite(value) ? value : 0f;
    }

    // Both limits set and the maximum below the minimum: no distance can satisfy them.
    public static bool DistanceRangeValid(float min, float max)
    {
        return !(max > 0f && max < min);
    }

    // Target position acquisition, kept apart from culling and selection: fixed targets are
    // read from their Target Points.
    private void ReadTargetPositions()
    {
        for (int i = 0; i < _targetCount; i++)
        {
            Transform target = _targetPoints[i];
            bool present = _targetUsable[i] && target != null;
            _targetPresent[i] = present;
            if (present) _targetPositions[i] = target.position;
        }
    }

    // Mode and distance culling, marker placement and marker visibility from the known target
    // positions. Fixed targets are offered outside player mode, receivers in it.
    public void PlaceMarkersAt(Vector3 origin)
    {
        _origin = origin;
        _hasOrigin = true;
        _markersStale = false;
        float referenceSpeed = referenceSpeedKmh / 3.6f;
        for (int i = 0; i < _targetCount; i++)
        {
            bool valid = false;
            if (!_playerMode && TargetAllowed(i))
            {
                Vector3 horizontal = _targetPositions[i] - origin;
                horizontal.y = 0f;
                float distanceSquared = horizontal.sqrMagnitude;
                valid = distanceSquared >= _minDistanceSquared[i] &&
                    (_maxDistanceSquared[i] < 0f || distanceSquared <= _maxDistanceSquared[i]);
                if (valid)
                {
                    float elevation = FieldingMath.AimElevationDegrees(Mathf.Sqrt(distanceSquared), referenceSpeed, aimElevationGain, maxAimElevation);
                    _markerDirections[i] = FieldingMath.LaunchDirection(horizontal, elevation, 0f);
                    _markerPositions[i] = origin + _markerDirections[i] * aimDistance;
                }
            }
            _markerValid[i] = valid;
            Transform marker = _markers[i];
            if (marker == null) continue;
            if (marker.gameObject.activeSelf != valid) marker.gameObject.SetActive(valid);
            if (!valid) continue;
            // The marker's +Z points away from the eye point. A Quad's visible face and TextMeshPro's
            // readable side both look along -Z, so they face the thrower unmirrored, and the reticle
            // material keeps back-face culling. The unit direction is never zero, whatever aimDistance.
            marker.SetPositionAndRotation(_markerPositions[i], Quaternion.LookRotation(_markerDirections[i], Vector3.up));
        }
        PlaceReceiverMarkersAt(origin, referenceSpeed);
    }

    private void PlaceReceiverMarkersAt(Vector3 origin, float referenceSpeed)
    {
        for (int j = 0; j < _receiverCount; j++)
        {
            bool valid = false;
            if (_playerMode && ReceiverAllowed(j))
            {
                Vector3 horizontal = _receiverPositions[j] - origin;
                horizontal.y = 0f;
                float distanceSquared = horizontal.sqrMagnitude;
                valid = distanceSquared >= MinReceiverDistance * MinReceiverDistance;
                if (valid)
                {
                    float elevation = FieldingMath.AimElevationDegrees(Mathf.Sqrt(distanceSquared), referenceSpeed, aimElevationGain, maxAimElevation);
                    _receiverMarkerDirections[j] = FieldingMath.LaunchDirection(horizontal, elevation, 0f);
                    _receiverMarkerPositions[j] = origin + _receiverMarkerDirections[j] * aimDistance;
                }
            }
            _receiverValid[j] = valid;
            _receiverPlacedPositions[j] = _receiverPositions[j];
        }
        for (int m = 0; m < _receiverMarkerCount; m++)
        {
            bool shown = m < _receiverCount && _receiverValid[m];
            Transform marker = _receiverMarkers[m];
            if (marker == null) continue;
            if (marker.gameObject.activeSelf != shown) marker.gameObject.SetActive(shown);
            if (shown) marker.SetPositionAndRotation(_receiverMarkerPositions[m], Quaternion.LookRotation(_receiverMarkerDirections[m], Vector3.up));
        }
    }

    // A present receiver may be shown and chosen, except the defense's catcher in pitcher mode.
    private bool ReceiverAllowed(int j)
    {
        return _receiverPresent[j] && !(_pitcherMode && _catcherId > 0 && _receiverIds[j] == _catcherId);
    }

    // Lists the other players who wear a glove now, once each time player mode starts, and asks
    // the catcher source once. Players who put a glove on later are listed at the next grip.
    private void CollectReceivers()
    {
        _receiversStale = false;
        if (partner != null)
        {
            _catcherId = 0;
            EnsureReceiverCapacity(1);
            _receiverIds[0] = 0;
            _receiverNames[0] = "";
            _receiverPresent[0] = false;
            _receiverCount = 1;
            EnsureReceiverMarkers(1);
            if (_receiverMarkerCount > 0 && _receiverLabels[0] != null) _receiverLabels[0].text = "";
            return;
        }
        _catcherId = catcherSource != null ? catcherSource.CatcherPlayerId() : 0;
        int total = VRCPlayerApi.GetPlayerCount();
        VRCPlayerApi[] players = VRCPlayerApi.GetPlayers(new VRCPlayerApi[total > 0 ? total : 1]);
        EnsureReceiverCapacity(players.Length);
        int count = 0;
        for (int i = 0; i < players.Length; i++)
        {
            VRCPlayerApi player = players[i];
            if (!Utilities.IsValid(player) || player.isLocal) continue;
            GloveBehaviour glove = GloveOf(player);
            if (glove == null || !glove.equipped) continue;
            _receiverIds[count] = player.playerId;
            _receiverPlayers[count] = player;
            _receiverGloves[count] = glove;
            _receiverNames[count] = player.displayName;
            _receiverPresent[count] = false;
            count++;
        }
        _receiverCount = count;
        EnsureReceiverMarkers(count);
        for (int j = 0; j < count && j < _receiverMarkerCount; j++)
            if (_receiverLabels[j] != null) _receiverLabels[j].text = _receiverNames[j];
    }

    // The player's glove, found through their PlayerObjects as the Ball finds it.
    private GloveBehaviour GloveOf(VRCPlayerApi player)
    {
        GameObject[] objects = Networking.GetPlayerObjects(player);
        if (objects == null) return null;
        for (int i = 0; i < objects.Length; i++)
        {
            if (objects[i] == null) continue;
            GloveBehaviour glove = objects[i].GetComponentInChildren<GloveBehaviour>(true);
            if (glove != null) return glove;
        }
        return null;
    }

    // The receivers' aimed points (feet + receiverHeight), read each placement. True when one
    // moved more than 5 cm since the markers were placed, left, or took the glove off.
    private bool ReadReceiverPositions()
    {
        bool changed = false;
        for (int j = 0; j < _receiverCount; j++)
        {
            VRCPlayerApi player = _receiverPlayers[j];
            GloveBehaviour glove = _receiverGloves[j];
            bool present = partner != null || Utilities.IsValid(player) && glove != null && glove.equipped;
            if (present)
            {
                Vector3 position = (partner != null ? partner.position : player.GetPosition()) + Vector3.up * receiverHeight;
                _receiverPositions[j] = position;
                if ((position - _receiverPlacedPositions[j]).sqrMagnitude > ReceiverMoveSquared) changed = true;
            }
            if (present != _receiverPresent[j]) changed = true;
            _receiverPresent[j] = present;
        }
        return changed;
    }

    // The receiver arrays hold at least `count` entries; they are refilled at every listing.
    private void EnsureReceiverCapacity(int count)
    {
        if (_receiverIds.Length >= count) return;
        _receiverIds = new int[count];
        _receiverPlayers = new VRCPlayerApi[count];
        _receiverGloves = new GloveBehaviour[count];
        _receiverNames = new string[count];
        _receiverPositions = new Vector3[count];
        _receiverPlacedPositions = new Vector3[count];
        _receiverMarkerPositions = new Vector3[count];
        _receiverMarkerDirections = new Vector3[count];
        _receiverPresent = new bool[count];
        _receiverValid = new bool[count];
    }

    // Copies the template until `count` markers exist. Copies are made once and reused; the
    // reticle colour is set on each copy (a property block is not copied).
    private void EnsureReceiverMarkers(int count)
    {
        if (receiverMarkerTemplate == null || _receiverMarkerCount >= count) return;
        if (_receiverMarkers.Length < count)
        {
            Transform[] markers = new Transform[count];
            TextMeshPro[] labels = new TextMeshPro[count];
            for (int m = 0; m < _receiverMarkerCount; m++)
            {
                markers[m] = _receiverMarkers[m];
                labels[m] = _receiverLabels[m];
            }
            _receiverMarkers = markers;
            _receiverLabels = labels;
        }
        MaterialPropertyBlock block = new MaterialPropertyBlock();
        block.SetColor("_Color", receiverMarkerColor);
        while (_receiverMarkerCount < count)
        {
            GameObject copy = Object.Instantiate(receiverMarkerTemplate.gameObject);
            Transform marker = copy.transform;
            marker.SetParent(receiverMarkerTemplate.parent, false);
            copy.name = "PlayerMarker" + (_receiverMarkerCount + 1);
            copy.SetActive(false);
            Transform reticle = marker.Find("Reticle");
            if (reticle != null)
            {
                MeshRenderer renderer = reticle.GetComponent<MeshRenderer>();
                if (renderer != null) renderer.SetPropertyBlock(block);
            }
            _receiverMarkers[_receiverMarkerCount] = marker;
            _receiverLabels[_receiverMarkerCount] = copy.GetComponentInChildren<TextMeshPro>(true);
            _receiverMarkerCount++;
        }
    }

    public int ReceiverCount() { return _receiverCount; }

    public bool ReceiverShown(int j)
    {
        return j >= 0 && j < _receiverCount && _receiverValid[j];
    }

    // The selection index of receiver j.
    public int ReceiverTarget(int j) { return TargetCount() + j; }

    // The aimed point and the marker of a selection index (a fixed target or a receiver).
    private Vector3 SelectionPosition(int index)
    {
        int count = TargetCount();
        return index < count ? _targetPositions[index] : _receiverPositions[index - count];
    }

    private Vector3 SelectionMarkerPosition(int index)
    {
        int count = TargetCount();
        return index < count ? _markerPositions[index] : _receiverMarkerPositions[index - count];
    }

    public Vector3 MarkerPosition(int index)
    {
        return _markerPositions[index];
    }

    public bool MarkerShown(int index)
    {
        return index >= 0 && index < _targetCount && _markerValid[index];
    }

    public int TargetCount()
    {
        return _targetCount < 0 ? 0 : _targetCount;
    }

    public void ResetSamples()
    {
        FieldingMath.ResetMotion(_sampleState);
    }

    // One sample of the throwing controller (the hand holding the ball) at `time`, with the
    // player's own velocity at that moment.
    public void SampleController(double time)
    {
        VRCPlayerApi player = Networking.LocalPlayer;
        if (!Utilities.IsValid(player)) return;
        Sample(time, player.GetTrackingData(_hand == GloveBehaviour.HandLeft
            ? VRCPlayerApi.TrackingDataType.LeftHand : VRCPlayerApi.TrackingDataType.RightHand).position,
            player.GetVelocity());
    }

    // One controller position of a player standing still.
    public void Sample(double time, Vector3 position)
    {
        Sample(time, position, Vector3.zero);
    }

    // One controller position (FieldingMath.SampleMotion): never discarded for its speed; a gap
    // longer than maxSampleGapSeconds starts the motion again. playerVelocity is stored at the
    // same index (a non-finite one as zero) and removed from the arm motion.
    public void Sample(double time, Vector3 position, Vector3 playerVelocity)
    {
        int index = FieldingMath.SampleMotion(_times, _positions, _sampleState, time, position, maxSampleGapSeconds);
        if (index < 0) return;
        bool finite = FieldingMath.Finite(playerVelocity.x) && FieldingMath.Finite(playerVelocity.y) && FieldingMath.Finite(playerVelocity.z);
        _frameVelocities[index] = finite ? playerVelocity : Vector3.zero;
    }

    // The arm motion of the newest three segments with the player's own movement removed
    // (FieldingMath.EstimateRelativeArmMotion): the throw's speed, minimum and aim ray.
    public ArmMotion ArmMotionNow()
    {
        return FieldingMath.EstimateRelativeArmMotion(_times, _positions, _frameVelocities, _sampleState);
    }

    // The same motion with the player's movement kept: the velocity a dropped ball leaves with.
    public ArmMotion RawArmMotionNow()
    {
        return FieldingMath.EstimateArmMotion(_times, _positions, _sampleState);
    }

    // Weighted mean velocity of the newest segments; zero when not measured.
    public Vector3 ArmVelocity()
    {
        return ArmMotionNow().velocity;
    }

    // Decides the release once from the markers placed last (call RefreshMarkers first).
    // The flight parameters are the Ball's (drag, Magnus, spin half-life, gravity magnitude
    // and fixed step), so the elevation is solved for the flight the Ball will really fly.
    // randomAngle (0..2pi) and randomRadius (0..1) are drawn by the caller so that the
    // decision is reproducible in tests.
    public void ComputeRelease(Vector3 releasePosition, Vector3 headForward, float drag, float magnus,
        float spinHalfLife, float gravity, float fixedStep, float randomAngle, float randomRadius)
    {
        EnsureTargets();
        // Speed and direction are read separately (FieldingMath.EstimateArmMotion), with the
        // player's own movement removed.
        ArmMotion arm = ArmMotionNow();
        releaseArmSpeed = arm.speed;
        // An unmeasured motion (segments 0) is a throw.
        releaseThrown = arm.segments == 0 || arm.speed >= minThrowArmSpeed;
        if (!releaseThrown)
        {
            RecordDrop(releasePosition);
            return;
        }
        Vector3 ray = releaseArmSpeed >= minDirectionSpeed && arm.direction != Vector3.zero ? arm.direction : FlatForward(headForward);
        selectedTarget = NoTarget;
        releaseMiss = 0f;
        float best = float.MaxValue;
        if (_playerMode)
        {
            for (int j = 0; j < _receiverCount; j++)
            {
                if (!_receiverValid[j] || !ReceiverAllowed(j)) continue;
                float miss = FieldingMath.RayDistance(releasePosition, ray, _receiverMarkerPositions[j]);
                if (miss >= best) continue;
                best = miss;
                selectedTarget = ReceiverTarget(j);
            }
        }
        else
        {
            for (int i = 0; i < _targetCount; i++)
            {
                // The mode is checked again here, so a target not allowed in pitcher mode is never
                // chosen even if the markers were last placed in the other mode.
                if (!_markerValid[i] || !TargetAllowed(i)) continue;
                float miss = FieldingMath.RayDistance(releasePosition, ray, _markerPositions[i]);
                if (miss >= best) continue;
                best = miss;
                selectedTarget = i;
            }
        }
        releaseMaxSpeedKmh = ThrowMaxSpeedKmh(maxThrowSpeedKmh, perkMaxThrowSpeedKmh);
        releaseMinSpeedKmh = Mathf.Min(minThrowSpeedKmh, releaseMaxSpeedKmh);
        float speed = FieldingMath.ThrowSpeed(releaseArmSpeed, slowArmSpeed, fastArmSpeed,
            releaseMinSpeedKmh / 3.6f, releaseMaxSpeedKmh / 3.6f);
        Vector3 heading;
        float elevation;
        float error = 0f;
        if (selectedTarget != NoTarget)
        {
            releaseMiss = best;
            Vector3 target = SelectionPosition(selectedTarget);
            heading = target - releasePosition;
            heading.y = 0f;
            releaseDistance = heading.magnitude;
            // Ground plane: the thrower's feet, below the eye point the markers were placed from.
            float ground = _hasOrigin ? _origin.y - _eyeHeight - releasePosition.y : float.NaN;
            elevation = SolveElevation(speed, releaseDistance, target.y - releasePosition.y, drag, magnus, spinHalfLife, gravity, fixedStep, ground);
            releasePredictedHeight = target.y + releaseHeightError;
            error = FieldingMath.ErrorDegrees(best, perfectAimRadius, wildAimRadius, minErrorDegrees, maxErrorDegrees);
        }
        else
        {
            heading = ray;
            elevation = Mathf.Clamp(Mathf.Asin(Mathf.Clamp(ray.y, -1f, 1f)) * Mathf.Rad2Deg, -maxLaunchElevation, maxLaunchElevation);
            releaseReach = ReachNoTarget;
            releaseDistance = 0f;
            releasePredictedHeight = 0f;
            releaseHeightError = 0f;
            releaseSolverEvaluations = 0;
        }
        releaseElevation = elevation;
        float radius = error * Mathf.Sqrt(Mathf.Clamp01(randomRadius));
        Vector3 direction = FieldingMath.LaunchDirection(heading, elevation + radius * Mathf.Sin(randomAngle), radius * Mathf.Cos(randomAngle));
        releaseVelocity = direction * speed;
        releaseSpin = FieldingMath.Backspin(direction, throwSpinRpm);
        RecordAimPoint(releasePosition, ray);
        RecordDirectionPoint(releasePosition, direction);
    }

    // A release below the minimum arm speed: no target, solver or control error; the ball
    // leaves with the uncorrected arm velocity (player movement included) and no spin.
    private void RecordDrop(Vector3 releasePosition)
    {
        Vector3 velocity = RawArmMotionNow().velocity;
        selectedTarget = NoTarget;
        releaseMiss = 0f;
        releaseMaxSpeedKmh = ThrowMaxSpeedKmh(maxThrowSpeedKmh, perkMaxThrowSpeedKmh);
        releaseMinSpeedKmh = Mathf.Min(minThrowSpeedKmh, releaseMaxSpeedKmh);
        releaseReach = ReachNoTarget;
        releaseDistance = 0f;
        releaseElevation = 0f;
        releasePredictedHeight = 0f;
        releaseHeightError = 0f;
        releaseSolverEvaluations = 0;
        releaseVelocity = velocity;
        releaseSpin = Vector3.zero;
        releaseAimValid = false;
        releaseAimPoint = Vector3.zero;
        releaseAimError = -1f;
        float speed = velocity.magnitude;
        if (speed > 0.000001f) RecordDirectionPoint(releasePosition, velocity / speed);
        else
        {
            releaseDirectionValid = false;
            releaseDirectionPoint = Vector3.zero;
        }
    }

    // Solves the elevation for the Ball's flight and records the solver result.
    private float SolveElevation(float speed, float distance, float height, float drag, float magnus,
        float spinHalfLife, float gravity, float step, float ground)
    {
        Vector4 solved = FieldingMath.SolveLaunchElevation(speed, distance, height, drag, magnus, throwSpinRpm,
            spinHalfLife, gravity, step, maxLaunchElevation, ground);
        releaseHeightError = solved.y;
        releaseReach = (int)solved.z;
        releaseSolverEvaluations = (int)solved.w;
        return solved.x;
    }

    // The aim ray is the one the target was chosen with. Its exit from the marker sphere is
    // recorded only when the ray really crosses the sphere; nothing is made up otherwise.
    private void RecordAimPoint(Vector3 rayOrigin, Vector3 ray)
    {
        float distance = _hasOrigin ? FieldingMath.RaySphereExit(rayOrigin, ray, _origin, aimDistance) : -1f;
        releaseAimValid = distance >= 0f;
        releaseAimPoint = releaseAimValid ? rayOrigin + ray * distance : Vector3.zero;
        releaseAimError = releaseAimValid && selectedTarget != NoTarget
            ? (releaseAimPoint - SelectionMarkerPosition(selectedTarget)).magnitude : -1f;
    }

    // The final launch direction projected on the same sphere, for comparison with the aim point.
    private void RecordDirectionPoint(Vector3 rayOrigin, Vector3 direction)
    {
        float distance = _hasOrigin ? FieldingMath.RaySphereExit(rayOrigin, direction, _origin, aimDistance) : -1f;
        releaseDirectionValid = distance >= 0f;
        releaseDirectionPoint = releaseDirectionValid ? rayOrigin + direction * distance : Vector3.zero;
    }

    public string TargetName(int index)
    {
        int count = TargetCount();
        if (index >= count && index < count + _receiverCount) return _receiverNames[index - count];
        if (index < 0 || index >= count) return "NoTarget";
        return _targetNames[index];
    }

    public static string ReachName(int reach)
    {
        switch (reach)
        {
            case ReachExact: return "reached";
            case ReachShortAtLimit: return "short at max elevation";
            case ReachHighAtLimit: return "high at min elevation";
            case ReachApproximate: return "not converged";
            default: return "-";
        }
    }

    public string ReleaseFeedbackText()
    {
        if (!releaseThrown)
            return "Drop\nArm speed: " + releaseArmSpeed.ToString("F1") + " m/s (min " + minThrowArmSpeed.ToString("F1") +
                ")\nBall: " + (releaseVelocity.magnitude * 3.6f).ToString("F0") + " km/h";
        string text = "Target: " + TargetName(selectedTarget);
        text += releaseAimValid
            ? (releaseAimError >= 0f ? "\nSphere error: " + releaseAimError.ToString("F2") + " m" : "\nSphere error: -")
            : "\nSphere: no crossing";
        if (selectedTarget != NoTarget) text += "\nRay distance: " + releaseMiss.ToString("F2") + " m";
        text += "\nArm speed: " + releaseArmSpeed.ToString("F1") + " m/s";
        text += "\nThrow: " + (releaseVelocity.magnitude * 3.6f).ToString("F0") + " km/h, elev " + releaseElevation.ToString("F1") + " deg";
        if (selectedTarget != NoTarget)
            text += "\nDistance: " + releaseDistance.ToString("F1") + " m, height error " + releaseHeightError.ToString("F2") +
                " m (" + ReachName(releaseReach) + ")";
        return text;
    }

    // Called by the Ball right after a release, while this object is still active, with the
    // current Time.timeAsDouble. Reuses the feedback objects; the markers stay where they were for
    // the same time.
    public void ShowReleaseFeedback(float now)
    {
        if (!showReleaseFeedback) return;
        string text = ReleaseFeedbackText();
        Debug.Log("ThrowAim: " + text.Replace("\n", ", "));
        bool selected = selectedTarget != NoTarget;
        if (aimPointMarker != null)
        {
            aimPointMarker.gameObject.SetActive(releaseAimValid);
            if (releaseAimValid) aimPointMarker.position = releaseAimPoint;
        }
        if (launchDirectionMarker != null)
        {
            launchDirectionMarker.gameObject.SetActive(releaseDirectionValid);
            if (releaseDirectionValid) launchDirectionMarker.position = releaseDirectionPoint;
        }
        if (selectedHighlight != null)
        {
            selectedHighlight.gameObject.SetActive(selected);
            if (selected) selectedHighlight.position = SelectionMarkerPosition(selectedTarget);
        }
        if (feedbackLabel != null) feedbackLabel.text = text;
        if (feedbackLabelRoot != null)
        {
            feedbackLabelRoot.gameObject.SetActive(true);
            PlaceLabel(selected);
        }
        _feedbackVisible = true;
        float seconds = Mathf.Max(0.1f, releaseFeedbackSeconds);
        _feedbackHideTime = now + seconds;
        SendCustomEventDelayedSeconds(nameof(EndReleaseFeedback), seconds);
    }

    private void PlaceLabel(bool selected)
    {
        Vector3 anchor = releaseAimValid ? releaseAimPoint : selected ? SelectionMarkerPosition(selectedTarget) : _origin;
        Vector3 position = anchor + Vector3.up * 0.25f;
        feedbackLabelRoot.position = position;
        VRCPlayerApi player = Networking.LocalPlayer;
        if (!Utilities.IsValid(player)) return;
        Vector3 away = position - player.GetTrackingData(VRCPlayerApi.TrackingDataType.Head).position;
        away.y = 0f;
        if (away.sqrMagnitude > 0.0001f) feedbackLabelRoot.rotation = Quaternion.LookRotation(away);
    }

#if VVBC_PROFILING
    public void EndReleaseFeedback()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_EndReleaseFeedback();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_EndReleaseFeedback()
#else
    public void EndReleaseFeedback()
#endif
    {
        EndReleaseFeedbackAt(Time.time);
    }

    // A later release or a new hold makes an earlier timer stale.
    private void EndReleaseFeedbackAt(float now)
    {
        if (!_feedbackVisible || now + 0.05f < _feedbackHideTime) return;
        HideReleaseFeedback();
        if (_ball == null) gameObject.SetActive(false);
    }

    private void HideReleaseFeedback()
    {
        if (!_feedbackVisible) return;
        _feedbackVisible = false;
        if (aimPointMarker != null) aimPointMarker.gameObject.SetActive(false);
        if (launchDirectionMarker != null) launchDirectionMarker.gameObject.SetActive(false);
        if (selectedHighlight != null) selectedHighlight.gameObject.SetActive(false);
        if (feedbackLabelRoot != null) feedbackLabelRoot.gameObject.SetActive(false);
    }

    public bool ReleaseFeedbackVisible() { return _feedbackVisible; }

    // Once, at the first hold. The root sits outside this folder, so its values are read by
    // name; a value the root does not hold keeps the default above.
    private void LoadConfig()
    {
        if (_configLoaded) return;
        _configLoaded = true;
        GameObject rootObject = GameObject.Find(ConfigRootName);
        if (rootObject == null) return;
        UdonBehaviour config = (UdonBehaviour)rootObject.GetComponent(typeof(UdonBehaviour));
        if (config == null) return;
        aimDistance = ConfigFloat(config, "throwAimDistance", aimDistance);
        maxAimElevation = ConfigFloat(config, "throwMaxAimElevation", maxAimElevation);
        aimElevationGain = ConfigFloat(config, "throwAimElevationGain", aimElevationGain);
        referenceSpeedKmh = ConfigFloat(config, "throwReferenceSpeedKmh", referenceSpeedKmh);
        minThrowSpeedKmh = ConfigFloat(config, "throwMinSpeedKmh", minThrowSpeedKmh);
        maxThrowSpeedKmh = ConfigFloat(config, "throwMaxSpeedKmh", maxThrowSpeedKmh);
        slowArmSpeed = ConfigFloat(config, "throwSlowArmSpeed", slowArmSpeed);
        fastArmSpeed = ConfigFloat(config, "throwFastArmSpeed", fastArmSpeed);
        minThrowArmSpeed = ConfigFloat(config, "throwMinArmSpeed", minThrowArmSpeed);
        maxLaunchElevation = ConfigFloat(config, "throwMaxLaunchElevation", maxLaunchElevation);
        throwSpinRpm = ConfigFloat(config, "throwSpinRpm", throwSpinRpm);
        perfectAimRadius = ConfigFloat(config, "throwPerfectAimRadius", perfectAimRadius);
        wildAimRadius = ConfigFloat(config, "throwWildAimRadius", wildAimRadius);
        minErrorDegrees = ConfigFloat(config, "throwMinErrorDegrees", minErrorDegrees);
        maxErrorDegrees = ConfigFloat(config, "throwMaxErrorDegrees", maxErrorDegrees);
        maxSampleGapSeconds = ConfigFloat(config, "throwMaxSampleGapSeconds", maxSampleGapSeconds);
        minDirectionSpeed = ConfigFloat(config, "throwMinDirectionSpeed", minDirectionSpeed);
        receiverHeight = ConfigFloat(config, "throwReceiverHeight", receiverHeight);
        _markersStale = true;
    }

    private static float ConfigFloat(UdonBehaviour config, string name, float fallback)
    {
        object value = config.GetProgramVariable(name);
        return value != null ? (float)value : fallback;
    }

    private Vector3 FlatForward(Vector3 forward)
    {
        Vector3 flat = new Vector3(forward.x, 0f, forward.z);
        return flat.sqrMagnitude > 0.000001f ? flat.normalized : Vector3.forward;
    }
}
