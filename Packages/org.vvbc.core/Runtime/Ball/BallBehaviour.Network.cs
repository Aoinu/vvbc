using Tsukimi;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon.Common;
using VRC.Udon;

// One instance on the physical ball. Only committed motion and possession snapshots
// are synced. A snapshot is accepted from the publisher every client sees as owner;
// see docs/development/fielding-system.md for the conflict rules.
public partial class BallBehaviour
{
    private UdonBehaviour[] _presentationListeners = new UdonBehaviour[0];
    [HideInInspector] public UdonBehaviour contactListener;

    [UdonSynced] private int _sequence;
    [UdonSynced] private byte _kind;
    [UdonSynced] private Vector3 _position;
    // Possession snapshots carry the holder-local grab offset here.
    [UdonSynced] private Vector3 _velocity;
    [UdonSynced] private Vector3 _spin;
    [UdonSynced] private double _serverTime;
    // Hit supplies the batter ID and the hit sound code (HitSoundCode: strength 0-1, a Bunt as
    // -1 - strength). Possession uses the ID for the holder, and Pitch or HandPitch uses the float
    // for the wake coefficient.
    [UdonSynced] private int _batterOrHolderId;
    [UdonSynced] private float _hitStrengthOrWakeCoefficient;
    [UdonSynced] private byte _hold;
    [UdonSynced] private int _publisherId;
    // The WakeProfile of a Pitch or HandPitch snapshot (world space).
    [UdonSynced] private byte _wakeMode;
    [UdonSynced] private Vector3 _wakeDirection;
    [UdonSynced] private float _wakeConeAngle;
    [UdonSynced] private float _wakePhase;
    // The PitchLineage of the state: a HandPitch's pitch ID (pitcher player ID and pitch
    // number), or the pitch a hit, catch or throw comes from (zero for none).
    [UdonSynced] private int _pitchPitcher;
    [UdonSynced] private int _pitchNumber;

    private const int StageState = 1;
    private const int PitchState = 2;
    private const int HitState = 3;
    // A free flight released by a fielder; never treated as a pitch or a hit.
    private const int ThrowState = 4;
    // A change of possession; _hold and _batterOrHolderId describe it.
    private const int PossessionState = 5;
    // A manual pitch released from a fielder's hand: a pitch flight (wake, strike zone, bat
    // contact) published as a fielding action (speculative ownership, never superseded).
    private const int HandPitchState = 6;
    public const int HoldFree = 0;
    public const int HoldGlove = 1;
    public const int HoldHand = 2;
    private const int SnapshotIgnore = 0;
    private const int SnapshotAccept = 1;
    private const int SnapshotStash = 2;

    [Header("Network")]
    [Tooltip("Maximum flight time simulated for a received flight snapshot, in seconds. An older automatic pitch is stopped; an older hit, throw or hand pitch is shown from this time (a hand pitch without bat contact). Default 3.")]
    public float maximumCatchupSeconds = 3f;
    [Tooltip("Smallest fixed timestep allowed for network catch-up, in seconds. Default 0.005.")]
    public float minimumCatchupStep = 0.005f;
    [Range(0, 10), Tooltip("Maximum retries after a failed serialization, and maximum owner republishes after a conflict. Default 3.")]
    public int maximumSerializationRetries = 3;
    [Tooltip("Delay between serialization retries, in seconds. Default 1.")]
    public float serializationRetrySeconds = 1f;
    [Tooltip("Delay before checking a pending ownership transfer or an ownership conflict, in seconds. Default 1.")]
    public float ownershipCheckSeconds = 1f;
    [Tooltip("Maximum age of a remote hit sound, in seconds. Default 0.75.")]
    public float maximumHitAudioAge = 0.75f;
    [Tooltip("Logs every publication, send, reception and application of a snapshot with the prefix BallNetwork[diag]. For tracing sync problems in real clients only; leave off in normal play.")]
    public bool networkDiagnostics;
    // Diagnostics only: when RequestSerialization was last called.
    private float _sendRequestedAt;

    // Accepted snapshot: the local truth, and what the owner serializes.
    private int _acceptedSequence;
    private int _acceptedKind;
    private Vector3 _acceptedPosition, _acceptedVelocity, _acceptedSpin;
    private double _acceptedServerTime;
    private int _acceptedBatterId;
    private float _acceptedHitStrength;
    private int _acceptedHold, _acceptedHolderId, _acceptedPublisherId;
    private WakeProfile _acceptedWake;
    private PitchLineage _acceptedLineage;

    // Candidates: received snapshots that could not be accepted yet because their publisher
    // was not the owner (or the owner was unknown). One slot per publisher holds only that
    // publisher's newest snapshot; a full table replaces the slot that arrived first.
    private const int CandidateSlots = 4;
    private readonly bool[] _candidateUsed = new bool[CandidateSlots];
    private readonly int[] _candidateSequence = new int[CandidateSlots];
    private readonly int[] _candidateKind = new int[CandidateSlots];
    private readonly Vector3[] _candidatePosition = new Vector3[CandidateSlots];
    private readonly Vector3[] _candidateVelocity = new Vector3[CandidateSlots];
    private readonly Vector3[] _candidateSpin = new Vector3[CandidateSlots];
    private readonly double[] _candidateServerTime = new double[CandidateSlots];
    private readonly int[] _candidateBatterId = new int[CandidateSlots];
    private readonly float[] _candidateHitStrength = new float[CandidateSlots];
    private readonly int[] _candidateHold = new int[CandidateSlots];
    private readonly int[] _candidateHolderId = new int[CandidateSlots];
    private readonly int[] _candidatePublisherId = new int[CandidateSlots];
    private readonly WakeProfile[] _candidateWake = new WakeProfile[CandidateSlots];
    private readonly PitchLineage[] _candidateLineage = new PitchLineage[CandidateSlots];
    private readonly int[] _candidateArrival = new int[CandidateSlots];
    private int _candidateClock;
    private bool _candidateCheckScheduled;
    private int _candidateChecks;
    private int _maxSeenSequence;
    private bool _conflictCheckScheduled;
    private int _conflictRepublishes;
    // The newest other player seen as owner. Only that player's snapshot may hand the ball
    // over to this client when it becomes owner without an accepted state of its own.
    private int _lastRemoteOwner;
    private bool _ownerRecheckScheduled;
    private int _ownerRechecks;

    // Speculation: a local fielding action shown before it is the accepted state. It ends
    // when this client publishes it as owner, or is abandoned when another player is the
    // owner once the bounded ownership check resolves.
    private bool _lossSuspected;
    private bool _ownershipRequested;
    private bool _ownershipCheckScheduled;
    private int _ownershipAttempts;

    // The newest local action waiting for ownership; a later action replaces it.
    private bool _pending;
    private int _pendingBaseSequence;
    private int _pendingBasePublisher;
    private int _pendingKind;
    private Vector3 _networkPendingPosition, _networkPendingVelocity, _networkPendingSpin;
    private double _pendingServerTime;
    private int _pendingBatterId;
    private float _pendingHitStrength;
    private int _pendingHold, _pendingHolderId;
    private WakeProfile _pendingWake;
    private PitchLineage _pendingLineage;
    private int _publishedSequence, _publishedKind;
    private int _serializationRetries;
    // Release time of a pitch this client already launched from the shared schedule, and the
    // local flight it started.
    private double _localPitchTime;
    private bool _hasLocalPitch;
    private int _localPitchFlight;
    // The pending hit was struck on that local pitch: its formal Pitch snapshot (same release)
    // arriving after the contact is the hit's own history, not a newer state.
    private bool _pendingHitOnLocalPitch;
    private double _pendingHitRelease;
    // Launch time of an automatic knock this client already launched from the shared schedule.
    private double _localKnockTime;
    private bool _hasLocalKnock;

#if VVBC_PROFILING
    public bool IsLocalOwner()
    {
        double vvbcStart = VvbcBegin(63, false);
        bool vvbcResult = VvbcBody_IsLocalOwner();
        VvbcEnd(63, vvbcStart);
        return vvbcResult;
    }
    private bool VvbcBody_IsLocalOwner()
#else
    public bool IsLocalOwner()
#endif
    {
        VRCPlayerApi player = Networking.LocalPlayer;
        if (localOnly) return player != null;
        return player != null && Networking.IsOwner(player, gameObject);
    }

    private int LocalId()
    {
        VRCPlayerApi player = Networking.LocalPlayer;
        return player != null ? player.playerId : 0;
    }

    private int OwnerId()
    {
        if (localOnly) return LocalId();
        VRCPlayerApi owner = Networking.GetOwner(gameObject);
        return Utilities.IsValid(owner) ? owner.playerId : -1;
    }

#if VVBC_PROFILING
    public bool ReadyForPitch()
    {
        double vvbcStart = VvbcBegin(64, false);
        bool vvbcResult = VvbcBody_ReadyForPitch();
        VvbcEnd(64, vvbcStart);
        return vvbcResult;
    }
    private bool VvbcBody_ReadyForPitch()
#else
    public bool ReadyForPitch()
#endif
    {
        return !_pending && _publishedSequence == _acceptedSequence &&
            _acceptedKind == StageState && _publishedKind == StageState && IsLocalOwner() && !IsHeld();
    }

#if VVBC_PROFILING
    public bool StageAccepted()
    {
        double vvbcStart = VvbcBegin(65, false);
        bool vvbcResult = VvbcBody_StageAccepted();
        VvbcEnd(65, vvbcStart);
        return vvbcResult;
    }
    private bool VvbcBody_StageAccepted()
#else
    public bool StageAccepted()
#endif
    {
        return !_pending && _acceptedKind == StageState;
    }

    // Starts the local flight at the shared release time, caught up by the lateness.
    // The formal Pitch snapshot carrying the same release time then does not restart it.
    // A held ball, or a fielding event newer than this release, is never moved by a pitch.
#if VVBC_PROFILING
    public bool LaunchPitchLocal(Vector3 position, Vector3 velocity, Vector3 spin, double releaseTime)
    {
        double vvbcStart = VvbcBegin(66, false);
        bool vvbcResult = VvbcBody_LaunchPitchLocal(position, velocity, spin, releaseTime);
        VvbcEnd(66, vvbcStart);
        return vvbcResult;
    }
    private bool VvbcBody_LaunchPitchLocal(Vector3 position, Vector3 velocity, Vector3 spin, double releaseTime)
#else
    public bool LaunchPitchLocal(Vector3 position, Vector3 velocity, Vector3 spin, double releaseTime)
#endif
    {
        return LaunchPitchLocal(position, velocity, spin, releaseTime, BallAerodynamics.WakeNone, 0f, Vector3.zero, 0f, 0f);
    }

    // The wake is the pitch's world-space WakeProfile, decided by the pitcher before the release.
#if VVBC_PROFILING
    public bool LaunchPitchLocal(Vector3 position, Vector3 velocity, Vector3 spin, double releaseTime, int wakeMode, float wakeCoefficient, Vector3 wakeDirection, float wakeConeAngle, float wakePhase)
    {
        double vvbcStart = VvbcBegin(67, false);
        bool vvbcResult = VvbcBody_LaunchPitchLocal(position, velocity, spin, releaseTime, wakeMode, wakeCoefficient, wakeDirection, wakeConeAngle, wakePhase);
        VvbcEnd(67, vvbcStart);
        return vvbcResult;
    }
    private bool VvbcBody_LaunchPitchLocal(Vector3 position, Vector3 velocity, Vector3 spin, double releaseTime, int wakeMode, float wakeCoefficient, Vector3 wakeDirection, float wakeConeAngle, float wakePhase)
#else
    public bool LaunchPitchLocal(Vector3 position, Vector3 velocity, Vector3 spin, double releaseTime,
        int wakeMode, float wakeCoefficient, Vector3 wakeDirection, float wakeConeAngle, float wakePhase)
#endif
    {
        return LaunchPitchLocal(position, velocity, spin, releaseTime, wakeMode, wakeCoefficient, wakeDirection, wakeConeAngle, wakePhase, 0, 0);
    }

    // A batting pitcher's pitch with its lineage (machine pitcher, number; 0, 0 = none), so the
    // flight it starts on every client is told apart from every other pitch.
#if VVBC_PROFILING
    public bool LaunchPitchLocal(Vector3 position, Vector3 velocity, Vector3 spin, double releaseTime, int wakeMode, float wakeCoefficient, Vector3 wakeDirection, float wakeConeAngle, float wakePhase, int lineagePitcher, int lineageNumber)
    {
        double vvbcStart = VvbcBegin(68, false);
        bool vvbcResult = VvbcBody_LaunchPitchLocal(position, velocity, spin, releaseTime, wakeMode, wakeCoefficient, wakeDirection, wakeConeAngle, wakePhase, lineagePitcher, lineageNumber);
        VvbcEnd(68, vvbcStart);
        return vvbcResult;
    }
    private bool VvbcBody_LaunchPitchLocal(Vector3 position, Vector3 velocity, Vector3 spin, double releaseTime, int wakeMode, float wakeCoefficient, Vector3 wakeDirection, float wakeConeAngle, float wakePhase, int lineagePitcher, int lineageNumber)
#else
    public bool LaunchPitchLocal(Vector3 position, Vector3 velocity, Vector3 spin, double releaseTime,
        int wakeMode, float wakeCoefficient, Vector3 wakeDirection, float wakeConeAngle, float wakePhase, int lineagePitcher, int lineageNumber)
#endif
    {
        if (body == null || IsHeld()) return false;
        if (IsFieldingKind(_acceptedKind) &&
            Networking.CalculateServerDeltaTime(_acceptedServerTime, releaseTime) > 0.0) return false;
        double elapsed = Networking.CalculateServerDeltaTime(Networking.GetServerTimeInSeconds(), releaseTime);
        if (elapsed < 0.0) elapsed = 0.0;
        if (!CanCatchUp(elapsed, Time.fixedDeltaTime)) return false;
        WakeProfile wake = MakeWake(PitchState, wakeMode, wakeCoefficient, wakeDirection, wakeConeAngle, wakePhase);
        BallFlightState state = AdvanceSnapshot(position, velocity, spin, Physics.gravity,
            dragCoefficient, magnusCoefficient, BallAerodynamics.PrepareWake(wake, spin), (float)elapsed, Time.fixedDeltaTime, 0f);
        _localPitchTime = releaseTime;
        _hasLocalPitch = true;
        _lineage = new PitchLineage();
        _lineage.pitcher = lineagePitcher;
        _lineage.number = lineageNumber;
        LaunchPitch(position, velocity, state.position, state.velocity, spin, wake, state.time);
        _lineage.pitcher = lineagePitcher;
        _lineage.number = lineageNumber;
        _localPitchFlight = flightSequence;
        return true;
    }

    // An automatic knock (AutomaticKnockBehaviour): a batted flight with no bat, started on every
    // client at the shared launch time and caught up by the lateness, like LaunchPitchLocal. It
    // flies as a Hit (batted spin decay, BattedFlight, no bat contact, no wake). The knock Owner
    // then publishes the formal Hit snapshot with the same launch time, which does not launch it
    // again here, and a Stage older than the launch cannot reset it. A held ball, or a fielding
    // event newer than the launch, is never moved by it.
#if VVBC_PROFILING
    public bool LaunchKnockLocal(Vector3 position, Vector3 velocity, Vector3 spin, double launchTime)
    {
        double vvbcStart = VvbcBegin(69, false);
        bool vvbcResult = VvbcBody_LaunchKnockLocal(position, velocity, spin, launchTime);
        VvbcEnd(69, vvbcStart);
        return vvbcResult;
    }
    private bool VvbcBody_LaunchKnockLocal(Vector3 position, Vector3 velocity, Vector3 spin, double launchTime)
#else
    public bool LaunchKnockLocal(Vector3 position, Vector3 velocity, Vector3 spin, double launchTime)
#endif
    {
        if (body == null || IsHeld()) return false;
        if (IsFieldingKind(_acceptedKind) &&
            Networking.CalculateServerDeltaTime(_acceptedServerTime, launchTime) > 0.0) return false;
        double elapsed = Networking.CalculateServerDeltaTime(Networking.GetServerTimeInSeconds(), launchTime);
        float duration = CatchUpSeconds(HitState, elapsed, Time.fixedDeltaTime);
        if (duration < 0f) return false;
        BallFlightState state = AdvanceToGround(position, velocity, spin, new BallWake(), duration,
            Time.fixedDeltaTime, battedSpinHalfLife);
        _localKnockTime = launchTime;
        _hasLocalKnock = true;
        _lineage = new PitchLineage();
        StartFlight(state.position, state.velocity, state.spin, false, battedSpinHalfLife);
        _flightOrigin = HitState;
        NotifyBattedFlightListeners();
        return true;
    }

    // The knock's own Hit snapshot carries the launch time unchanged.
    private bool IsLocalKnock(double launchTime)
    {
        return _hasLocalKnock && (launchTime == _localKnockTime ||
            Mathf.Abs((float)Networking.CalculateServerDeltaTime(launchTime, _localKnockTime)) < 0.001f);
    }

    // A Stage older than the knock already launched here must not reset that flight.
    private bool StageBeforeLocalKnock(double stageTime)
    {
        return _hasLocalKnock && Networking.CalculateServerDeltaTime(stageTime, _localKnockTime) < 0.0;
    }

    // Anything but a pitch carries no wake.
#if VVBC_PROFILING
    private WakeProfile MakeWake(int kind, int mode, float coefficient, Vector3 direction, float coneAngle, float phase)
    {
        double vvbcStart = VvbcBegin(70, false);
        WakeProfile vvbcResult = VvbcBody_MakeWake(kind, mode, coefficient, direction, coneAngle, phase);
        VvbcEnd(70, vvbcStart);
        return vvbcResult;
    }
    private WakeProfile VvbcBody_MakeWake(int kind, int mode, float coefficient, Vector3 direction, float coneAngle, float phase)
#else
    private WakeProfile MakeWake(int kind, int mode, float coefficient, Vector3 direction, float coneAngle, float phase)
#endif
    {
        WakeProfile wake = new WakeProfile();
        if (!IsPitchKind(kind)) return wake;
        wake.mode = mode;
        wake.coefficient = coefficient;
        wake.direction = direction;
        wake.coneAngle = coneAngle;
        wake.initialPhase = phase;
        return wake;
    }

    // The Pitch snapshot carries the schedule's release time unchanged, so it is normally equal.
    private bool IsLocalPitch(double releaseTime)
    {
        return _hasLocalPitch && (releaseTime == _localPitchTime ||
            Mathf.Abs((float)Networking.CalculateServerDeltaTime(releaseTime, _localPitchTime)) < 0.001f);
    }

    // A Stage older than the pitch already launched here must not reset that flight.
    private bool StageBeforeLocalPitch(double stageTime)
    {
        return _hasLocalPitch && Networking.CalculateServerDeltaTime(stageTime, _localPitchTime) < 0.0;
    }

#if VVBC_PROFILING
    public bool AwaitingStage()
    {
        double vvbcStart = VvbcBegin(71, false);
        bool vvbcResult = VvbcBody_AwaitingStage();
        VvbcEnd(71, vvbcStart);
        return vvbcResult;
    }
    private bool VvbcBody_AwaitingStage()
#else
    public bool AwaitingStage()
#endif
    {
        return _pending && _pendingKind == StageState;
    }

    // Pitcher entry point. Nothing is staged or pitched while the ball is held or while a
    // local fielding action (such as an unpublished throw) waits for ownership.
#if VVBC_PROFILING
    public void QueueState(int kind, Vector3 position, Vector3 velocity, Vector3 spin, double serverTime)
    {
        double vvbcStart = VvbcBegin(72, false);
        VvbcBody_QueueState(kind, position, velocity, spin, serverTime);
        VvbcEnd(72, vvbcStart);
    }
    private void VvbcBody_QueueState(int kind, Vector3 position, Vector3 velocity, Vector3 spin, double serverTime)
#else
    public void QueueState(int kind, Vector3 position, Vector3 velocity, Vector3 spin, double serverTime)
#endif
    {
        if (IsHeld() || FieldingPending()) return;
        QueueSnapshot(kind, position, velocity, spin, serverTime, -1, 0f, HoldFree, 0);
    }

    // The formal Pitch snapshot, with the same wake LaunchPitchLocal was given.
#if VVBC_PROFILING
    public void QueuePitch(Vector3 position, Vector3 velocity, Vector3 spin, double releaseTime, int wakeMode, float wakeCoefficient, Vector3 wakeDirection, float wakeConeAngle, float wakePhase)
    {
        double vvbcStart = VvbcBegin(73, false);
        VvbcBody_QueuePitch(position, velocity, spin, releaseTime, wakeMode, wakeCoefficient, wakeDirection, wakeConeAngle, wakePhase);
        VvbcEnd(73, vvbcStart);
    }
    private void VvbcBody_QueuePitch(Vector3 position, Vector3 velocity, Vector3 spin, double releaseTime, int wakeMode, float wakeCoefficient, Vector3 wakeDirection, float wakeConeAngle, float wakePhase)
#else
    public void QueuePitch(Vector3 position, Vector3 velocity, Vector3 spin, double releaseTime,
        int wakeMode, float wakeCoefficient, Vector3 wakeDirection, float wakeConeAngle, float wakePhase)
#endif
    {
        QueuePitch(position, velocity, spin, releaseTime, wakeMode, wakeCoefficient, wakeDirection, wakeConeAngle, wakePhase, 0, 0);
    }

    // With the batting pitcher's lineage: the Pitch snapshot carries it (in the synced pitch
    // fields), so every client's history records which pitch it was.
#if VVBC_PROFILING
    public void QueuePitch(Vector3 position, Vector3 velocity, Vector3 spin, double releaseTime, int wakeMode, float wakeCoefficient, Vector3 wakeDirection, float wakeConeAngle, float wakePhase, int lineagePitcher, int lineageNumber)
    {
        double vvbcStart = VvbcBegin(74, false);
        VvbcBody_QueuePitch(position, velocity, spin, releaseTime, wakeMode, wakeCoefficient, wakeDirection, wakeConeAngle, wakePhase, lineagePitcher, lineageNumber);
        VvbcEnd(74, vvbcStart);
    }
    private void VvbcBody_QueuePitch(Vector3 position, Vector3 velocity, Vector3 spin, double releaseTime, int wakeMode, float wakeCoefficient, Vector3 wakeDirection, float wakeConeAngle, float wakePhase, int lineagePitcher, int lineageNumber)
#else
    public void QueuePitch(Vector3 position, Vector3 velocity, Vector3 spin, double releaseTime,
        int wakeMode, float wakeCoefficient, Vector3 wakeDirection, float wakeConeAngle, float wakePhase, int lineagePitcher, int lineageNumber)
#endif
    {
        if (IsHeld() || FieldingPending()) return;
        _machineLineage = new PitchLineage();
        _machineLineage.pitcher = lineagePitcher;
        _machineLineage.number = lineageNumber;
        QueueSnapshot(PitchState, position, velocity, spin, releaseTime, -1, 0f, HoldFree, 0,
            MakeWake(PitchState, wakeMode, wakeCoefficient, wakeDirection, wakeConeAngle, wakePhase));
    }

#if VVBC_PROFILING
    public void QueueHit(Vector3 position, Vector3 velocity, Vector3 spin, double serverTime, int batterId, float strength, bool bunt)
    {
        double vvbcStart = VvbcBegin(75, false);
        VvbcBody_QueueHit(position, velocity, spin, serverTime, batterId, strength, bunt);
        VvbcEnd(75, vvbcStart);
    }
    private void VvbcBody_QueueHit(Vector3 position, Vector3 velocity, Vector3 spin, double serverTime, int batterId, float strength, bool bunt)
#else
    public void QueueHit(Vector3 position, Vector3 velocity, Vector3 spin, double serverTime, int batterId, float strength, bool bunt)
#endif
    {
        _pendingHitOnLocalPitch = _hasLocalPitch && _localPitchFlight == flightSequence;
        _pendingHitRelease = _localPitchTime;
        QueueSnapshot(HitState, position, velocity, spin, serverTime, batterId, HitSoundCode(strength, bunt), HoldFree, 0);
    }

    // The Hit snapshot's float: the contact strength 0-1 for a normal hit, -1 - strength for a
    // Bunt, so receivers can choose the Bunt sound without another synced field.
    private float HitSoundCode(float strength, bool bunt)
    {
        strength = Mathf.Clamp01(strength);
        return bunt ? -1f - strength : strength;
    }

    private bool HitSoundCodeIsBunt(float code) => code < -0.5f;

    private float HitSoundCodeStrength(float code) => code < -0.5f ? Mathf.Clamp01(-1f - code) : Mathf.Clamp01(code);

    // A single snapshot is kept before SetOwner, which can invoke callbacks inline.
    private void QueueSnapshot(int kind, Vector3 position, Vector3 velocity, Vector3 spin, double serverTime,
        int batterId, float strength, int hold, int holderId)
    {
        QueueSnapshot(kind, position, velocity, spin, serverTime, batterId, strength, hold, holderId, new WakeProfile());
    }

#if VVBC_PROFILING
    private void QueueSnapshot(int kind, Vector3 position, Vector3 velocity, Vector3 spin, double serverTime, int batterId, float strength, int hold, int holderId, WakeProfile wake)
    {
        double vvbcStart = VvbcBegin(76, false);
        VvbcBody_QueueSnapshot(kind, position, velocity, spin, serverTime, batterId, strength, hold, holderId, wake);
        VvbcEnd(76, vvbcStart);
    }
    private void VvbcBody_QueueSnapshot(int kind, Vector3 position, Vector3 velocity, Vector3 spin, double serverTime, int batterId, float strength, int hold, int holderId, WakeProfile wake)
#else
    private void QueueSnapshot(int kind, Vector3 position, Vector3 velocity, Vector3 spin, double serverTime,
        int batterId, float strength, int hold, int holderId, WakeProfile wake)
#endif
    {
        if (Networking.LocalPlayer == null) return;
        RecordPending(kind, position, velocity, spin, serverTime, batterId, strength, hold, holderId, wake);
        if (networkDiagnostics)
            Diag("pending kind=" + kind + " time=" + serverTime + " base=" + _pendingBaseSequence + "/" + _pendingBasePublisher +
                (kind == HitState ? " onLocalPitch=" + _pendingHitOnLocalPitch + " release=" + _pendingHitRelease : ""));
        if (IsLocalOwner())
        {
            PublishPending();
            return;
        }
        // One request at a time for fielding actions: further actions while it is outstanding
        // only replace the pending action, so a contested ownership is not requested again
        // and again. Pitcher and hit requests ask every time, as before.
        if (!IsFieldingKind(kind) || !_ownershipRequested)
        {
            _ownershipRequested = true;
            _ownershipAttempts = 0;
            Networking.SetOwner(Networking.LocalPlayer, gameObject);
        }
        if (_pending) ScheduleOwnershipCheck();
    }

    private bool IsFieldingKind(int kind)
    {
        return kind == PossessionState || kind == ThrowState || kind == HandPitchState;
    }

    // Flights with pitch aerodynamics (a wake) and pitch handling (strike zone, bat contact).
    private bool IsPitchKind(int kind)
    {
        return kind == PitchState || kind == HandPitchState;
    }

    private bool FieldingPending()
    {
        return _pending && IsFieldingKind(_pendingKind);
    }

    // Local presentation runs ahead of the accepted state: an unpublished fielding action,
    // or a contest whose outcome is not settled yet.
    private bool SpeculationUnresolved()
    {
        return FieldingPending() || _lossSuspected;
    }

    private void ScheduleOwnershipCheck()
    {
        if (_ownershipCheckScheduled) return;
        _ownershipCheckScheduled = true;
        SendCustomEventDelayedSeconds(nameof(CheckPendingOwnership), ownershipCheckSeconds);
    }

    // Keeps only the newest local action; it replaces any earlier unpublished one.
    private void RecordPending(int kind, Vector3 position, Vector3 velocity, Vector3 spin, double serverTime,
        int batterId, float strength, int hold, int holderId)
    {
        RecordPending(kind, position, velocity, spin, serverTime, batterId, strength, hold, holderId, new WakeProfile());
    }

#if VVBC_PROFILING
    private void RecordPending(int kind, Vector3 position, Vector3 velocity, Vector3 spin, double serverTime, int batterId, float strength, int hold, int holderId, WakeProfile wake)
    {
        double vvbcStart = VvbcBegin(77, false);
        VvbcBody_RecordPending(kind, position, velocity, spin, serverTime, batterId, strength, hold, holderId, wake);
        VvbcEnd(77, vvbcStart);
    }
    private void VvbcBody_RecordPending(int kind, Vector3 position, Vector3 velocity, Vector3 spin, double serverTime, int batterId, float strength, int hold, int holderId, WakeProfile wake)
#else
    private void RecordPending(int kind, Vector3 position, Vector3 velocity, Vector3 spin, double serverTime,
        int batterId, float strength, int hold, int holderId, WakeProfile wake)
#endif
    {
        _pending = true;
        _pendingBaseSequence = _acceptedSequence;
        _pendingBasePublisher = _acceptedPublisherId;
        _pendingKind = kind;
        _networkPendingPosition = position;
        _networkPendingVelocity = velocity;
        _networkPendingSpin = spin;
        _pendingServerTime = serverTime;
        _pendingBatterId = batterId;
        _pendingHitStrength = strength;
        _pendingHold = hold;
        _pendingHolderId = holderId;
        _pendingWake = IsPitchKind(kind) ? wake : new WakeProfile();
        _pendingLineage = LineageFor(kind);
    }

    // Delayed check of an ownership request. Recovers a missed callback; a fielding action
    // re-requests a bounded number of times while no other player is known to have taken
    // the ball, then converges on the owner's state. Local actions are never blocked meanwhile.
#if VVBC_PROFILING
    public void CheckPendingOwnership()
    {
        double vvbcStart = VvbcBegin(12, false);
        VvbcBody_CheckPendingOwnership();
        VvbcEnd(12, vvbcStart);
    }
    private void VvbcBody_CheckPendingOwnership()
#else
    public void CheckPendingOwnership()
#endif
    {
        _ownershipCheckScheduled = false;
        if (!_pending && !_lossSuspected) return;
        if (IsLocalOwner())
        {
            _lossSuspected = false;
            _ownershipRequested = false;
            if (_pending) PublishPending();
            else ReclaimOwnPossession();
            return;
        }
        if (!SpeculationUnresolved())
        {
            Debug.LogWarning("BallNetwork: ownership transfer is still pending");
            return;
        }
        if (!_lossSuspected && _ownershipAttempts < maximumSerializationRetries)
        {
            _ownershipAttempts++;
            Networking.SetOwner(Networking.LocalPlayer, gameObject);
            if (SpeculationUnresolved() && !IsLocalOwner()) ScheduleOwnershipCheck();
            return;
        }
        AbandonSpeculation();
    }

    // The contest was lost or never granted: drop the local action and show the owner's
    // state, or a local free ball until the owner's state arrives. A local throw that was
    // never published is stopped as well; it is not the network state.
#if VVBC_PROFILING
    private void AbandonSpeculation()
    {
        double vvbcStart = VvbcBegin(78, false);
        VvbcBody_AbandonSpeculation();
        VvbcEnd(78, vvbcStart);
    }
    private void VvbcBody_AbandonSpeculation()
#else
    private void AbandonSpeculation()
#endif
    {
        bool releasedLocally = _pending && (_pendingKind == ThrowState || _pendingKind == HandPitchState);
        _pending = false;
        _lossSuspected = false;
        _ownershipRequested = false;
        int owner = OwnerId();
        bool ownerState = owner > 0 &&
            (AcceptCandidateOf(owner) || (_acceptedSequence > 0 && _acceptedPublisherId == owner));
        // The owner's state replaces a held speculation by itself; a released one is stopped
        // first, since not every accepted state restarts the flight.
        if (!ownerState || releasedLocally) DropLocalSpeculation(releasedLocally);
        if (ownerState) ApplyAccepted();
    }

    // The owner as it is now decides, not the order notifications arrive in: a notification
    // that arrives late for an earlier transfer is settled against the current owner, so
    // the named player's candidate is never taken unless that player still owns the ball.
#if VVBC_PROFILING
    public override void OnOwnershipTransferred(VRCPlayerApi player)
    {
        double vvbcStart = VvbcBegin(13, false);
        VvbcBody_OnOwnershipTransferred(player);
        VvbcEnd(13, vvbcStart);
    }
    private void VvbcBody_OnOwnershipTransferred(VRCPlayerApi player)
#else
    public override void OnOwnershipTransferred(VRCPlayerApi player)
#endif
    {
        if (!Utilities.IsValid(player)) return;
        SettleOwnership();
    }

#if VVBC_PROFILING
    private void SettleOwnership()
    {
        double vvbcStart = VvbcBegin(79, false);
        VvbcBody_SettleOwnership();
        VvbcEnd(79, vvbcStart);
    }
    private void VvbcBody_SettleOwnership()
#else
    private void SettleOwnership()
#endif
    {
        int owner = OwnerId();
        if (owner <= 0)
        {
            ScheduleOwnerRecheck();
            return;
        }
        _ownerRechecks = 0;
        int local = LocalId();
        if (owner == local) SettleLocalOwnership();
        else SettleRemoteOwnership(owner);
    }

    // An owner unknown when a notification arrives is looked up again a bounded number of times.
    private void ScheduleOwnerRecheck()
    {
        if (_ownerRecheckScheduled || _ownerRechecks >= maximumSerializationRetries) return;
        _ownerRechecks++;
        _ownerRecheckScheduled = true;
        SendCustomEventDelayedSeconds(nameof(RecheckOwnership), ownershipCheckSeconds);
    }

#if VVBC_PROFILING
    public void RecheckOwnership()
    {
        double vvbcStart = VvbcBegin(14, false);
        VvbcBody_RecheckOwnership();
        VvbcEnd(14, vvbcStart);
    }
    private void VvbcBody_RecheckOwnership()
#else
    public void RecheckOwnership()
#endif
    {
        _ownerRecheckScheduled = false;
        SettleOwnership();
    }

#if VVBC_PROFILING
    private void SettleLocalOwnership()
    {
        double vvbcStart = VvbcBegin(80, false);
        VvbcBody_SettleLocalOwnership();
        VvbcEnd(80, vvbcStart);
    }
    private void VvbcBody_SettleLocalOwnership()
#else
    private void SettleLocalOwnership()
#endif
    {
        _lossSuspected = false;
        _ownershipRequested = false;
        if (_pending)
        {
            PublishPending();
            return;
        }
        ReclaimOwnPossession();
        if (_acceptedSequence > 0) AdoptAcceptedState();
        else TakeOverFromPreviousOwner();
        // Ownership can pass to this client because the holder left; check once the
        // player list has settled.
        if (IsHeld()) SendCustomEventDelayedFrames(nameof(CheckHolderPresent), 1);
    }

#if VVBC_PROFILING
    private void SettleRemoteOwnership(int owner)
    {
        double vvbcStart = VvbcBegin(81, false);
        VvbcBody_SettleRemoteOwnership(owner);
        VvbcEnd(81, vvbcStart);
    }
    private void VvbcBody_SettleRemoteOwnership(int owner)
#else
    private void SettleRemoteOwnership(int owner)
#endif
    {
        NoteOwner(owner);
        // A pitcher or hit request cannot be published by this client any more.
        if (_pending && !IsFieldingKind(_pendingKind)) _pending = false;
        // The owner's newest candidate becomes the accepted state.
        bool accepted = AcceptCandidateOf(owner);
        // A notification alone does not decide a contest: ownership can still be on its way
        // here. A local fielding action keeps running and is resolved once.
        if (FieldingPending() || HeldLocally())
        {
            _lossSuspected = true;
            ScheduleOwnershipCheck();
            return;
        }
        _ownershipRequested = false;
        if (accepted) ApplyAccepted();
    }

    private void NoteOwner(int owner)
    {
        if (owner > 0 && owner != LocalId()) _lastRemoteOwner = owner;
    }

    // This client owns the ball but has never accepted a state, so it has nothing to
    // republish. Only a snapshot of the player last seen as owner here is taken over; with
    // no such player known, nothing is assumed and the ball stays as it is.
    private void TakeOverFromPreviousOwner()
    {
        if (_pending || _acceptedSequence > 0 || _lastRemoteOwner <= 0 || !AcceptCandidateOf(_lastRemoteOwner)) return;
        ApplyAccepted();
        AdoptAcceptedState();
    }

    // This client owns the ball and the accepted state is its own possession, but the local
    // presentation was released while the contest was unresolved: show it again.
    private void ReclaimOwnPossession()
    {
        int local = LocalId();
        if (local > 0 && _acceptedKind == PossessionState && _acceptedHolderId == local &&
            _acceptedPublisherId == local && !HeldLocally()) ApplyPossession();
    }

    // Ownership arrived without a local action (automatic transfer or a pickup): the owner
    // republishes the accepted state as its own once, so late joiners, who accept only the
    // owner's snapshots, still receive it. Receivers recognise the same content.
#if VVBC_PROFILING
    private void AdoptAcceptedState()
    {
        double vvbcStart = VvbcBegin(82, false);
        VvbcBody_AdoptAcceptedState();
        VvbcEnd(82, vvbcStart);
    }
    private void VvbcBody_AdoptAcceptedState()
#else
    private void AdoptAcceptedState()
#endif
    {
        int local = LocalId();
        if (_acceptedSequence <= 0 || local <= 0 || _acceptedPublisherId == local) return;
        _acceptedPublisherId = local;
        _acceptedSequence = Mathf.Max(_acceptedSequence, _maxSeenSequence) + 1;
        _publishedSequence = _acceptedSequence;
        _publishedKind = _acceptedKind;
        _serializationRetries = 0;
        RecordAcceptedHistory();
        CopyAccepted();
        Send();
    }

#if VVBC_PROFILING
    private void PublishPending()
    {
        double vvbcStart = VvbcBegin(83, false);
        VvbcBody_PublishPending();
        VvbcEnd(83, vvbcStart);
    }
    private void VvbcBody_PublishPending()
#else
    private void PublishPending()
#endif
    {
        if (!_pending || !IsLocalOwner()) return;
        if (PendingSuperseded())
        {
            _pending = false;
            Debug.LogWarning("BallNetwork: discarded a pending snapshot superseded during ownership transfer");
            return;
        }
        _acceptedSequence = Mathf.Max(_acceptedSequence, _maxSeenSequence) + 1;
        _acceptedKind = _pendingKind;
        _acceptedPosition = _networkPendingPosition;
        _acceptedVelocity = _networkPendingVelocity;
        _acceptedSpin = _networkPendingSpin;
        _acceptedServerTime = _pendingServerTime;
        _acceptedBatterId = _pendingBatterId;
        _acceptedHitStrength = _pendingHitStrength;
        _acceptedHold = _pendingHold;
        _acceptedHolderId = _pendingHolderId;
        _acceptedWake = _pendingWake;
        _acceptedLineage = _pendingLineage;
        _acceptedPublisherId = LocalId();
        _publishedSequence = _acceptedSequence;
        _publishedKind = _acceptedKind;
        _serializationRetries = 0;
        _conflictRepublishes = 0;
        _pending = false;
        _lossSuspected = false;
        _ownershipRequested = false;
        ClearCandidates();
        RecordAcceptedHistory();
        CopyAccepted();
        // Fielding actions were applied when they happened; pitcher states apply on publish.
        if (_acceptedKind == StageState)
        {
            Stage(_acceptedPosition);
        }
        else if (_acceptedKind == PitchState)
        {
            if (!IsLocalPitch(_acceptedServerTime))
                LaunchPitch(_acceptedPosition, _acceptedVelocity, _acceptedPosition, _acceptedVelocity, _acceptedSpin, _acceptedWake, 0f);
        }
        if (networkDiagnostics) Diag("publish kind=" + _acceptedKind + " seq=" + _acceptedSequence + " time=" + _acceptedServerTime);
        if (pitchSyncDiagnostics && _acceptedLineage.IsPitch())
            PitchDiag(_acceptedLineage, "publish kind=" + _acceptedKind + " seq=" + _acceptedSequence);
        Send();
        NotifyPresentationListeners();
    }

    // A pitcher or hit request is superseded by any newer accepted state. A fielding action
    // is what this player physically did; the winner publishes it regardless. A hit answers
    // the local pitch it was struck on, so that pitch's own Pitch snapshot, or a Stage before
    // its release, reaching this client after the contact does not supersede the hit.
#if VVBC_PROFILING
    private bool PendingSuperseded()
    {
        double vvbcStart = VvbcBegin(84, false);
        bool vvbcResult = VvbcBody_PendingSuperseded();
        VvbcEnd(84, vvbcStart);
        return vvbcResult;
    }
    private bool VvbcBody_PendingSuperseded()
#else
    private bool PendingSuperseded()
#endif
    {
        if (!_pending || IsFieldingKind(_pendingKind)) return false;
        if (_pendingBaseSequence == _acceptedSequence && _pendingBasePublisher == _acceptedPublisherId) return false;
        if (_pendingKind == HitState && _pendingHitOnLocalPitch)
        {
            if (_acceptedKind == PitchState && _acceptedServerTime == _pendingHitRelease) return false;
            if (_acceptedKind == StageState &&
                Networking.CalculateServerDeltaTime(_acceptedServerTime, _pendingHitRelease) < 0.0) return false;
        }
        return true;
    }

    // Drops a pitcher or hit request that an accepted state superseded.
    private void DropSupersededPending()
    {
        if (!PendingSuperseded()) return;
        _pending = false;
        if (networkDiagnostics) Diag("pending kind=" + _pendingKind + " superseded by kind=" + _acceptedKind + " seq=" + _acceptedSequence + "/" + _acceptedPublisherId);
    }

    public void OnLocalHitApplied()
    {
        BeginFlight();
    }

#if VVBC_PROFILING
    private void CopyAccepted()
    {
        double vvbcStart = VvbcBegin(85, false);
        VvbcBody_CopyAccepted();
        VvbcEnd(85, vvbcStart);
    }
    private void VvbcBody_CopyAccepted()
#else
    private void CopyAccepted()
#endif
    {
        _sequence = _acceptedSequence;
        _kind = (byte)_acceptedKind;
        _position = _acceptedPosition;
        _velocity = _acceptedVelocity;
        _spin = _acceptedSpin;
        _serverTime = _acceptedServerTime;
        _batterOrHolderId = _acceptedKind == PossessionState ? _acceptedHolderId : _acceptedBatterId;
        _hitStrengthOrWakeCoefficient = _acceptedKind == HitState ? _acceptedHitStrength : _acceptedWake.coefficient;
        _hold = (byte)_acceptedHold;
        _publisherId = _acceptedPublisherId;
        _wakeMode = (byte)_acceptedWake.mode;
        _wakeDirection = _acceptedWake.direction;
        _wakeConeAngle = _acceptedWake.coneAngle;
        _wakePhase = _acceptedWake.initialPhase;
        _pitchPitcher = _acceptedLineage.pitcher;
        _pitchNumber = _acceptedLineage.number;
    }

    private PitchLineage SyncedLineage()
    {
        PitchLineage lineage = new PitchLineage();
        lineage.pitcher = _pitchPitcher;
        lineage.number = _pitchNumber;
        return lineage;
    }

    private bool SameLineage(PitchLineage a, PitchLineage b)
    {
        return a.pitcher == b.pitcher && a.number == b.number;
    }

    private WakeProfile SyncedWake()
    {
        return MakeWake(_kind, _wakeMode, _hitStrengthOrWakeCoefficient, _wakeDirection, _wakeConeAngle, _wakePhase);
    }

    private int SyncedBatterId() => _kind == HitState ? _batterOrHolderId : -1;
    private int SyncedHolderId() => _kind == PossessionState ? _batterOrHolderId : 0;
    private float SyncedHitStrength() => _kind == HitState ? _hitStrengthOrWakeCoefficient : 0f;

    // A LocalRig ball accepts its own actions at once (QueueSnapshot -> PublishPending) and never sends.
    private void Send()
    {
        if (localOnly) return;
        if (networkDiagnostics) _sendRequestedAt = Time.realtimeSinceStartup;
        RequestSerialization();
    }

#if VVBC_PROFILING
    private void AcceptSynced()
    {
        double vvbcStart = VvbcBegin(86, false);
        VvbcBody_AcceptSynced();
        VvbcEnd(86, vvbcStart);
    }
    private void VvbcBody_AcceptSynced()
#else
    private void AcceptSynced()
#endif
    {
        _acceptedSequence = _sequence;
        _acceptedKind = _kind;
        _acceptedPosition = _position;
        _acceptedVelocity = _velocity;
        _acceptedSpin = _spin;
        _acceptedServerTime = _serverTime;
        _acceptedBatterId = SyncedBatterId();
        _acceptedHitStrength = SyncedHitStrength();
        _acceptedHold = _hold;
        _acceptedHolderId = SyncedHolderId();
        _acceptedPublisherId = _publisherId;
        _acceptedWake = SyncedWake();
        _acceptedLineage = SyncedLineage();
        RecordAcceptedHistory();
        // The publisher's own older candidate can never be taken any more.
        int slot = FindCandidate(_acceptedPublisherId);
        if (slot >= 0 && !NewerThanAccepted(_candidateSequence[slot], _candidateKind[slot], _acceptedPublisherId))
            _candidateUsed[slot] = false;
    }

    // Same publisher: newer sequence, or the same sequence with a higher state priority.
    private bool Newer(int sequence, int kind, int thanSequence, int thanKind)
    {
        return sequence > thanSequence || (sequence == thanSequence && StatePriority(kind) > StatePriority(thanKind));
    }

    // Sequences are compared only within one publisher's stream.
    private bool NewerThanAccepted(int sequence, int kind, int publisher)
    {
        return _acceptedSequence <= 0 || publisher != _acceptedPublisherId ||
            Newer(sequence, kind, _acceptedSequence, _acceptedKind);
    }

    private int FindCandidate(int publisher)
    {
        for (int i = 0; i < CandidateSlots; i++)
            if (_candidateUsed[i] && _candidatePublisherId[i] == publisher) return i;
        return -1;
    }

    public bool HasCandidates()
    {
        for (int i = 0; i < CandidateSlots; i++)
            if (_candidateUsed[i]) return true;
        return false;
    }

    private void ClearCandidates()
    {
        for (int i = 0; i < CandidateSlots; i++) _candidateUsed[i] = false;
    }

    // Keeps the received snapshot as its publisher's candidate unless that publisher's
    // candidate is already newer. A full table replaces the slot that arrived first.
#if VVBC_PROFILING
    private void StoreCandidate()
    {
        double vvbcStart = VvbcBegin(87, false);
        VvbcBody_StoreCandidate();
        VvbcEnd(87, vvbcStart);
    }
    private void VvbcBody_StoreCandidate()
#else
    private void StoreCandidate()
#endif
    {
        int slot = FindCandidate(_publisherId);
        if (slot >= 0)
        {
            if (!Newer(_sequence, _kind, _candidateSequence[slot], _candidateKind[slot])) return;
        }
        else
        {
            for (int i = 0; i < CandidateSlots; i++)
            {
                if (!_candidateUsed[i]) { slot = i; break; }
                if (slot < 0 || _candidateArrival[i] < _candidateArrival[slot]) slot = i;
            }
        }
        _candidateUsed[slot] = true;
        _candidateSequence[slot] = _sequence;
        _candidateKind[slot] = _kind;
        _candidatePosition[slot] = _position;
        _candidateVelocity[slot] = _velocity;
        _candidateSpin[slot] = _spin;
        _candidateServerTime[slot] = _serverTime;
        _candidateBatterId[slot] = SyncedBatterId();
        _candidateHitStrength[slot] = SyncedHitStrength();
        _candidateHold[slot] = _hold;
        _candidateHolderId[slot] = SyncedHolderId();
        _candidatePublisherId[slot] = _publisherId;
        _candidateWake[slot] = SyncedWake();
        _candidateLineage[slot] = SyncedLineage();
        _candidateArrival[slot] = ++_candidateClock;
    }

    // Makes the publisher's candidate the accepted state when it is newer than what was
    // accepted from that publisher. Presentation is up to the caller.
#if VVBC_PROFILING
    private bool AcceptCandidateOf(int publisher)
    {
        double vvbcStart = VvbcBegin(88, false);
        bool vvbcResult = VvbcBody_AcceptCandidateOf(publisher);
        VvbcEnd(88, vvbcStart);
        return vvbcResult;
    }
    private bool VvbcBody_AcceptCandidateOf(int publisher)
#else
    private bool AcceptCandidateOf(int publisher)
#endif
    {
        int slot = FindCandidate(publisher);
        if (slot < 0) return false;
        _candidateUsed[slot] = false;
        if (!NewerThanAccepted(_candidateSequence[slot], _candidateKind[slot], publisher)) return false;
        if (RejectPitchSnapshot(_candidateKind[slot], _candidateLineage[slot], _candidateHold[slot],
            _candidateHolderId[slot], _candidateSpin[slot], _candidateServerTime[slot])) return false;
        // A Stage, Pitch or Hit request never wins by a lower sequence the way a contested
        // fielding action can: one published before the accepted state was is that state's
        // history (an old Hit must not undo the catch that followed it).
        if (!IsFieldingKind(_candidateKind[slot]) && _acceptedSequence > 0 &&
            _candidateSequence[slot] < _acceptedSequence) return false;
        _acceptedSequence = _candidateSequence[slot];
        _acceptedKind = _candidateKind[slot];
        _acceptedPosition = _candidatePosition[slot];
        _acceptedVelocity = _candidateVelocity[slot];
        _acceptedSpin = _candidateSpin[slot];
        _acceptedServerTime = _candidateServerTime[slot];
        _acceptedBatterId = _candidateBatterId[slot];
        _acceptedHitStrength = _candidateHitStrength[slot];
        _acceptedHold = _candidateHold[slot];
        _acceptedHolderId = _candidateHolderId[slot];
        _acceptedWake = _candidateWake[slot];
        _acceptedLineage = _candidateLineage[slot];
        _acceptedPublisherId = publisher;
        RecordAcceptedHistory();
        return true;
    }

    // With the owner unknown on arrival, candidates are checked again a bounded number of
    // times; nothing is accepted from a publisher that is not known to be the owner.
    private void ScheduleCandidateCheck()
    {
        if (_candidateCheckScheduled) return;
        _candidateCheckScheduled = true;
        SendCustomEventDelayedSeconds(nameof(ResolveCandidates), ownershipCheckSeconds);
    }

#if VVBC_PROFILING
    public void ResolveCandidates()
    {
        double vvbcStart = VvbcBegin(15, false);
        VvbcBody_ResolveCandidates();
        VvbcEnd(15, vvbcStart);
    }
    private void VvbcBody_ResolveCandidates()
#else
    public void ResolveCandidates()
#endif
    {
        _candidateCheckScheduled = false;
        int owner = OwnerId();
        if (owner <= 0)
        {
            if (_candidateChecks++ < maximumSerializationRetries) ScheduleCandidateCheck();
            return;
        }
        _candidateChecks = 0;
        if (owner == LocalId()) TakeOverFromPreviousOwner();
        else
        {
            NoteOwner(owner);
            if (AcceptCandidateOf(owner)) ApplyAccepted();
        }
    }

    // The owner always serializes the accepted snapshot, including for late joiners.
#if VVBC_PROFILING
    public override void OnPreSerialization()
    {
        double vvbcStart = VvbcBegin(16, false);
        VvbcBody_OnPreSerialization();
        VvbcEnd(16, vvbcStart);
    }
    private void VvbcBody_OnPreSerialization()
#else
    public override void OnPreSerialization()
#endif
    {
        if (IsLocalOwner()) CopyAccepted();
        if (networkDiagnostics)
            Diag("send kind=" + _kind + " seq=" + _sequence + " time=" + _serverTime + " requestedAgo=" + (Time.realtimeSinceStartup - _sendRequestedAt));
        if (pitchSyncDiagnostics && _kind == HandPitchState) PitchDiagSerialize();
    }

#if VVBC_PROFILING
    public override void OnPostSerialization(SerializationResult result)
    {
        VvbcSerialized(result.success, result.byteCount);
        double vvbcStart = VvbcBegin(17, false);
        VvbcBody_OnPostSerialization(result);
        VvbcEnd(17, vvbcStart);
    }
    private void VvbcBody_OnPostSerialization(SerializationResult result)
#else
    public override void OnPostSerialization(SerializationResult result)
#endif
    {
        if (networkDiagnostics) Diag("sent success=" + result.success + " bytes=" + result.byteCount + " seq=" + _sequence);
        if (pitchSyncDiagnostics && _kind == HandPitchState) PitchDiagSerialized(result.success, result.byteCount);
        if (result.success) { _serializationRetries = 0; return; }
        if (!IsLocalOwner() || _publishedSequence != _acceptedSequence || _publishedKind != _acceptedKind) return;
        if (_serializationRetries >= maximumSerializationRetries)
        {
            Debug.LogWarning("BallNetwork: serialization failed after retries");
            return;
        }
        _serializationRetries++;
        SendCustomEventDelayedSeconds(nameof(RetrySerialization), serializationRetrySeconds);
    }

#if VVBC_PROFILING
    public void RetrySerialization()
    {
        double vvbcStart = VvbcBegin(18, false);
        VvbcBody_RetrySerialization();
        VvbcEnd(18, vvbcStart);
    }
    private void VvbcBody_RetrySerialization()
#else
    public void RetrySerialization()
#endif
    {
        if (IsLocalOwner() && _publishedSequence == _acceptedSequence && _publishedKind == _acceptedKind) Send();
    }

    // sendTime and receiveTime are only read for diagnostics.
#if VVBC_PROFILING
    public override void OnDeserialization(DeserializationResult result)
    {
        double vvbcStart = VvbcBegin(19, false);
        VvbcBody_OnDeserialization(result);
        VvbcEnd(19, vvbcStart);
    }
    private void VvbcBody_OnDeserialization(DeserializationResult result)
#else
    public override void OnDeserialization(DeserializationResult result)
#endif
    {
        if (networkDiagnostics)
            Diag("receive kind=" + _kind + " seq=" + _sequence + " publisher=" + _publisherId + " time=" + _serverTime +
                " age=" + Networking.CalculateServerDeltaTime(Networking.GetServerTimeInSeconds(), _serverTime) +
                " sendTime=" + result.sendTime + " receiveTime=" + result.receiveTime + " storage=" + result.isFromStorage);
        if (pitchSyncDiagnostics) PitchDiagReceived(result.sendTime, result.receiveTime, result.isFromStorage);
        ReceiveSnapshot();
    }

#if VVBC_PROFILING
    private void ReceiveSnapshot()
    {
        double vvbcStart = VvbcBegin(89, false);
        VvbcBody_ReceiveSnapshot();
        VvbcEnd(89, vvbcStart);
    }
    private void VvbcBody_ReceiveSnapshot()
#else
    private void ReceiveSnapshot()
#endif
    {
        if (_sequence > _maxSeenSequence) _maxSeenSequence = _sequence;
        PitchLineage lineage = SyncedLineage();
        if (RejectPitchSnapshot(_kind, lineage, _hold, SyncedHolderId(), _spin, _serverTime))
        {
            if (pitchSyncDiagnostics && lineage.IsPitch()) PitchDiag(lineage, "rejected kind=" + _kind + " seq=" + _sequence + " (applied or older)");
            return;
        }
        int owner = OwnerId();
        NoteOwner(owner);
        int decision = SnapshotDecision(_sequence, _kind, _publisherId, owner);
        if (networkDiagnostics) Diag("decision " + DecisionText(decision, owner));
        if (decision == SnapshotAccept)
        {
            // The same state sent again (a new owner adopting it, or a conflict republish) is
            // not applied again while the ball already shows it; a ball showing something else
            // converges on it.
            bool repeated = SameAsAccepted();
            AcceptSynced();
            if (!repeated || !ShowsAccepted()) ApplyAccepted();
            else DropSupersededPending();
        }
        else if (decision == SnapshotStash)
        {
            StoreCandidate();
            if (owner <= 0) ScheduleCandidateCheck();
            else if (owner == LocalId())
            {
                // The previous owner's snapshot reaching a new owner that has nothing of its
                // own is the hand-over; anything else is a conflict.
                if (_acceptedSequence <= 0 && _publisherId == _lastRemoteOwner) TakeOverFromPreviousOwner();
                else ScheduleConflictCheck();
            }
        }
    }

    // The received snapshot describes the accepted state: every field that gives it meaning
    // matches. Sequence and publisher are not compared; they only order the streams.
    private bool SameAsAccepted()
    {
        return _acceptedSequence > 0 && _kind == _acceptedKind && _serverTime == _acceptedServerTime &&
            _position == _acceptedPosition && _velocity == _acceptedVelocity && _spin == _acceptedSpin &&
            SyncedBatterId() == _acceptedBatterId && SyncedHitStrength() == _acceptedHitStrength &&
            _hold == _acceptedHold && SyncedHolderId() == _acceptedHolderId && SameWake(SyncedWake(), _acceptedWake) &&
            SameLineage(SyncedLineage(), _acceptedLineage);
    }

    private bool SameWake(WakeProfile a, WakeProfile b)
    {
        return a.mode == b.mode && a.coefficient == b.coefficient && a.direction == b.direction &&
            a.coneAngle == b.coneAngle && a.initialPhase == b.initialPhase;
    }

    // Whether the local ball presents the accepted state: the same holder and hold for a
    // possession, a ball held by nobody for a Stage, and a free ball in flight for a Pitch,
    // Hit, Throw or HandPitch. The flight path itself is left to physics once applied, so
    // it is not compared; a flight that was stopped (staged) is applied again.
    private bool ShowsAccepted()
    {
        if (_acceptedKind == StageState) return _localHold == HoldFree;
        if (_acceptedKind != PossessionState) return _localHold == HoldFree && flying;
        if (_localHold != _acceptedHold || _localHolderId != _acceptedHolderId) return false;
        return _acceptedHold != HoldHand || _localHolderId == LocalId() || _holdOffset == _acceptedVelocity;
    }

    // Only the current owner's snapshot is accepted; one publisher's stream stays in order;
    // anything else is kept as that publisher's candidate until ownership settles. Sequences
    // of different publishers are never compared, and an unknown owner accepts nothing.
    private int SnapshotDecision(int sequence, int kind, int publisher, int owner)
    {
        if (sequence <= 0) return SnapshotIgnore;
        if (!NewerThanAccepted(sequence, kind, publisher)) return SnapshotIgnore;
        return owner > 0 && publisher == owner ? SnapshotAccept : SnapshotStash;
    }

    // Diagnostics: the decision and the rule of SnapshotDecision that made it.
    private string DecisionText(int decision, int owner)
    {
        string reason;
        if (decision == SnapshotAccept) reason = "accept: publisher is owner";
        else if (decision == SnapshotStash) reason = owner <= 0 ? "stash: owner unknown" : "stash: publisher is not owner";
        else reason = _sequence <= 0 ? "ignore: no sequence" : "ignore: not newer than accepted";
        return reason + " local=" + LocalId() + " owner=" + owner + " publisher=" + _publisherId +
            " accepted=" + _acceptedSequence + "/" + _acceptedPublisherId + " kind=" + _acceptedKind + " pending=" + _pending;
    }

    // Diagnostics: one log line with the local player and the ball as this client shows it.
    private void Diag(string message)
    {
        string ball = " flying=" + flying + " hold=" + _localHold;
        if (body != null) ball += " kinematic=" + body.isKinematic + " position=" + body.position;
        if (ballRenderer != null) ball += " rendered=" + ballRenderer.enabled;
        Debug.Log("BallNetwork[diag] local=" + LocalId() + " owner=" + OwnerId() + " now=" + Networking.GetServerTimeInSeconds() +
            " " + message + ball);
    }

    // Applies a newly accepted snapshot to the local ball. A pitcher or hit request is
    // superseded by it. An unresolved local fielding action keeps its presentation: the
    // accepted state is shown when the contest is lost or abandoned.
#if VVBC_PROFILING
    private void ApplyAccepted()
    {
        double vvbcStart = VvbcBegin(90, false);
        VvbcBody_ApplyAccepted();
        VvbcEnd(90, vvbcStart);
    }
    private void VvbcBody_ApplyAccepted()
#else
    private void ApplyAccepted()
#endif
    {
        DropSupersededPending();
        if (SpeculationUnresolved())
        {
            NotifyPresentationListeners();
            return;
        }
        if (_acceptedKind == HandPitchState)
        {
            // Planned once per pitch ID; a repeat, an ownership republish or a late duplicate
            // never launches it again. Without a body (a test run) nothing can be flown.
            if (body != null && !HandPitchApplied(_acceptedLineage)) PlanAcceptedHandPitch();
            NotifyPresentationListeners();
            return;
        }
        if (pitchSyncDiagnostics && _acceptedLineage.IsPitch())
            PitchDiag(_acceptedLineage, "apply follow kind=" + _acceptedKind + " seq=" + _acceptedSequence + "/" + _acceptedPublisherId);
        if (_acceptedKind == PossessionState)
        {
            _lineage = _acceptedLineage;
            ApplyPossession();
            NotifyPresentationListeners();
            return;
        }
        _lineage = _acceptedLineage;
        ExitHold();
        ApplyMotionSnapshot();
        NotifyPresentationListeners();
    }

#if VVBC_PROFILING
    private void ApplyMotionSnapshot()
    {
        double vvbcStart = VvbcBegin(91, false);
        VvbcBody_ApplyMotionSnapshot();
        VvbcEnd(91, vvbcStart);
    }
    private void VvbcBody_ApplyMotionSnapshot()
#else
    private void ApplyMotionSnapshot()
#endif
    {
        if (_acceptedKind == StageState)
        {
            if (!StageBeforeLocalPitch(_acceptedServerTime) && !StageBeforeLocalKnock(_acceptedServerTime))
            {
                Stage(_acceptedPosition);
                if (networkDiagnostics) Diag("apply Stage seq=" + _acceptedSequence + "/" + _acceptedPublisherId);
            }
            return;
        }
        if (!IsPitchKind(_acceptedKind) && _acceptedKind != HitState && _acceptedKind != ThrowState) return;
        if (_acceptedKind == PitchState && IsLocalPitch(_acceptedServerTime)) return;
        if (_acceptedKind == HitState && IsLocalKnock(_acceptedServerTime)) return;
        if (body == null && (_acceptedKind != HitState || _acceptedBatterId <= 0)) return;
        double elapsed = Networking.CalculateServerDeltaTime(Networking.GetServerTimeInSeconds(), _acceptedServerTime);
        if (body != null) LaunchAccepted(elapsed);
        VRCPlayerApi localPlayer = Networking.LocalPlayer;
        if (_acceptedKind == HitState && localPlayer != null &&
            ShouldPlayHitAudio(_acceptedBatterId, localPlayer.playerId, elapsed < 0.0 ? 0.0 : elapsed))
            PlayRemoteHitAudio(_acceptedBatterId, _acceptedHitStrength, _acceptedVelocity, _acceptedPosition);
    }

    // Starts the accepted flight where it is after elapsed seconds, or stops a stale pitch.
#if VVBC_PROFILING
    private void LaunchAccepted(double elapsed)
    {
        double vvbcStart = VvbcBegin(92, false);
        VvbcBody_LaunchAccepted(elapsed);
        VvbcEnd(92, vvbcStart);
    }
    private void VvbcBody_LaunchAccepted(double elapsed)
#else
    private void LaunchAccepted(double elapsed)
#endif
    {
        float duration = CatchUpSeconds(_acceptedKind, elapsed, Time.fixedDeltaTime);
        if (duration < 0f)
        {
            Debug.LogWarning("BallNetwork: snapshot age outside catch-up range: " + elapsed);
            Stage(body.position);
            if (networkDiagnostics) Diag("apply kind=" + _acceptedKind + " stopped age=" + elapsed);
            return;
        }
        if (elapsed > duration && duration > 0f)
            Debug.LogWarning("BallNetwork: flight snapshot older than the catch-up window, shown from " + duration + " s: " + elapsed);
        bool pitch = IsPitchKind(_acceptedKind);
        float spinHalfLife = pitch ? 0f : _acceptedKind == HitState ? battedSpinHalfLife : ThrowSpinHalfLife;
        BallWake wake = !pitch ? new BallWake() : BallAerodynamics.PrepareWake(_acceptedWake, _acceptedSpin);
        BallFlightState state = AdvanceToGround(_acceptedPosition, _acceptedVelocity, _acceptedSpin,
            wake, duration, Time.fixedDeltaTime, spinHalfLife);
        if (!pitch)
        {
            StartFlight(state.position, state.velocity, state.spin, false, spinHalfLife);
            _flightOrigin = _acceptedKind;
            // StartFlight notifies before the origin is known; a batted flight is announced here.
            if (_acceptedKind == HitState) NotifyBattedFlightListeners();
        }
        else LaunchPitch(_acceptedPosition, _acceptedVelocity, state.position, state.velocity, _acceptedSpin, _acceptedWake, state.time);
        if (networkDiagnostics)
            Diag("apply kind=" + _acceptedKind + " seq=" + _acceptedSequence + "/" + _acceptedPublisherId + " age=" + elapsed +
                " simulated=" + state.time + " groundStop=" + (state.time < duration - 0.0001f));
    }

    // Flight time to simulate for a received snapshot of this age, or -1 to stop the flight.
    // A negative age (server clock estimates differ, or the contact was stamped slightly
    // ahead of the frame) starts at the snapshot. A free flight (Hit, Throw) older than the
    // window is shown from the window, never hidden: a fielder can still see and field it,
    // and the next state corrects it. A stale pitch must not cross the zone or meet a bat again.
    private float CatchUpSeconds(int kind, double elapsed, float step)
    {
        if (step < minimumCatchupStep) return -1f;
        if (elapsed <= 0.0) return 0f;
        if (elapsed <= maximumCatchupSeconds) return (float)elapsed;
        return IsPitchKind(kind) ? -1f : Mathf.Max(0f, maximumCatchupSeconds);
    }

    // Network catch-up that ends where the path first meets a groundLayers surface. The
    // free-flight model has no collisions, so a ball advanced past its first bounce was placed
    // under the field and fell out of sight. From that contact the physics engine bounces it;
    // the flight time after the contact is not reproduced. state.time is the time reached.
#if VVBC_PROFILING
    private BallFlightState AdvanceToGround(Vector3 position, Vector3 velocity, Vector3 spin, BallWake wake, float duration, float step, float spinHalfLife)
    {
        double vvbcStart = VvbcBegin(93, false);
        BallFlightState vvbcResult = VvbcBody_AdvanceToGround(position, velocity, spin, wake, duration, step, spinHalfLife);
        VvbcEnd(93, vvbcStart);
        return vvbcResult;
    }
    private BallFlightState VvbcBody_AdvanceToGround(Vector3 position, Vector3 velocity, Vector3 spin, BallWake wake, float duration, float step, float spinHalfLife)
#else
    private BallFlightState AdvanceToGround(Vector3 position, Vector3 velocity, Vector3 spin, BallWake wake,
        float duration, float step, float spinHalfLife)
#endif
    {
        BallFlightState state = new BallFlightState();
        state.position = position;
        state.velocity = velocity;
        state.spin = spin;
        if (duration <= 0f || step <= 0f) return state;
        int mask = groundLayers.value;
        float radius = BallRadius();
        Vector3 gravity = Physics.gravity;
        float remaining = duration;
        while (remaining > 0.000001f)
        {
            float dt = Mathf.Min(remaining, step);
            Vector3 from = state.position;
            Vector3 stepSpin = state.spin;
            state = BallFlightModel.Step(state, stepSpin, gravity, dragCoefficient, magnusCoefficient, wake, dt);
            state.spin = BallFlightModel.DecaySpin(stepSpin, spinHalfLife, dt);
            remaining -= dt;
            if (mask == 0) continue;
            Vector3 path = state.position - from;
            float distance = path.magnitude;
            if (distance <= 0f) continue;
            Vector3 direction = path / distance;
            RaycastHit hit;
            if (Physics.SphereCast(from, radius, direction, out hit, distance, mask, QueryTriggerInteraction.Ignore))
            {
                state.position = from + direction * hit.distance;
                state.time -= dt * (1f - hit.distance / distance);
                break;
            }
        }
        return state;
    }

    // An owner that receives another publisher's data checks once later. If it still owns
    // its own accepted state, it republishes that state above every sequence seen, so
    // clients that took the other snapshot converge. Bounded per local action.
    private void ScheduleConflictCheck()
    {
        if (_conflictCheckScheduled) return;
        _conflictCheckScheduled = true;
        SendCustomEventDelayedSeconds(nameof(ResolveOwnershipConflict), ownershipCheckSeconds);
    }

#if VVBC_PROFILING
    public void ResolveOwnershipConflict()
    {
        double vvbcStart = VvbcBegin(20, false);
        VvbcBody_ResolveOwnershipConflict();
        VvbcEnd(20, vvbcStart);
    }
    private void VvbcBody_ResolveOwnershipConflict()
#else
    public void ResolveOwnershipConflict()
#endif
    {
        _conflictCheckScheduled = false;
        if (!HasCandidates() || _pending || !IsLocalOwner() || _acceptedPublisherId != LocalId()) return;
        if (!CanRepublishConflict())
        {
            Debug.LogWarning("BallNetwork: ownership conflict persists after republishing");
            return;
        }
        _conflictRepublishes++;
        ClearCandidates();
        _acceptedSequence = Mathf.Max(_acceptedSequence, _maxSeenSequence) + 1;
        _publishedSequence = _acceptedSequence;
        _publishedKind = _acceptedKind;
        _serializationRetries = 0;
        RecordAcceptedHistory();
        CopyAccepted();
        Send();
    }

    private bool CanRepublishConflict()
    {
        return _conflictRepublishes < maximumSerializationRetries;
    }

    private bool ShouldPlayHitAudio(int batterId, int localId, double elapsed)
    {
        return batterId > 0 && batterId != localId && elapsed >= 0.0 && elapsed <= Mathf.Max(0f, maximumHitAudioAge);
    }

    // The Hit snapshot's velocity is the launch velocity, so its speed chooses the critical sound.
    private void PlayRemoteHitAudio(int batterId, float code, Vector3 launchVelocity, Vector3 contactPosition)
    {
        PlayBatContactAudio(batterId, HitSoundCodeStrength(code), launchVelocity.magnitude * 3.6f,
            HitSoundCodeIsBunt(code), contactPosition);
    }

    // Plays the bat contact sound of the player's PlayerObject Bat (its contact source; the Bunt,
    // critical or normal clip by bunt and launch speed in km/h; volume and pitch by strength 0-1)
    // at a position. Used for a remote hit, and by the automatic knock with the local player's own
    // Bat. False when the player has no single owned Bat with its wired effects.
#if VVBC_PROFILING
    public bool PlayBatContactAudio(int playerId, float strength, float speedKmh, bool bunt, Vector3 contactPosition)
    {
        double vvbcStart = VvbcBegin(94, false);
        bool vvbcResult = VvbcBody_PlayBatContactAudio(playerId, strength, speedKmh, bunt, contactPosition);
        VvbcEnd(94, vvbcStart);
        return vvbcResult;
    }
    private bool VvbcBody_PlayBatContactAudio(int playerId, float strength, float speedKmh, bool bunt, Vector3 contactPosition)
#else
    public bool PlayBatContactAudio(int playerId, float strength, float speedKmh, bool bunt, Vector3 contactPosition)
#endif
    {
        VRCPlayerApi player = VRCPlayerApi.GetPlayerById(playerId);
        if (!Utilities.IsValid(player)) return false;
        GameObject[] objects = Networking.GetPlayerObjects(player);
        if (objects == null) return false;
        UdonBehaviour bat = null;
        for (int i = 0; i < objects.Length; i++)
        {
            if (objects[i] == null) continue;
            Component[] candidates = objects[i].GetComponentsInChildren(typeof(UdonBehaviour), true);
            for (int j = 0; j < candidates.Length; j++)
            {
                UdonBehaviour candidate = (UdonBehaviour)candidates[j];
                if (candidate == null || candidate.GetProgramVariableType("vvbcBatContactEffects") == null) continue;
                if (bat != null) return false;
                bat = candidate;
            }
        }
        if (bat == null || !Networking.IsOwner(player, bat.gameObject)) return false;
        UdonBehaviour effects = (UdonBehaviour)bat.GetProgramVariable("vvbcBatContactEffects");
        if (effects == null || effects == bat || !effects.transform.IsChildOf(bat.transform)) return false;
        effects.SetProgramVariable("remoteContactStrength", strength);
        effects.SetProgramVariable("remoteContactSpeedKmh", speedKmh);
        effects.SetProgramVariable("remoteContactBunt", bunt);
        effects.SetProgramVariable("remoteContactPosition", contactPosition);
        effects.SendCustomEvent("PlayRemoteContact");
        return true;
    }

    private bool CanCatchUp(double elapsed, float step)
    {
        return elapsed >= 0.0 && elapsed <= maximumCatchupSeconds && step >= minimumCatchupStep;
    }

    private BallFlightState AdvanceSnapshot(Vector3 position, Vector3 velocity, Vector3 spin,
        Vector3 gravity, float drag, float magnus, float elapsed, float step, float spinHalfLife)
    {
        return AdvanceSnapshot(position, velocity, spin, gravity, drag, magnus, new BallWake(), elapsed, step, spinHalfLife);
    }

    // Catch-up from the release (flight time 0) to elapsed; state.time is the flight time reached.
    private BallFlightState AdvanceSnapshot(Vector3 position, Vector3 velocity, Vector3 spin,
        Vector3 gravity, float drag, float magnus, BallWake wake, float elapsed, float step, float spinHalfLife)
    {
        BallFlightState state = new BallFlightState();
        state.position = position;
        state.velocity = velocity;
        return BallFlightModel.AdvanceDecayingSpin(state, spin, gravity, drag, magnus, wake, elapsed, step, spinHalfLife);
    }

    // Tie-break within one publisher's equal sequence: a reset wins an old hit; a hit or a
    // fielding event wins the pitch it replaces.
    private int StatePriority(int kind)
    {
        if (kind == StageState) return 3;
        if (kind == HitState || kind == ThrowState || kind == PossessionState || kind == HandPitchState) return 2;
        if (kind == PitchState) return 1;
        return 0;
    }

    private void SetPresentation(bool visible)
    {
        if (ballRenderer != null) ballRenderer.enabled = visible;
        if (ballCollider != null) ballCollider.enabled = visible;
        if (visible && contactListener != null) contactListener.SendCustomEvent("IgnorePlayerBatCollisions");
        UpdatePickupable();
        NotifyPresentationListeners();
    }

    private void NotifyPresentationListeners()
    {
        for (int i = 0; i < _presentationListeners.Length; i++)
            if (_presentationListeners[i] != null) _presentationListeners[i].SendCustomEvent("OnBallPresentationChanged");
    }

    // A pitch was launched on this client with its wake prepared; its release is in released*.
    private void NotifyPitchReleasedListeners()
    {
        for (int i = 0; i < _presentationListeners.Length; i++)
            if (_presentationListeners[i] != null) _presentationListeners[i].SendCustomEvent("OnBallPitchReleased");
    }

    // Every ground bounce of a flight; listeners keep only the first one they need.
    private void NotifyGroundContactListeners()
    {
        for (int i = 0; i < _presentationListeners.Length; i++)
            if (_presentationListeners[i] != null) _presentationListeners[i].SendCustomEvent("OnBallGroundContact");
    }

    // A batted flight (a local contact applied, or a received Hit) is flying with its origin
    // set; BattedFlight() is true from here. Local only: the landing indicator predicts from it.
    private void NotifyBattedFlightListeners()
    {
        for (int i = 0; i < _presentationListeners.Length; i++)
            if (_presentationListeners[i] != null) _presentationListeners[i].SendCustomEvent("OnBallBattedFlightStarted");
    }

#if VVBC_PROFILING
    public void RegisterPresentationListener(UdonBehaviour listener)
    {
        double vvbcStart = VvbcBegin(95, false);
        VvbcBody_RegisterPresentationListener(listener);
        VvbcEnd(95, vvbcStart);
    }
    private void VvbcBody_RegisterPresentationListener(UdonBehaviour listener)
#else
    public void RegisterPresentationListener(UdonBehaviour listener)
#endif
    {
        if (listener == null) return;
        for (int i = 0; i < _presentationListeners.Length; i++)
            if (_presentationListeners[i] == listener) return;
        UdonBehaviour[] next = new UdonBehaviour[_presentationListeners.Length + 1];
        for (int i = 0; i < _presentationListeners.Length; i++) next[i] = _presentationListeners[i];
        next[next.Length - 1] = listener;
        _presentationListeners = next;
    }
}
