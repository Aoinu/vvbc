using Tsukimi;
using UnityEngine;
using VRC.SDK3.UdonNetworkCalling;
using VRC.SDKBase;
using VRC.Udon.Common;
using VRC.Udon.Common.Interfaces;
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
    // for the wake coefficient. Possession and Throw use the float for the catch code (CatchCode:
    // whether the state continues a catch of the pitch flight itself, and whether the ball had
    // touched the ground before that client took it).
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
    [Tooltip("A received throw whose path passes within throwReceiverReach of this player's ready glove is caught up only until this much flight time is left before it reaches the glove, in seconds, so that a fielder at close range can react; from there it flies behind the real flight, and a catch of it is stamped at the flight's own time. 0 turns it off. Default 0.3.")]
    public float throwReactionLeadSeconds = 0.3f;
    [Tooltip("How close to this player's ready glove a received throw's path must pass for throwReactionLeadSeconds to apply, in metres. Default 1.5.")]
    public float throwReceiverReach = 1.5f;
    [Range(0, 10), Tooltip("Maximum retries after a failed serialization, and maximum owner republishes after a conflict. Default 3.")]
    public int maximumSerializationRetries = 3;
    [Tooltip("Delay between serialization retries, in seconds. Default 1.")]
    public float serializationRetrySeconds = 1f;
    [Tooltip("Delay before checking a pending ownership transfer or an ownership conflict, in seconds. Default 1.")]
    public float ownershipCheckSeconds = 1f;
    [Tooltip("How long after a received catch of the pitch was made it is held back, in seconds, so that the batter's hit of that pitch can still reach this client first. Default 0.3.")]
    public float pitchCatchHitWaitSeconds = 0.3f;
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
    // The accepted Possession or Throw continues a catch (or pickup) of the pitch flight itself,
    // not of a batted ball or a throw of one: a Hit of that pitch means the catch never happened
    // (the batter struck the pitch first).
    private bool _acceptedFromPitch;
    // The ball had touched the ground before its publisher took it (GroundedBeforeTake there).
    private bool _acceptedGrounded;
    // The pitch lineage of the newest Hit of a pitch this client accepted or struck: a pitch catch
    // of that lineage is rejected, whenever it was made or arrives (CatchOfAHitPitch).
    private PitchLineage _hitLineage;
    // The server time of that Hit's contact.
    private double _hitTime;
    // A pitch catch kept as its publisher's candidate until this client's own pitch of that lineage
    // reaches the catch: the batter keeps the chance to hit the pitch as shown here.
    private bool _catchDeferred;
    private int _catchDeferredPublisher;
    // This client's own catch of the pitch flight, shown here but not requested or published yet:
    // the ball's owner is a player whose state has not arrived here (HoldsOwnPitchCatch).
    private const float OwnPitchCatchHoldSeconds = 0.75f;
    private bool _catchPublishHeld;
    private int _catchHoldTimers;
    // Catch-up of a received flight: the local glove tested along the skipped stretch, and
    // whether the flight met it there.
    private GloveBehaviour _catchUpGlove;
    private bool _catchUpCaught;
    // Where the last catch-up stopped: it started touching the ground, or it stopped one fixed
    // step before its first ground contact (that bounce is then resolved by physics there).
    private bool _catchUpTouching;
    private bool _catchUpBeforeGround;
    // A received throw's catch-up stops throwReactionLeadSeconds before the local glove
    // (_catchUpLead asks for it, _catchUpHeldBack reports that it happened). The flight then
    // runs _heldBackSeconds behind the real one; a glove catch of that flight (_heldBackFlight)
    // is stamped at the flight's own time, not when this client showed it.
    private bool _catchUpLead;
    private bool _catchUpHeldBack;
    private int _heldBackFlight = -1;
    private double _heldBackSeconds;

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
    private readonly bool[] _candidateFromPitch = new bool[CandidateSlots];
    private readonly bool[] _candidateGrounded = new bool[CandidateSlots];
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
    // The wait before this client takes the ball for itself after another player took it
    // (TakeOwnership): the newest transfer's timer ends it, and what was wanted runs then.
    private int _retakeTimers;
    private bool _retakeWanted;
    private bool _reassertWanted;
    private int _reassertSequence;
    // Another player's recall was followed and their possession has not arrived (FollowRecall).
    private bool _recallWait;
    private int _recallWaitBy;
    private int _recallWaitTimers;
    // A requested send that OnPreSerialization has not answered yet (ball.ownerStall).
    private bool _sendWaiting;
    private int _sendSerial;
    private bool _stallCheckScheduled;
    private int _stallCheckSerial;
    private bool _sendRecent;
    private string _takeCause = "none";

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
    // Whether the candidate AcceptCandidateOf last took repeated the accepted state.
    private bool _candidateRepeated;
    private bool _pendingFromPitch;
    private bool _pendingGrounded;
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

    public bool IsLocalOwner()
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

    public bool ReadyForPitch()
    {
        return !_pending && _publishedSequence == _acceptedSequence &&
            _acceptedKind == StageState && _publishedKind == StageState && IsLocalOwner() && !IsHeld();
    }

    public bool StageAccepted()
    {
        return !_pending && _acceptedKind == StageState;
    }

    // Starts the local flight at the shared release time, caught up by the lateness.
    // The formal Pitch snapshot carrying the same release time then does not restart it.
    // A held ball, or a fielding event newer than this release, is never moved by a pitch.
    public bool LaunchPitchLocal(Vector3 position, Vector3 velocity, Vector3 spin, double releaseTime)
    {
        return LaunchPitchLocal(position, velocity, spin, releaseTime, BallAerodynamics.WakeNone, 0f, Vector3.zero, 0f, 0f);
    }

    // The wake is the pitch's world-space WakeProfile, decided by the pitcher before the release.
    public bool LaunchPitchLocal(Vector3 position, Vector3 velocity, Vector3 spin, double releaseTime,
        int wakeMode, float wakeCoefficient, Vector3 wakeDirection, float wakeConeAngle, float wakePhase)
    {
        return LaunchPitchLocal(position, velocity, spin, releaseTime, wakeMode, wakeCoefficient, wakeDirection, wakeConeAngle, wakePhase, 0, 0);
    }

    // A batting pitcher's pitch with its lineage (machine pitcher, number; 0, 0 = none), so the
    // flight it starts on every client is told apart from every other pitch.
    public bool LaunchPitchLocal(Vector3 position, Vector3 velocity, Vector3 spin, double releaseTime,
        int wakeMode, float wakeCoefficient, Vector3 wakeDirection, float wakeConeAngle, float wakePhase, int lineagePitcher, int lineageNumber)
    {
        if (body == null || IsHeld()) return false;
        if (IsFieldingKind(_acceptedKind) &&
            Networking.CalculateServerDeltaTime(_acceptedServerTime, releaseTime) > 0.0) return false;
        double elapsed = Networking.CalculateServerDeltaTime(Networking.GetServerTimeInSeconds(), releaseTime);
        if (elapsed < 0.0) elapsed = 0.0;
        if (!CanCatchUp(elapsed)) return false;
        WakeProfile wake = MakeWake(PitchState, wakeMode, wakeCoefficient, wakeDirection, wakeConeAngle, wakePhase);
        BallFlightState state = AdvanceSnapshot(position, velocity, spin, Physics.gravity,
            dragCoefficient, magnusCoefficient, BallAerodynamics.PrepareWake(wake, spin), (float)elapsed, Time.fixedDeltaTime, 0f);
        _localPitchTime = releaseTime;
        _hasLocalPitch = true;
        LaunchPitch(position, velocity, state.position, state.velocity, spin, wake, state.time, lineagePitcher, lineageNumber, releaseTime);
        _localPitchFlight = flightSequence;
        return true;
    }

    // An automatic knock (AutomaticKnockBehaviour): a batted flight with no bat, started on every
    // client at the shared launch time and caught up by the lateness, like LaunchPitchLocal. It
    // flies as a Hit (batted spin decay, BattedFlight, no bat contact, no wake). The knock Owner
    // then publishes the formal Hit snapshot with the same launch time, which does not launch it
    // again here, and a Stage older than the launch cannot reset it. A held ball, or a fielding
    // event newer than the launch, is never moved by it.
    public bool LaunchKnockLocal(Vector3 position, Vector3 velocity, Vector3 spin, double launchTime)
    {
        if (body == null || IsHeld()) return false;
        if (IsFieldingKind(_acceptedKind) &&
            Networking.CalculateServerDeltaTime(_acceptedServerTime, launchTime) > 0.0) return false;
        double elapsed = Networking.CalculateServerDeltaTime(Networking.GetServerTimeInSeconds(), launchTime);
        float duration = WholeSteps(CatchUpSeconds(HitState, elapsed), Time.fixedDeltaTime);
        BallFlightState state = AdvanceToGround(position, velocity, spin, new BallWake(), duration,
            Time.fixedDeltaTime, battedSpinHalfLife, true);
        _localKnockTime = launchTime;
        _hasLocalKnock = true;
        _lineage = new PitchLineage();
        StartFlight(state.position, state.velocity, state.spin, false, battedSpinHalfLife);
        _flightOrigin = HitState;
        MarkLeavingGlove(state.position, state.velocity);
        MarkLeavingAi(state.position, state.velocity);
        NotifyBattedFlightListeners();
        if (_catchUpBeforeGround) ExpectGroundBounce();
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
    private WakeProfile MakeWake(int kind, int mode, float coefficient, Vector3 direction, float coneAngle, float phase)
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

    // A LocalRig ball only (localOnly): taken back to this place from wherever it is, also out of
    // the player's glove or hand. Stage alone ends the hold that is shown and leaves the accepted
    // possession, so IsHeld would stay true and LaunchKnockLocal would refuse the next throw
    // (issue #161). The accepted state becomes this Stage, as for any published action.
    public void TakeBackLocal(Vector3 position, double serverTime)
    {
        if (!localOnly) return;
        QueueSnapshot(StageState, position, Vector3.zero, Vector3.zero, serverTime, -1, 0f, HoldFree, 0);
    }

    public bool AwaitingStage()
    {
        return _pending && _pendingKind == StageState;
    }

    // Pitcher entry point. Nothing is staged or pitched while the ball is held or while a
    // local fielding action (such as an unpublished throw) waits for ownership.
    public void QueueState(int kind, Vector3 position, Vector3 velocity, Vector3 spin, double serverTime)
    {
        if (IsHeld() || FieldingPending()) return;
        QueueSnapshot(kind, position, velocity, spin, serverTime, -1, 0f, HoldFree, 0);
    }

    // The formal Pitch snapshot, with the same wake LaunchPitchLocal was given.
    public void QueuePitch(Vector3 position, Vector3 velocity, Vector3 spin, double releaseTime,
        int wakeMode, float wakeCoefficient, Vector3 wakeDirection, float wakeConeAngle, float wakePhase)
    {
        QueuePitch(position, velocity, spin, releaseTime, wakeMode, wakeCoefficient, wakeDirection, wakeConeAngle, wakePhase, 0, 0);
    }

    // With the batting pitcher's lineage: the Pitch snapshot carries it (in the synced pitch
    // fields), so every client's history records which pitch it was.
    public void QueuePitch(Vector3 position, Vector3 velocity, Vector3 spin, double releaseTime,
        int wakeMode, float wakeCoefficient, Vector3 wakeDirection, float wakeConeAngle, float wakePhase, int lineagePitcher, int lineageNumber)
    {
        if (IsHeld() || FieldingPending()) return;
        _machineLineage = new PitchLineage();
        _machineLineage.pitcher = lineagePitcher;
        _machineLineage.number = lineageNumber;
        QueueSnapshot(PitchState, position, velocity, spin, releaseTime, -1, 0f, HoldFree, 0,
            MakeWake(PitchState, wakeMode, wakeCoefficient, wakeDirection, wakeConeAngle, wakePhase));
    }

    public void QueueHit(Vector3 position, Vector3 velocity, Vector3 spin, double serverTime, int batterId, float strength, bool bunt)
    {
        _pendingHitOnLocalPitch = _hasLocalPitch && _localPitchFlight == flightSequence;
        _pendingHitRelease = _localPitchTime;
        // An automatic knock has no contact: its Owner is the batter of the shot it launched here.
        if (IsLocalKnock(serverTime))
        {
            BeginBatted(LocalId(), serverTime, _lineage);
            _battedHereFlight = flightSequence;
        }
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

    private void QueueSnapshot(int kind, Vector3 position, Vector3 velocity, Vector3 spin, double serverTime,
        int batterId, float strength, int hold, int holderId, WakeProfile wake)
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
        if (HoldsOwnPitchCatch(kind))
        {
            HoldCatchPublish();
            return;
        }
        _catchPublishHeld = false;
        RequestPendingOwnership(kind);
    }

    private void RequestPendingOwnership(int kind)
    {
        // One request at a time for fielding actions: further actions while it is outstanding
        // only replace the pending action, so a contested ownership is not requested again
        // and again. Pitcher and hit requests ask every time, as before.
        if (!IsFieldingKind(kind) || !_ownershipRequested)
        {
            _ownershipRequested = true;
            _ownershipAttempts = 0;
            TakeOwnership("pending");
            // SetOwner takes ownership on this client at once; its notification may come later
            // (or inline, which has already published). Publish without waiting for it.
            if (_pending && IsLocalOwner())
            {
                _ownershipRequested = false;
                PublishPending();
                return;
            }
        }
        if (_pending) ScheduleOwnershipCheck();
    }

    // ---- Taking the ball for this client (issue #60) ----

    // A request made within a few hundredths of a second after another player took the ball can be
    // lost: this client then sees itself as the owner, every other client sees that player, and
    // nothing either sends arrives at the other. In the logs of 2026-12-20, 5 of 7 requests made
    // less than 0.05 s after the notice were lost and none of the 12 made after 0.05 to 0.5 s.
    private const float RetakeDelaySeconds = 0.15f;

    // Every request of the ball for this client, except the recall's (RetakeAfterRecall). Within
    // RetakeDelaySeconds of another player's transfer it is made once when that time has passed
    // (_RetakeOwnership); false then. What is shown here never waits for it.
    private bool TakeOwnership(string cause)
    {
        if (_retakeTimers > 0)
        {
            _retakeWanted = true;
            if (networkDiagnostics) Diag("take ownership waits cause=" + cause);
            return false;
        }
        _retakeWanted = false;
        _takeCause = cause;
        Networking.SetOwner(Networking.LocalPlayer, gameObject);
        return true;
    }

    private void NoteOtherTransfer()
    {
        _takeCause = "none";
        _retakeTimers++;
        SendCustomEventDelayedSeconds(nameof(_RetakeOwnership), RetakeDelaySeconds);
    }

#if VVBC_PROFILING
    public void _RetakeOwnership()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_RetakeOwnership();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_RetakeOwnership()
#else
    public void _RetakeOwnership()
#endif
    {
        // Only the timer of the newest transfer ends the wait.
        if (_retakeTimers > 0) _retakeTimers--;
        if (_retakeTimers > 0 || !_retakeWanted) return;
        _retakeWanted = false;
        bool reassert = _reassertWanted;
        _reassertWanted = false;
        if (_pending)
        {
            // A held pitch catch is requested by its own timer.
            if (_catchPublishHeld) return;
            if (!IsLocalOwner()) TakeOwnership("pendingDelayed");
            if (_pending && IsLocalOwner())
            {
                _ownershipRequested = false;
                PublishPending();
            }
            return;
        }
        if (reassert && _acceptedSequence == _reassertSequence) ReassertAccepted();
    }

    // This client's catch of the pitch flight (or its move to the hand) while the ball's owner is
    // another player whose state has not been accepted here. Ownership moved after the pitch, and
    // what its new owner did is still on its way: taking the ball back now would make VRChat drop
    // that data here (a client that owns an object ignores what others send for it). When it is
    // the batter's Hit of this pitch, the catch never happened (issue #14).
    private bool HoldsOwnPitchCatch(int kind)
    {
        if (kind != PossessionState || !_pendingFromPitch || !_pendingLineage.IsPitch() || localOnly) return false;
        int owner = OwnerId();
        return owner > 0 && owner != LocalId() && owner != _acceptedPublisherId;
    }

    // The catch stays shown here and unpublished until the owner's state arrives (a Hit of the
    // pitch cancels it, YieldToHit; anything else ends the wait) or OwnPitchCatchHoldSeconds pass.
    private void HoldCatchPublish()
    {
        if (_catchPublishHeld) return;
        _catchPublishHeld = true;
        _catchHoldTimers++;
        if (networkDiagnostics) Diag("hold own pitch catch: nothing of owner " + OwnerId() + " accepted yet");
        SendCustomEventDelayedSeconds(nameof(_PublishHeldCatch), OwnPitchCatchHoldSeconds);
    }

#if VVBC_PROFILING
    public void _PublishHeldCatch()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_PublishHeldCatch();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_PublishHeldCatch()
#else
    public void _PublishHeldCatch()
#endif
    {
        // Only the timer of the newest hold ends it.
        _catchHoldTimers--;
        if (_catchHoldTimers > 0) return;
        _catchHoldTimers = 0;
        ReleaseHeldCatch();
    }

    // The wait is over: the catch is requested and published as any fielding action.
    private void ReleaseHeldCatch()
    {
        if (!_catchPublishHeld) return;
        _catchPublishHeld = false;
        if (!_pending) return;
        if (networkDiagnostics) Diag("release own pitch catch");
        if (IsLocalOwner())
        {
            PublishPending();
            return;
        }
        RequestPendingOwnership(_pendingKind);
    }

    // Another player's published catch (or its throw) of the very pitch whose catch this client
    // holds back, or has not requested yet (TakeOwnership): that player published first and keeps
    // the ball. Taking it back would undo a play every other client has seen, moments after their
    // transfer (issue #60).
    private bool OthersCatchOfHeldPitch(int kind, bool fromPitch, PitchLineage lineage, int publisher)
    {
        return (_catchPublishHeld || (_retakeWanted && _pending && _pendingKind == PossessionState && _pendingFromPitch)) &&
            fromPitch && CarriesFromPitch(kind) && publisher != LocalId() &&
            _pendingLineage.IsPitch() && SameLineage(lineage, _pendingLineage);
    }

    // The held catch is given up without a request. The ball stays in the glove here until the
    // other player's catch is shown (it can be held back itself, DeferCatch); the ownership check
    // converges on the owner's state should that never happen.
    private void CancelHeldCatch()
    {
        if (networkDiagnostics) Diag("cancel own pitch catch: another player's catch of it arrived");
        _pending = false;
        _catchPublishHeld = false;
        _ownershipRequested = false;
        _retakeWanted = false;
        _lossSuspected = true;
        ScheduleOwnershipCheck();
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
        SendCustomEventDelayedSeconds(nameof(_CheckPendingOwnership), ownershipCheckSeconds);
    }

    // Keeps only the newest local action; it replaces any earlier unpublished one.
    private void RecordPending(int kind, Vector3 position, Vector3 velocity, Vector3 spin, double serverTime,
        int batterId, float strength, int hold, int holderId)
    {
        RecordPending(kind, position, velocity, spin, serverTime, batterId, strength, hold, holderId, new WakeProfile());
    }

    private void RecordPending(int kind, Vector3 position, Vector3 velocity, Vector3 spin, double serverTime,
        int batterId, float strength, int hold, int holderId, WakeProfile wake)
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
        _pendingFromPitch = CarriesFromPitch(kind) && _localFromPitch;
        _pendingGrounded = CarriesFromPitch(kind) && _localGrounded;
        // The batter's own contact rejects a catch of that pitch even before it is published.
        if (kind == HitState) NoteHit(_pendingLineage, serverTime);
    }

    // Delayed check of an ownership request. Recovers a missed callback; a fielding action
    // re-requests a bounded number of times while no other player is known to have taken
    // the ball, then converges on the owner's state. Local actions are never blocked meanwhile.
#if VVBC_PROFILING
    public void _CheckPendingOwnership()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_CheckPendingOwnership();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_CheckPendingOwnership()
#else
    public void _CheckPendingOwnership()
#endif
    {
        _ownershipCheckScheduled = false;
        if (!_pending && !_lossSuspected) return;
        // A held pitch catch is requested by its own timer.
        if (_catchPublishHeld && !IsLocalOwner()) return;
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
            TakeOwnership("check");
            if (SpeculationUnresolved() && !IsLocalOwner()) ScheduleOwnershipCheck();
            return;
        }
        AbandonSpeculation();
    }

    // The contest was lost or never granted: drop the local action and show the owner's
    // state, or a local free ball until the owner's state arrives. A local throw that was
    // never published is stopped as well; it is not the network state.
    private void AbandonSpeculation()
    {
        bool releasedLocally = _pending && (_pendingKind == ThrowState || _pendingKind == HandPitchState);
        _pending = false;
        _catchPublishHeld = false;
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
        double vvbcStart = VvbcBegin(false);
        VvbcBody_OnOwnershipTransferred(player);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_OnOwnershipTransferred(VRCPlayerApi player)
#else
    public override void OnOwnershipTransferred(VRCPlayerApi player)
#endif
    {
        if (networkDiagnostics)
            Diag("ownership transferred player=" + (Utilities.IsValid(player) ? player.playerId : -1) + " getOwner=" + OwnerId() +
                " isOwner=" + Networking.IsOwner(gameObject) + " accepted=" + _acceptedSequence + "/" + _acceptedPublisherId +
                " pending=" + _pending + " lossSuspected=" + _lossSuspected);
        if (!Utilities.IsValid(player)) return;
        if (player.playerId != LocalId()) NoteOtherTransfer();
        SettleOwnership();
    }

    private void SettleOwnership()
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
        SendCustomEventDelayedSeconds(nameof(_RecheckOwnership), ownershipCheckSeconds);
    }

#if VVBC_PROFILING
    public void _RecheckOwnership()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_RecheckOwnership();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_RecheckOwnership()
#else
    public void _RecheckOwnership()
#endif
    {
        _ownerRecheckScheduled = false;
        SettleOwnership();
    }

    private void SettleLocalOwnership()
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
        if (IsHeld()) SendCustomEventDelayedFrames(nameof(_CheckHolderPresent), 1);
    }

    private void SettleRemoteOwnership(int owner)
    {
        NoteOwner(owner);
        // A pitcher or hit request cannot be published by this client any more, unless it still
        // waits to be made (TakeOwnership).
        if (_pending && !IsFieldingKind(_pendingKind) && !_retakeWanted) _pending = false;
        // The owner's newest candidate becomes the accepted state.
        bool accepted = AcceptCandidateOf(owner);
        // A notification alone does not decide a contest: ownership can still be on its way
        // here. A local fielding action keeps running and is resolved once. A ball only held
        // (its possession was published) follows the new owner's state as soon as it is known.
        if (FieldingPending() || (HeldLocally() && !accepted))
        {
            _lossSuspected = true;
            ScheduleOwnershipCheck();
            return;
        }
        _ownershipRequested = false;
        if (accepted) PresentAcceptedCandidate();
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
    private void AdoptAcceptedState()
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

    private void PublishPending()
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
        _acceptedFromPitch = _pendingFromPitch;
        _acceptedGrounded = _pendingGrounded;
        _acceptedPublisherId = LocalId();
        _publishedSequence = _acceptedSequence;
        _publishedKind = _acceptedKind;
        _serializationRetries = 0;
        _conflictRepublishes = 0;
        _pending = false;
        _catchPublishHeld = false;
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
                LaunchPitch(_acceptedPosition, _acceptedVelocity, _acceptedPosition, _acceptedVelocity, _acceptedSpin, _acceptedWake, 0f,
                    _acceptedLineage.pitcher, _acceptedLineage.number, _acceptedServerTime);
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
    private bool PendingSuperseded()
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

    private void OnLocalHitApplied()
    {
        BeginFlight(false);
    }

    private void CopyAccepted()
    {
        _sequence = _acceptedSequence;
        _kind = (byte)_acceptedKind;
        _position = _acceptedPosition;
        _velocity = _acceptedVelocity;
        _spin = _acceptedSpin;
        _serverTime = _acceptedServerTime;
        _batterOrHolderId = _acceptedKind == PossessionState ? _acceptedHolderId : _acceptedBatterId;
        _hitStrengthOrWakeCoefficient = _acceptedKind == HitState ? _acceptedHitStrength :
            CarriesFromPitch(_acceptedKind) ? CatchCode(_acceptedFromPitch, _acceptedGrounded) : _acceptedWake.coefficient;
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
    private bool SyncedFromPitch() => CarriesFromPitch(_kind) && _hitStrengthOrWakeCoefficient > 0.5f && _hitStrengthOrWakeCoefficient < 2.5f;
    private bool SyncedGrounded() => CarriesFromPitch(_kind) && _hitStrengthOrWakeCoefficient > 1.5f;
    private int SyncedHolderId() => _kind == PossessionState ? _batterOrHolderId : 0;
    private float SyncedHitStrength() => _kind == HitState ? _hitStrengthOrWakeCoefficient : 0f;

    // A LocalRig ball accepts its own actions at once (QueueSnapshot -> PublishPending) and never sends.
    private void Send()
    {
        if (localOnly) return;
        if (networkDiagnostics) _sendRequestedAt = Time.realtimeSinceStartup;
        if (!_sendWaiting) WatchSend();
        RequestSerialization();
    }

    // ---- A send that is never made (issue #60) ----

    // An owner's requested send is normally made within 0.21 s. A client that sees itself as the
    // owner while the others do not is not asked for its data until its view is repaired: a send
    // still not made after OwnerStallSeconds is logged once. A log only: a crowded instance can be
    // this slow as well, so nothing is repaired from it.
    private const float OwnerStallSeconds = 1f;

    // One check at a time: a send requested while an earlier check runs is looked at once more.
    private void WatchSend()
    {
        _sendWaiting = true;
        _sendSerial++;
        _sendRecent = _retakeTimers > 0;
        ScheduleStallCheck();
    }

    private void ScheduleStallCheck()
    {
        if (_stallCheckScheduled) return;
        _stallCheckScheduled = true;
        _stallCheckSerial = _sendSerial;
        SendCustomEventDelayedSeconds(nameof(_CheckSendStall), OwnerStallSeconds);
    }

#if VVBC_PROFILING
    public void _CheckSendStall()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_CheckSendStall();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_CheckSendStall()
#else
    public void _CheckSendStall()
#endif
    {
        if (SendStalled() && VRCPlayerApi.GetPlayerCount() > 1) LogOwnerStall();
    }

    // True once for a send that has waited for a whole check.
    private bool SendStalled()
    {
        _stallCheckScheduled = false;
        if (!_sendWaiting) return false;
        if (!IsLocalOwner())
        {
            _sendWaiting = false;
            return false;
        }
        if (_sendSerial != _stallCheckSerial)
        {
            ScheduleStallCheck();
            return false;
        }
        _sendWaiting = false;
        return true;
    }

    // recent: another player's transfer was less than RetakeDelaySeconds old when the send was
    // requested. cause: this client's last own request of the ball since that transfer.
    private void LogOwnerStall()
    {
        Debug.LogWarning("[VVBC-EVT] {\"fmt\":1,\"comp\":\"ball\",\"ev\":\"ball.ownerStall\",\"sv\":1,\"rt\":" + DiagFixed(Time.realtimeSinceStartupAsDouble) +
            ",\"st\":" + DiagFixed(Networking.GetServerTimeInSeconds()) + ",\"obs\":" + LocalId() +
            ",\"ball\":\"" + gameObject.name + "\",\"owner\":" + OwnerId() + ",\"seq\":" + _acceptedSequence + ",\"kind\":" + _acceptedKind +
            ",\"lastOther\":" + _lastRemoteOwner + ",\"recent\":" + (_sendRecent ? "true" : "false") + ",\"cause\":\"" + _takeCause + "\"}");
    }

    private void AcceptSynced()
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
        _acceptedFromPitch = SyncedFromPitch();
        _acceptedGrounded = SyncedGrounded();
        NoteRecallArrival();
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
    private void StoreCandidate()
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
        _candidateFromPitch[slot] = SyncedFromPitch();
        _candidateGrounded[slot] = SyncedGrounded();
        _candidateArrival[slot] = ++_candidateClock;
    }

    // Makes the publisher's candidate the accepted state when it is newer than what was
    // accepted from that publisher. Presentation is up to the caller.
    private bool AcceptCandidateOf(int publisher)
    {
        int slot = FindCandidate(publisher);
        if (slot < 0) return false;
        if (OthersCatchOfHeldPitch(_candidateKind[slot], _candidateFromPitch[slot], _candidateLineage[slot], publisher)) CancelHeldCatch();
        if (CatchAhead(_candidateKind[slot], _candidateFromPitch[slot], _candidateLineage[slot], _candidatePosition[slot]) ||
            HitMayStillArrive(_candidateKind[slot], _candidateFromPitch[slot], _candidateLineage[slot], _candidateServerTime[slot]))
        {
            DeferCatch(publisher);
            return false;
        }
        _candidateUsed[slot] = false;
        if (!NewerThanAccepted(_candidateSequence[slot], _candidateKind[slot], publisher)) return false;
        if (RejectPitchSnapshot(_candidateKind[slot], _candidateLineage[slot], _candidateHold[slot],
            _candidateHolderId[slot], _candidateSpin[slot], _candidateServerTime[slot])) return false;
        if (CatchOfAHitPitch(_candidateKind[slot], _candidateFromPitch[slot], _candidateLineage[slot])) return false;
        // A Stage, Pitch or Hit request never wins by a lower sequence the way a contested
        // fielding action can: one published before the accepted state was is that state's
        // history (an old Hit must not undo the catch that followed it).
        if (!IsFieldingKind(_candidateKind[slot]) && _acceptedSequence > 0 &&
            _candidateSequence[slot] < _acceptedSequence) return false;
        _candidateRepeated = CandidateSameAsAccepted(slot);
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
        _acceptedFromPitch = _candidateFromPitch[slot];
        _acceptedGrounded = _candidateGrounded[slot];
        _acceptedPublisherId = publisher;
        NoteRecallArrival();
        RecordAcceptedHistory();
        return true;
    }

    // With the owner unknown on arrival, candidates are checked again a bounded number of
    // times; nothing is accepted from a publisher that is not known to be the owner.
    private void ScheduleCandidateCheck()
    {
        if (_candidateCheckScheduled) return;
        _candidateCheckScheduled = true;
        SendCustomEventDelayedSeconds(nameof(_ResolveCandidates), ownershipCheckSeconds);
    }

#if VVBC_PROFILING
    public void _ResolveCandidates()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_ResolveCandidates();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_ResolveCandidates()
#else
    public void _ResolveCandidates()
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
            if (AcceptCandidateOf(owner)) PresentAcceptedCandidate();
        }
    }

    // The owner always serializes the accepted snapshot, including for late joiners.
#if VVBC_PROFILING
    public override void OnPreSerialization()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_OnPreSerialization();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_OnPreSerialization()
#else
    public override void OnPreSerialization()
#endif
    {
        _sendWaiting = false;
        if (IsLocalOwner()) CopyAccepted();
        if (networkDiagnostics)
            Diag("send kind=" + _kind + " seq=" + _sequence + " time=" + _serverTime + " requestedAgo=" + (Time.realtimeSinceStartup - _sendRequestedAt));
        if (pitchSyncDiagnostics && _kind == HandPitchState) PitchDiagSerialize();
    }

#if VVBC_PROFILING
    public override void OnPostSerialization(SerializationResult result)
    {
        VvbcSerialized(result.success, result.byteCount);
        double vvbcStart = VvbcBegin(false);
        VvbcBody_OnPostSerialization(result);
        VvbcEnd(vvbcStart);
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
        SendCustomEventDelayedSeconds(nameof(_RetrySerialization), serializationRetrySeconds);
    }

#if VVBC_PROFILING
    public void _RetrySerialization()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_RetrySerialization();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_RetrySerialization()
#else
    public void _RetrySerialization()
#endif
    {
        if (IsLocalOwner() && _publishedSequence == _acceptedSequence && _publishedKind == _acceptedKind) Send();
    }

    // sendTime and receiveTime are only read for diagnostics.
#if VVBC_PROFILING
    public override void OnDeserialization(DeserializationResult result)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_OnDeserialization(result);
        VvbcEnd(vvbcStart);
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
        if (networkDiagnostics) _diagReceivedAt = Time.time;
        if (pitchSyncDiagnostics) PitchDiagReceived(result.sendTime, result.receiveTime, result.isFromStorage);
        // The lateness rules of a Hit may read the server clock during this reception.
        _receiveClock = true;
        ReceiveSnapshot();
        _receiveClock = false;
        _receiveNowKnown = false;
        if (_lateHitRefused) LogLateHit();
    }

    private bool _insaneWarned;

    // A received snapshot is written to the Rigidbody, so one that is not finite or is far outside
    // any field (1e5 m, m/s or rad/s) is ignored: NaN and infinity fail the comparisons. There is
    // no sign test on the server time; negative and wrapping times are ordinary (server-time.md).
    public static bool SnapshotSane(Vector3 position, Vector3 velocity, Vector3 spin, Vector3 wakeDirection,
        float scalar, double serverTime)
    {
        float magnitude = position.sqrMagnitude + velocity.sqrMagnitude + spin.sqrMagnitude +
            wakeDirection.sqrMagnitude + scalar * scalar;
        return magnitude < 1e10f && serverTime > -1e10 && serverTime < 1e10;
    }

    private void ReceiveSnapshot()
    {
        if (_sequence > _maxSeenSequence) _maxSeenSequence = _sequence;
        // The sequence is still noted above, so this client's next publish outranks the stream.
        if (!SnapshotSane(_position, _velocity, _spin, _wakeDirection, _hitStrengthOrWakeCoefficient, _serverTime))
        {
            if (!_insaneWarned)
            {
                _insaneWarned = true;
                Debug.LogWarning("BallNetwork: ignored a snapshot with non-finite or out-of-range values seq=" + _sequence + "/" + _publisherId);
            }
            return;
        }
        PitchLineage lineage = SyncedLineage();
        if (RejectPitchSnapshot(_kind, lineage, _hold, SyncedHolderId(), _spin, _serverTime))
        {
            if (pitchSyncDiagnostics && lineage.IsPitch()) PitchDiag(lineage, "rejected kind=" + _kind + " seq=" + _sequence + " (applied or older)");
            return;
        }
        if (CatchOfAHitPitch(_kind, SyncedFromPitch(), lineage))
        {
            if (!HitExpired())
            {
                if (networkDiagnostics) Diag("ignore: catch of a pitch the batter hit first seq=" + _sequence + "/" + _publisherId);
                ReassertAccepted();
                return;
            }
            // The catch side still publishes its catch HitAcceptSeconds after the contact: the Hit
            // did not reach it in time and was discarded there, so the catch stands here as well
            // (on the batter's client too) and is judged by the ordinary rules below.
            if (networkDiagnostics) Diag("hit expired: the catch side's state stands seq=" + _sequence + "/" + _publisherId);
            _lateHitRefused = true;
            ForgetHit();
        }
        int owner = OwnerId();
        NoteOwner(owner);
        if (_kind == HitState && OwnPendingHit(lineage))
        {
            TakeOwnHitAsAccepted();
            return;
        }
        // A Hit of the pitch whose catch this client shows or holds: the catch never happened.
        // The Hit wins whoever owns the ball; an owner republishes it as its own.
        if (_kind == HitState && HoldsPitchCatchOf(lineage))
        {
            // Later than HitAcceptSeconds after its contact the Hit no longer undoes the catch.
            if (ReceiveNowKnown() && ServerDelta(_receiveNow, _serverTime) > HitAcceptSeconds) RefuseLateHit();
            else YieldToHit();
            return;
        }
        int decision = SnapshotDecision(_sequence, _kind, _publisherId, owner);
        if (decision == SnapshotAccept && OthersCatchOfHeldPitch(_kind, SyncedFromPitch(), lineage, _publisherId)) CancelHeldCatch();
        if (networkDiagnostics) Diag("decision " + DecisionText(decision, owner));
        // A Hit of the pitch this client still shows as pitched, from a player who does not own
        // the ball here any more (ownership went on to the catcher before the Hit arrived): the
        // Hit came first whoever owns the ball, so it is taken and that catch is then ignored.
        if (decision == SnapshotStash && HitOfAcceptedPitch(_kind, lineage))
        {
            decision = SnapshotAccept;
            if (networkDiagnostics) Diag("accept: hit of the accepted pitch from a player who is not the owner");
        }
        if (decision == SnapshotAccept && (CatchAhead(_kind, SyncedFromPitch(), lineage, _position) ||
            HitMayStillArrive(_kind, SyncedFromPitch(), lineage, _serverTime)))
        {
            StoreCandidate();
            DeferCatch(_publisherId);
            return;
        }
        if (decision == SnapshotAccept)
        {
            // The same state sent again (a new owner adopting it, or a conflict republish) is
            // not applied again while the ball already shows it; a ball showing something else
            // converges on it.
            bool repeated = SameAsAccepted();
            AcceptSynced();
            if (!repeated || !ShowsAccepted()) ApplyAccepted();
            else DropSupersededPending();
            // The state a held pitch catch waited for arrived and is no Hit of that pitch.
            if (_catchPublishHeld) ReleaseHeldCatch();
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

    // The Hit received is this client's own, still waiting to be published here (TakeOwnership):
    // the owner took it from the Hit event and published it as its own state.
    private bool OwnPendingHit(PitchLineage lineage)
    {
        return _pending && _pendingKind == HitState && _batterOrHolderId == _pendingBatterId &&
            lineage.IsPitch() && SameLineage(lineage, _pendingLineage);
    }

    // The ball already flies that Hit here, so it is only recorded: nothing is requested and the
    // flight is not started again.
    private void TakeOwnHitAsAccepted()
    {
        if (networkDiagnostics) Diag("own hit published by the owner seq=" + _sequence + "/" + _publisherId);
        _pending = false;
        _ownershipRequested = false;
        _lossSuspected = false;
        _catchDeferred = false;
        AcceptSynced();
        NotifyPresentationListeners();
    }

    // The received snapshot describes the accepted state: every field that gives it meaning
    // matches. Sequence and publisher are not compared; they only order the streams.
    // A Hit of the accepted Hit's pitch by its batter is that Hit whatever its values: one pitch is
    // hit once, and the Hit event and the snapshot bring the same Hit over two paths whose values
    // need not match to the last bit (issue #19).
    private bool SameAsAccepted()
    {
        if (_acceptedSequence > 0 && _kind == HitState && _acceptedKind == HitState && _batterOrHolderId == _acceptedBatterId &&
            _pitchPitcher > 0 && _pitchNumber > 0 && _acceptedLineage.SamePitch(_pitchPitcher, _pitchNumber)) return true;
        return _acceptedSequence > 0 && _kind == _acceptedKind && _serverTime == _acceptedServerTime &&
            _position == _acceptedPosition && _velocity == _acceptedVelocity && _spin == _acceptedSpin &&
            SyncedBatterId() == _acceptedBatterId && SyncedHitStrength() == _acceptedHitStrength &&
            _hold == _acceptedHold && SyncedHolderId() == _acceptedHolderId && SameWake(SyncedWake(), _acceptedWake) &&
            SameLineage(SyncedLineage(), _acceptedLineage) && SyncedFromPitch() == _acceptedFromPitch &&
            SyncedGrounded() == _acceptedGrounded;
    }

    // The candidate in the slot describes the accepted state (the fields SameAsAccepted compares).
    private bool CandidateSameAsAccepted(int slot)
    {
        if (_acceptedSequence > 0 && _candidateKind[slot] == HitState && _acceptedKind == HitState &&
            _candidateBatterId[slot] == _acceptedBatterId && _candidateLineage[slot].IsPitch() &&
            SameLineage(_candidateLineage[slot], _acceptedLineage)) return true;
        return _acceptedSequence > 0 && _candidateKind[slot] == _acceptedKind && _candidateServerTime[slot] == _acceptedServerTime &&
            _candidatePosition[slot] == _acceptedPosition && _candidateVelocity[slot] == _acceptedVelocity &&
            _candidateSpin[slot] == _acceptedSpin && _candidateBatterId[slot] == _acceptedBatterId &&
            _candidateHitStrength[slot] == _acceptedHitStrength && _candidateHold[slot] == _acceptedHold &&
            _candidateHolderId[slot] == _acceptedHolderId && SameWake(_candidateWake[slot], _acceptedWake) &&
            SameLineage(_candidateLineage[slot], _acceptedLineage) && _candidateFromPitch[slot] == _acceptedFromPitch &&
            _candidateGrounded[slot] == _acceptedGrounded;
    }

    // A candidate taken once its publisher owns the ball is presented like a received snapshot:
    // the same state again (a conflict republish stashed while another player owned the ball)
    // is not applied again while the ball already shows it.
    private void PresentAcceptedCandidate()
    {
        if (!_candidateRepeated || !ShowsAccepted()) ApplyAccepted();
        else DropSupersededPending();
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

    // ---- Ownership view diagnostics (networkDiagnostics only) ----

    // A client whose view of the owner differs from the others' gets none of the owner's
    // snapshots: VRChat drops them before Udon sees them, so nothing in the snapshot rules can
    // notice it. With networkDiagnostics on, every client tells the others every
    // OwnerWatchSeconds which player it sees as the owner and the newest sequence it has seen;
    // a receiver that sees another owner logs it (ball.ownerView, split). One that has seen less
    // while nothing arrived here for OwnerSilenceSeconds looks again OwnerSilenceSeconds later and
    // logs it (behind) only when that sequence still has not arrived: a client reports the
    // sequence it is about to send, and that report can overtake its snapshot after the ball was
    // idle (issue #59). One split line right after a transfer can be the transfer still on its
    // way; lines that repeat are a split.
    private const float OwnerWatchSeconds = 10f;
    private const float OwnerSilenceSeconds = 3f;
    public const int OwnerViewAgree = 0;
    public const int OwnerViewSplit = 1;    // the two clients see different owners
    public const int OwnerViewBehind = 2;   // the other client saw newer snapshots, none arrived here lately
    private float _ownerWatchNext;
    private float _diagReceivedAt;
    // The newest report this client was behind of, waiting for its second look.
    private bool _behindWaiting, _behindScheduled;
    private int _behindBy, _behindOwner, _behindSeen;

    public static int OwnerViewFinding(int localOwner, int localSeen, int remoteOwner, int remoteSeen, float sinceReceive)
    {
        if (localOwner > 0 && remoteOwner > 0 && localOwner != remoteOwner) return OwnerViewSplit;
        if (remoteSeen > localSeen && sinceReceive > OwnerSilenceSeconds) return OwnerViewBehind;
        return OwnerViewAgree;
    }

    // Started once at Start when networkDiagnostics is on (or by a later call after it was
    // switched on); a second chain ends at the time check, and the chain ends when it is off.
#if VVBC_PROFILING
    public void _DiagOwnerWatch()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_DiagOwnerWatch();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_DiagOwnerWatch()
#else
    public void _DiagOwnerWatch()
#endif
    {
        if (!networkDiagnostics || localOnly) return;
        float now = Time.time;
        if (now < _ownerWatchNext - 0.5f) return;
        _ownerWatchNext = now + OwnerWatchSeconds;
        int seen = Mathf.Max(_maxSeenSequence, _publishedSequence);
        Diag("watch seen=" + seen + " accepted=" + _acceptedSequence + "/" + _acceptedPublisherId + " kind=" + _acceptedKind +
            " isOwner=" + Networking.IsOwner(gameObject) + " receivedAgo=" + (now - _diagReceivedAt));
        SendCustomNetworkEvent(NetworkEventTarget.Others, nameof(DiagOwnerView), OwnerId(), seen);
        SendCustomEventDelayedSeconds(nameof(_DiagOwnerWatch), OwnerWatchSeconds);
    }

    [NetworkCallable(maxEventsPerSecond: 2)]
#if VVBC_PROFILING
    public void DiagOwnerView(int owner, int seen)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_DiagOwnerView(owner, seen);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_DiagOwnerView(int owner, int seen)
#else
    public void DiagOwnerView(int owner, int seen)
#endif
    {
        if (!networkDiagnostics) return;
        VRCPlayerApi caller = NetworkCalling.CallingPlayer;
        int by = Utilities.IsValid(caller) ? caller.playerId : 0;
        int local = LocalId();
        if (by <= 0 || by == local) return;
        int mine = OwnerId();
        int mySeen = Mathf.Max(_maxSeenSequence, _publishedSequence);
        float since = Time.time - _diagReceivedAt;
        int finding = OwnerViewFinding(mine, mySeen, owner, seen, since);
        if (finding == OwnerViewBehind)
        {
            NoteBehind(by, owner, seen);
            if (_behindScheduled) return;
            _behindScheduled = true;
            SendCustomEventDelayedSeconds(nameof(_DiagBehindCheck), OwnerSilenceSeconds);
            return;
        }
        if (finding == OwnerViewSplit) LogOwnerView("split", by, owner, seen);
    }

    // Kept for the second look: the report with the newest sequence.
    private void NoteBehind(int by, int owner, int seen)
    {
        if (_behindWaiting && seen <= _behindSeen) return;
        _behindWaiting = true;
        _behindBy = by;
        _behindOwner = owner;
        _behindSeen = seen;
    }

    // The second look: true when the reported sequence still has not been seen here.
    private bool BehindConfirmed()
    {
        bool waiting = _behindWaiting;
        _behindWaiting = false;
        return waiting && _behindSeen > Mathf.Max(_maxSeenSequence, _publishedSequence);
    }

#if VVBC_PROFILING
    public void _DiagBehindCheck()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_DiagBehindCheck();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_DiagBehindCheck()
#else
    public void _DiagBehindCheck()
#endif
    {
        _behindScheduled = false;
        if (BehindConfirmed()) LogOwnerView("behind", _behindBy, _behindOwner, _behindSeen);
    }

    private void LogOwnerView(string finding, int by, int owner, int seen)
    {
        Debug.LogWarning("[VVBC-EVT] {\"fmt\":1,\"comp\":\"ball\",\"ev\":\"ball.ownerView\",\"sv\":1,\"rt\":" + DiagFixed(Time.realtimeSinceStartupAsDouble) +
            ",\"st\":" + DiagFixed(Networking.GetServerTimeInSeconds()) + ",\"obs\":" + LocalId() +
            ",\"finding\":\"" + finding + "\",\"ball\":\"" + gameObject.name +
            "\",\"owner\":" + OwnerId() + ",\"seen\":" + Mathf.Max(_maxSeenSequence, _publishedSequence) + ",\"by\":" + by + ",\"byOwner\":" + owner + ",\"bySeen\":" + seen +
            ",\"accepted\":" + _acceptedSequence + ",\"publisher\":" + _acceptedPublisherId + ",\"receivedAgo\":" + DiagFixed(Time.time - _diagReceivedAt) + "}");
    }

    // ---- Recall: every client's view of the owner follows the recalling player (issue #60) ----

    // A client whose view of the owner differs from the others' neither receives the owner's
    // snapshots nor reaches anyone with its own, and nothing in the snapshot rules ends that. A
    // recall is the manual way out: the recalling player tells every client (a network event
    // does not depend on the ball's owner), each drops what it was doing with the ball and hands
    // its view of the ball to that player, and that player takes the ball again and sends its
    // possession once more after RecallResendSeconds (when it already saw itself as the owner,
    // nothing tells it that the ownership has really arrived).
    private const float RecallResendSeconds = 1f;

    private void AnnounceRecall()
    {
        if (localOnly) return;
        if (networkDiagnostics) Diag("recall announce owner=" + OwnerId());
        SendCustomNetworkEvent(NetworkEventTarget.Others, nameof(RecallOwner));
    }

    // After the recall's possession was queued (a client that did not own the ball has requested
    // it there). owned: this client saw itself as the owner before the recall.
    private void RetakeAfterRecall(bool owned)
    {
        if (localOnly) return;
        if (owned) Networking.SetOwner(Networking.LocalPlayer, gameObject);
        SendCustomEventDelayedSeconds(nameof(_RetrySerialization), RecallResendSeconds);
    }

    [NetworkCallable(maxEventsPerSecond: 2)]
#if VVBC_PROFILING
    public void RecallOwner()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_RecallOwner();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_RecallOwner()
#else
    public void RecallOwner()
#endif
    {
        VRCPlayerApi caller = NetworkCalling.CallingPlayer;
        int before = OwnerId();
        bool busy = _pending || HeldLocally();
        if (!FollowRecall(caller)) return;
        Debug.Log("[VVBC-EVT] {\"fmt\":1,\"comp\":\"ball\",\"ev\":\"ball.recall\",\"sv\":1,\"rt\":" + DiagFixed(Time.realtimeSinceStartupAsDouble) +
            ",\"st\":" + DiagFixed(Networking.GetServerTimeInSeconds()) + ",\"obs\":" + LocalId() +
            ",\"ball\":\"" + gameObject.name + "\",\"by\":" + caller.playerId + ",\"ownerBefore\":" + before +
            ",\"dropped\":" + (busy ? "true" : "false") + ",\"accepted\":" + _acceptedSequence + ",\"publisher\":" + _acceptedPublisherId + "}");
        NotifyRecalledListeners();
    }

    // Another player recalled the ball: this client's unpublished action and its own hold end
    // (a free ball where it is until that player's possession arrives), and a client that sees
    // another owner hands its view to that player. False when nothing was done.
    private bool FollowRecall(VRCPlayerApi caller)
    {
        if (localOnly || !Utilities.IsValid(caller)) return false;
        int local = LocalId();
        if (local <= 0 || caller.playerId == local) return false;
        bool released = _pending && (_pendingKind == ThrowState || _pendingKind == HandPitchState);
        _pending = false;
        _catchPublishHeld = false;
        _lossSuspected = false;
        _ownershipRequested = false;
        _reassertWanted = false;
        StartRecallWait(caller.playerId);
        DropLocalSpeculation(released);
        if (OwnerId() != caller.playerId) Networking.SetOwner(caller, gameObject);
        return true;
    }

    // From a followed recall until the recalling player's possession arrives nobody takes the ball
    // here: no glove or AI catch, no pickup, no throw of an AI holder. The ball dropped from a glove
    // starts inside it, and catching it again (or an AI throw) would request the ball moments after
    // it was handed over, which splits the views again. The possession normally arrives within
    // 0.2 s; after RecallWaitSeconds the ball is free for everybody again.
    private const float RecallWaitSeconds = 1f;

    private void StartRecallWait(int by)
    {
        _recallWait = true;
        _recallWaitBy = by;
        _recallWaitTimers++;
        SendCustomEventDelayedSeconds(nameof(_EndRecallWait), RecallWaitSeconds);
        UpdatePickupable();
    }

#if VVBC_PROFILING
    public void _EndRecallWait()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_EndRecallWait();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_EndRecallWait()
#else
    public void _EndRecallWait()
#endif
    {
        // Only the timer of the newest recall ends the wait.
        if (_recallWaitTimers > 0) _recallWaitTimers--;
        if (_recallWaitTimers > 0 || !_recallWait) return;
        _recallWait = false;
        UpdatePickupable();
        // The AI director decides again: a throw refused meanwhile is not repeated by itself.
        NotifyPresentationListeners();
    }

    // The accepted state was just replaced: the recalling player's possession, or the throw that
    // followed it before it was sent, ends the wait.
    private void NoteRecallArrival()
    {
        if (_recallWait && _acceptedPublisherId == _recallWaitBy && IsFieldingKind(_acceptedKind)) _recallWait = false;
    }

    // Culture-independent fixed point with three decimals.
    private static string DiagFixed(double value)
    {
        bool negative = value < 0.0;
        long scaled = (long)((negative ? -value : value) * 1000.0 + 0.5);
        long whole = scaled / 1000L;
        string fraction = ((int)(scaled - whole * 1000L)).ToString();
        while (fraction.Length < 3) fraction = "0" + fraction;
        return (negative ? "-" : "") + ((int)whole).ToString() + "." + fraction;
    }

    // Applies a newly accepted snapshot to the local ball. A pitcher or hit request is
    // superseded by it. An unresolved local fielding action keeps its presentation: the
    // accepted state is shown when the contest is lost or abandoned.
    private void ApplyAccepted()
    {
        DropSupersededPending();
        if (SpeculationUnresolved())
        {
            // An unpublished fielding action keeps its presentation until its contest is settled.
            // A ball only held (the hold was published before) follows another player's newer
            // state at once: the ball leaves the hand, and _lineage is that state's, so what this
            // client publishes next is not taken for the old pitch (issues #14, #15).
            if (FieldingPending() || _acceptedPublisherId == LocalId())
            {
                NotifyPresentationListeners();
                return;
            }
            _lossSuspected = false;
            _ownershipRequested = false;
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

    private void ApplyMotionSnapshot()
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
        if (_acceptedKind == HitState)
        {
            // Before the flight starts: the fact that came first is used when it does.
            BeginBatted(_acceptedPublisherId, _acceptedServerTime, _acceptedLineage);
            if (SameHit(_factBy, _factHit)) _factPending = true;
        }
        if (_acceptedKind == HitState && IsLocalKnock(_acceptedServerTime))
        {
            _TakeFact();
            return;
        }
        if (body == null && (_acceptedKind != HitState || _acceptedBatterId <= 0)) return;
        double elapsed = Networking.CalculateServerDeltaTime(Networking.GetServerTimeInSeconds(), _acceptedServerTime);
        if (body != null) LaunchAccepted(elapsed);
        // This client's own Hit started again: its ball stays the reference.
        if (_acceptedKind == HitState && _acceptedPublisherId == LocalId()) _battedHereFlight = flightSequence;
        if (_factPending) _TakeFact();
        VRCPlayerApi localPlayer = Networking.LocalPlayer;
        if (_acceptedKind == HitState && localPlayer != null &&
            ShouldPlayHitAudio(_acceptedBatterId, localPlayer.playerId, elapsed < 0.0 ? 0.0 : elapsed))
            PlayRemoteHitAudio(_acceptedBatterId, _acceptedHitStrength, _acceptedVelocity, _acceptedPosition);
    }

    // The accepted Hit was struck on the pitch this client still flies: its strike-zone observer
    // has no crossing of it yet and would never get one.
    private bool HitEndsTrackedPitch()
    {
        return _acceptedKind == HitState && flying && _flightOrigin == PitchState && _sampleCount > 0 &&
            motionObserver != null && _lineage.pitcher == _acceptedLineage.pitcher && _lineage.number == _acceptedLineage.number;
    }

    // The observer predicts the crossing from the pitch's last state here, as on the batter's
    // client at the contact, so every client shows the phantom of a pitch that was hit
    // (docs/development/automatic-umpire.md#pitch-result-batters-client). Public and without locals: the call
    // into the observer stays out of LaunchAccepted (docs/development/tsharp-performance.md).
    public void _TellObserverHit()
    {
        motionObserver.NotifyContact(_times[(_nextSample - 1 + HistoryCapacity) % HistoryCapacity],
            _positions[(_nextSample - 1 + HistoryCapacity) % HistoryCapacity],
            _velocities[(_nextSample - 1 + HistoryCapacity) % HistoryCapacity],
            _angularVelocities[(_nextSample - 1 + HistoryCapacity) % HistoryCapacity]);
    }

    // Starts the accepted flight where it is after elapsed seconds, or stops a stale pitch.
    private void LaunchAccepted(double elapsed)
    {
        float duration = CatchUpSeconds(_acceptedKind, elapsed);
        if (duration < 0f)
        {
            Debug.LogWarning("BallNetwork: snapshot age outside catch-up range: " + elapsed);
            Stage(body.position);
            if (networkDiagnostics) Diag("apply kind=" + _acceptedKind + " stopped age=" + elapsed);
            return;
        }
        if (CatchUpCut(elapsed, duration, maximumCatchupSeconds))
            Debug.LogWarning("BallNetwork: flight snapshot older than the catch-up window, shown from " + duration + " s: " + elapsed);
        bool pitch = IsPitchKind(_acceptedKind);
        if (!pitch) duration = WholeSteps(duration, Time.fixedDeltaTime);
        float spinHalfLife = pitch ? 0f : _acceptedKind == HitState ? battedSpinHalfLife : ThrowSpinHalfLife;
        BallWake wake = !pitch ? new BallWake() : BallAerodynamics.PrepareWake(_acceptedWake, _acceptedSpin);
        // The stretch a late snapshot skips is still tested against this client's glove as it is
        // now: a throw or batted ball that passed through it while the snapshot was on its way
        // is caught there (at that point and time), not flown on past the fielder.
        _catchUpGlove = !pitch && _localHold == HoldFree && !_recallWait && Time.time >= _catchBlockedUntil ? ReadyCatchGlove() : null;
        _catchUpCaught = false;
        // A throw is held back before this client's glove (a short throw in a rundown would
        // otherwise appear right at, or past, its receiver).
        _catchUpLead = _acceptedKind == ThrowState;
        BallFlightState state = AdvanceToGround(_acceptedPosition, _acceptedVelocity, _acceptedSpin,
            wake, duration, Time.fixedDeltaTime, spinHalfLife, !pitch);
        _catchUpLead = false;
        GloveBehaviour catchUpGlove = _catchUpGlove;
        _catchUpGlove = null;
        if (!pitch)
        {
            if (HitEndsTrackedPitch()) _TellObserverHit();
            StartFlight(state.position, state.velocity, state.spin, false, spinHalfLife);
            _heldBackFlight = _catchUpHeldBack ? flightSequence : -1;
            _heldBackSeconds = _catchUpHeldBack ? duration - state.time : 0.0;
            _flightOrigin = _acceptedKind;
            _flightFromPitch = _acceptedKind == ThrowState && _acceptedFromPitch;
            _flightCarriedGround = _acceptedKind == ThrowState && _acceptedGrounded;
            if (_acceptedKind == HitState && !_catchUpCaught)
            {
                MarkLeavingGlove(state.position, state.velocity);
                MarkLeavingAi(state.position, state.velocity);
            }
            // StartFlight notifies before the origin is known; a batted flight is announced here.
            if (_acceptedKind == HitState) NotifyBattedFlightListeners();
            int local = LocalId();
            if (_catchUpCaught && catchUpGlove != null && local > 0)
            {
                _hasGloveSample = false;
                CatchLocally(catchUpGlove, local, state.position, state.velocity.magnitude, FoldServerTime(_acceptedServerTime + state.time));
            }
            else if (_catchUpTouching) ApplyGroundAtStart();
            else if (_catchUpBeforeGround) ExpectGroundBounce();
        }
        else LaunchPitch(_acceptedPosition, _acceptedVelocity, state.position, state.velocity, _acceptedSpin, _acceptedWake, state.time,
            _acceptedLineage.pitcher, _acceptedLineage.number, _acceptedServerTime);
        if (networkDiagnostics)
            Diag("apply kind=" + _acceptedKind + " seq=" + _acceptedSequence + "/" + _acceptedPublisherId + " age=" + elapsed +
                " simulated=" + state.time + " groundStop=" + (state.time < duration - 0.0001f && !_catchUpHeldBack) +
                " heldBack=" + (_catchUpHeldBack ? duration - state.time : 0f));
    }

    // Flight time to simulate for a received snapshot of this age, or -1 to stop the flight.
    // A negative age (server clock estimates differ, or the contact was stamped slightly
    // ahead of the frame) starts at the snapshot. A free flight (Hit, Throw) older than the
    // window is shown from the window, never hidden: a fielder can still see and field it,
    // and the next state corrects it. A stale pitch must not cross the zone or meet a bat again.
    // The fixed step does not matter: VRChat runs it at the display's refresh rate, so it is 5 ms
    // and less on a display of 200 Hz and more.
    private float CatchUpSeconds(int kind, double elapsed)
    {
        if (elapsed <= 0.0) return 0f;
        if (elapsed <= maximumCatchupSeconds) return (float)elapsed;
        return IsPitchKind(kind) ? -1f : Mathf.Max(0f, maximumCatchupSeconds);
    }

    // The flight is shown from the catch-up window, not from its age: the snapshot was older than
    // the window. The age is compared with the window itself; `shown` is the age rounded to a
    // float, which is below it about every second time (issue #58).
    public static bool CatchUpCut(double elapsed, float shown, float window)
    {
        return shown > 0f && elapsed > window;
    }

    // A free flight (Hit, Throw, knock) is caught up by whole fixed steps, so it continues on the
    // publisher's step grid (contact or release + n steps) and every bounce starts from the
    // state the publisher's starts from: whether PhysX gives a bounce friction depends on how
    // close to the ground the ball starts that step. At most half a step early or late.
    private float WholeSteps(float duration, float step)
    {
        if (duration <= 0f || step <= 0f) return duration;
        return Mathf.Round(duration / step) * step;
    }

    // Network catch-up that ends at the path's first groundLayers contact. The free-flight model
    // has no collisions, so a ball advanced past its first bounce was placed under the field and
    // fell out of sight. With beforeGround the flight stops at the last step before that contact
    // and the physics engine resolves the bounce from there, as on the publisher; otherwise it
    // stops touching the surface. The flight time after the contact is not reproduced.
    // With _catchUpLead it also stops at the first step from which the flight reaches the
    // catch-up glove within throwReactionLeadSeconds (_catchUpHeldBack).
    // state.time is the time reached.
    private BallFlightState AdvanceToGround(Vector3 position, Vector3 velocity, Vector3 spin, BallWake wake,
        float duration, float step, float spinHalfLife, bool beforeGround)
    {
        return AdvanceToGroundOn(position, velocity, spin, wake, duration, step, spinHalfLife, beforeGround,
            groundLayers.value, Physics.gravity);
    }

    // AdvanceToGround against the given ground mask and gravity.
    private BallFlightState AdvanceToGroundOn(Vector3 position, Vector3 velocity, Vector3 spin, BallWake wake,
        float duration, float step, float spinHalfLife, bool beforeGround, int mask, Vector3 gravity)
    {
        BallFlightState state = new BallFlightState();
        state.position = position;
        state.velocity = velocity;
        state.spin = spin;
        _catchUpTouching = false;
        _catchUpBeforeGround = false;
        _catchUpHeldBack = false;
        if (duration <= 0f || step <= 0f) return state;
        float radius = BallRadius();
        GloveBehaviour glove = _catchUpGlove;
        Vector3 gloveCenter = glove != null ? glove.catchCenter : Vector3.zero;
        Vector3 halfAxis = glove != null ? glove.catchHalfAxis : Vector3.zero;
        float catchRadius = glove != null ? CatchTestRadius(glove.catchRadius, radius, _acceptedKind, throwCatchRadiusMultiplier) : 0f;
        // A flight that starts touching the ground and moving down into it (a late contact on a
        // rolling ball): the sphere cast cannot see a surface it starts in, so the first ground
        // contact is at the start.
        if (mask != 0 && velocity.y < 0f &&
            Physics.CheckSphere(position, radius, mask, QueryTriggerInteraction.Ignore))
        {
            _catchUpTouching = true;
            return state;
        }
        // A hit struck out of the glove it starts in is caught only after it has left it once.
        bool leaving = glove != null && _acceptedKind == HitState &&
            FieldingMath.LeavingCapsule(position - gloveCenter, velocity, halfAxis, catchRadius);
        bool lead = _catchUpLead && glove != null && throwReactionLeadSeconds > 0f;
        float leadSeconds = throwReactionLeadSeconds;
        float reach = throwReceiverReach;
        float remaining = duration;
        while (remaining > 0.000001f)
        {
            // Stopped on the step grid, so the flight keeps the publisher's grid.
            if (lead && WithinReactionLead(state.position - gloveCenter, state.velocity, gravity, leadSeconds, reach))
            {
                _catchUpHeldBack = true;
                break;
            }
            float dt = Mathf.Min(remaining, step);
            BallFlightState previous = state;
            Vector3 from = state.position;
            Vector3 stepSpin = state.spin;
            state = BallFlightModel.Step(state, stepSpin, gravity, dragCoefficient, magnusCoefficient, wake, dt);
            state.spin = BallFlightModel.DecaySpin(stepSpin, spinHalfLife, dt);
            remaining -= dt;
            if (leaving) leaving = FieldingMath.InsideCapsule(state.position - gloveCenter, halfAxis, catchRadius);
            else if (glove != null)
            {
                Vector3 motion = state.position - from;
                float fraction = FieldingMath.CatchFraction(from - gloveCenter, motion, halfAxis, catchRadius);
                if (fraction >= 0f)
                {
                    state.position = from + motion * fraction;
                    state.time -= dt * (1f - fraction);
                    _catchUpCaught = true;
                    break;
                }
            }
            if (mask == 0) continue;
            Vector3 path = state.position - from;
            float distance = path.magnitude;
            if (distance <= 0f) continue;
            Vector3 direction = path / distance;
            RaycastHit hit;
            if (Physics.SphereCast(from, radius, direction, out hit, distance, mask, QueryTriggerInteraction.Ignore))
            {
                if (beforeGround)
                {
                    state = previous;
                    _catchUpBeforeGround = true;
                    break;
                }
                state.position = from + direction * hit.distance;
                state.time -= dt * (1f - hit.distance / distance);
                break;
            }
        }
        return state;
    }

    // Whether a flight at relative (ball minus glove), moving at velocity, comes closest to the
    // glove within lead seconds and passes within reach of it there. The approach time is the
    // straight line's; the miss at that time includes the gravity drop.
    private static bool WithinReactionLead(Vector3 relative, Vector3 velocity, Vector3 gravity, float lead, float reach)
    {
        float speedSquared = velocity.sqrMagnitude;
        if (lead <= 0f || speedSquared < 0.0001f) return false;
        float approach = -Vector3.Dot(relative, velocity) / speedSquared;
        if (approach <= 0f || approach > lead) return false;
        Vector3 miss = relative + velocity * approach + gravity * (0.5f * approach * approach);
        return miss.sqrMagnitude <= reach * reach;
    }

    // The server time of a local glove catch made now: a flight held back before this glove
    // is caught at its own time (the snapshot's time plus the flight time), on the same time
    // line as the publisher and the runners.
    private double LocalCatchServerTime(double now)
    {
        return _heldBackFlight == flightSequence ? FoldServerTime(now - _heldBackSeconds) : now;
    }

    // An owner that receives another publisher's data checks once later. If it still owns
    // its own accepted state, it republishes that state above every sequence seen, so
    // clients that took the other snapshot converge. Bounded per local action.
    private void ScheduleConflictCheck()
    {
        if (_conflictCheckScheduled) return;
        _conflictCheckScheduled = true;
        SendCustomEventDelayedSeconds(nameof(_ResolveOwnershipConflict), ownershipCheckSeconds);
    }

#if VVBC_PROFILING
    public void _ResolveOwnershipConflict()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_ResolveOwnershipConflict();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_ResolveOwnershipConflict()
#else
    public void _ResolveOwnershipConflict()
#endif
    {
        _conflictCheckScheduled = false;
        // Also asked for by an owner that refused a late Hit event (PrepareHitAnswer).
        bool wanted = _republishWanted;
        _republishWanted = false;
        if ((!wanted && !HasCandidates()) || _pending || !IsLocalOwner() || _acceptedPublisherId != LocalId()) return;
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
    public bool PlayBatContactAudio(int playerId, float strength, float speedKmh, bool bunt, Vector3 contactPosition)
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

    private bool CanCatchUp(double elapsed)
    {
        return elapsed >= 0.0 && elapsed <= maximumCatchupSeconds;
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
            if (_presentationListeners[i] != null) _presentationListeners[i].SendCustomEvent("_OnBallPresentationChanged");
    }

    // A pitch was launched on this client with its wake prepared; its release is in released*.
    private void NotifyPitchReleasedListeners()
    {
        Record(PlayRecordEvents.PitchShown, releasedPitchPitcher, releasedPitchNumber, RecordSpeed(releasedPitchVelocity), releasedPitchServerTime, releasedPitchPosition);
        for (int i = 0; i < _presentationListeners.Length; i++)
            if (_presentationListeners[i] != null) _presentationListeners[i].SendCustomEvent("_OnBallPitchReleased");
    }

    // Every ground bounce of a flight; listeners keep only the first one they need.
    private void NotifyGroundContactListeners()
    {
        for (int i = 0; i < _presentationListeners.Length; i++)
            if (_presentationListeners[i] != null) _presentationListeners[i].SendCustomEvent("_OnBallGroundContact");
    }

    // The ball was recalled into a glove, by this client or by another player (RecallOwner; the
    // ball itself may arrive a moment later). Local only: nothing is sent for it.
    private void NotifyRecalledListeners()
    {
        for (int i = 0; i < _presentationListeners.Length; i++)
            if (_presentationListeners[i] != null) _presentationListeners[i].SendCustomEvent("_OnBallRecalled");
    }

    // A batted flight (a local contact applied, or a received Hit) is flying with its origin
    // set; BattedFlight() is true from here. Local only: the landing indicator predicts from it.
    private void NotifyBattedFlightListeners()
    {
        for (int i = 0; i < _presentationListeners.Length; i++)
            if (_presentationListeners[i] != null) _presentationListeners[i].SendCustomEvent("_OnBallBattedFlightStarted");
    }

    // ---- Pitch catch against a hit of the same pitch ----

    // The catch code of a Possession or Throw, synced in the wake float and kept in the history
    // (MatchBallQueryBehaviour.HistoryCatch): 0 neither, 1 from the pitch flight itself, 2 from the
    // pitch flight after it touched the ground, 3 any other ball after it touched the ground.
    private static int CatchCode(bool fromPitch, bool grounded)
    {
        if (fromPitch) return grounded ? 2 : 1;
        return grounded ? 3 : 0;
    }

    private bool CarriesFromPitch(int kind)
    {
        return kind == PossessionState || kind == ThrowState;
    }

    // The order of a Hit and a catch of the same pitch is where they happened along the pitch's
    // path, not when they were stamped: a hand pitch is shown on each client later by that
    // client's view of the pitcher's avatar, so stamps of two clients do not compare. A pitch can
    // be hit only inside the plate's contact zone and caught only outside it
    // (PitchInContactZone), so every catch of the pitch flight lies past every point where it can
    // be struck: a Hit of that pitch always came first.
    private void NoteHit(PitchLineage lineage, double time)
    {
        if (!lineage.IsPitch()) return;
        _hitLineage = lineage;
        _hitTime = time;
    }

    // A catch (or its throw) of the pitch flight of a pitch this client knows was hit: the pitch
    // never reached the fielder.
    private bool CatchOfAHitPitch(int kind, bool fromPitch, PitchLineage lineage)
    {
        return fromPitch && CarriesFromPitch(kind) && lineage.IsPitch() &&
            _hitLineage.SamePitch(lineage.pitcher, lineage.number);
    }

    // A Hit of the pitch whose own release is still the accepted state here.
    private bool HitOfAcceptedPitch(int kind, PitchLineage lineage)
    {
        return kind == HitState && lineage.IsPitch() && _acceptedSequence > 0 && IsPitchKind(_acceptedKind) &&
            _acceptedLineage.SamePitch(lineage.pitcher, lineage.number);
    }

    // This client shows, holds or waits to publish a catch of the pitch flight of lineage.
    private bool HoldsPitchCatchOf(PitchLineage lineage)
    {
        if (!lineage.IsPitch()) return false;
        if (_pending && _pendingFromPitch && _pendingLineage.SamePitch(lineage.pitcher, lineage.number)) return true;
        // A received pitch catch held back (CatchAhead, HitMayStillArrive) waits to be shown.
        if (_catchDeferred)
        {
            int slot = FindCandidate(_catchDeferredPublisher);
            if (slot >= 0 && _candidateFromPitch[slot] && _candidateLineage[slot].SamePitch(lineage.pitcher, lineage.number)) return true;
        }
        return _acceptedSequence > 0 && _acceptedFromPitch && _acceptedLineage.SamePitch(lineage.pitcher, lineage.number);
    }

    // The received Hit replaces a pitch catch that never happened: the local catch, hold or
    // unpublished throw is dropped and the batted flight shown from its contact. An owner
    // republishes the Hit as its own, so every client converges on it.
    private void YieldToHit()
    {
        if (networkDiagnostics) Diag("yield to hit seq=" + _sequence + "/" + _publisherId + " time=" + _serverTime);
        _pending = false;
        _catchPublishHeld = false;
        _lossSuspected = false;
        _ownershipRequested = false;
        _releaseReassert = false;
        _localFromPitch = false;
        _localGrounded = false;
        _catchDeferred = false;
        if (HeldLocally()) ExitHold();
        AcceptSynced();
        ApplyAccepted();
        if (IsLocalOwner()) AdoptAcceptedState();
        if (networkDiagnostics) _diagYieldSteps = YieldDiagSteps;
    }

    // Diagnostics (networkDiagnostics only): the ball on the fixed steps right after a yield to a
    // hit, the Rigidbody beside the transform (device 2026-12-14: an AI catcher caught the ball
    // again ~3 steps after the yield, by its glove, while the hit was applied near the plate).
    private const int YieldDiagSteps = 4;
    private int _diagYieldSteps;

    private void YieldDiagStep()
    {
        _diagYieldSteps--;
        Diag("after yield step " + (YieldDiagSteps - _diagYieldSteps) + " transform=" + transform.position +
            " velocity=" + (body != null ? body.velocity.ToString() : "-") + " origin=" + _flightOrigin + " flight=" + flightSequence +
            " holderActor=" + (_holderActor != null));
    }

    // This client published the accepted state (the Hit itself, or a later play such as a recall)
    // and ignores the owner's catch of the pitch that was hit. That owner may never have received
    // the Hit (the data of a player who no longer owns the ball can be dropped) and nobody takes
    // what it publishes, so this client takes the ball back and publishes its state again,
    // bounded like a conflict republish. While the request waits (TakeOwnership) nothing is
    // published; it is done then if that state is still the accepted one.
    private void ReassertAccepted()
    {
        int local = LocalId();
        if (local <= 0 || _pending || _acceptedSequence <= 0 || _acceptedPublisherId != local || !CanRepublishConflict()) return;
        if (!IsLocalOwner() && !TakeOwnership("reassert"))
        {
            _reassertWanted = true;
            _reassertSequence = _acceptedSequence;
            return;
        }
        if (networkDiagnostics) Diag("reassert accepted kind=" + _acceptedKind + " seq=" + _acceptedSequence);
        _conflictRepublishes++;
        _acceptedSequence = Mathf.Max(_acceptedSequence, _maxSeenSequence) + 1;
        _publishedSequence = _acceptedSequence;
        _publishedKind = _acceptedKind;
        _serializationRetries = 0;
        RecordAcceptedHistory();
        CopyAccepted();
        Send();
    }

    // A pitch catch (kind, flag, lineage, the catch position) still ahead of this client's own
    // flight of that pitch: its hand pitch not released here yet, or the ball here still coming
    // toward the catch position.
    private bool CatchAhead(int kind, bool fromPitch, PitchLineage lineage, Vector3 position)
    {
        if (!fromPitch || !CarriesFromPitch(kind) || !lineage.IsPitch()) return false;
        if (_handPitchWaiting && _waitingLineage.SamePitch(lineage.pitcher, lineage.number)) return true;
        if (!flying || body == null || body.isKinematic || _flightOrigin != PitchState) return false;
        if (!_lineage.SamePitch(lineage.pitcher, lineage.number)) return false;
        // The pitch's own direction is its accepted release velocity: a pitch that went past the
        // catcher and rolls back (off the backstop), or came to rest short of the catch, is no
        // longer coming toward it.
        bool released = (_acceptedKind == PitchState || _acceptedKind == HandPitchState) &&
            _acceptedLineage.SamePitch(lineage.pitcher, lineage.number);
        return PitchStillComing(position, body.position, body.velocity, released ? _acceptedVelocity : body.velocity);
    }

    // Below this speed along the pitch's direction the ball here no longer approaches the catch
    // (a ball at rest or creeping on the ground).
    private const float CatchApproachSpeed = 0.5f;

    // The ball here is short of the catch position along the pitch's direction and still moving
    // along it. A bounced pitch still on its way keeps the catch held back (it can still be hit).
    private bool PitchStillComing(Vector3 catchPosition, Vector3 ballPosition, Vector3 ballVelocity, Vector3 pitchVelocity)
    {
        Vector3 direction = pitchVelocity.normalized;
        if (direction == Vector3.zero) return false;
        return Vector3.Dot(catchPosition - ballPosition, direction) > 0f && Vector3.Dot(ballVelocity, direction) > CatchApproachSpeed;
    }

    // A received pitch catch made less than pitchCatchHitWaitSeconds ago: the batter's hit of that
    // pitch, struck just before it, can still be on its way here (it travels from another player
    // and on that player's clock), so the catch is not shown yet.
    private bool HitMayStillArrive(int kind, bool fromPitch, PitchLineage lineage, double catchTime)
    {
        if (!fromPitch || !CarriesFromPitch(kind) || !lineage.IsPitch() || pitchCatchHitWaitSeconds <= 0f) return false;
        return HitWaitRunning(Networking.GetServerTimeInSeconds(), catchTime);
    }

    private bool HitWaitRunning(double now, double catchTime)
    {
        return ServerDelta(now, catchTime) < pitchCatchHitWaitSeconds;
    }

    // Server times wrap (int32 milliseconds, docs/development/server-time.md); zero and negative
    // values are times. a - b folded, and a time folded back into the range. Pure arithmetic, as
    // AutomaticKnock's ServerDelta (T# cannot share Match/ServerTimeRules with this folder).
    private const double ServerTimePeriod = 4294967.296;

    private static double ServerDelta(double a, double b) { return FoldServerTime(a - b); }

    private static double FoldServerTime(double time)
    {
        if (time >= ServerTimePeriod * 0.5) return time - ServerTimePeriod;
        if (time < -ServerTimePeriod * 0.5) return time + ServerTimePeriod;
        return time;
    }

    // While a pitch catch is held back, this client's pitch of that lineage that reached the catch
    // position stops there instead of flying on past the catcher.
    private void StopPitchAtCatch(PitchLineage lineage, Vector3 position)
    {
        if (!flying || body == null || body.isKinematic || _flightOrigin != PitchState) return;
        if (!_lineage.SamePitch(lineage.pitcher, lineage.number)) return;
        PitchFact("_OnPitchCaught", position);
        StopFlightForHold();
        body.position = position;
        transform.position = position;
    }

    private void DeferCatch(int publisher)
    {
        _catchDeferred = true;
        _catchDeferredPublisher = publisher;
        if (networkDiagnostics) Diag("defer pitch catch of publisher " + publisher);
    }

    // Each fixed step while a pitch catch is held back: accepted once the pitch here reaches it (if
    // its publisher still owns the ball), or dropped when this client knows a Hit of that pitch.
    private void ResumeDeferredCatch()
    {
        int slot = FindCandidate(_catchDeferredPublisher);
        if (slot < 0) { _catchDeferred = false; return; }
        if (CatchOfAHitPitch(_candidateKind[slot], _candidateFromPitch[slot], _candidateLineage[slot]))
        {
            _catchDeferred = false;
            _candidateUsed[slot] = false;
            return;
        }
        if (CatchAhead(_candidateKind[slot], _candidateFromPitch[slot], _candidateLineage[slot], _candidatePosition[slot])) return;
        if (HitMayStillArrive(_candidateKind[slot], _candidateFromPitch[slot], _candidateLineage[slot], _candidateServerTime[slot]))
        {
            StopPitchAtCatch(_candidateLineage[slot], _candidatePosition[slot]);
            return;
        }
        _catchDeferred = false;
        if (OwnerId() == _catchDeferredPublisher && AcceptCandidateOf(_catchDeferredPublisher)) ApplyAccepted();
    }

    // ---- The Hit over a path that does not depend on ownership (issue #19) ----

    // Only the ball's owner can send a snapshot. When a catcher and the batter take the ball within
    // a moment of each other, VRChat can leave the batter's client seeing itself as the owner while
    // every other client sees the catcher: nothing the batter serializes arrives anywhere, and
    // nothing the others send arrives at the batter. So the batter also sends its Hit of a pitch as
    // one network event to the other clients (HitEvent), which needs no ownership. A receiver
    // handles it as the Hit snapshot it is (ReceiveSnapshot: a catch of that pitch is cancelled and
    // an owner republishes the Hit as its own state). A client that still sees itself as the owner
    // HitOwnerCheckSeconds later answers the batter (HitAnswer): the views are split, and the
    // batter takes the ball back and sends the Hit again; or the Hit came too late, and the batter
    // follows the catch side.

    // A Hit that reaches a client showing a catch of that pitch later than this after its contact
    // is discarded there, and a Hit event older than this is discarded everywhere: the catch (and
    // the ruling made on it) stands, so the ball never turns into a batted ball after the play went
    // on. The same limit ends the precedence of a Hit over a catch whose side still publishes it.
    public const float HitAcceptSeconds = 2f;
    // How long the batter's ownership may take to reach a client that saw itself as the owner
    // when the Hit event arrived, before that client answers.
    private const float HitOwnerCheckSeconds = 0.3f;
    public const int HitAnswerSplit = 1;
    public const int HitAnswerRefused = 2;

    // The server time of the reception being handled. HitEvent sets it; OnDeserialization only
    // allows reading the clock (_receiveClock), and the two lateness rules read it when they are
    // reached, so an ordinary reception reads no clock. Not known for a snapshot handled outside a
    // reception; then no lateness rule applies.
    private bool _receiveClock;
    private bool _receiveNowKnown;
    private double _receiveNow;

    private bool ReceiveNowKnown()
    {
        if (!_receiveNowKnown && _receiveClock)
        {
            _receiveNow = Networking.GetServerTimeInSeconds();
            _receiveNowKnown = true;
        }
        return _receiveNowKnown;
    }
    // A Hit was discarded for its lateness during this reception (logged once after it).
    private bool _lateHitRefused;
    // The newest Hit event received while this client saw itself as the owner, and its outcome.
    private int _hitEventBatter, _hitEventPitcher, _hitEventNumber, _hitEventVerdict;
    private bool _hitAnswerScheduled;
    private bool _republishWanted;

    // The sequence of the Hit QueueHit just queued, or 0 when no event is sent for it: only a Hit
    // of a known pitch is announced (the receivers' rules go by the pitch; a knock has none), and a
    // LocalRig ball sends nothing.
    private int HitEventSequence()
    {
        int local = LocalId();
        if (localOnly || local <= 0) return 0;
        if (_pending)
            return _pendingKind == HitState && _pendingLineage.IsPitch() ? Mathf.Max(_acceptedSequence, _maxSeenSequence) + 1 : 0;
        return _acceptedKind == HitState && _acceptedPublisherId == local && _acceptedLineage.IsPitch() ? _acceptedSequence : 0;
    }

    // Once per bat contact, after QueueHit: one event with the values of the Hit snapshot. The
    // caller is the batter; code is the Hit sound code.
    private void AnnounceHit(Vector3 position, Vector3 velocity, Vector3 spin, double time, float code)
    {
        int sequence = HitEventSequence();
        if (sequence <= 0) return;
        Record(PlayRecordEvents.LocalHit, LocalId(), sequence, RecordSpeed(velocity), time, position);
        PitchLineage lineage = _pending ? _pendingLineage : _acceptedLineage;
        if (networkDiagnostics) Diag("hit event send seq=" + sequence + " time=" + time + " pitch=" + lineage.pitcher + "/" + lineage.number);
        SendCustomNetworkEvent(NetworkEventTarget.Others, nameof(HitEvent), position, velocity, spin, time, code,
            lineage.pitcher, lineage.number, sequence);
    }

    [NetworkCallable(maxEventsPerSecond: 5)]
#if VVBC_PROFILING
    public void HitEvent(Vector3 position, Vector3 velocity, Vector3 spin, double time, float code, int pitcher, int number, int sequence)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_HitEvent(position, velocity, spin, time, code, pitcher, number, sequence);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_HitEvent(Vector3 position, Vector3 velocity, Vector3 spin, double time, float code, int pitcher, int number, int sequence)
#else
    public void HitEvent(Vector3 position, Vector3 velocity, Vector3 spin, double time, float code, int pitcher, int number, int sequence)
#endif
    {
        VRCPlayerApi caller = NetworkCalling.CallingPlayer;
        int by = Utilities.IsValid(caller) ? caller.playerId : 0;
        double now = Networking.GetServerTimeInSeconds();
        if (networkDiagnostics)
            Diag("hit event receive by=" + by + " seq=" + sequence + " time=" + time + " age=" + ServerDelta(now, time) +
                " pitch=" + pitcher + "/" + number);
        ReceiveHitEvent(by, by, true, now, position, velocity, spin, time, code, pitcher, number, sequence);
        if (_lateHitRefused) LogLateHit();
    }

    // The batter's Hit event, sent by player by and received at server time now (nowKnown false:
    // no clock, no lateness rule). batterId is by in play. True when this client knows the Hit.
    private bool ReceiveHitEvent(int by, int batterId, bool nowKnown, double now, Vector3 position, Vector3 velocity, Vector3 spin,
        double time, float code, int pitcher, int number, int sequence)
    {
        int local = LocalId();
        if (localOnly || local <= 0 || by <= 0 || by == local || sequence <= 0 || pitcher <= 0 || number <= 0) return false;
        if (!SnapshotSane(position, velocity, spin, Vector3.zero, code, time)) return false;
        // Known already: its snapshot was first, or the event came twice.
        if (_hitLineage.SamePitch(pitcher, number)) return true;
        _hitEventBatter = by;
        _hitEventPitcher = pitcher;
        _hitEventNumber = number;
        if (nowKnown && ServerDelta(now, time) > HitAcceptSeconds)
        {
            _lateHitRefused = true;
            _hitEventVerdict = HitAnswerRefused;
            Record(PlayRecordEvents.LateHit, pitcher, number, 0, time, position);
        }
        else
        {
            // The synced fields only carry the values to ReceiveSnapshot, as a received snapshot
            // would; an owner puts its accepted state back below (and before every serialization).
            _sequence = sequence;
            _kind = (byte)HitState;
            _position = position;
            _velocity = velocity;
            _spin = spin;
            _serverTime = time;
            _batterOrHolderId = batterId;
            _hitStrengthOrWakeCoefficient = code;
            _hold = (byte)HoldFree;
            _publisherId = by;
            _wakeMode = 0;
            _wakeDirection = Vector3.zero;
            _wakeConeAngle = 0f;
            _wakePhase = 0f;
            _pitchPitcher = pitcher;
            _pitchNumber = number;
            _receiveNow = now;
            _receiveNowKnown = nowKnown;
            ReceiveSnapshot();
            _receiveNowKnown = false;
            // Not taken: the accepted state here is newer than that pitch.
            _hitEventVerdict = _hitLineage.SamePitch(pitcher, number) ? HitAnswerSplit : HitAnswerRefused;
        }
        if (IsLocalOwner())
        {
            CopyAccepted();
            ScheduleHitAnswer();
        }
        else _hitEventBatter = 0;
        return _hitEventVerdict == HitAnswerSplit;
    }

    // After the reception, outside the snapshot rules: one warning per discarded Hit.
    private void LogLateHit()
    {
        _lateHitRefused = false;
        Debug.LogWarning("BallNetwork: a hit was discarded (it did not arrive within " + HitAcceptSeconds +
            " s of its contact); the catch side's state stands");
    }

    // A Hit of the pitch whose catch this client shows arrived later than HitAcceptSeconds after
    // its contact: the catch, and what followed it, stands. A Hit that came as a snapshot was sent
    // by the ball's owner, so the publisher of the accepted state takes the ball back (bounded).
    private void RefuseLateHit()
    {
        _lateHitRefused = true;
        Record(PlayRecordEvents.LateHit, _pitchPitcher, _pitchNumber, 0, _serverTime, _position);
        if (networkDiagnostics) Diag("refuse late hit seq=" + _sequence + "/" + _publisherId + " time=" + _serverTime);
        ReassertAccepted();
    }

    // The newest noted Hit is older than HitAcceptSeconds at this reception.
    private bool HitExpired()
    {
        return ReceiveNowKnown() && ServerDelta(_receiveNow, _hitTime) > HitAcceptSeconds;
    }

    // The Hit is given up: catches of its pitch are judged by the ordinary rules again, and an
    // unpublished Hit is dropped.
    private void ForgetHit()
    {
        _hitLineage = new PitchLineage();
        if (_pending && _pendingKind == HitState) _pending = false;
    }

    private void ScheduleHitAnswer()
    {
        if (_hitAnswerScheduled) return;
        _hitAnswerScheduled = true;
        SendCustomEventDelayedSeconds(nameof(_AnswerHitEvent), HitOwnerCheckSeconds);
    }

#if VVBC_PROFILING
    public void _AnswerHitEvent()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_AnswerHitEvent();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_AnswerHitEvent()
#else
    public void _AnswerHitEvent()
#endif
    {
        _hitAnswerScheduled = false;
        if (!PrepareHitAnswer()) return;
        if (networkDiagnostics)
            Diag("hit answer send batter=" + _hitEventBatter + " pitch=" + _hitEventPitcher + "/" + _hitEventNumber + " verdict=" + _hitEventVerdict);
        SendCustomNetworkEvent(NetworkEventTarget.Others, nameof(HitAnswer), _hitEventBatter, _hitEventPitcher, _hitEventNumber, _hitEventVerdict);
        _hitEventBatter = 0;
    }

    // Whether the batter of the last Hit event is answered. In ordinary play the batter's
    // ownership has arrived by now and nothing is sent. A client that still sees itself as the
    // owner tells the batter so: the Hit it took stays published as this owner's state, or, for a
    // Hit it refused, its own state is sent once more after the answer (the batter then takes it).
    private bool PrepareHitAnswer()
    {
        int local = LocalId();
        if (_hitEventBatter <= 0 || _hitEventBatter == local || !IsLocalOwner())
        {
            _hitEventBatter = 0;
            return false;
        }
        if (_hitEventVerdict == HitAnswerSplit)
        {
            if (_acceptedKind == HitState && _acceptedLineage.SamePitch(_hitEventPitcher, _hitEventNumber)) AdoptAcceptedState();
        }
        else
        {
            _republishWanted = true;
            ScheduleConflictCheck();
        }
        return true;
    }

    [NetworkCallable(maxEventsPerSecond: 5)]
#if VVBC_PROFILING
    public void HitAnswer(int batter, int pitcher, int number, int verdict)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_HitAnswer(batter, pitcher, number, verdict);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_HitAnswer(int batter, int pitcher, int number, int verdict)
#else
    public void HitAnswer(int batter, int pitcher, int number, int verdict)
#endif
    {
        VRCPlayerApi caller = NetworkCalling.CallingPlayer;
        if (networkDiagnostics)
            Diag("hit answer receive by=" + (Utilities.IsValid(caller) ? caller.playerId : 0) + " batter=" + batter +
                " pitch=" + pitcher + "/" + number + " verdict=" + verdict);
        ReceiveHitAnswer(caller, batter, pitcher, number, verdict);
        if (_lateHitRefused) LogLateHit();
    }

    // The answer of a client that sees itself as the ball's owner to this client's Hit event.
    private void ReceiveHitAnswer(VRCPlayerApi caller, int batter, int pitcher, int number, int verdict)
    {
        int local = LocalId();
        if (!Utilities.IsValid(caller) || local <= 0 || batter != local || caller.playerId == local) return;
        if (!StandsByHit(pitcher, number)) return;
        if (verdict == HitAnswerSplit) RepairHitOwnership(caller);
        else if (verdict == HitAnswerRefused) FollowCatchSide(caller);
    }

    // This client's own Hit of that pitch is still what it shows and publishes.
    private bool StandsByHit(int pitcher, int number)
    {
        if (!_hitLineage.SamePitch(pitcher, number)) return false;
        if (_pending) return _pendingKind == HitState && _pendingLineage.SamePitch(pitcher, number);
        return _acceptedKind == HitState && _acceptedPublisherId == LocalId() && _acceptedLineage.SamePitch(pitcher, number);
    }

    // The views of the owner are split. A client that already sees itself as the owner cannot
    // repair that by asking for the ball again (it had no effect in the logs of issue #60); it hands
    // its view to the answering owner, which has published the Hit as its own state. Otherwise the
    // ball is taken and the Hit sent again (bounded like a conflict republish).
    private void RepairHitOwnership(VRCPlayerApi owner)
    {
        if (IsLocalOwner())
        {
            Networking.SetOwner(owner, gameObject);
            return;
        }
        if (_pending)
        {
            RequestPendingOwnership(HitState);
            return;
        }
        ReassertAccepted();
    }

    // The Hit reached the owner too late and was refused there: this client gives it up and takes
    // that owner's state. A client that still sees itself as the owner hands its view of the ball
    // to that owner, so the owner's snapshots arrive here again.
    private void FollowCatchSide(VRCPlayerApi owner)
    {
        _lateHitRefused = true;
        ForgetHit();
        if (IsLocalOwner()) Networking.SetOwner(owner, gameObject);
    }

    public void RegisterPresentationListener(UdonBehaviour listener)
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
