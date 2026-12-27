using Tsukimi;
using UnityEngine;
using VRC.SDKBase;

// AI actors as holders of the ball (docs/development/ai-fielders.md). An AI actor id in a
// Possession snapshot is a holder like a playerId: confirmed, recorded and presented the same
// way, at the AI body's socket instead of a glove. Nobody is the "local holder" of such a hold,
// so nobody can take the ball out of it. The AI director's host catches for its actors in this
// Ball's fixed step and releases through AiRelease; both are published as any fielding action
// (speculative ownership, the owner's snapshot decides).
public partial class BallBehaviour
{
    [Header("AI")]
    [Tooltip("The scene's AiDirector, on the match Ball only. Empty = no AI actor ever catches this ball; a received AI hold is still shown where it was caught.")]
    public AiDirectorBehaviour aiDirector;

    // Diagnostics: catches made by AI actors on this client.
    [HideInInspector] public int aiCatchCount;

    private AiActorBehaviour _holderActor;
    private Vector3[] _aiFeet;
    private int[] _aiCatchSlots;
    private float _aiCatchRadius;
    private float _aiCatchShoulder;

    // The Hit flight that started within the reach of AI actors and heads out of it, and those
    // actors' slots as bits (issue #69, as _leavingFlight for a glove): none of them catches it
    // before it has left that reach once. On the ground the ball is theirs to field at once: it
    // may never leave the reach.
    private int _aiLeavingFlight = -1;
    private int _aiLeaving;

    // The body of an AI holder presents the ball; a client without that body keeps the ball
    // where the snapshot put it.
    private void AttachAiHolder(int holderId)
    {
        int slot = AiPlanRules.SlotOf(holderId);
        AiActorBehaviour actor = null;
        if (aiDirector != null && slot >= 0)
        {
            AiActorBehaviour[] bodies = aiDirector.bodies;
            if (bodies != null && slot < bodies.Length) actor = bodies[slot];
        }
        if (_holderActor != null && _holderActor != actor) _holderActor.ReleaseBall(false);
        _holderActor = actor;
        if (actor != null) actor.HoldBall(transform);
    }

    private void ReleaseAiHolder(bool thrown)
    {
        if (_holderActor == null) return;
        AiActorBehaviour actor = _holderActor;
        _holderActor = null;
        actor.ReleaseBall(thrown);
    }

    // ---- The host's catch gate ----

    // Called from FixedUpdate for a free flying ball, before the new sample is recorded. The
    // director's tables are empty on every client but its host, so this costs one field read
    // there. A pitch is caught only by the catcher, where it crosses the catch plane behind
    // the contact zone; any other flight by an actor whose reach the ball is in.
    private void CheckAiCatch(Vector3 ballPosition)
    {
        // Another player just recalled the ball (FollowRecall).
        if (_recallWait) return;
        if (_flightOrigin == PitchState)
        {
            int catcher = aiDirector.pitchCatchSlot;
            if (catcher < 0) return;
            if (_sampleCount <= 0) return;
            LoadAiTables();
            Vector3 previous = _positions[(_nextSample - 1 + HistoryCapacity) % HistoryCapacity];
            Vector3 crossing;
            if (!PlaneCrossing(previous, ballPosition, aiDirector.pitchCatchPoint, aiDirector.pitchCatchNormal, out crossing)) return;
            if (!AiPlanRules.InReach(crossing - _aiFeet[catcher], _aiCatchRadius, _aiCatchShoulder) || PitchInContactZone(crossing)) return;
            CatchByAi(catcher, crossing, body.velocity.magnitude, Networking.GetServerTimeInSeconds());
            return;
        }
        int slot = AiCatcher(ballPosition);
        if (slot >= 0) CatchByAi(slot, ballPosition, body.velocity.magnitude, Networking.GetServerTimeInSeconds());
    }

    // The slot of the AI actor that catches a ball in play at this position, -1 none.
    private int AiCatcher(Vector3 ballPosition)
    {
        if (_aiLeaving != 0) FollowLeavingAi(ballPosition);
        int count = aiDirector.catchCount;
        if (count <= 0) return -1;
        LoadAiTables();
        for (int i = 0; i < count; i++)
        {
            int slot = _aiCatchSlots[i];
            if ((_aiLeaving & (1 << slot)) != 0) continue;
            if (AiPlanRules.InReach(ballPosition - _aiFeet[slot], _aiCatchRadius, _aiCatchShoulder)) return slot;
        }
        return -1;
    }

    // Called when a batted flight starts here, with the state it starts from.
    private void MarkLeavingAi(Vector3 position, Vector3 velocity)
    {
        _aiLeaving = 0;
        if (aiDirector == null) return;
        LoadAiTables();
        _aiLeavingFlight = flightSequence;
        for (int slot = 0; slot < _aiFeet.Length; slot++)
            if (AiPlanRules.LeavingReach(position - _aiFeet[slot], velocity, _aiCatchRadius, _aiCatchShoulder)) _aiLeaving |= 1 << slot;
    }

    private void FollowLeavingAi(Vector3 ballPosition)
    {
        if (_aiLeavingFlight != flightSequence || _flightGrounded)
        {
            _aiLeaving = 0;
            return;
        }
        for (int slot = 0; slot < _aiFeet.Length; slot++)
            if ((_aiLeaving & (1 << slot)) != 0 && !AiPlanRules.InReach(ballPosition - _aiFeet[slot], _aiCatchRadius, _aiCatchShoulder))
                _aiLeaving &= ~(1 << slot);
    }

    // The director's arrays are its own from Start on; the reach is scene configuration.
    private void LoadAiTables()
    {
        if (_aiFeet != null) return;
        _aiFeet = aiDirector.actorFeet;
        _aiCatchSlots = aiDirector.catchSlots;
        _aiCatchRadius = aiDirector.catchRadius;
        _aiCatchShoulder = aiDirector.catchShoulder;
    }

    // Where the segment from..to passes the plane (point, normal) in the normal's direction.
    public static bool PlaneCrossing(Vector3 from, Vector3 to, Vector3 point, Vector3 normal, out Vector3 crossing)
    {
        float before = Vector3.Dot(from - point, normal);
        float after = Vector3.Dot(to - point, normal);
        crossing = to;
        if (!(before < 0f) || !(after >= 0f)) return false;
        crossing = from + (to - from) * (before / (before - after));
        return true;
    }

    // The catch of an AI actor on this client (the director's host): applied at once and
    // published as a Possession, as a player's own catch is.
    private void CatchByAi(int slot, Vector3 position, float speed, double serverTime)
    {
        int actor = AiPlanRules.ActorId(slot);
        int flight = flightSequence;
        int origin = _flightOrigin;
        aiCatchCount++;
        if (networkDiagnostics)
            Diag("ai catch slot=" + slot + " origin=" + origin + " flight=" + flight + " at=" + position + " transform=" + transform.position +
                " previous=" + (_sampleCount > 0 ? _positions[(_nextSample - 1 + HistoryCapacity) % HistoryCapacity].ToString() : "-") +
                " velocity=" + (body != null ? body.velocity.ToString() : "-"));
        _localFromPitch = _flightFromPitch && _lineage.IsPitch();
        _localGrounded = GroundedBeforeTake();
        Record(PlayRecordEvents.LocalCatch, actor, 0, speed < 10000f ? (int)(speed * 10f) : -1, serverTime, position);
        if (body != null) body.position = position;
        EnterHold(HoldGlove, actor, Vector3.zero);
        QueueSnapshot(PossessionState, position, Vector3.zero, Vector3.zero, serverTime, -1, 0f, HoldGlove, actor);
        RequestCatchEffect(flight, null, position, speed, origin, true);
    }

    // ---- Release (the director's host, through the root adapter) ----

    // The AI actor that holds the ball here throws it (zero velocity: drops it). False when
    // that actor does not hold the ball on this client, or while another player's recall of it is
    // on its way (_EndRecallWait makes the director decide again).
    public bool AiRelease(int actorId, Vector3 position, Vector3 velocity, Vector3 spin, double serverTime)
    {
        if (_recallWait || !AiPlanRules.IsAiActor(actorId) || _localHold == HoldFree || _localHolderId != actorId) return false;
        if (!SnapshotSane(position, velocity, spin, Vector3.zero, 0f, serverTime)) return false;
        ReleaseAiHolder(velocity.sqrMagnitude > 0.01f);
        ExitHold();
        StartFlight(position, velocity, spin, false);
        _flightOrigin = ThrowState;
        _flightFromPitch = _localFromPitch;
        _flightCarriedGround = _localGrounded;
        QueueSnapshot(ThrowState, position, velocity, spin, serverTime, -1, 0f, HoldFree, 0);
        return true;
    }

    // What the root adapter reads for the director: the flight kind of the ball shown here.
    public bool PitchOriginFlight() { return flying && _flightOrigin == PitchState; }
    public bool FreeFlight() { return flying && _localHold == HoldFree; }
}
