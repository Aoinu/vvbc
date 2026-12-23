using UnityEngine;

public partial class BatMotionBehaviour
{
    [Header("Bat Geometry")]
    public float batLength = 0.855f;
    public AnimationCurve radiusCurve;
    public float sweetSpotNormalized = 0.680f / 0.855f;
    public float contactStartNormalized = 0.100f / 0.855f;
    public float contactEndNormalized = 1f;
    public float contactMargin;

    [Header("Batting")]
    public AnimationCurve powerCurve;
    public float minimumQuality = 0.25f;
    public float timingYawDegrees = 30f;

    // Batting assists, local to this player's Bat and not synchronized. Off by default (no
    // perk); the player perk system sets them through SetHoming/SetBuntEnabled.
    [Header("Bunt")]
    public bool buntEnabled = false;
    [Tooltip("Pattern A: raw Power (before caps) must be below this.")]
    public float buntPatternARawPowerThreshold = 0.20f;
    [Tooltip("Pattern B: two-hand free grip with the upper hand at or beyond this fraction of Bat length.")]
    public float buntUpperGripThreshold = 0.65f;
    [Tooltip("Multiplies the whole contact width (radius, Ball radius and margin). The Bat length range is unchanged.")]
    public float buntContactWidthMultiplier = 1.5f;
    public float buntPowerCap = 0.30f;
    [Tooltip("m/s. Contact-point speed along the batting direction below this gives a Bunt zero Power.")]
    public float buntPullThreshold = -0.1f;

    [Header("Homing")]
    public bool homingEnabled = false;
    [Tooltip("Fraction of the contact-plane offset from the sweet spot removed before evaluating a normal swing. Default 0 (no perk).")]
    [Range(0f, 1f)] public float homingRate = 0f;

    // Rate applied to a normal swing; zero when disabled or invalid.
    public float EffectiveHomingRate()
    {
        if (!homingEnabled || !ContactFinite(homingRate)) return 0f;
        return Mathf.Clamp01(homingRate);
    }

    public bool SetHoming(bool enabled, float rate)
    {
        if (!ContactFinite(rate) || rate < 0f || rate > 1f) return false;
        CaptureBattingDefaults();
        homingEnabled = enabled;
        homingRate = rate;
        return true;
    }

    public void SetBuntEnabled(bool enabled)
    {
        CaptureBattingDefaults();
        buntEnabled = enabled;
    }

    // Batting perks (player-perks.md), set by the local PerkEffects; neutral by default, so the
    // contact and result are the previous ones exactly. Normal swings only: a Bunt keeps the
    // standard width, the symmetric timing gate and no speed bonus or gamma.
    [Header("Batting perks")]
    [Tooltip("Batted Ball Speed buff: exit speed (km/h) the bonus reaches at Power 1 and quality 1; 0 = no bonus.")]
    public float battedSpeedBonusTopKmh;
    [Tooltip("Batted Ball Speed debuff: hard cap on the exit speed (km/h); 0 = none.")]
    public float battedSpeedCapKmh;
    [Tooltip("Sweet Spot Tolerance: the exit speed uses quality^gamma. 1 = unchanged.")]
    public float speedQualityGamma = 1f;
    [Tooltip("Contact Range: offset (m) on a normal swing's contact half width.")]
    public float contactWidthOffset;
    [Tooltip("Timing Tolerance: a normal swing's early / late yaw tolerance (degrees); 0 = timingYawDegrees.")]
    public float timingEarlyYawDegrees;
    public float timingLateYawDegrees;
    [Tooltip("Timing Tolerance: the timing window (s) of a normal swing, on each side of the plane crossing; 0 = the crossing only. Perk-managed.")]
    public float timingWindowSeconds;
    [Tooltip("Timing window: a line candidate with the Bat yaw within this of perpendicular (degrees) is taken at once.")]
    public float timingSquareYawDegrees = 15f;
    [Tooltip("Contact Range buff: the speed contribution at the widened edge, as a fraction (1 at the normal edge, linear between). Provisional.")]
    [Range(0f, 1f)] public float contactExtensionMinimumScale = 0.25f;

    public float NormalSwingEarlyYaw() { return timingEarlyYawDegrees > 0f ? timingEarlyYawDegrees : timingYawDegrees; }
    public float NormalSwingLateYaw() { return timingLateYawDegrees > 0f ? timingLateYawDegrees : timingYawDegrees; }

    // topKmh above 162 (the formula's 45 m/s maximum) gives the bonus; capKmh above 0 the debuff
    // cap. Both 0: neither. Invalid values are rejected and leave the settings unchanged.
    public bool SetBattedBallSpeed(float topKmh, float capKmh)
    {
        if (!ContactFinite(topKmh) || !ContactFinite(capKmh) || topKmh < 0f || capKmh < 0f || topKmh > 400f || capKmh > 400f) return false;
        CaptureBattingDefaults();
        battedSpeedBonusTopKmh = topKmh;
        battedSpeedCapKmh = capKmh;
        return true;
    }

    public bool SetSpeedQualityGamma(float gamma)
    {
        if (!ContactFinite(gamma) || gamma <= 0f || gamma > 10f) return false;
        CaptureBattingDefaults();
        speedQualityGamma = gamma;
        return true;
    }

    public bool SetContactWidthOffset(float offsetMeters)
    {
        if (!ContactFinite(offsetMeters) || offsetMeters < -0.5f || offsetMeters > 0.5f) return false;
        CaptureBattingDefaults();
        contactWidthOffset = offsetMeters;
        return true;
    }

    // 0 for either side: that side uses timingYawDegrees.
    public bool SetTimingTolerance(float earlyDegrees, float lateDegrees)
    {
        if (!ContactFinite(earlyDegrees) || !ContactFinite(lateDegrees) || earlyDegrees < 0f || lateDegrees < 0f ||
            earlyDegrees > 90f || lateDegrees > 90f) return false;
        CaptureBattingDefaults();
        timingEarlyYawDegrees = earlyDegrees;
        timingLateYawDegrees = lateDegrees;
        return true;
    }

    // 0: the plane crossing only (no line evaluation).
    public bool SetTimingWindow(float seconds)
    {
        if (!ContactFinite(seconds) || seconds < 0f || seconds > 0.05f) return false;
        CaptureBattingDefaults();
        timingWindowSeconds = seconds;
        return true;
    }

    public float SweetSpotLocalY() { return BatGeometry.NormalizedToLocalY(batLength, sweetSpotNormalized); }
    public float ContactStartLocalY() { return BatGeometry.NormalizedToLocalY(batLength, contactStartNormalized); }
    public float ContactEndLocalY() { return BatGeometry.NormalizedToLocalY(batLength, contactEndNormalized); }

    public float ContactPlaneDistanceToLocalY(float distance)
    {
        float scale = body != null ? Mathf.Abs(body.transform.lossyScale.y) : 1f;
        if (!BatGeometry.Finite(distance) || !BatGeometry.Finite(scale) || scale <= 0.000001f) return float.NaN;
        return distance / scale;
    }

    public float PlaneDistanceFromLocalY(float localY)
    {
        float scale = body != null ? Mathf.Abs(body.transform.lossyScale.y) : 1f;
        if (!BatGeometry.Finite(localY) || !BatGeometry.Finite(scale) || scale <= 0.000001f) return float.NaN;
        return localY * scale;
    }

    public float NormalizedContactXAtLocalY(float localY)
    {
        return BatGeometry.NormalizedContactX(batLength, localY, contactStartNormalized,
            sweetSpotNormalized, contactEndNormalized);
    }

    public float ContactWidthAtLocalY(float localY, float ballRadiusWorld)
    {
        if (!GeometrySettingsValid() || !BatGeometry.Finite(localY) ||
            !BatGeometry.Finite(ballRadiusWorld) || ballRadiusWorld < 0f) return 0f;
        float radialScale = 1f;
        if (body != null)
        {
            Vector3 scale = body.transform.lossyScale;
            radialScale = Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z));
            if (!BatGeometry.Finite(radialScale) || radialScale <= 0.000001f) return 0f;
        }
        return BatGeometry.ContactWidth(radiusCurve, batLength, localY, ballRadiusWorld, contactMargin, radialScale);
    }

    // A feedback Scan is synchronous. Snapshot validated inputs once for its
    // samples; direct field and in-place curve changes are observed next Scan.
    private bool _feedbackGeometryValid;
    private float _feedbackLength, _feedbackStartY, _feedbackEndY, _feedbackMargin;
    private float _feedbackAxisScale, _feedbackRadialScale, _feedbackBallRadius;
    private AnimationCurve _feedbackRadiusCurve, _feedbackCurveSnapshot;
    private bool _feedbackShapeKnown;
    private int _feedbackGeometryRevision;

    public int FeedbackGeometryRevision() { return _feedbackGeometryRevision; }
    public bool FeedbackGeometryIsValid() { return _feedbackGeometryValid; }

    public void PrepareFeedbackGeometry(float ballRadiusWorld)
    {
        _feedbackGeometryValid = false;
        if (!GeometrySettingsValid() || !BatGeometry.Finite(ballRadiusWorld) || ballRadiusWorld < 0f) return;
        Vector3 scale = body != null ? body.transform.lossyScale : Vector3.one;
        float axial = Mathf.Abs(scale.y);
        float radial = Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z));
        if (!BatGeometry.Finite(axial) || axial <= 0.000001f ||
            !BatGeometry.Finite(radial) || radial <= 0.000001f) return;
        float startY = ContactStartLocalY(), endY = ContactEndLocalY();
        bool curveChanged = _feedbackCurveSnapshot == null ||
            !radiusCurve.Equals(_feedbackCurveSnapshot) ||
            radiusCurve.preWrapMode != _feedbackCurveSnapshot.preWrapMode ||
            radiusCurve.postWrapMode != _feedbackCurveSnapshot.postWrapMode;
        if (!_feedbackShapeKnown || curveChanged || _feedbackLength != batLength || _feedbackStartY != startY ||
            _feedbackEndY != endY || _feedbackMargin != contactMargin || _feedbackAxisScale != axial ||
            _feedbackRadialScale != radial || _feedbackBallRadius != ballRadiusWorld)
        {
            if (curveChanged) _feedbackCurveSnapshot = CloneCurve(radiusCurve);
            _feedbackShapeKnown = true;
            _feedbackGeometryRevision++;
        }
        _feedbackLength = batLength; _feedbackRadiusCurve = radiusCurve;
        _feedbackStartY = startY; _feedbackEndY = endY;
        _feedbackMargin = contactMargin; _feedbackAxisScale = axial;
        _feedbackRadialScale = radial; _feedbackBallRadius = ballRadiusWorld;
        _feedbackGeometryValid = true;
    }

    public float FeedbackSampleWidth(float planeDistance)
    {
        if (!_feedbackGeometryValid || !BatGeometry.Finite(planeDistance)) return 0f;
        float localY = planeDistance / _feedbackAxisScale;
        if (!BatGeometry.Finite(localY)) return 0f;
        localY = Mathf.Clamp(localY, _feedbackStartY, _feedbackEndY);
        return FeedbackLocalWidth(localY);
    }

    // Contour vertices must retain the original x / axialScale rounding; unlike
    // a candidate position they are not clamped to the contact range first.
    public float FeedbackOutlineWidth(float planeDistance)
    {
        if (!_feedbackGeometryValid || !BatGeometry.Finite(planeDistance)) return 0f;
        float localY = planeDistance / _feedbackAxisScale;
        if (!BatGeometry.Finite(localY)) return 0f;
        return FeedbackLocalWidth(localY);
    }

    private float FeedbackLocalWidth(float localY)
    {
        float normalized = Mathf.Clamp01(localY / _feedbackLength);
        float radius = _feedbackRadiusCurve.Evaluate(normalized);
        if (!BatGeometry.Finite(radius)) return 0f;
        return Mathf.Max(0f, radius) * _feedbackRadialScale + _feedbackBallRadius + _feedbackMargin;
    }

    public bool IsInsideContactRange(float localY)
    {
        if (!GeometrySettingsValid() || !BatGeometry.Finite(localY)) return false;
        return localY >= ContactStartLocalY() && localY <= ContactEndLocalY();
    }

    public float ContactQualityAtLocalY(float localY)
    {
        if (!GeometrySettingsValid() || !BatGeometry.Finite(localY)) return 0f;
        return BatGeometry.ContactQuality(BatGeometry.LocalYToNormalized(batLength, localY), contactStartNormalized,
            contactEndNormalized, sweetSpotNormalized, minimumQuality);
    }

    private bool GeometrySettingsValid()
    {
        return BatGeometry.IsValidGeometrySettings(batLength, radiusCurve, sweetSpotNormalized,
            contactStartNormalized, contactEndNormalized, contactMargin, minimumQuality);
    }

    public float EvaluateRawPower(float speed)
    {
        if (float.IsNaN(speed) || speed <= 0f || speed > float.MaxValue) return 0f;
        if (powerCurve == null) powerCurve = CreateDefaultPowerCurve();
        if (powerCurve.length == 0) return 0f;
        powerCurve.preWrapMode = WrapMode.ClampForever;
        powerCurve.postWrapMode = WrapMode.ClampForever;
        float power = powerCurve.Evaluate(speed);
        return float.IsNaN(power) ? 0f : Mathf.Clamp01(power);
    }

    private AnimationCurve CreateDefaultPowerCurve()
    {
        AnimationCurve curve = AnimationCurve.Linear(0f, 0f, 2.5f, 0f);
        curve.AddKey(2.75f, 0.03437588f);
        curve.AddKey(3f, 0.0657586f);
        curve.AddKey(3.5f, 0.1214268f);
        curve.AddKey(4f, 0.16951798f);
        curve.AddKey(5f, 0.25f);
        curve.AddKey(7.5f, 0.3962406f);
        curve.AddKey(10f, 0.5f);
        curve.AddKey(15f, 0.6462406f);
        curve.AddKey(20f, 0.75f);
        curve.AddKey(30f, 0.8962406f);
        curve.AddKey(40f, 1f);
        for (int i = 0; i < curve.length; i++) curve.SmoothTangents(i, i == 1 ? 1f : 0f);
        return curve;
    }

    private bool _battingDefaultsCaptured;
    private AnimationCurve _defaultPowerCurve;
    private AnimationCurve _defaultRadiusCurve;
    private float _defaultBatLength, _defaultSweetSpotNormalized, _defaultContactStartNormalized;
    private float _defaultContactEndNormalized, _defaultContactMargin, _defaultMinimumQuality, _defaultTimingYaw;
    private bool _defaultBuntEnabled, _defaultHomingEnabled;
    private float _defaultHomingRate;
    private float _defaultBonusTop, _defaultSpeedCap, _defaultGamma, _defaultWidthOffset, _defaultEarlyYaw, _defaultLateYaw;
    private float _defaultTimingWindow;
    private readonly float[] _defaultCapSettings = new float[14];

#if VVBC_PROFILING
    public void Start()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_Start();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_Start()
#else
    public void Start()
#endif
    {
        CaptureBattingDefaults();
        // The captured default is an independent curve and can also detect
        // in-place edits without allocating a second copy on the first Scan.
        _feedbackCurveSnapshot = _defaultRadiusCurve;
    }

    private void CaptureBattingDefaults()
    {
        if (_battingDefaultsCaptured) return;
        _defaultPowerCurve = CloneCurve(powerCurve);
        _defaultBatLength = batLength; _defaultRadiusCurve = CloneCurve(radiusCurve);
        _defaultSweetSpotNormalized = sweetSpotNormalized;
        _defaultContactStartNormalized = contactStartNormalized; _defaultContactEndNormalized = contactEndNormalized;
        _defaultContactMargin = contactMargin; _defaultMinimumQuality = minimumQuality;
        _defaultTimingYaw = timingYawDegrees;
        _defaultBuntEnabled = buntEnabled;
        _defaultHomingEnabled = homingEnabled; _defaultHomingRate = homingRate;
        _defaultBonusTop = battedSpeedBonusTopKmh; _defaultSpeedCap = battedSpeedCapKmh;
        _defaultGamma = speedQualityGamma; _defaultWidthOffset = contactWidthOffset;
        _defaultEarlyYaw = timingEarlyYawDegrees; _defaultLateYaw = timingLateYawDegrees;
        _defaultTimingWindow = timingWindowSeconds;
        _defaultCapSettings[0] = invalidWindowSeconds;
        _defaultCapSettings[1] = oneHandMovingDistance; _defaultCapSettings[2] = oneHandStillDistance;
        _defaultCapSettings[3] = wristStillDistance; _defaultCapSettings[4] = wristRotationDegrees;
        _defaultCapSettings[5] = pushDistance; _defaultCapSettings[6] = pushMaximumRotation;
        _defaultCapSettings[7] = handSpikeSpeed; _defaultCapSettings[8] = wristMinimumPower;
        _defaultCapSettings[9] = pushMinimumDirectionDot;
        _defaultCapSettings[10] = oneHandPowerCap; _defaultCapSettings[11] = wristPowerCap;
        _defaultCapSettings[12] = pushPowerCap; _defaultCapSettings[13] = spikePowerCap;
        _battingDefaultsCaptured = true;
    }

    public bool SetBattingPowerCurve(AnimationCurve curve)
    {
        if (curve == null) return false;
        Keyframe[] keys = curve.keys;
        CaptureBattingDefaults();
        AnimationCurve copy = new AnimationCurve();
        copy.keys = keys;
        powerCurve = copy;
        return true;
    }

    public bool SetBatGeometry(float length, AnimationCurve curve, float sweetSpot,
        float contactStart, float contactEnd, float margin, float quality)
    {
        if (!BatGeometry.IsValidBatGeometry(length, curve, sweetSpot, contactStart, contactEnd, margin, quality)) return false;
        CaptureBattingDefaults();
        bool measurementPointChanged = batLength != length || sweetSpotNormalized != sweetSpot;
        batLength = length; radiusCurve = CloneCurve(curve);
        sweetSpotNormalized = sweetSpot; contactStartNormalized = contactStart;
        contactEndNormalized = contactEnd; contactMargin = margin; minimumQuality = quality;
        if (measurementPointChanged) ResetContactHistory();
        return true;
    }

    public bool SetBattingTiming(float yawDegrees)
    {
        if (!ContactFinite(yawDegrees) || yawDegrees < 0f || yawDegrees > 90f) return false;
        CaptureBattingDefaults();
        timingYawDegrees = yawDegrees;
        return true;
    }

    // IDs are documented in bat-contact.md. Invalid settings leave all values unchanged.
    public bool SetBattingCapSetting(int setting, float value)
    {
        if (setting < 0 || setting >= 14 || !ContactFinite(value) || value < 0f ||
            (setting == 0 && value <= 0f) ||
            ((setting == 4 || setting == 6) && value > 180f) ||
            (setting >= 8 && value > 1f)) return false;
        CaptureBattingDefaults();
        ApplyBattingCapSetting(setting, value);
        return true;
    }

    private void ApplyBattingCapSetting(int setting, float value)
    {
        if (setting == 0) invalidWindowSeconds = value;
        else if (setting == 1) oneHandMovingDistance = value;
        else if (setting == 2) oneHandStillDistance = value;
        else if (setting == 3) wristStillDistance = value;
        else if (setting == 4) wristRotationDegrees = value;
        else if (setting == 5) pushDistance = value;
        else if (setting == 6) pushMaximumRotation = value;
        else if (setting == 7) handSpikeSpeed = value;
        else if (setting == 8) wristMinimumPower = value;
        else if (setting == 9) pushMinimumDirectionDot = value;
        else if (setting == 10) oneHandPowerCap = value;
        else if (setting == 11) wristPowerCap = value;
        else if (setting == 12) pushPowerCap = value;
        else if (setting == 13) spikePowerCap = value;
    }

    public void ResetBattingSettings()
    {
        CaptureBattingDefaults();
        powerCurve = CloneCurve(_defaultPowerCurve);
        bool measurementPointChanged = batLength != _defaultBatLength || sweetSpotNormalized != _defaultSweetSpotNormalized;
        batLength = _defaultBatLength; radiusCurve = CloneCurve(_defaultRadiusCurve);
        sweetSpotNormalized = _defaultSweetSpotNormalized;
        contactStartNormalized = _defaultContactStartNormalized; contactEndNormalized = _defaultContactEndNormalized;
        contactMargin = _defaultContactMargin; minimumQuality = _defaultMinimumQuality;
        if (measurementPointChanged) ResetContactHistory();
        timingYawDegrees = _defaultTimingYaw;
        buntEnabled = _defaultBuntEnabled;
        homingEnabled = _defaultHomingEnabled; homingRate = _defaultHomingRate;
        battedSpeedBonusTopKmh = _defaultBonusTop; battedSpeedCapKmh = _defaultSpeedCap;
        speedQualityGamma = _defaultGamma; contactWidthOffset = _defaultWidthOffset;
        timingEarlyYawDegrees = _defaultEarlyYaw; timingLateYawDegrees = _defaultLateYaw;
        timingWindowSeconds = _defaultTimingWindow;
        for (int i = 0; i < _defaultCapSettings.Length; i++) ApplyBattingCapSetting(i, _defaultCapSettings[i]);
    }

    private AnimationCurve CloneCurve(AnimationCurve curve)
    {
        if (curve == null) return null;
        AnimationCurve copy = new AnimationCurve();
        copy.keys = curve.keys;
        copy.preWrapMode = curve.preWrapMode;
        copy.postWrapMode = curve.postWrapMode;
        return copy;
    }
}
