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
#if VVBC_PROFILING
    public float EffectiveHomingRate()
    {
        double vvbcStart = VvbcBegin(2, false);
        float vvbcResult = VvbcBody_EffectiveHomingRate();
        VvbcEnd(2, vvbcStart);
        return vvbcResult;
    }
    private float VvbcBody_EffectiveHomingRate()
#else
    public float EffectiveHomingRate()
#endif
    {
        if (!homingEnabled || !ContactFinite(homingRate)) return 0f;
        return Mathf.Clamp01(homingRate);
    }

#if VVBC_PROFILING
    public bool SetHoming(bool enabled, float rate)
    {
        double vvbcStart = VvbcBegin(3, false);
        bool vvbcResult = VvbcBody_SetHoming(enabled, rate);
        VvbcEnd(3, vvbcStart);
        return vvbcResult;
    }
    private bool VvbcBody_SetHoming(bool enabled, float rate)
#else
    public bool SetHoming(bool enabled, float rate)
#endif
    {
        if (!ContactFinite(rate) || rate < 0f || rate > 1f) return false;
        CaptureBattingDefaults();
        homingEnabled = enabled;
        homingRate = rate;
        return true;
    }

#if VVBC_PROFILING
    public void SetBuntEnabled(bool enabled)
    {
        double vvbcStart = VvbcBegin(4, false);
        VvbcBody_SetBuntEnabled(enabled);
        VvbcEnd(4, vvbcStart);
    }
    private void VvbcBody_SetBuntEnabled(bool enabled)
#else
    public void SetBuntEnabled(bool enabled)
#endif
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
    [Tooltip("Contact Range buff: the speed contribution at the widened edge, as a fraction (1 at the normal edge, linear between). Provisional.")]
    [Range(0f, 1f)] public float contactExtensionMinimumScale = 0.25f;

    public float NormalSwingEarlyYaw() { return timingEarlyYawDegrees > 0f ? timingEarlyYawDegrees : timingYawDegrees; }
    public float NormalSwingLateYaw() { return timingLateYawDegrees > 0f ? timingLateYawDegrees : timingYawDegrees; }

    // topKmh above 162 (the formula's 45 m/s maximum) gives the bonus; capKmh above 0 the debuff
    // cap. Both 0: neither. Invalid values are rejected and leave the settings unchanged.
#if VVBC_PROFILING
    public bool SetBattedBallSpeed(float topKmh, float capKmh)
    {
        double vvbcStart = VvbcBegin(5, false);
        bool vvbcResult = VvbcBody_SetBattedBallSpeed(topKmh, capKmh);
        VvbcEnd(5, vvbcStart);
        return vvbcResult;
    }
    private bool VvbcBody_SetBattedBallSpeed(float topKmh, float capKmh)
#else
    public bool SetBattedBallSpeed(float topKmh, float capKmh)
#endif
    {
        if (!ContactFinite(topKmh) || !ContactFinite(capKmh) || topKmh < 0f || capKmh < 0f || topKmh > 400f || capKmh > 400f) return false;
        CaptureBattingDefaults();
        battedSpeedBonusTopKmh = topKmh;
        battedSpeedCapKmh = capKmh;
        return true;
    }

#if VVBC_PROFILING
    public bool SetSpeedQualityGamma(float gamma)
    {
        double vvbcStart = VvbcBegin(6, false);
        bool vvbcResult = VvbcBody_SetSpeedQualityGamma(gamma);
        VvbcEnd(6, vvbcStart);
        return vvbcResult;
    }
    private bool VvbcBody_SetSpeedQualityGamma(float gamma)
#else
    public bool SetSpeedQualityGamma(float gamma)
#endif
    {
        if (!ContactFinite(gamma) || gamma <= 0f || gamma > 10f) return false;
        CaptureBattingDefaults();
        speedQualityGamma = gamma;
        return true;
    }

#if VVBC_PROFILING
    public bool SetContactWidthOffset(float offsetMeters)
    {
        double vvbcStart = VvbcBegin(7, false);
        bool vvbcResult = VvbcBody_SetContactWidthOffset(offsetMeters);
        VvbcEnd(7, vvbcStart);
        return vvbcResult;
    }
    private bool VvbcBody_SetContactWidthOffset(float offsetMeters)
#else
    public bool SetContactWidthOffset(float offsetMeters)
#endif
    {
        if (!ContactFinite(offsetMeters) || offsetMeters < -0.5f || offsetMeters > 0.5f) return false;
        CaptureBattingDefaults();
        contactWidthOffset = offsetMeters;
        return true;
    }

    // 0 for either side: that side uses timingYawDegrees.
#if VVBC_PROFILING
    public bool SetTimingTolerance(float earlyDegrees, float lateDegrees)
    {
        double vvbcStart = VvbcBegin(8, false);
        bool vvbcResult = VvbcBody_SetTimingTolerance(earlyDegrees, lateDegrees);
        VvbcEnd(8, vvbcStart);
        return vvbcResult;
    }
    private bool VvbcBody_SetTimingTolerance(float earlyDegrees, float lateDegrees)
#else
    public bool SetTimingTolerance(float earlyDegrees, float lateDegrees)
#endif
    {
        if (!ContactFinite(earlyDegrees) || !ContactFinite(lateDegrees) || earlyDegrees < 0f || lateDegrees < 0f ||
            earlyDegrees > 90f || lateDegrees > 90f) return false;
        CaptureBattingDefaults();
        timingEarlyYawDegrees = earlyDegrees;
        timingLateYawDegrees = lateDegrees;
        return true;
    }

    public float SweetSpotLocalY() { return BatGeometry.NormalizedToLocalY(batLength, sweetSpotNormalized); }
    public float ContactStartLocalY() { return BatGeometry.NormalizedToLocalY(batLength, contactStartNormalized); }
    public float ContactEndLocalY() { return BatGeometry.NormalizedToLocalY(batLength, contactEndNormalized); }

#if VVBC_PROFILING
    public float ContactPlaneDistanceToLocalY(float distance)
    {
        double vvbcStart = VvbcBegin(9, false);
        float vvbcResult = VvbcBody_ContactPlaneDistanceToLocalY(distance);
        VvbcEnd(9, vvbcStart);
        return vvbcResult;
    }
    private float VvbcBody_ContactPlaneDistanceToLocalY(float distance)
#else
    public float ContactPlaneDistanceToLocalY(float distance)
#endif
    {
        float scale = body != null ? Mathf.Abs(body.transform.lossyScale.y) : 1f;
        if (!BatGeometry.Finite(distance) || !BatGeometry.Finite(scale) || scale <= 0.000001f) return float.NaN;
        return distance / scale;
    }

#if VVBC_PROFILING
    public float PlaneDistanceFromLocalY(float localY)
    {
        double vvbcStart = VvbcBegin(10, false);
        float vvbcResult = VvbcBody_PlaneDistanceFromLocalY(localY);
        VvbcEnd(10, vvbcStart);
        return vvbcResult;
    }
    private float VvbcBody_PlaneDistanceFromLocalY(float localY)
#else
    public float PlaneDistanceFromLocalY(float localY)
#endif
    {
        float scale = body != null ? Mathf.Abs(body.transform.lossyScale.y) : 1f;
        if (!BatGeometry.Finite(localY) || !BatGeometry.Finite(scale) || scale <= 0.000001f) return float.NaN;
        return localY * scale;
    }

#if VVBC_PROFILING
    public float NormalizedContactXAtLocalY(float localY)
    {
        double vvbcStart = VvbcBegin(11, false);
        float vvbcResult = VvbcBody_NormalizedContactXAtLocalY(localY);
        VvbcEnd(11, vvbcStart);
        return vvbcResult;
    }
    private float VvbcBody_NormalizedContactXAtLocalY(float localY)
#else
    public float NormalizedContactXAtLocalY(float localY)
#endif
    {
        return BatGeometry.NormalizedContactX(batLength, localY, contactStartNormalized,
            sweetSpotNormalized, contactEndNormalized);
    }

#if VVBC_PROFILING
    public float ContactWidthAtLocalY(float localY, float ballRadiusWorld)
    {
        double vvbcStart = VvbcBegin(12, false);
        float vvbcResult = VvbcBody_ContactWidthAtLocalY(localY, ballRadiusWorld);
        VvbcEnd(12, vvbcStart);
        return vvbcResult;
    }
    private float VvbcBody_ContactWidthAtLocalY(float localY, float ballRadiusWorld)
#else
    public float ContactWidthAtLocalY(float localY, float ballRadiusWorld)
#endif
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

#if VVBC_PROFILING
    public void PrepareFeedbackGeometry(float ballRadiusWorld)
    {
        double vvbcStart = VvbcBegin(13, false);
        VvbcBody_PrepareFeedbackGeometry(ballRadiusWorld);
        VvbcEnd(13, vvbcStart);
    }
    private void VvbcBody_PrepareFeedbackGeometry(float ballRadiusWorld)
#else
    public void PrepareFeedbackGeometry(float ballRadiusWorld)
#endif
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

#if VVBC_PROFILING
    public float FeedbackSampleWidth(float planeDistance)
    {
        double vvbcStart = VvbcBegin(14, false);
        float vvbcResult = VvbcBody_FeedbackSampleWidth(planeDistance);
        VvbcEnd(14, vvbcStart);
        return vvbcResult;
    }
    private float VvbcBody_FeedbackSampleWidth(float planeDistance)
#else
    public float FeedbackSampleWidth(float planeDistance)
#endif
    {
        if (!_feedbackGeometryValid || !BatGeometry.Finite(planeDistance)) return 0f;
        float localY = planeDistance / _feedbackAxisScale;
        if (!BatGeometry.Finite(localY)) return 0f;
        localY = Mathf.Clamp(localY, _feedbackStartY, _feedbackEndY);
        return FeedbackLocalWidth(localY);
    }

    // Contour vertices must retain the original x / axialScale rounding; unlike
    // a candidate position they are not clamped to the contact range first.
#if VVBC_PROFILING
    public float FeedbackOutlineWidth(float planeDistance)
    {
        double vvbcStart = VvbcBegin(15, false);
        float vvbcResult = VvbcBody_FeedbackOutlineWidth(planeDistance);
        VvbcEnd(15, vvbcStart);
        return vvbcResult;
    }
    private float VvbcBody_FeedbackOutlineWidth(float planeDistance)
#else
    public float FeedbackOutlineWidth(float planeDistance)
#endif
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

#if VVBC_PROFILING
    public bool IsInsideContactRange(float localY)
    {
        double vvbcStart = VvbcBegin(16, false);
        bool vvbcResult = VvbcBody_IsInsideContactRange(localY);
        VvbcEnd(16, vvbcStart);
        return vvbcResult;
    }
    private bool VvbcBody_IsInsideContactRange(float localY)
#else
    public bool IsInsideContactRange(float localY)
#endif
    {
        if (!GeometrySettingsValid() || !BatGeometry.Finite(localY)) return false;
        return localY >= ContactStartLocalY() && localY <= ContactEndLocalY();
    }

#if VVBC_PROFILING
    public float ContactQualityAtLocalY(float localY)
    {
        double vvbcStart = VvbcBegin(17, false);
        float vvbcResult = VvbcBody_ContactQualityAtLocalY(localY);
        VvbcEnd(17, vvbcStart);
        return vvbcResult;
    }
    private float VvbcBody_ContactQualityAtLocalY(float localY)
#else
    public float ContactQualityAtLocalY(float localY)
#endif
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

#if VVBC_PROFILING
    public float EvaluateRawPower(float speed)
    {
        double vvbcStart = VvbcBegin(18, false);
        float vvbcResult = VvbcBody_EvaluateRawPower(speed);
        VvbcEnd(18, vvbcStart);
        return vvbcResult;
    }
    private float VvbcBody_EvaluateRawPower(float speed)
#else
    public float EvaluateRawPower(float speed)
#endif
    {
        if (float.IsNaN(speed) || speed <= 0f || speed > float.MaxValue) return 0f;
        if (powerCurve == null) powerCurve = CreateDefaultPowerCurve();
        if (powerCurve.length == 0) return 0f;
        powerCurve.preWrapMode = WrapMode.ClampForever;
        powerCurve.postWrapMode = WrapMode.ClampForever;
        float power = powerCurve.Evaluate(speed);
        return float.IsNaN(power) ? 0f : Mathf.Clamp01(power);
    }

#if VVBC_PROFILING
    private AnimationCurve CreateDefaultPowerCurve()
    {
        double vvbcStart = VvbcBegin(19, false);
        AnimationCurve vvbcResult = VvbcBody_CreateDefaultPowerCurve();
        VvbcEnd(19, vvbcStart);
        return vvbcResult;
    }
    private AnimationCurve VvbcBody_CreateDefaultPowerCurve()
#else
    private AnimationCurve CreateDefaultPowerCurve()
#endif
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
    private readonly float[] _defaultCapSettings = new float[14];

#if VVBC_PROFILING
    public void Start()
    {
        double vvbcStart = VvbcBegin(0, false);
        VvbcBody_Start();
        VvbcEnd(0, vvbcStart);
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

#if VVBC_PROFILING
    private void CaptureBattingDefaults()
    {
        double vvbcStart = VvbcBegin(20, false);
        VvbcBody_CaptureBattingDefaults();
        VvbcEnd(20, vvbcStart);
    }
    private void VvbcBody_CaptureBattingDefaults()
#else
    private void CaptureBattingDefaults()
#endif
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
        powerCurve = new AnimationCurve(keys);
        return true;
    }

#if VVBC_PROFILING
    public bool SetBatGeometry(float length, AnimationCurve curve, float sweetSpot, float contactStart, float contactEnd, float margin, float quality)
    {
        double vvbcStart = VvbcBegin(21, false);
        bool vvbcResult = VvbcBody_SetBatGeometry(length, curve, sweetSpot, contactStart, contactEnd, margin, quality);
        VvbcEnd(21, vvbcStart);
        return vvbcResult;
    }
    private bool VvbcBody_SetBatGeometry(float length, AnimationCurve curve, float sweetSpot, float contactStart, float contactEnd, float margin, float quality)
#else
    public bool SetBatGeometry(float length, AnimationCurve curve, float sweetSpot,
        float contactStart, float contactEnd, float margin, float quality)
#endif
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

#if VVBC_PROFILING
    private void ApplyBattingCapSetting(int setting, float value)
    {
        double vvbcStart = VvbcBegin(22, false);
        VvbcBody_ApplyBattingCapSetting(setting, value);
        VvbcEnd(22, vvbcStart);
    }
    private void VvbcBody_ApplyBattingCapSetting(int setting, float value)
#else
    private void ApplyBattingCapSetting(int setting, float value)
#endif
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

#if VVBC_PROFILING
    public void ResetBattingSettings()
    {
        double vvbcStart = VvbcBegin(23, false);
        VvbcBody_ResetBattingSettings();
        VvbcEnd(23, vvbcStart);
    }
    private void VvbcBody_ResetBattingSettings()
#else
    public void ResetBattingSettings()
#endif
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
        for (int i = 0; i < _defaultCapSettings.Length; i++) ApplyBattingCapSetting(i, _defaultCapSettings[i]);
    }

    private AnimationCurve CloneCurve(AnimationCurve curve)
    {
        if (curve == null) return null;
        return new AnimationCurve(curve.keys) { preWrapMode = curve.preWrapMode, postWrapMode = curve.postWrapMode };
    }
}
