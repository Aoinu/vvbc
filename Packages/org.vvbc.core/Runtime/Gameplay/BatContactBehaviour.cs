using Tsukimi;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

// Local contact evaluator. Bat Motion invokes this after it records the pose.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class BatContactBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "BatContactBehaviour", "none" };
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
    public BallBehaviour flight;
    public BatMotionBehaviour motion;
    public UdonBehaviour feedbackListener;
    public Transform contactZone;
    [Tooltip("HomePlate defining the direction toward the pitcher.")]
    public StrikeZoneBehaviour strikeZone;
    [Tooltip("Independent contact box half extents, in metres.")]
    public Vector3 zoneHalfSize = new Vector3(1.5f, 1.5f, 1.5f);
    // Used only by legacy standalone instances without a HomePlate reference.
    [HideInInspector] public Vector3 centerDirection = Vector3.forward;
    public float maxExtrapolation = 0.025f;
    public float sprayScale = 1f;
    public float launchScale = 1f;
    [Header("Batted Ball Spin")]
    [Tooltip("Peak batted-ball spin in rpm, reached where Spin Curve outputs 1. Must be finite and >= 0.")]
    public float maxSpinRpm = 2000f;
    [Tooltip("Input: abs(normalized Y contact offset), 0..1. Output: fraction of Max Spin Rpm, 0..1. Spin direction comes from the sign of the offset. Default is x^2.")]
    public AnimationCurve spinCurve;
    [Header("Diagnostics")]
    [Tooltip("Log one line per confirmed contact with its Bunt and Homing evaluation.")]
    public bool debugLogging;

    private int _sequence = -1;
    private int _collisionSequence = -1;
    private int _collisionRevision = -1;
    private int _historyRevision = -1;
    private double _scannedUntil;
    private bool _enteredZone;
    private bool _opportunityEnded;
    private double _activationTime = -double.MaxValue;
    private bool _bindRetryPending;
    private bool _shutdown;
    private Vector3 _previousY;
    private Vector3 _centerDirectionSnapshot;
    private bool _hasPreviousY;
    private bool _pendingY;
    private double _pendingYTime;
    private Vector3 _ballPosition, _ballVelocity, _ballSpin;
    private Vector3 _core, _coreVelocity, _batOmega, _axis, _y, _normal, _referenceVelocity;
    private Quaternion _rotation;
    private float _planeValue;
    // Bunt Pattern A evidence for the current pitch: the last scanned time the
    // Ball was outside the zone, and the sweet-spot state just before entry.
    private int _buntEntryState;
    private bool _hasLastOutside;
    private double _lastOutsideTime, _buntEntryTime;
    // Written by ClassifyCandidate / BuntPower for the candidate being accepted.
    private int _candidatePattern;
    private float _candidateUpperGrip, _candidateX, _candidateY, _candidateLocalY;
    private float _candidateNormalWidth, _candidateWidth, _candidateHomingRate;
    private float _candidateForwardSpeed, _candidateBuntCap;
    private bool _candidatePulled;
    // Batting perks of the candidate: its signed timing sine (positive early) and where it lies
    // in a Contact Range band (0 inside the normal width).
    private float _candidateTimingSine, _candidateExtension;
    // Set before PrepareCandidate: the point the plane tests and the result use (the Ball at a
    // plane crossing, the line point Q of a line candidate) and its timing offset (0 at a crossing).
    private Vector3 _contactPoint;
    private float _candidateOffset;
    // Written by PrepareCandidate for the state of Evaluate at the candidate's time.
    private Vector3 _candidateRoot;
    private float _candidatePx, _candidatePy, _candidateBallRadius, _candidateReferenceSpeed, _candidateRawPower;
    // What the Ball is handed: the physical Ball of the scan point that decided the contact.
    private double _handoffTime;
    private Vector3 _handoffPosition, _handoffVelocity, _handoffSpin;
    // Timing window (bat-contact.md, line evaluation). _window and the gates are this pose
    // event's copies of the Bat's settings; without a window (_windowOn false, tested as a
    // bool: no extern) every path below is as it was.
    private bool _windowOn;
    private float _window, _squareSine, _windowEarlyYaw, _windowLateYaw;
    // The remembered candidate: its time, |timing sine|, whether it is inside the square yaw,
    // and whether it is a plane crossing (legal only through the perk's wider yaw gate).
    private bool _lineHeld, _lineHeldSquare, _lineHeldCrossing;
    private double _lineHeldTime;
    private float _lineHeldAbsSine;
    // The scan point handed to _LinePoint / _AfterCrossing / _AdoptHeld, and their answer.
    private double _pointTime, _lineCheckedTime;
    private float _pointOffset, _pointAbsSine;
    private bool _pointSquare, _lineContact;
    [HideInInspector] public double feedbackCandidateTime;
    [HideInInspector] public bool feedbackTrailActive;
    // Set by Feedback: bat poses are only worth forwarding while its trail is entered.
    [HideInInspector] public bool feedbackPoseWanted;
    public double contactTime;
    public Vector3 contactPosition;
    public Vector3 resultVelocity;
    public Vector3 resultSpin;
    public float contactQuality;
    public float finalBatPower;
    public int contactPitchSequence;
    public int contactSequence;
    public bool contactValid;
    public bool ballSampleExtrapolated;
    public bool batSampleExtrapolated;
    public Vector3 snapshotBatCorePosition;
    public Vector3 snapshotBatRootPosition;
    public Quaternion snapshotBatRotation;
    public Vector3 snapshotBatCoreVelocity;
    public Vector3 snapshotBatAngularVelocity;
    public Vector3 snapshotX, snapshotY, snapshotN;
    public float snapshotPlaneX, snapshotPlaneY, snapshotNormalizedX, snapshotNormalizedY;
    public Vector3 snapshotIncomingVelocity, snapshotIncomingSpin;
    public Quaternion snapshotBallRotation;
    public bool snapshotBallRotationValid;
    public float snapshotReferenceSpeed, snapshotRawPower, snapshotPowerCap;
    public int snapshotPowerCapReason, snapshotHeldHands;
    // Bunt / Homing diagnostics of the confirmed contact. snapshotPlaneX/Y stay
    // the physical Ball coordinates; the corrected pair is what the result used.
    public bool contactIsBunt;
    public int contactBuntPattern;
    public int snapshotBuntEntryState;
    public double snapshotBuntEntryTime; public float snapshotUpperGripFraction;
    public float snapshotBuntPowerCap, snapshotContactForwardSpeed;
    public bool snapshotPulled;
    public float snapshotNormalWidth, snapshotEffectiveWidth, snapshotHomingRate;
    public float snapshotCorrectedPlaneX, snapshotCorrectedPlaneY;
    // Batting perk diagnostics of the confirmed contact (neutral values without perks).
    public float snapshotTimingSine, snapshotExtensionFraction, snapshotSpeedGamma;
    // Timing window: seconds from the candidate to the Ball's plane crossing along its velocity
    // (positive: the swing was early); 0 for a plane-crossing contact.
    public float snapshotTimingOffset;
    public float snapshotSpeedBonusMax, snapshotSpeedCap;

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
        if (flight != null)
        {
            flight.contactListener = GetComponent<UdonBehaviour>();
            // Every client: no fielder catches the pitch where the batter can still hit it.
            flight.SetContactZone(contactZone, zoneHalfSize);
        }
        // Never trust an authored Bat reference: resolve this client's PlayerObject.
        if (motion != null)
        {
            motion.SetContactListenerActive(GetComponent<UdonBehaviour>(), false);
            motion = null;
        }
        if (CanUseContact()) BindMotion();
    }

    public Vector3 CenterDirection()
    {
        if (strikeZone != null) return StrikeZoneGeometry.Forward(strikeZone.PlateTransform().forward);
        // Keep existing standalone contact prefabs usable until migrated.
        return StrikeZoneGeometry.Forward(centerDirection);
    }

    // Evaluated once at contact. An unset curve falls back to the default x^2.
    public float EvaluateSpinRatio(float normalizedY)
    {
        float offset = Mathf.Clamp01(Mathf.Abs(normalizedY));
        float ratio = spinCurve != null ? spinCurve.Evaluate(offset) : offset * offset;
        return float.IsNaN(ratio) ? 0f : Mathf.Clamp01(ratio);
    }

    public float EvaluateRawPower(float speed)
    {
        return motion != null ? motion.EvaluateRawPower(speed) : 0f;
    }

    // Physics.IgnoreCollision is local. Apply it to every player's Bat on each
    // launch, after the ball collider has been enabled on this client.
#if VVBC_PROFILING
    public void IgnorePlayerBatCollisions()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_IgnorePlayerBatCollisions();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_IgnorePlayerBatCollisions()
#else
    public void IgnorePlayerBatCollisions()
#endif
    {
        if (flight == null || flight.ballCollider == null) return;
        VRCPlayerApi[] players = new VRCPlayerApi[VRCPlayerApi.GetPlayerCount()];
        VRCPlayerApi.GetPlayers(players);
        // Player ids only grow, so the same count and id sum means the same players.
        int idSum = 0;
        for (int i = 0; i < players.Length; i++)
            if (players[i] != null) idSum += players[i].playerId;
        if (!_playerBatsComplete || _playerBatCount != players.Length || _playerBatIdSum != idSum)
        {
            FindPlayerBats(players);
            _playerBatCount = players.Length; _playerBatIdSum = idSum;
        }
        _IgnoreKnownPlayerBats();
    }

    // The players' Bats are searched only when the players change, or while a player's
    // PlayerObjects have not produced a Bat yet; each launch then re-applies the ignores.
    private BatMotionBehaviour[] _playerBats = new BatMotionBehaviour[0];
    private bool _playerBatsComplete;
    private int _playerBatCount = -1, _playerBatIdSum;

    private void FindPlayerBats(VRCPlayerApi[] players)
    {
        BatMotionBehaviour[] found = new BatMotionBehaviour[players.Length];
        int n = 0;
        bool complete = true;
        for (int i = 0; i < players.Length; i++)
        {
            if (players[i] == null) { complete = false; continue; }
            GameObject[] objects = Networking.GetPlayerObjects(players[i]);
            bool any = false;
            if (objects != null)
            {
                for (int j = 0; j < objects.Length; j++)
                {
                    if (objects[j] == null) continue;
                    BatMotionBehaviour candidate = objects[j].GetComponentInChildren<BatMotionBehaviour>(true);
                    if (candidate == null) continue;
                    if (n == found.Length)
                    {
                        BatMotionBehaviour[] grown = new BatMotionBehaviour[n + 4];
                        for (int k = 0; k < n; k++) grown[k] = found[k];
                        found = grown;
                    }
                    found[n++] = candidate;
                    any = true;
                }
            }
            if (!any) complete = false;
        }
        BatMotionBehaviour[] bats = new BatMotionBehaviour[n];
        for (int k = 0; k < n; k++) bats[k] = found[k];
        _playerBats = bats;
        _playerBatsComplete = complete;
    }

    // Kept apart so each call into a Bat saves only the loop counter.
    public void _IgnoreKnownPlayerBats()
    {
        for (int i = 0; i < _playerBats.Length; i++)
            if (_playerBats[i] != null) _playerBats[i].IgnoreBallCollision(flight.ballCollider);
    }

#if VVBC_PROFILING
    public void BindMotion()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_BindMotion();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_BindMotion()
#else
    public void BindMotion()
#endif
    {
        _bindRetryPending = false;
        if (_shutdown || !CanUseContact()) return;
        if (motion == null)
        {
            VRCPlayerApi player = Networking.LocalPlayer;
            if (player != null)
            {
                GameObject[] objects = Networking.GetPlayerObjects(player);
                if (objects != null)
                {
                    for (int i = 0; i < objects.Length; i++)
                    {
                        if (objects[i] == null) continue;
                        BatMotionBehaviour candidate = objects[i].GetComponentInChildren<BatMotionBehaviour>(true);
                        if (candidate == null) continue;
                        if (motion != null) { motion = null; break; }
                        motion = candidate;
                    }
                }
            }
        }
        if (motion != null)
        {
            motion.RegisterContactListener(GetComponent<UdonBehaviour>(), flight != null && flight.flying && !flight.contactConsumed);
            if (feedbackListener != null) feedbackListener.SendCustomEvent("OnContactAccessGained");
        }
        else if (!_bindRetryPending)
        {
            _bindRetryPending = true;
            SendCustomEventDelayedFrames(nameof(BindMotion), 60);
        }
    }

    // The LocalRig is ending: no further contact, and the Bat forgets this listener.
#if VVBC_PROFILING
    public void Shutdown()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_Shutdown();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_Shutdown()
#else
    public void Shutdown()
#endif
    {
        _shutdown = true;
        UdonBehaviour self = GetComponent<UdonBehaviour>();
        if (motion != null) motion.UnregisterContactListener(self);
        motion = null;
        contactValid = false;
        if (flight != null && flight.contactListener == self) flight.contactListener = null;
    }

    private bool CanUseContact()
    {
        return !_shutdown && (strikeZone == null || !strikeZone.useBatterOccupancy || strikeZone.IsLocalOccupant());
    }

#if VVBC_PROFILING
    public void OnOccupancyChanged()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_OnOccupancyChanged();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_OnOccupancyChanged()
#else
    public void OnOccupancyChanged()
#endif
    {
        if (CanUseContact())
        {
            if (motion == null)
            {
                _activationTime = Time.timeAsDouble;
                _sequence = -1;
                if (!_bindRetryPending) BindMotion();
            }
            return;
        }
        if (feedbackListener != null) feedbackListener.SendCustomEvent("OnContactAccessLost");
        if (motion != null) motion.SetContactListenerActive(GetComponent<UdonBehaviour>(), false);
        motion = null;
        _sequence = -1;
        contactValid = false;
        _enteredZone = false;
        _opportunityEnded = false;
        _hasPreviousY = false; _pendingY = false;
        _lineHeld = false;
        ResetBuntEntry();
    }

#if VVBC_PROFILING
    public void OnBallPitchStarted()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_OnBallPitchStarted();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_OnBallPitchStarted()
#else
    public void OnBallPitchStarted()
#endif
    {
        if (!CanUseContact() || flight == null || !flight.flying || flight.contactConsumed) return;
        _activationTime = Time.timeAsDouble;
        _sequence = -1;
        if (motion != null) motion.SetContactListenerActive(GetComponent<UdonBehaviour>(), true);
        else if (!_bindRetryPending) BindMotion();
    }

#if VVBC_PROFILING
    public void OnBallPitchStopped()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_OnBallPitchStopped();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_OnBallPitchStopped()
#else
    public void OnBallPitchStopped()
#endif
    {
        if (motion != null) motion.SetContactListenerActive(GetComponent<UdonBehaviour>(), false);
    }

#if VVBC_PROFILING
    public void OnBatContactPose()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_OnBatContactPose();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_OnBatContactPose()
#else
    public void OnBatContactPose()
#endif
    {
        if (!CanUseContact())
        {
            OnOccupancyChanged();
            return;
        }
        if (flight == null || !flight.flying || flight.contactConsumed)
        {
            if (motion != null) motion.SetContactListenerActive(GetComponent<UdonBehaviour>(), false);
            return;
        }
        if (feedbackTrailActive && feedbackPoseWanted && feedbackListener != null && flight != null && flight.flying)
            feedbackListener.SendCustomEvent("OnFeedbackBatPose");
        if (flight == null || motion == null || contactZone == null || !flight.flying || flight.contactConsumed) return;
        if (_collisionSequence != flight.flightSequence || _collisionRevision != motion.contactRevision)
        {
            motion.IgnoreBallCollision(flight.ballCollider);
            _collisionSequence = flight.flightSequence;
            _collisionRevision = motion.contactRevision;
        }
        if (_sequence != flight.flightSequence)
        {
            _sequence = flight.flightSequence;
            contactValid = false;
            _scannedUntil = System.Math.Max(motion.contactPreviousTime, _activationTime);
            _enteredZone = false;
            _farPhaseOver = false;
            _opportunityEnded = false;
            _hasPreviousY = false; _pendingY = false;
            _historyRevision = motion.contactHistoryRevision;
            _lineHeld = false; _lineCheckedTime = -1.0;
            ResetBuntEntry();
        }
        if (_opportunityEnded) return;
        if (_historyRevision != motion.contactHistoryRevision)
        {
            _historyRevision = motion.contactHistoryRevision;
            _scannedUntil = System.Math.Max(motion.contactOldestTime, _activationTime);
            _hasPreviousY = false; _pendingY = false;
            _lineHeld = false; _lineCheckedTime = -1.0;
            OnBuntHistoryReset();
        }
        double start = System.Math.Max(_scannedUntil, System.Math.Max(motion.contactOldestTime, flight.oldestMotionTime));
        double end = System.Math.Min(motion.contactLatestTime, flight.latestMotionTime + Mathf.Clamp(maxExtrapolation, 0f, 0.03f));
        // Far phase: while the ball cannot have come within reach of the zone, the whole
        // range is provably outside it. This leaves the same state as the per-interval
        // broad phase below, from the Ball's public fields alone (no call into the Ball or Bat).
        // It is tried only until the ball first comes near, and lives in its own public method so
        // that its values are not saved around every call of the scan below.
        if (end > start && !_enteredZone && !_farPhaseOver)
        {
            _farStart = start; _farEnd = end;
            _FarPhase();
            if (!_farPhaseOver) return;
        }
        _centerDirectionSnapshot = CenterDirection();
        _window = motion.timingWindowSeconds;
        _windowOn = _window > 0f;
        if (_windowOn) _ReadWindowGates(); else _lineHeld = false;
        while (end > start)
        {
            double boundary = motion.NextContactSampleTime(start, end);
            boundary = flight.NextMotionSampleTime(start, boundary);
            if (boundary <= start) return;
            // Broad phase: before the first zone entry, a path provably outside
            // the zone has no candidate and no state change. Only the direction
            // history of the last skipped interval is rebuilt later.
            if (!_enteredZone && flight.ContactPathOutsideBox(start, boundary, maxExtrapolation, contactZone, zoneHalfSize))
            {
                _pendingY = true; _pendingYTime = boundary;
                _hasLastOutside = true; _lastOutsideTime = boundary;
                _scannedUntil = boundary;
                start = boundary;
                continue;
            }
            if (_pendingY)
            {
                _pendingY = false;
                if (Evaluate(_pendingYTime)) { _previousY = _y; _hasPreviousY = true; }
            }
            if (ScanInterval(start, boundary)) return;
            _scannedUntil = boundary;
            start = boundary;
        }
    }

    private bool _farPhaseOver;
    private double _farStart, _farEnd;

    // Skips [_farStart, _farEnd] when the latest ball sample is outside the zone box by more than
    // the path can travel in that range; otherwise ends the far phase for this pitch.
    public void _FarPhase()
    {
        double latest = flight.latestMotionTime;
        float reach = (float)(System.Math.Max(_farEnd, latest) - System.Math.Min(_farStart, latest));
        // 0.04 s covers one history step and its Hermite hull; the factor and the constants
        // cover the extrapolated tail.
        float bound = (1.1f * Mathf.Sqrt(flight.motionMaxSpeedSq) + 2f) * (reach + 0.04f) + 0.1f;
        Vector3 local = contactZone.InverseTransformPoint(flight.latestMotionPosition);
        Vector3 zoneScale = contactZone.lossyScale;
        if ((Mathf.Abs(local.x) - zoneHalfSize.x) * Mathf.Abs(zoneScale.x) > bound ||
            (Mathf.Abs(local.y) - zoneHalfSize.y) * Mathf.Abs(zoneScale.y) > bound ||
            (Mathf.Abs(local.z) - zoneHalfSize.z) * Mathf.Abs(zoneScale.z) > bound)
        {
            _pendingY = true; _pendingYTime = _farEnd;
            _hasLastOutside = true; _lastOutsideTime = _farEnd;
            _scannedUntil = _farEnd;
            return;
        }
        _farPhaseOver = true;
    }

    // Each interval lies within one Bat and one Ball history segment, or the
    // permitted extrapolated tail. Evaluate roots in chronological order.
    private bool ScanInterval(double start, double end)
    {
        double left = start;
        if (!Evaluate(left)) return false;
        bool startsInside = InsideZone(_ballPosition);
        if (startsInside) _enteredZone = true;
        else if (_enteredZone)
        {
            _opportunityEnded = true;
            if (_lineHeld) { _pointTime = left; _AdoptHeld(); }
            return true;
        }
        else { _hasLastOutside = true; _lastOutsideTime = left; }
        float leftValue = _planeValue;
        // Plain nested tests of bool fields: without a window this is one branch, no extern.
        if (_windowOn)
        {
            if (startsInside)
            {
                if (left != _lineCheckedTime)
                {
                    _pointTime = left;
                    _LinePoint();
                    if (_lineContact) return true;
                }
            }
        }
        for (int i = 1; i <= 4; i++)
        {
            double right = start + (end - start) * (i / 4f);
            if (!Evaluate(right)) return false;
            float rightValue = _planeValue;
            bool rightInside = InsideZone(_ballPosition);
            if ((leftValue < 0f && rightValue >= 0f) || (leftValue > 0f && rightValue <= 0f) ||
                (leftValue == 0f && rightValue != 0f))
            {
                double a = left; double b = right; float fa = leftValue;
                for (int j = 0; j < 8; j++)
                {
                    double mid = (a + b) * 0.5;
                    if (!Evaluate(mid)) return false;
                    if ((fa < 0f && _planeValue < 0f) || (fa > 0f && _planeValue > 0f))
                    { a = mid; fa = _planeValue; }
                    else b = mid;
                }
                double candidateTime = (a + b) * 0.5;
                if (Evaluate(candidateTime))
                {
                    if (AcceptCandidate(candidateTime)) return true;
                    if (_windowOn)
                    {
                        _pointTime = candidateTime;
                        _AfterCrossing();
                        if (_lineContact) return true;
                    }
                }
                // The bracket end is a scan point of the timing window: restore its state.
                if (_windowOn)
                {
                    if (!Evaluate(right)) return false;
                }
            }
            if (rightInside) _enteredZone = true;
            else if (_enteredZone)
            {
                _opportunityEnded = true;
                if (_lineHeld) { _pointTime = right; _AdoptHeld(); }
                return true;
            }
            else { _hasLastOutside = true; _lastOutsideTime = right; }
            if (_windowOn)
            {
                if (rightInside)
                {
                    _pointTime = right;
                    _LinePoint();
                    if (_lineContact) return true;
                }
            }
            left = right;
            leftValue = rightValue;
        }
        if (Evaluate(end))
        {
            _previousY = _y;
            _hasPreviousY = true;
        }
        return false;
    }

    private bool Evaluate(double time)
    {
        if (!flight.TrySampleContactMotion(time, maxExtrapolation) || !motion.TrySampleContactPose(time, maxExtrapolation)) return false;
        _ballPosition = flight.sampledPosition;
        _ballVelocity = flight.sampledVelocity;
        _ballSpin = flight.sampledAngularVelocity;
        _core = motion.contactSamplePosition;
        _rotation = motion.contactSampleRotation;
        _coreVelocity = motion.contactSampleVelocity;
        _batOmega = motion.contactSampleAngularVelocity;
        _referenceVelocity = motion.contactSampleReferenceVelocity;
        if (!BuildPlane(_rotation * Vector3.up, _ballVelocity, _centerDirectionSnapshot)) return false;
        _planeValue = Vector3.Dot(_ballPosition - _core, _normal);
        return !float.IsNaN(_planeValue) && _planeValue <= float.MaxValue && _planeValue >= -float.MaxValue;
    }

    private bool BuildPlane(Vector3 axis, Vector3 velocity, Vector3 centerDirectionValue)
    {
        _axis = axis;
        if (!FiniteVector(_axis) || !FiniteVector(velocity) || !FiniteVector(centerDirectionValue) ||
            _axis.sqrMagnitude < 0.0000000001f || centerDirectionValue.sqrMagnitude < 0.00000001f) return false;
        _axis = _axis.normalized;
        Vector3 incoming = velocity.magnitude < 0.1f ? -centerDirectionValue.normalized : velocity.normalized;
        _y = Vector3.Cross(incoming, _axis);
        if (_y.sqrMagnitude < 0.000001f)
        {
            _y = _hasPreviousY ? _previousY - Vector3.Dot(_previousY, _axis) * _axis : Vector3.zero;
            if (_y.sqrMagnitude < 0.000001f) _y = Vector3.Cross(-centerDirectionValue.normalized, _axis);
            if (_y.sqrMagnitude < 0.000001f) _y = Vector3.Cross(Vector3.up, _axis);
            if (_y.sqrMagnitude < 0.000001f) _y = Vector3.Cross(Vector3.Cross(Vector3.up, centerDirectionValue.normalized), _axis);
        }
        if (_y.sqrMagnitude < 0.000001f) return false;
        _y = _y.normalized;
        _normal = Vector3.Cross(_axis, _y).normalized;
        return true;
    }

    private bool FiniteVector(Vector3 v)
    {
        return !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsNaN(v.z) &&
            v.x <= float.MaxValue && v.x >= -float.MaxValue &&
            v.y <= float.MaxValue && v.y >= -float.MaxValue && v.z <= float.MaxValue && v.z >= -float.MaxValue;
    }

    private bool InsideZone(Vector3 position)
    {
        Vector3 p = contactZone.InverseTransformPoint(position);
        return Mathf.Abs(p.x) <= zoneHalfSize.x && Mathf.Abs(p.y) <= zoneHalfSize.y && Mathf.Abs(p.z) <= zoneHalfSize.z;
    }

    // Shared path for normal swings and Bunts: one candidate search, timing
    // gate, quality, BallResultMath and hand-off. A Bunt only widens the
    // contact width and limits Power; Homing only moves the virtual contact
    // coordinates of a normal swing. Both are decided before any width test,
    // so the standard width never rejects a candidate they would accept.
    private bool AcceptCandidate(double time)
    {
        if (!InsideZone(_ballPosition)) return false;
        // One gate wide enough for either kind of swing; the kind's own gate follows once the
        // candidate is classified (a normal swing's early / late tolerances, a Bunt's symmetric).
        _candidateTimingSine = BattingAssist.TimingSine(_axis, _centerDirectionSnapshot);
        if (!BattingAssist.TimingAccepts(_candidateTimingSine, Mathf.Max(motion.NormalSwingEarlyYaw(), motion.timingYawDegrees),
            Mathf.Max(motion.NormalSwingLateYaw(), motion.timingYawDegrees))) return false;
        _contactPoint = _ballPosition;
        _candidateOffset = 0f;
        if (!PrepareCandidate(time)) return false;
        bool bunt = _candidatePattern != BattingAssist.BuntNone;
        if (!KindTimingAccepts(bunt)) return false;
        // Timing window: a normal swing's crossing beyond the standard yaw (legal only through
        // Timing Tolerance) is one more candidate, compared by its yaw with the line candidates.
        if (_windowOn && !bunt &&
            !BattingAssist.TimingAccepts(_candidateTimingSine, motion.timingYawDegrees, motion.timingYawDegrees))
        {
            float absSine = Mathf.Abs(_candidateTimingSine);
            if (BattingAssist.ReplacesCandidate(_lineHeld, _lineHeldSquare, _lineHeldAbsSine, false, absSine))
            {
                _lineHeld = true; _lineHeldSquare = false; _lineHeldCrossing = true;
                _lineHeldTime = time; _lineHeldAbsSine = absSine;
            }
            return false;
        }
        _handoffTime = time;
        _handoffPosition = _ballPosition; _handoffVelocity = _ballVelocity; _handoffSpin = _ballSpin;
        return CommitCandidate(time);
    }

    // The Bat root, the plane coordinates of _contactPoint, raw Power and the classification
    // (Bunt or normal swing, Homing, length range, width) for the state of Evaluate(time).
    private bool PrepareCandidate(double time)
    {
        _candidateRoot = motion.contactSampleRootPosition;
        Vector3 delta = _contactPoint - _core;
        _candidatePx = Vector3.Dot(delta, _axis);
        _candidatePy = Vector3.Dot(delta, _y);
        if (flight.ballCollider == null) return false;
        _candidateBallRadius = BatGeometry.EffectiveSphereRadius(
            flight.ballCollider.radius, flight.ballCollider.transform.lossyScale);
        _candidateReferenceSpeed = _referenceVelocity.magnitude;
        _candidateRawPower = EvaluateRawPower(_candidateReferenceSpeed);
        return ClassifyCandidate(time, _candidatePx, _candidatePy, _candidateRawPower, _candidateBallRadius);
    }

    // ---- Timing window (bat-contact.md, line evaluation) ----

    // This pose event's copies of the Bat's gates, read only while a window is set.
    public void _ReadWindowGates()
    {
        _squareSine = Mathf.Sin(motion.timingSquareYawDegrees * Mathf.Deg2Rad);
        _windowEarlyYaw = motion.timingEarlyYawDegrees > 0f ? motion.timingEarlyYawDegrees : motion.timingYawDegrees;
        _windowLateYaw = motion.timingLateYawDegrees > 0f ? motion.timingLateYawDegrees : motion.timingYawDegrees;
    }

    // One scan point of the timing window: the state of Evaluate(_pointTime), with the physical
    // Ball inside the zone. Decides the remembered candidate once the Ball has passed the Bat
    // plane; otherwise tests this point as a line candidate (the cheap, local tests first, the
    // plane tests in the Bat only for a point that could replace the remembered one). A public
    // method without locals: the calls into the Bat save nothing of the scan.
    public void _LinePoint()
    {
        _lineContact = false;
        _lineCheckedTime = _pointTime;
        _pointOffset = BattingAssist.LineOffset(_planeValue, Vector3.Dot(_ballVelocity, _normal));
        if (BattingAssist.DecidesHeld(_lineHeld, _lineHeldSquare, _pointOffset, _window)) { _AdoptHeld(); return; }
        if (!BattingAssist.InsideWindow(_pointOffset, _window)) return;
        _candidateTimingSine = BattingAssist.TimingSine(_axis, _centerDirectionSnapshot);
        if (!BattingAssist.TimingAccepts(_candidateTimingSine, _windowEarlyYaw, _windowLateYaw)) return;
        _pointAbsSine = Mathf.Abs(_candidateTimingSine);
        _pointSquare = _pointAbsSine <= _squareSine;
        if (!BattingAssist.ReplacesCandidate(_lineHeld, _lineHeldSquare, _lineHeldAbsSine, _pointSquare, _pointAbsSine)) return;
        _contactPoint = _ballPosition + _ballVelocity * _pointOffset;
        if (!InsideZone(_contactPoint)) return;
        // A Bunt is decided at the plane crossing only.
        if (!PrepareCandidate(_pointTime) || _candidatePattern != BattingAssist.BuntNone) return;
        if (_pointOffset < 0f && _pointSquare)
        {
            // The Ball has passed the plane and the Bat is square: this candidate, now.
            _lineHeld = false;
            _candidateOffset = _pointOffset;
            _handoffTime = _pointTime;
            _handoffPosition = _ballPosition; _handoffVelocity = _ballVelocity; _handoffSpin = _ballSpin;
            _lineContact = CommitCandidate(_pointTime);
            return;
        }
        _lineHeld = true; _lineHeldSquare = _pointSquare; _lineHeldCrossing = false;
        _lineHeldTime = _pointTime; _lineHeldAbsSine = _pointAbsSine;
    }

    // The plane crossing at _pointTime was evaluated and is not the contact: a remembered
    // candidate inside the square yaw is the first one in time, so it is taken now.
    public void _AfterCrossing()
    {
        _lineContact = false;
        if (_lineHeld && _lineHeldSquare) _AdoptHeld();
    }

    // Confirms the remembered candidate from the Bat and Ball state at its own time. The Ball
    // is handed the physical Ball of the deciding scan point (the state of Evaluate(_pointTime));
    // a remembered plane crossing is handed its own crossing, where the Ball was on the Bat.
    public void _AdoptHeld()
    {
        _lineContact = false;
        _lineHeld = false;
        _handoffTime = _pointTime;
        _handoffPosition = _ballPosition; _handoffVelocity = _ballVelocity; _handoffSpin = _ballSpin;
        if (!Evaluate(_lineHeldTime)) return;
        _candidateTimingSine = BattingAssist.TimingSine(_axis, _centerDirectionSnapshot);
        if (_lineHeldCrossing)
        {
            _candidateOffset = 0f;
            _contactPoint = _ballPosition;
            _handoffTime = _lineHeldTime;
            _handoffPosition = _ballPosition; _handoffVelocity = _ballVelocity; _handoffSpin = _ballSpin;
        }
        else
        {
            _candidateOffset = BattingAssist.LineOffset(_planeValue, Vector3.Dot(_ballVelocity, _normal));
            if (!BattingAssist.InsideWindow(_candidateOffset, _window)) return;
            _contactPoint = _ballPosition + _ballVelocity * _candidateOffset;
        }
        if (!PrepareCandidate(_lineHeldTime) || _candidatePattern != BattingAssist.BuntNone) return;
        _lineContact = CommitCandidate(_lineHeldTime);
    }

    // The result of the prepared candidate (the state of Evaluate(time), _contactPoint and the
    // values of PrepareCandidate) and its hand-off to the Ball, Feedback and the diagnostics.
    private bool CommitCandidate(double time)
    {
        bool bunt = _candidatePattern != BattingAssist.BuntNone;
        Vector3 center = _centerDirectionSnapshot;
        Vector3 batRootPosition = _candidateRoot;
        float px = _candidatePx;
        float py = _candidatePy;
        float referenceSpeed = _candidateReferenceSpeed;
        float rawPower = _candidateRawPower;
        BallResultSnapshot snapshot = new BallResultSnapshot();
        snapshot.contactPosition = CalculationContactPosition(px, py);
        snapshot.batCorePosition = _core;
        snapshot.batCoreVelocity = _coreVelocity;
        snapshot.batAngularVelocity = _batOmega;
        snapshot.incomingVelocity = _ballVelocity;
        snapshot.axisX = _axis;
        snapshot.axisY = _y;
        snapshot.normal = _normal;
        snapshot.centerDirection = center.normalized;
        snapshot.worldUp = Vector3.up;
        // A normal swing's launch and spin keep the normal width's scale, so a Contact Range
        // band only weakens the speed (extensionFraction), never the angle or the spin.
        snapshot.normalizedY = Mathf.Clamp(_candidateY / (bunt ? _candidateWidth : _candidateNormalWidth), -1f, 1f);
        snapshot.quality = motion.ContactQualityAtLocalY(_candidateLocalY);
        float powerCap = motion.ContactPowerCap(time, center.normalized, rawPower);
        int capReason = motion.contactPowerCapReason;
        snapshot.power = Mathf.Min(rawPower, powerCap);
        if (bunt) snapshot.power = BuntPower(snapshot.power, _contactPoint - _core, center);
        snapshot.sprayScale = sprayScale;
        snapshot.launchScale = launchScale;
        snapshot.maxSpinRpm = maxSpinRpm;
        snapshot.spinRatio = EvaluateSpinRatio(snapshot.normalizedY);
        snapshot = WithPerks(snapshot, bunt);
        BallResult result = BallResultMath.Calculate(snapshot);
        bool ballExtrapolated = _handoffTime > flight.latestMotionTime;
        bool batExtrapolated = time > motion.contactLatestTime;
        bool ballRotationValid = flight.TrySampleFeedbackRotation(_handoffTime, maxExtrapolation);
        Quaternion ballRotation = flight.sampledRotation;
        int heldHands = motion.LocalHeldHands();
        if (!result.valid) return false;
        feedbackCandidateTime = _handoffTime;
        if (feedbackListener != null) feedbackListener.SendCustomEvent("OnFeedbackPreContact");
        VRCPlayerApi localPlayer = Networking.LocalPlayer;
        int batterId = localPlayer != null ? localPlayer.playerId : -1;
        float strength = Mathf.Clamp01(snapshot.power * snapshot.quality);
        BatBehaviour bat = motion.GetComponentInParent<BatBehaviour>();
        FeedbackImpactAudioBehaviour effects = bat != null ? bat.GetComponentInChildren<FeedbackImpactAudioBehaviour>(true) : null;
        if (!flight.ApplyContactResult(_sequence, _handoffTime, _handoffPosition, _handoffVelocity, _handoffSpin,
            result.linearVelocity, result.angularVelocity, batterId, strength, bunt)) return false;
        if (effects != null) effects.PlayLocalContact(_handoffPosition, strength, result.linearVelocity.magnitude * 3.6f, bunt, heldHands);
        contactTime = _handoffTime;
        contactPitchSequence = _sequence;
        contactSequence++;
        contactValid = true;
        ballSampleExtrapolated = ballExtrapolated;
        batSampleExtrapolated = batExtrapolated;
        contactPosition = _handoffPosition;
        snapshotBatCorePosition = snapshot.batCorePosition;
        snapshotBatRootPosition = batRootPosition;
        snapshotBatRotation = _rotation;
        snapshotBatCoreVelocity = snapshot.batCoreVelocity;
        snapshotBatAngularVelocity = snapshot.batAngularVelocity;
        snapshotX = snapshot.axisX; snapshotY = snapshot.axisY; snapshotN = snapshot.normal;
        snapshotPlaneX = px; snapshotPlaneY = py; snapshotNormalizedX = motion.NormalizedContactXAtLocalY(_candidateLocalY);
        snapshotNormalizedY = snapshot.normalizedY;
        snapshotIncomingVelocity = snapshot.incomingVelocity;
        snapshotIncomingSpin = _handoffSpin;
        snapshotBallRotation = ballRotation;
        snapshotBallRotationValid = ballRotationValid;
        snapshotReferenceSpeed = referenceSpeed;
        snapshotRawPower = rawPower;
        snapshotPowerCap = powerCap;
        snapshotPowerCapReason = capReason;
        snapshotHeldHands = heldHands;
        contactQuality = snapshot.quality;
        finalBatPower = snapshot.power;
        resultVelocity = result.linearVelocity;
        resultSpin = result.angularVelocity;
        snapshotSpeedGamma = snapshot.speedQualityGamma;
        snapshotSpeedBonusMax = snapshot.speedBonusMax;
        snapshotSpeedCap = snapshot.speedCap;
        StoreAssistDiagnostics();
        _previousY = _y;
        _hasPreviousY = true;
        _opportunityEnded = true;
        if (feedbackListener != null) feedbackListener.SendCustomEvent("OnContactConfirmed");
        motion.SetContactListenerActive(GetComponent<UdonBehaviour>(), false);
        if (debugLogging) LogContact();
        return true;
    }

    // Batting perks of a normal swing (Bat Motion settings): speed gamma, Batted Ball Speed bonus
    // or cap, and the Contact Range band. A Bunt keeps the shared model (its Power cap) and gets
    // only the debuff's cap.
    private BallResultSnapshot WithPerks(BallResultSnapshot snapshot, bool bunt)
    {
        snapshot.speedCap = motion.battedSpeedCapKmh > 0f ? motion.battedSpeedCapKmh / 3.6f : 0f;
        snapshot.speedQualityGamma = bunt ? 1f : motion.speedQualityGamma;
        snapshot.speedBonusMax = !bunt && motion.battedSpeedBonusTopKmh > MaxExitSpeedKmh
            ? (motion.battedSpeedBonusTopKmh - MaxExitSpeedKmh) / 3.6f : 0f;
        snapshot.extensionFraction = bunt ? 0f : _candidateExtension;
        snapshot.extensionMinimumScale = motion.contactExtensionMinimumScale;
        return snapshot;
    }

    // 8 + 37 m/s: the formula's top exit speed, the Batted Ball Speed standard.
    public const float MaxExitSpeedKmh = (BallResultMath.MinimumExitSpeed + BallResultMath.ExitSpeedRange) * 3.6f;

    // The contact point (the physical Ball at a plane crossing, the line point of a line
    // candidate) unless Homing moved the virtual contact point within the contact plane; the
    // normal coordinate is never changed.
    private Vector3 CalculationContactPosition(float px, float py)
    {
        if (_candidateHomingRate <= 0f) return _contactPoint;
        return _contactPoint + _axis * (_candidateX - px) + _y * (_candidateY - py);
    }

    // Decides Bunt or normal swing for a candidate that already passed the zone
    // and timing gates, applies Homing to a normal swing, then tests the Bat
    // length range (never widened) and the possibly widened contact width.
    private bool ClassifyCandidate(double time, float px, float py, float rawPower, float ballRadius)
    {
        _candidatePattern = BattingAssist.BuntNone;
        _candidateUpperGrip = float.NaN;
        if (motion.buntEnabled)
        {
            if (_buntEntryState == BattingAssist.EntryUnknown) ResolveZoneEntry(time);
            _candidateUpperGrip = motion.ContactUpperGripFraction(time);
            _candidatePattern = BattingAssist.BuntPattern(_buntEntryState, rawPower,
                motion.buntPatternARawPowerThreshold, _candidateUpperGrip, motion.buntUpperGripThreshold);
        }
        float homingRate = _candidatePattern == BattingAssist.BuntNone ? motion.EffectiveHomingRate() : 0f;
        float sweetSpotX = homingRate > 0f ? motion.PlaneDistanceFromLocalY(motion.SweetSpotLocalY()) : 0f;
        return ResolveContactPlane(px, py, sweetSpotX, homingRate, ballRadius);
    }

    // Homing (normal swing only) and the width test on the resulting
    // coordinates. A Bunt keeps the physical coordinates and multiplies the
    // whole standard width. A Ball short of the grip end (plane X 0) is no contact:
    // Homing would pull it onto a Bat that points away from it (#108).
    private bool ResolveContactPlane(float px, float py, float sweetSpotX, float homingRate, float ballRadius)
    {
        ApplyHoming(px, py, sweetSpotX, homingRate);
        if (px < 0f) return false;
        _candidateLocalY = motion.ContactPlaneDistanceToLocalY(_candidateX);
        if (!motion.IsInsideContactRange(_candidateLocalY)) return false;
        return WithinKindWidth(motion.ContactWidthAtLocalY(_candidateLocalY, ballRadius));
    }

    // A Bunt multiplies the standard width; a normal swing adds the Contact Range offset.
    private bool WithinKindWidth(float normalWidth)
    {
        bool bunt = _candidatePattern != BattingAssist.BuntNone;
        return WithinContactWidth(normalWidth, bunt ? motion.buntContactWidthMultiplier : 1f, bunt ? 0f : motion.contactWidthOffset);
    }

    private void ApplyHoming(float px, float py, float sweetSpotX, float homingRate)
    {
        _candidateHomingRate = homingRate > 0f ? homingRate : 0f;
        _candidateX = px;
        _candidateY = py;
        if (_candidateHomingRate <= 0f) return;
        _candidateX = BattingAssist.HomingX(px, sweetSpotX, _candidateHomingRate);
        _candidateY = BattingAssist.HomingY(py, _candidateHomingRate);
    }

    // normalWidth is the standard ContactWidthAtLocalY result; a Bunt
    // multiplies all of it, a normal swing adds the Contact Range offset (on the
    // Homing-corrected coordinates). NaN or invalid widths reject the candidate.
    private bool WithinContactWidth(float normalWidth, float multiplier)
    {
        return WithinContactWidth(normalWidth, multiplier, 0f);
    }

    private bool WithinContactWidth(float normalWidth, float multiplier, float offset)
    {
        _candidateNormalWidth = normalWidth;
        _candidateWidth = offset != 0f ? BattingAssist.OffsetHalfWidth(normalWidth, offset) : normalWidth * multiplier;
        // Only a Contact Range offset makes the weak band; a Bunt's wider width is a full contact.
        _candidateExtension = offset > 0f ? BattingAssist.ExtensionFraction(Mathf.Abs(_candidateY), normalWidth, _candidateWidth) : 0f;
        return normalWidth > 0.00001f && Mathf.Abs(_candidateY) <= _candidateWidth;
    }

    // Bunt Power: the existing cap is already applied; the Bunt cap follows,
    // and pulling the Bat back at the contact point gives zero Power.
    private float BuntPower(float power, Vector3 contactOffset, Vector3 center)
    {
        _candidateForwardSpeed = BattingAssist.ContactForwardSpeed(_coreVelocity, _batOmega, contactOffset, center);
        _candidatePulled = BattingAssist.IsPull(_candidateForwardSpeed, motion.buntPullThreshold);
        _candidateBuntCap = motion.buntPowerCap;
        return BattingAssist.BuntPower(power, _candidateBuntCap, _candidatePulled);
    }

    private void ResetBuntEntry()
    {
        _buntEntryState = BattingAssist.EntryUnknown;
        _hasLastOutside = false;
        _buntEntryTime = 0f;
    }

    // Bat history restarted (grip or authority change): pre-entry evidence from
    // the old history no longer describes the Bat held now.
    private void OnBuntHistoryReset()
    {
        _hasLastOutside = false;
        if (_enteredZone) _buntEntryState = BattingAssist.EntryHistoryMissing;
    }

    // Bisects the Ball history for the zone boundary between the last scanned
    // outside time and insideTime, then checks the sweet spot of the Bat pose
    // interpolated at the outside side of that boundary (just before entry).
    private void ResolveZoneEntry(double insideTime)
    {
        _buntEntryState = BattingAssist.EntryHistoryMissing;
        if (!_hasLastOutside || !(_lastOutsideTime < insideTime)) return;
        double a = _lastOutsideTime, b = insideTime;
        for (int i = 0; i < 8; i++)
        {
            double mid = (a + b) * 0.5;
            if (!flight.TrySampleContactMotion(mid, maxExtrapolation)) return;
            if (InsideZone(flight.sampledPosition)) b = mid; else a = mid;
        }
        if (!motion.TrySampleContactPose(a, maxExtrapolation)) return;
        Vector3 sweetSpot = motion.contactSamplePosition + (motion.contactSampleRotation * Vector3.up) *
            motion.PlaneDistanceFromLocalY(motion.SweetSpotLocalY());
        _buntEntryTime = a;
        _buntEntryState = InsideZone(sweetSpot) ? BattingAssist.EntrySweetSpotInside : BattingAssist.EntrySweetSpotOutside;
    }

    private void StoreAssistDiagnostics()
    {
        contactIsBunt = _candidatePattern != BattingAssist.BuntNone;
        contactBuntPattern = _candidatePattern;
        snapshotBuntEntryState = _buntEntryState;
        snapshotBuntEntryTime = _buntEntryTime;
        snapshotUpperGripFraction = _candidateUpperGrip;
        snapshotBuntPowerCap = contactIsBunt ? _candidateBuntCap : 1f;
        snapshotContactForwardSpeed = contactIsBunt ? _candidateForwardSpeed : 0f;
        snapshotPulled = contactIsBunt && _candidatePulled;
        snapshotNormalWidth = _candidateNormalWidth;
        snapshotEffectiveWidth = _candidateWidth;
        snapshotHomingRate = _candidateHomingRate;
        snapshotCorrectedPlaneX = _candidateX;
        snapshotCorrectedPlaneY = _candidateY;
        snapshotTimingSine = _candidateTimingSine;
        snapshotTimingOffset = _candidateOffset;
        snapshotExtensionFraction = contactIsBunt ? 0f : _candidateExtension;
    }

    private void LogContact()
    {
        Debug.Log("[VVBC Contact] bunt=" + contactIsBunt + " pattern=" + contactBuntPattern +
            " entry=" + snapshotBuntEntryState + "@" + snapshotBuntEntryTime.ToString("F3") +
            " upperGrip=" + snapshotUpperGripFraction.ToString("F3") +
            " raw=" + snapshotRawPower.ToString("F3") + " cap=" + snapshotPowerCap.ToString("F3") +
            " buntCap=" + snapshotBuntPowerCap.ToString("F3") + " final=" + finalBatPower.ToString("F3") +
            " forward=" + snapshotContactForwardSpeed.ToString("F2") + " pulled=" + snapshotPulled +
            " width=" + snapshotNormalWidth.ToString("F4") + "/" + snapshotEffectiveWidth.ToString("F4") +
            " homing=" + snapshotHomingRate.ToString("F2") +
            " x=" + snapshotPlaneX.ToString("F4") + "->" + snapshotCorrectedPlaneX.ToString("F4") +
            " y=" + snapshotPlaneY.ToString("F4") + "->" + snapshotCorrectedPlaneY.ToString("F4") +
            " timing=" + snapshotTimingSine.ToString("F3") + " tau=" + snapshotTimingOffset.ToString("F4") + " band=" + snapshotExtensionFraction.ToString("F2") +
            " gamma=" + snapshotSpeedGamma.ToString("F2") + " bonus=" + snapshotSpeedBonusMax.ToString("F2") + " cap=" + snapshotSpeedCap.ToString("F2") +
            " quality=" + contactQuality.ToString("F3") + " exit=" + resultVelocity.magnitude.ToString("F2") +
            " spin=" + resultSpin.magnitude.ToString("F1"));
    }

    // The candidate's own gate once classified: a Bunt's symmetric yaw, a normal swing's early
    // and late tolerances (Timing Tolerance perk; both the symmetric yaw without it).
    private bool KindTimingAccepts(bool bunt)
    {
        if (bunt) return BattingAssist.TimingAccepts(_candidateTimingSine, motion.timingYawDegrees, motion.timingYawDegrees);
        return BattingAssist.TimingAccepts(_candidateTimingSine, motion.NormalSwingEarlyYaw(), motion.NormalSwingLateYaw());
    }

    // The symmetric gate (a Bunt's, and a normal swing's without Timing Tolerance).
    private bool ValidTiming(Vector3 axis, Vector3 centerDirectionValue, float yawDegrees)
    {
        return BattingAssist.TimingAccepts(BattingAssist.TimingSine(axis, centerDirectionValue), yawDegrees, yawDegrees);
    }

}
