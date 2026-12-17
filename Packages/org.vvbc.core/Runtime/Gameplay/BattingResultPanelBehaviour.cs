using TMPro;
using Tsukimi;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.Udon;

// The batting result panel (docs/development/batting-result-panel.md): after a contact or a swing
// and miss, a small World Space panel in front of the box opposite the batter shows the swing
// timing, the pitch's course, speed and estimated type, where on the Bat the ball was met, the
// contact rating, exit velocity, launch angle, a Barrel badge, contact quality and final power.
//
// Presentation only and local: nothing is synced, and no contact, Ball, strike or menu state is
// changed. It has no Update. The lane's BattingFeedbackBehaviour tells it of each result
// (_OnContact, _OnMiss) and of the next pitch (_OnPitch); it copies the values with field reads,
// shows them after showDelay and hides them visibleSeconds later or at the next pitch. Delayed
// events reach a disabled Behaviour too, so this stays on an always-active object and only the
// visual root is switched; a stale delay is told apart by counting the ones still to come.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class BattingResultPanelBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "BattingResultPanelBehaviour", "none" };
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
    [Tooltip("The lane's batting feedback; its Bat Contact and Ball are read through it.")]
    public BattingFeedbackBehaviour feedback;
    [Tooltip("Main Menu settings (Logic/VVBCBattingPanelSettings, set by Connect). Empty = shown, also on a miss.")]
    public VVBC.Menu.BattingPanelSettingsBehaviour settings;
    [Tooltip("The panel's visual root (World Space Canvas, no collider). Switched and placed per show.")]
    public GameObject visual;

    [Header("Timing")]
    public float showDelay = 0.25f;
    public float visibleSeconds = 5f;

    [Header("Placement (plate frame of the pitch)")]
    [Tooltip("Distance from the plate centre to the panel centre, in metres.")]
    public float distance = 2.0f;
    [Tooltip("Angle from the pitcher direction toward the box opposite the batter, in degrees.")]
    public float frontAngle = 25f;
    [Tooltip("Height of the panel centre above the plate, in metres.")]
    public float height = 0.32f;
    public float minElevation = 5f;
    public float maxElevation = 45f;
    [Tooltip("Elevation without a valid head, in degrees.")]
    public float defaultElevation = 25f;
    [Tooltip("Without a valid head the panel faces the batter's box centre this far from the plate centre, in metres.")]
    public float boxOffset = 0.9f;

    [Header("Swing timing (left, top-down, catcher's view)")]
    [Tooltip("Canvas units per metre.")]
    public float timingScale = 200f;
    [Tooltip("The figure is centred this far in front of the plate centre, in metres.")]
    public float timingViewAhead = 0.10f;
    [Tooltip("Half size of the figure, in canvas units; points are kept inside it.")]
    public Vector2 timingHalfSize = new Vector2(230f, 230f);
    [Tooltip("Bat bar: pivot at its knob end (0, 0.5), width set to the Bat's length.")]
    public RectTransform timingBat;
    public RectTransform timingBall;
    [Tooltip("Timing fan root, pivoted at the Bat root; its fans are filled radially about the root's local up.")]
    public RectTransform timingFan;
    public Image fanGreen;
    public Image fanYellow;
    public Image fanRed;
    public float fanHalfDegrees = 40f;
    public TextMeshProUGUI timingLabel;

    [Header("Pitch (right, catcher's view)")]
    [Tooltip("Canvas units per metre.")]
    public float zoneScale = 260f;
    [Tooltip("Position of the zone centre in the pitch figure, in canvas units.")]
    public Vector2 zoneCenter = new Vector2(0f, 40f);
    [Tooltip("Bounds of the pitch figure above the Bat strip, in canvas units.")]
    public Vector2 pitchMin = new Vector2(-230f, -110f);
    public Vector2 pitchMax = new Vector2(230f, 230f);
    public RectTransform zoneFrame;
    public RectTransform pitchBall;
    [Tooltip("Ball diameter drawn to the zone's scale, in metres.")]
    public float ballDiameter = 0.074f;
    public RectTransform pitchLabel;
    public Vector2 pitchLabelSize = new Vector2(120f, 60f);
    public float pitchLabelGap = 6f;
    public TextMeshProUGUI pitchTypeText;
    public TextMeshProUGUI pitchSpeedText;
    public GameObject bounceTag;

    [Header("Bat strip (contact only)")]
    public GameObject batStrip;
    [Tooltip("Length of the Bat silhouette (knob left, tip right), in canvas units.")]
    public float batStripLength = 380f;
    public float batStripHalfHeight = 14f;
    public RectTransform batStripContact;
    public RectTransform batStripSweet;

    [Header("Result band")]
    public GameObject contactBand;
    [Tooltip("CONTACT MISSED.")]
    public GameObject missBand;
    public TextMeshProUGUI ratingText;
    public TextMeshProUGUI exitText;
    public TextMeshProUGUI launchText;
    public TextMeshProUGUI qualityText;
    public TextMeshProUGUI powerText;
    public Image qualityFill;
    public Image powerFill;
    public GameObject barrelBadge;
    public float sweetSpotQuality = 0.90f;
    public float goodQuality = 0.65f;
    [Tooltip("|normalized Y| from which TOPPED or UNDER is added.")]
    public float verticalEdge = 0.60f;
    [Tooltip("Barrel table: exit speeds (km/h, ascending) and the launch-angle range at each.")]
    public float[] barrelSpeedsKmh = { BarrelRule.Mph98Kmh, BarrelRule.Mph99Kmh, BarrelRule.Mph100Kmh, BarrelRule.Mph116Kmh };
    public float[] barrelMinDegrees = { 26f, 25f, 24f, 8f };
    public float[] barrelMaxDegrees = { 30f, 31f, 33f, 50f };

    [Header("Pitch type")]
    public float templateSpinRpm = PitchTypeEstimator.DefaultTemplateSpinRpm;
    public float handedThreshold = PitchTypeEstimator.DefaultHandedThreshold;
    public float unknownDistance = PitchTypeEstimator.DefaultUnknownDistance;

    [Header("Colours")]
    public Color onTimeColor = new Color(0.30f, 0.85f, 0.35f, 1f);
    public Color yellowColor = new Color(1f, 0.85f, 0.20f, 1f);
    public Color redColor = new Color(1f, 0.30f, 0.25f, 1f);
    [Tooltip("Quality and power gauges above gaugeRedPercent up to gaugeOrangePercent; red at or below gaugeRedPercent, onTimeColor above gaugeOrangePercent.")]
    public Color orangeColor = new Color(1f, 0.55f, 0.15f, 1f);
    public int gaugeRedPercent = 50;
    public int gaugeOrangePercent = 80;

    // Read by the feedback (field reads): the panel is shown, or a show is waiting.
    [HideInInspector] public bool shown;
    [HideInInspector] public bool pending;

    // The result, copied when it arrives.
    private bool _contact, _bunt;
    private Vector3 _batPosition, _batAxis, _ballPosition;
    private bool _missingTiming;
    private float _yaw, _yellow, _red;
    private float _quality, _power, _planeX, _normalizedX, _normalizedY, _vertical, _batLength, _sweetSpot;
    private Vector3 _exitVelocity;
    private Vector3 _releasePosition, _releaseVelocity, _releaseSpin, _wakeDirection;
    private int _wakeMode;
    private float _wakeCoefficient;
    private PitchCrossingBehaviour _observer;
    private int _showQueued, _hideQueued;

    // Composed at the show, then written to the canvas.
    private Vector3 _panelPosition, _panelForward;
    private Vector2 _batPoint, _ballPoint, _zoneSize, _pitchPoint, _labelPoint, _stripContact;
    private float _batBarLength, _batAngle, _fanAngle, _stripSweet, _exitKmh, _launch;
    private int _timingBand, _pitchType;
    private bool _showBall, _showBounce, _barrel, _labelBelow;
    private string _timingText = "", _typeText = "", _speedText = "", _ratingText = "", _exitText = "", _launchText = "";

    // Pitch type templates, built at the first show.
    private int _templateCount = -1;
    private float[] _templateMagnusX, _templateMagnusY, _templateWakeX, _templateWakeY, _templateRpm;
    private int[] _templateTypes;
    private bool[] _templateLeft;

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
        shown = false;
        if (visual != null) visual.SetActive(false);
        if (settings != null) settings.RegisterPanel((UdonBehaviour)(Component)this);
    }

    private bool PanelOn() { return settings == null || settings.panelEnabled; }
    private bool MissOn() { return settings == null || settings.showMiss; }

    // ---- Results (from the feedback) ----

#if VVBC_PROFILING
    public void _OnContact()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnContact();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnContact()
#else
    public void _OnContact()
#endif
    {
        if (!PanelOn() || !CopyResult(true)) return;
        ScheduleShow();
    }

#if VVBC_PROFILING
    public void _OnMiss()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnMiss();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnMiss()
#else
    public void _OnMiss()
#endif
    {
        if (!PanelOn() || !MissOn() || !CopyResult(false)) return;
        ScheduleShow();
    }

    // The next pitch was launched: a waiting show is dropped and the panel hides now.
#if VVBC_PROFILING
    public void _OnPitch()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnPitch();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnPitch()
#else
    public void _OnPitch()
#endif
    {
        pending = false;
        HideVisual();
    }

#if VVBC_PROFILING
    public void _OnSettingsChanged()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnSettingsChanged();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnSettingsChanged()
#else
    public void _OnSettingsChanged()
#endif
    {
        if (PanelOn() && (_contact || MissOn())) return;
        pending = false;
        HideVisual();
    }

    // Field reads only: this runs in the swing frame.
    private bool CopyResult(bool contactResult)
    {
        BattingFeedbackBehaviour f = feedback;
        if (f == null) return false;
        BallBehaviour ball = f.flight;
        if (ball == null) return false;
        BatContactBehaviour c = f.contact;
        _contact = contactResult;
        _missingTiming = !contactResult && f.resultTimingMissing;
        _batPosition = _missingTiming ? Vector3.zero : f.resultBatPosition;
        _batAxis = _missingTiming ? Vector3.up : f.resultBatRotation * Vector3.up;
        _ballPosition = _missingTiming ? Vector3.zero : f.resultBallPosition;
        _yaw = _missingTiming ? 0f : f.timingYaw;
        _yellow = f.yellowDegrees;
        _red = f.redDegrees;
        _observer = ball.motionObserver;
        _releasePosition = ball.releasedPitchPosition;
        _releaseVelocity = ball.releasedPitchVelocity;
        _releaseSpin = ball.releasedPitchSpin;
        _wakeMode = ball.releasedPitchWakeMode;
        _wakeCoefficient = ball.releasedPitchWakeCoefficient;
        _wakeDirection = ball.releasedPitchWakeDirection;
        BatMotionBehaviour motion = c != null ? c.motion : null;
        _batLength = motion != null ? motion.batLength : 0f;
        _sweetSpot = motion != null ? motion.sweetSpotNormalized : 0f;
        bool contactValues = contactResult && c != null;
        _quality = contactValues ? c.contactQuality : 0f;
        _power = contactValues ? c.finalBatPower : 0f;
        _exitVelocity = contactValues ? c.resultVelocity : Vector3.zero;
        _planeX = contactValues ? c.snapshotPlaneX : 0f;
        _normalizedX = contactValues ? c.snapshotNormalizedX : 0f;
        _normalizedY = contactValues ? c.snapshotNormalizedY : 0f;
        // The ball's side of the Bat: the contact plane's Y axis is not always up.
        _vertical = contactValues ? c.snapshotNormalizedY * c.snapshotY.y : 0f;
        _bunt = contactValues && c.contactBuntPattern != BattingAssist.BuntNone;
        return true;
    }

    public void ScheduleShow()
    {
        pending = true;
        _showQueued++;
        SendCustomEventDelayedSeconds(nameof(_ShowDue), Mathf.Max(0f, showDelay));
    }

    // ---- Show and hide ----

#if VVBC_PROFILING
    public void _ShowDue()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_ShowDue();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_ShowDue()
#else
    public void _ShowDue()
#endif
    {
        if (_showQueued > 0) _showQueued--;
        if (_showQueued > 0 || !pending) return;
        VRCPlayerApi local = Networking.LocalPlayer;
        bool headValid = Utilities.IsValid(local);
        Vector3 head = headValid ? local.GetTrackingData(VRCPlayerApi.TrackingDataType.Head).position : Vector3.zero;
        ShowWithHead(head, headValid);
    }

    // The waiting result is composed, written and shown; the hide is scheduled.
    public void ShowWithHead(Vector3 head, bool headValid)
    {
        pending = false;
        if (!PanelOn() || (!_contact && !MissOn())) return;
        if (!Compose(head, headValid)) return;
        WriteCanvas();
        ApplyVisibility();
        _hideQueued++;
        SendCustomEventDelayedSeconds(nameof(_HideDue), Mathf.Max(0f, visibleSeconds));
    }

#if VVBC_PROFILING
    public void _HideDue()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_HideDue();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_HideDue()
#else
    public void _HideDue()
#endif
    {
        if (_hideQueued > 0) _hideQueued--;
        if (_hideQueued > 0) return;
        HideVisual();
    }

    public void HideVisual()
    {
        if (!shown) return;
        shown = false;
        if (visual != null) visual.SetActive(false);
    }

    // Every switch of the show in one small method.
    public void ApplyVisibility()
    {
        if (pitchBall != null) pitchBall.gameObject.SetActive(_showBall);
        if (pitchLabel != null) pitchLabel.gameObject.SetActive(_showBall);
        if (bounceTag != null) bounceTag.SetActive(_showBounce);
        if (timingBat != null) timingBat.gameObject.SetActive(!_missingTiming);
        if (timingBall != null) timingBall.gameObject.SetActive(!_missingTiming);
        if (timingFan != null) timingFan.gameObject.SetActive(!_missingTiming);
        if (batStrip != null) batStrip.SetActive(_contact);
        if (contactBand != null) contactBand.SetActive(_contact);
        if (missBand != null) missBand.SetActive(!_contact);
        if (barrelBadge != null) barrelBadge.SetActive(_barrel);
        if (visual != null) visual.SetActive(true);
        shown = true;
    }

    // ---- Compose ----

    // Everything the show writes, from the copied result, the pitch's zone snapshot and crossing,
    // and the head. False when the pitch has no plate frame.
    private bool Compose(Vector3 head, bool headValid)
    {
        PitchCrossingBehaviour observer = _observer;
        if (observer == null) return false;
        StrikeZoneBehaviour zone = observer.zone;
        if (zone == null) return false;
        Vector3 origin = zone.snapshotOrigin, forward = zone.snapshotForward, right = zone.snapshotRight;
        if (forward.sqrMagnitude < 0.5f || right.sqrMagnitude < 0.5f) return false;
        ComposePlacement(origin, forward, right, head, headValid);
        if (_missingTiming) { _timingText = "—"; _timingBand = 0; }
        else ComposeTiming(origin, forward, right);
        bool hasCrossing = observer.hasResult;
        Vector3 crossing = observer.resultCrossing;
        bool bounced = hasCrossing && observer.bounced;
        if (bounced && observer.hasFrontCrossing) crossing = observer.frontCrossing;
        ComposePitch(origin, right, zone.snapshotWidth, zone.snapshotBottom, zone.snapshotTop, hasCrossing, crossing, bounced);
        ComposeBand();
        return true;
    }

    // In front of the box opposite the batter, turned toward the head and tilted up to it.
    private void ComposePlacement(Vector3 origin, Vector3 forward, Vector3 right, Vector3 head, bool headValid)
    {
        if (headValid && !Finite(head)) headValid = false;
        Vector3 reference = headValid ? head : _batPosition;
        float side = Vector3.Dot(reference - origin, right) >= 0f ? 1f : -1f;
        float angle = frontAngle * Mathf.Deg2Rad;
        Vector3 centre = origin + forward * (distance * Mathf.Cos(angle)) - right * (side * distance * Mathf.Sin(angle))
            + Vector3.up * height;
        Vector3 target = headValid ? head : origin + right * (side * boxOffset);
        Vector3 flat = target - centre;
        float rise = flat.y;
        flat.y = 0f;
        float horizontal = flat.magnitude;
        Vector3 toward = horizontal > 0.01f ? flat / horizontal : -forward;
        float elevation = headValid ? Mathf.Atan2(rise, Mathf.Max(horizontal, 0.01f)) * Mathf.Rad2Deg : defaultElevation;
        elevation = Mathf.Clamp(elevation, minElevation, maxElevation) * Mathf.Deg2Rad;
        _panelPosition = centre;
        // A canvas is read from behind its forward: forward points away from the reader, down the tilt.
        _panelForward = -toward * Mathf.Cos(elevation) - Vector3.up * Mathf.Sin(elevation);
    }

    private void ComposeTiming(Vector3 origin, Vector3 forward, Vector3 right)
    {
        Vector3 view = origin + forward * timingViewAhead;
        _batPoint = FigurePoint(_batPosition - view, forward, right);
        _ballPoint = FigurePoint(_ballPosition - view, forward, right);
        float ax = Vector3.Dot(_batAxis, right), az = Vector3.Dot(_batAxis, forward);
        float flat = Mathf.Sqrt(ax * ax + az * az);
        _batBarLength = Mathf.Max(0f, _batLength) * flat * timingScale;
        _batAngle = flat > 0.0001f ? Mathf.Atan2(az, ax) * Mathf.Rad2Deg : 0f;
        // The fan is centred on the on-time Bat: from the batter's side of the plate across it. A late
        // Bat wrapped past the catcher points out of the box, so the root's side decides, not the axis;
        // a root on the plate's centre line falls back to the side the Bat points to.
        float rootSide = Vector3.Dot(_batPosition - origin, right);
        _fanAngle = Mathf.Abs(rootSide) > 0.01f ? (rootSide < 0f ? -90f : 90f) : (ax >= 0f ? -90f : 90f);
        _timingBand = TimingBand(_yaw, _yellow, _red);
        _timingText = TimingText(_yaw, _yellow, _bunt);
    }

    private Vector2 FigurePoint(Vector3 offset, Vector3 forward, Vector3 right)
    {
        float x = Mathf.Clamp(Vector3.Dot(offset, right) * timingScale, -timingHalfSize.x, timingHalfSize.x);
        float y = Mathf.Clamp(Vector3.Dot(offset, forward) * timingScale, -timingHalfSize.y, timingHalfSize.y);
        return new Vector2(x, y);
    }

    private void ComposePitch(Vector3 origin, Vector3 right, float width, float bottom, float top,
        bool hasCrossing, Vector3 crossing, bool bounced)
    {
        _zoneSize = new Vector2(Mathf.Max(0f, width) * zoneScale, Mathf.Max(0f, top - bottom) * zoneScale);
        _showBall = hasCrossing && Finite(crossing);
        _showBounce = _showBall && bounced;
        if (_showBall)
        {
            float x = Vector3.Dot(crossing - origin, right) * zoneScale + zoneCenter.x;
            float y = (crossing.y - origin.y - (bottom + top) * 0.5f) * zoneScale + zoneCenter.y;
            x = Mathf.Clamp(x, pitchMin.x, pitchMax.x);
            y = Mathf.Clamp(y, pitchMin.y, pitchMax.y);
            _pitchPoint = new Vector2(x, y);
            float radius = ballDiameter * 0.5f * zoneScale;
            float halfWidth = pitchLabelSize.x * 0.5f, halfHeight = pitchLabelSize.y * 0.5f;
            float below = y - radius - pitchLabelGap - halfHeight;
            _labelBelow = below - halfHeight >= pitchMin.y;
            float labelY = _labelBelow ? below : y + radius + pitchLabelGap + halfHeight;
            float labelX = Mathf.Clamp(x, pitchMin.x + halfWidth, Mathf.Max(pitchMin.x + halfWidth, pitchMax.x - halfWidth));
            _labelPoint = new Vector2(labelX, labelY);
        }
        EnsureTemplates();
        float handSide = Vector3.Dot(_releasePosition - origin, right);
        _pitchType = PitchTypeEstimator.Classify(_releaseVelocity, _releaseSpin, _wakeMode, _wakeCoefficient,
            _wakeDirection, handSide, handedThreshold, unknownDistance, _templateMagnusX, _templateMagnusY,
            _templateWakeX, _templateWakeY, _templateRpm, _templateTypes, _templateLeft, _templateCount);
        _typeText = PitchTypeEstimator.Code(_pitchType);
        float kmh = _releaseVelocity.magnitude * 3.6f;
        _speedText = Finite(kmh) ? Mathf.RoundToInt(kmh).ToString() + " km/h" : "—";
        float along = _batLength > 0.0001f && Finite(_planeX) ? Mathf.Clamp(_planeX / _batLength, -0.05f, 1.05f) : 0.5f;
        float vertical = Finite(_vertical) ? Mathf.Clamp(_vertical, -1f, 1f) : 0f;
        _stripContact = new Vector2((along - 0.5f) * batStripLength, vertical * batStripHalfHeight);
        _stripSweet = (Mathf.Clamp01(_sweetSpot) - 0.5f) * batStripLength;
    }

    private void ComposeBand()
    {
        Vector3 v = _exitVelocity;
        _exitKmh = v.magnitude * 3.6f;
        _launch = Mathf.Atan2(v.y, Mathf.Sqrt(v.x * v.x + v.z * v.z)) * Mathf.Rad2Deg;
        _barrel = _contact && BarrelRule.IsBarrel(_exitKmh, _launch, _bunt, barrelSpeedsKmh, barrelMinDegrees, barrelMaxDegrees);
        _ratingText = "CONTACT " + Rating(_quality, _normalizedX, _normalizedY, _vertical);
        _exitText = "EV " + _exitKmh.ToString("F1") + " km/h";
        _launchText = "LA " + Mathf.RoundToInt(_launch).ToString() + "°";
    }

    private void EnsureTemplates()
    {
        if (_templateCount >= 0) return;
        int n = PitchTypeEstimator.TemplateCapacity;
        _templateMagnusX = new float[n]; _templateMagnusY = new float[n];
        _templateWakeX = new float[n]; _templateWakeY = new float[n]; _templateRpm = new float[n];
        _templateTypes = new int[n]; _templateLeft = new bool[n];
        _templateCount = PitchTypeEstimator.FillTemplates(_templateMagnusX, _templateMagnusY, _templateWakeX,
            _templateWakeY, _templateRpm, _templateTypes, _templateLeft, templateSpinRpm);
    }

    // ---- Labels ----

    // 0 on time (within yellow), 1 yellow, 2 red.
    private static int TimingBand(float yaw, float yellow, float red)
    {
        float angle = Mathf.Abs(yaw);
        if (angle <= yellow) return 0;
        return angle <= red ? 1 : 2;
    }

    private static string TimingText(float yaw, float yellow, bool bunt)
    {
        if (bunt) return "BUNT";
        string word = Mathf.Abs(yaw) <= yellow ? "ON TIME" : (yaw > 0f ? "EARLY" : "LATE");
        int degrees = Mathf.RoundToInt(yaw);
        return word + " " + (degrees > 0 ? "+" : "") + degrees.ToString() + "°";
    }

    private string Rating(float quality, float normalizedX, float normalizedY, float vertical)
    {
        string rating = quality >= sweetSpotQuality ? "SWEET SPOT"
            : quality >= goodQuality ? "GOOD" : (normalizedX > 0f ? "TIP" : "HANDLE");
        if (Mathf.Abs(normalizedY) >= verticalEdge) rating += vertical > 0f ? " UNDER" : " TOPPED";
        return rating;
    }

    // By the shown percentage: red to gaugeRedPercent, orange to gaugeOrangePercent, green above.
    private Color GaugeColor(int percent)
    {
        if (percent <= gaugeRedPercent) return redColor;
        return percent <= gaugeOrangePercent ? orangeColor : onTimeColor;
    }

    private Color BandColor(int band)
    {
        return band == 0 ? onTimeColor : (band == 1 ? yellowColor : redColor);
    }

    // ---- Canvas ----

    private void WriteCanvas()
    {
        if (visual != null)
            visual.transform.SetPositionAndRotation(_panelPosition, Quaternion.LookRotation(_panelForward, Vector3.up));
        if (timingBat != null)
        {
            timingBat.anchoredPosition = _batPoint;
            timingBat.sizeDelta = new Vector2(_batBarLength, timingBat.sizeDelta.y);
            timingBat.localEulerAngles = new Vector3(0f, 0f, _batAngle);
        }
        if (timingBall != null) timingBall.anchoredPosition = _ballPoint;
        if (timingFan != null)
        {
            timingFan.anchoredPosition = _batPoint;
            timingFan.localEulerAngles = new Vector3(0f, 0f, _fanAngle);
        }
        float half = Mathf.Max(0f, fanHalfDegrees);
        float red = Mathf.Clamp(_red, 0f, half);
        float yellow = Mathf.Clamp(_yellow, 0f, red);
        if (fanRed != null) SetFan(fanRed, half);
        if (fanYellow != null) SetFan(fanYellow, red);
        if (fanGreen != null) SetFan(fanGreen, yellow);
        if (timingLabel != null)
        {
            timingLabel.text = _timingText;
            timingLabel.color = BandColor(_timingBand);
        }
        if (zoneFrame != null)
        {
            zoneFrame.anchoredPosition = zoneCenter;
            zoneFrame.sizeDelta = _zoneSize;
        }
        if (pitchBall != null)
        {
            float diameter = ballDiameter * zoneScale;
            pitchBall.anchoredPosition = _pitchPoint;
            pitchBall.sizeDelta = new Vector2(diameter, diameter);
        }
        if (pitchLabel != null) pitchLabel.anchoredPosition = _labelPoint;
        if (pitchTypeText != null) pitchTypeText.text = _typeText;
        if (pitchSpeedText != null) pitchSpeedText.text = _speedText;
        if (batStripContact != null) batStripContact.anchoredPosition = _stripContact;
        if (batStripSweet != null) batStripSweet.anchoredPosition = new Vector2(_stripSweet, batStripSweet.anchoredPosition.y);
        if (ratingText != null) ratingText.text = _ratingText;
        if (exitText != null) exitText.text = _exitText;
        if (launchText != null) launchText.text = _launchText;
        int qualityPercent = Mathf.RoundToInt(Mathf.Clamp01(_quality) * 100f);
        int powerPercent = Mathf.RoundToInt(Mathf.Clamp01(_power) * 100f);
        if (qualityFill != null)
        {
            qualityFill.fillAmount = Mathf.Clamp01(_quality);
            qualityFill.color = GaugeColor(qualityPercent);
        }
        if (powerFill != null)
        {
            powerFill.fillAmount = Mathf.Clamp01(_power);
            powerFill.color = GaugeColor(powerPercent);
        }
        if (qualityText != null) qualityText.text = qualityPercent.ToString() + "%";
        if (powerText != null) powerText.text = powerPercent.ToString() + "%";
    }

    // A radial fill about the image's local up, halfDegrees to each side.
    private static void SetFan(Image fan, float halfDegrees)
    {
        fan.fillAmount = Mathf.Clamp01(halfDegrees / 180f);
        fan.rectTransform.localEulerAngles = new Vector3(0f, 0f, halfDegrees);
    }

    private static bool Finite(float value)
    {
        return !float.IsNaN(value) && value <= float.MaxValue && value >= -float.MaxValue;
    }

    private static bool Finite(Vector3 v)
    {
        return Finite(v.x) && Finite(v.y) && Finite(v.z);
    }
}
