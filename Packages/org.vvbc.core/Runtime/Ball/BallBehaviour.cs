using Tsukimi;
using UnityEngine;
using VRC.Udon;
using VRC.SDKBase;

[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public partial class BallBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Detailed runtime profiling (docs/development/runtime-profiling.md). Same as the standard block,
    // except: every call is timed (no 1-in-16 sampling), helper methods from index _vvbcFirstSection are
    // measured as sections, and calls of 2 ms or more are kept as SPIKE records with their frame and depth.
    // _vvbcStats: [0] period start, [1] next flush, [2] requests, [3] serializations, [4] successes,
    // [5] failures, [6] bytes, [7] max bytes, then calls, samples, summed seconds and max seconds per event.
    private string[] _vvbcNames = { "BallBehaviour", "manual", "Start", "OnTriggerEnter", "RetryHolderGlove", "OnPlayerLeft", "CheckHolderPresent", "OnPickup", "ResolvePickupHand", "OnDrop", "OnPickupUseDown", "OnPickupUseUp", "FixedUpdate", "OnCollisionEnter", "CheckPendingOwnership", "OnOwnershipTransferred", "RecheckOwnership", "ResolveCandidates", "OnPreSerialization", "OnPostSerialization", "RetrySerialization", "OnDeserialization", "ResolveOwnershipConflict", "LaunchWaitingHandPitch", "LoadAudioConfig", "PlayImpact", "UpdateWind", "ApplyRemotePossession", "IsHeld", "HasConfirmedHold", "ReadyCatchGlove", "CheckLocalCatch", "FlightGrounded", "BattedFlight", "RecallToLocalGlove", "GloveOf", "EnterHold", "StopFlightForHold", "ExitHold", "ApplyPossession", "DropLocalSpeculation", "ReleaseDepartedHolder", "TakeIntoHand", "RestoreAfterRejectedPickup", "AutoReleaseHand", "SetManualPitcher", "ClearManualPitcher", "ReleaseThrow", "LaunchRelease", "ReassertRelease", "Stage", "LaunchPitch", "RecordReleasedPitch", "StartFlight", "ApplyContactResult", "ApplyPendingContact", "RecordMotion", "TrySampleFeedbackRotation", "TrySampleMotion", "NextMotionSampleTime", "TrySampleContactMotion", "SampleContactMotion", "ContactPathOutsideBox", "ContactPathOutsideLocalBox", "IsLocalOwner", "ReadyForPitch", "StageAccepted", "LaunchPitchLocal#1", "LaunchPitchLocal#2", "LaunchPitchLocal#3", "LaunchKnockLocal", "MakeWake", "AwaitingStage", "QueueState", "QueuePitch#1", "QueuePitch#2", "QueueHit", "QueueSnapshot", "RecordPending", "AbandonSpeculation", "SettleOwnership", "SettleLocalOwnership", "SettleRemoteOwnership", "AdoptAcceptedState", "PublishPending", "PendingSuperseded", "CopyAccepted", "AcceptSynced", "StoreCandidate", "AcceptCandidateOf", "ReceiveSnapshot", "ApplyAccepted", "ApplyMotionSnapshot", "LaunchAccepted", "AdvanceToGround", "PlayBatContactAudio", "RegisterPresentationListener", "EnsurePitchProgress", "RejectPitchSnapshot", "PlanAcceptedHandPitch", "PlanHandPitchAt", "LaunchWaitingHandPitchAt", "LaunchHandPitchAt", "PitchDiagReceived", "FlightDiagBegin", "FlightDiagStep", "GetPossessionHistoryField", "GetPossessionHistoryTime", "GetPossessionHistoryPosition", "RecordAcceptedHistory", "BeginFlight", "EndFlight", "UpdateFlightVisual" };
    private double[] _vvbcStats = new double[8 + 4 * 111];
    private int _vvbcFirstSection = 22;
    private int _vvbcDepth;
    // SPIKE records: index, start, elapsed, frame, depth.
    private double[] _vvbcSpikes = new double[5 * 64];
    private int _vvbcSpikeCount;
    private int _vvbcSpikeDropped;
    private bool _vvbcSpikeFlushScheduled;
    private double VvbcBegin(int index, bool sampled)
    {
        _vvbcStats[8 + 4 * index] += 1.0;
        _vvbcDepth++;
        return Time.realtimeSinceStartupAsDouble;
    }
    private void VvbcEnd(int index, double start)
    {
        double now = Time.realtimeSinceStartupAsDouble;
        double elapsed = now - start;
        _vvbcDepth--;
        int k = 8 + 4 * index;
        _vvbcStats[k + 1] += 1.0;
        _vvbcStats[k + 2] += elapsed;
        if (elapsed > _vvbcStats[k + 3]) _vvbcStats[k + 3] = elapsed;
        if (elapsed >= 0.002) VvbcSpike(index, start, elapsed);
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
    private void VvbcSpike(int index, double start, double elapsed)
    {
        if (_vvbcSpikeCount >= 64)
        {
            _vvbcSpikeDropped++;
            return;
        }
        int s = 5 * _vvbcSpikeCount;
        _vvbcSpikeCount++;
        _vvbcSpikes[s] = index;
        _vvbcSpikes[s + 1] = start;
        _vvbcSpikes[s + 2] = elapsed;
        _vvbcSpikes[s + 3] = Time.frameCount;
        _vvbcSpikes[s + 4] = _vvbcDepth;
        if (_vvbcSpikeFlushScheduled) return;
        // Log a second later, so a burst of spikes is written together and away from the slow frames.
        _vvbcSpikeFlushScheduled = true;
        SendCustomEventDelayedSeconds(nameof(_VvbcFlushSpikes), 1.0f);
    }
    private void VvbcSerialized(bool success, int bytes)
    {
        _vvbcStats[3] += 1.0;
        if (success) _vvbcStats[4] += 1.0; else _vvbcStats[5] += 1.0;
        _vvbcStats[6] += bytes;
        if (bytes > _vvbcStats[7]) _vvbcStats[7] = bytes;
    }
    // Writes one CPU line per event or section called in the period (and one NET line), then starts the next period.
    public void _VvbcFlush()
    {
        double now = Time.realtimeSinceStartupAsDouble;
        string head = " t0=" + VvbcFixed(_vvbcStats[0], 3) + " t1=" + VvbcFixed(now, 3) + " component=" + _vvbcNames[0]
            + " obj=" + gameObject.name.Replace(' ', '_') + " id=" + gameObject.GetInstanceID();
        for (int k = 8, i = 2; k < _vvbcStats.Length; k += 4, i++)
        {
            double calls = _vvbcStats[k];
            if (calls <= 0.0) continue;
            double samples = _vvbcStats[k + 1];
            Debug.Log("[VVBC-PROF] type=CPU" + head + " event=" + _vvbcNames[i]
                + " kind=" + (i - 2 >= _vvbcFirstSection ? "section" : "event") + " calls=" + (int)calls
                + " samples=" + (int)samples
                + " avg_us=" + (samples > 0.0 ? VvbcFixed(_vvbcStats[k + 2] / samples * 1000000.0, 1) : "0.0")
                + " max_us=" + VvbcFixed(_vvbcStats[k + 3] * 1000000.0, 1));
            _vvbcStats[k] = 0.0; _vvbcStats[k + 1] = 0.0; _vvbcStats[k + 2] = 0.0; _vvbcStats[k + 3] = 0.0;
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
    // Writes the SPIKE records kept since the last call: start_ms is realtimeSinceStartup in ms,
    // depth counts the measured calls of this Behaviour that enclose it (0 = called from outside).
    public void _VvbcFlushSpikes()
    {
        _vvbcSpikeFlushScheduled = false;
        string head = " component=" + _vvbcNames[0] + " obj=" + gameObject.name.Replace(' ', '_')
            + " id=" + gameObject.GetInstanceID();
        for (int s = 0; s < 5 * _vvbcSpikeCount; s += 5)
        {
            int i = (int)_vvbcSpikes[s];
            Debug.Log("[VVBC-PROF] type=SPIKE" + head + " event=" + _vvbcNames[i + 2]
                + " kind=" + (i >= _vvbcFirstSection ? "section" : "event") + " depth=" + (int)_vvbcSpikes[s + 4]
                + " frame=" + (int)_vvbcSpikes[s + 3] + " start_ms=" + VvbcFixed(_vvbcSpikes[s + 1] * 1000.0, 3)
                + " ms=" + VvbcFixed(_vvbcSpikes[s + 2] * 1000.0, 3));
        }
        if (_vvbcSpikeDropped > 0) Debug.Log("[VVBC-PROF] type=SPIKE" + head + " dropped=" + _vvbcSpikeDropped);
        _vvbcSpikeCount = 0;
        _vvbcSpikeDropped = 0;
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
    [Tooltip("Rigidbody on the Ball root.")] public Rigidbody body;
    [Tooltip("Collider on the Ball root.")] public SphereCollider ballCollider;
    [Tooltip("Renderer for the physical ball model.")] public Renderer ballRenderer;
    [Tooltip("Speed trail following the ball.")] public TrailRenderer speedTrail;
    [Tooltip("World-space flight path renderer.")] public LineRenderer flightPath;
    [Tooltip("Bounce audio source on the ball.")] public AudioSource impactAudio;
    [Tooltip("Wind audio source on the ball.")] public AudioSource windAudio;
    [Tooltip("Optional strike-zone observer.")] public PitchCrossingBehaviour motionObserver;
    [HideInInspector] public UdonBehaviour feedbackListener;
    [Tooltip("Local practice copy (LocalRig): this client is its only publisher and nothing is serialized.")]
    public bool localOnly;
    [Header("Flight Physics")]
    [Tooltip("Aerodynamic drag coefficient, in inverse metres. Default 0.00622.")] public float dragCoefficient = 0.00622f;
    [Tooltip("Magnus coefficient. Default 0.00055; spin is in radians per second.")] public float magnusCoefficient = 0.00055f;
    [Tooltip("Half-life of a batted ball's spin, in seconds; sets Rigidbody.angularDrag at the hit. 0 disables decay. Default 5.")] public float battedSpinHalfLife = 5f;
    // Fielding throws keep their existing spin decay.
    private const float ThrowSpinHalfLife = 1f;
    [Range(0f, 1f), Tooltip("Fraction of spin kept after each ground bounce. Default 0.4.")] public float bounceSpinRetention = 0.4f;
    [Tooltip("Rigidbody.angularDrag after a ground bounce, per second. Acts as rolling resistance: a rolling ball loses speed at about 0.29 x this value per second. Default 0.8.")]
    public float rollingAngularDrag = 0.8f;
    [Tooltip("Ground surfaces reported to the strike observer.")] public LayerMask groundLayers;

    // The owner of the Ball lifecycle turns flight on only for a free ball.
    [HideInInspector] public bool flying;

    // Local generation and contact state. This is not a network authority token.
    [HideInInspector] public int flightSequence;
    [HideInInspector] public bool contactConsumed;
    private bool _contactPending;
    private int _pendingSequence;
    private float _pendingTime;
    private Vector3 _pendingPosition, _pendingVelocity, _pendingSpin;
    // Wake of the pitch in flight, prepared at the release; None for every other flight.
    // _wakeTime is the flight time of the next FixedUpdate step, _wakeSampleTime that of the
    // newest motion sample. Only LaunchPitch sets it; ClearWake ends it.
    private BallWake _wake;
    private float _wakeTime, _wakeSampleTime;
    // The flight shown here has touched a groundLayers collider; a new flight, hold or Stage clears it.
    private bool _flightGrounded;
    // The pitch most recently launched on this client, as released (flight time 0): position,
    // velocity, spin and its world-space WakeProfile. Set before OnBallPitchReleased; local only.
    [HideInInspector] public Vector3 releasedPitchPosition, releasedPitchVelocity, releasedPitchSpin;
    [HideInInspector] public int releasedPitchWakeMode;
    [HideInInspector] public float releasedPitchWakeCoefficient, releasedPitchWakeConeAngle, releasedPitchWakePhase;
    [HideInInspector] public Vector3 releasedPitchWakeDirection;

}
