using Tsukimi;
using UnityEngine;
using VRC.SDKBase;

// The host's decisions (docs/development/ai-fielders.md#decisions-host-only). Everything here runs
// on events (the ball's notifications, the game view, a scheduled tick), never per frame, and
// ends in the plan table. Deciding twice from the same inputs writes the same table.
public partial class AiDirectorBehaviour
{
    private const int FirstRole = AiPlanRules.RoleC;
    private const int LastRole = AiPlanRules.RoleRF;
    private const float NoReceiver = 900f;
    // Internal option of a holder; the others are plan kinds.
    private const int OptionDrop = 100;
    // Practice: a return throw to the pitcher longer than this may go by the relay man.
    private const float PracticeRelayThrow = 45f;

    private bool _decideQueued;
    private bool _tickQueued;
    private double _tickDueLocal;
    private float _tickWant = -1f;

    // What each role of the defense should do now (index = role), filled by a decision.
    private int[] _roleSlot = new int[AiPlanRules.RoleCount];
    private int[] _wantKind = new int[AiPlanRules.RoleCount];
    private int[] _wantArg = new int[AiPlanRules.RoleCount];
    private Vector3[] _wantTo = new Vector3[AiPlanRules.RoleCount];
    private bool[] _wantAction = new bool[AiPlanRules.RoleCount];
    private float[] _wantDelay = new float[AiPlanRules.RoleCount];

    // The AI that holds the ball, since when, and what it does with it.
    private int _holderSlot = -1;
    private double _holdSince;
    private int _optionKind;
    private int _optionArg;
    private Vector3 _optionTo;
    private bool _optionPlay;
    private int _lastThrower = -1;
    private double _lastThrowAt;
    // A ball an AI dropped for the machine to take: left alone until its flight changes.
    private int _ignoreSerial = -1;
    // A batted flight began and no decision has taken it yet: the reaction time starts at that decision.
    private bool _reactPending;
    private bool _reacting;
    private double _reactUntil;
    private int _chaseRole = -1;
    // A fly left to a player: their role (-1: none) in this decision, and the flight it was. An AI
    // that goes for a fly (_takenSerial: its flight) keeps it until it lands.
    private int _yieldRole = -1;
    private int _yieldSerial = -1;
    private int _takenSerial = -1;
    // The sample PlayerMeetsBy found.
    private int _meetIndex;
    // Where the ball is played: where it is, or where the chase meets it (a batted ball is
    // still at the plate when the covers are first decided).
    private Vector3 _playAt;
    // A thrown ball (a loose flight that began in the air at ThrowMinSpeed or more), noted once
    // per flight: the AI it is thrown to (-1: to nobody, or to a player) takes it and nobody
    // else leaves a base for it.
    private const float ThrowMinSpeed = 3f;
    private const float ThrowReceiveRadius = 2.5f;
    private int _throwSerial = -1;
    private bool _thrown;
    private int _throwRole = -1;
    // The last loose ball is an AI's throw at a player: no AI takes it out of the air.
    private bool _throwNobody;
    // The ball was released in this decision.
    private bool _releasedNow;
    // The ball can go back to the pitcher (no play left, the holder in the infield, the pitcher
    // on the mound, or nobody to give it to), and since when: the return waits from then.
    private bool _returnReady;
    private double _returnReadyAt;
    // The holder's way in from the outfield goes to a base nobody receives at (only the relay man can take it).
    private bool _optionOpen;
    // The ball state of the last decision, and whether the last pitch was caught without contact
    // (until the next pitch or batted ball).
    private int _lastState;
    private bool _noContact;
    // When the batted ball of this play was hit (the catcher's and the outfielders' own waits
    // count from it).
    private bool _battedKnown;
    private double _battedAt;
    // The batter up, where they stand (filled by ReadPlayers).
    private bool _batterHere;
    private Vector3 _batterAt;
    // What each row was asked to go to before the fences cut it short (host only).
    private bool[] _sentKnown = new bool[AiPlanRules.Rows];
    private Vector3[] _sentTo = new Vector3[AiPlanRules.Rows];
    // An AI's throw was just released at _intentTo (until the loose ball is noted).
    private bool _intentThrow;
    private Vector3 _intentTo;
    // Infielders who step toward a batted ball that passes just out of their reach (at most one
    // on each side of it), until it has passed them. Once anybody did, the covers already taken
    // are kept for the rest of the play, so nobody swaps bases when the attempt ends.
    private bool[] _attemptOn = new bool[AiPlanRules.RoleCount];
    private bool[] _attemptDone = new bool[AiPlanRules.RoleCount];
    private int[] _attemptSide = new int[AiPlanRules.RoleCount];
    private Vector3[] _attemptTo = new Vector3[AiPlanRules.RoleCount];
    private double[] _attemptUntil = new double[AiPlanRules.RoleCount];
    private bool _attemptPlay;
    private float _react;
    private bool _looseSlow;
    private double _looseSlowSince;
    // The ball and its path as the decision reads them (copied from the source by _Decide).
    private int _ballState;
    private int _ballHolder;
    private int _ballSerial;
    private bool _ballGrounded;
    private Vector3 _ballPosition;
    private Vector3 _ballVelocity;
    private Vector3[] _path;
    private int _pathCount;
    private float _pathGround;
    private float[] _runTable = new float[AiGameSourceBehaviour.PathCapacity];
    // The players the decision reads (filled by ReadPlayers before it): the defense's players
    // by role and the runners by view index, where they stand.
    private bool[] _fielderHere = new bool[AiPlanRules.RoleCount];
    private Vector3[] _fielderAt = new Vector3[AiPlanRules.RoleCount];
    private bool[] _runnerHere = new bool[4];
    private Vector3[] _runnerAt = new Vector3[4];
    private Vector3[] _runnerVelocity = new Vector3[4];
    // A batted ball in the air at the last decision, and the runners who were off their bases
    // when it was caught: they have to retouch.
    private bool _flyOpen;
    private bool[] _retouch = new bool[4];
    // The relay man of this decision (-1: none).
    private int _relayRole = -1;
    // Tags: the runners in reach of the holder now (one tag per contact), and the tag handed in.
    private bool[] _tagTouching = new bool[4];
    private bool _tagArmed;
    private bool _tagQueued;
    private int _tagIndex = -1;
    private Vector3 _tagAt;
    // Inputs of _ExecuteRelease.
    private int _execSlot;
    private Vector3 _execFeet;
    private Vector3 _execTarget;
    private bool _execDrop;

    // Diagnostics.
    [HideInInspector] public int decisions;
    [HideInInspector] public int releaseRequests;
    [HideInInspector] public int releases;
    [HideInInspector] public int tags;

#if VVBC_PROFILING
    public void _OnGameViewChanged() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnGameViewChanged(); VvbcEnd(vvbcStart); } private void VvbcBodyU_OnGameViewChanged() { if (_iconsOn != (showIcons && viewLocalDefends)) _ApplyIcons(); QueueDecide(); }
#else
    public void _OnGameViewChanged() { if (_iconsOn != (showIcons && viewLocalDefends)) _ApplyIcons(); QueueDecide(); }
#endif
#if VVBC_PROFILING
    public void _OnBallPresentationChanged() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnBallPresentationChanged(); VvbcEnd(vvbcStart); } private void VvbcBodyU_OnBallPresentationChanged() { QueueDecide(); }
#else
    public void _OnBallPresentationChanged() { QueueDecide(); }
#endif
#if VVBC_PROFILING
    public void _OnBallPitchReleased() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnBallPitchReleased(); VvbcEnd(vvbcStart); } private void VvbcBodyU_OnBallPitchReleased() { QueueDecide(); }
#else
    public void _OnBallPitchReleased() { QueueDecide(); }
#endif
#if VVBC_PROFILING
    public void _OnBallGroundContact() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnBallGroundContact(); VvbcEnd(vvbcStart); } private void VvbcBodyU_OnBallGroundContact() { QueueDecide(); }
#else
    public void _OnBallGroundContact() { QueueDecide(); }
#endif
#if VVBC_PROFILING
    public void _OnBallBattedFlightStarted()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnBallBattedFlightStarted();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnBallBattedFlightStarted()
#else
    public void _OnBallBattedFlightStarted()
#endif
    {
        _reactPending = true;
        QueueDecide();
    }

#if VVBC_PROFILING
    public override void OnOwnershipTransferred(VRCPlayerApi player) { double vvbcStart = VvbcBegin(false); VvbcBody_OnOwnershipTransferred(player); VvbcEnd(vvbcStart); } private void VvbcBody_OnOwnershipTransferred(VRCPlayerApi player) { QueueDecide(); }
#else
    public override void OnOwnershipTransferred(VRCPlayerApi player) { QueueDecide(); }
#endif

    private void QueueDecide()
    {
        if (_decideQueued) return;
        _decideQueued = true;
        SendCustomEventDelayedFrames(nameof(_Decide), 1);
    }

    // Decisions ask for the next one here; _Decide queues it (a decision itself reads no clock).
    private void WantTick(float seconds)
    {
        if (_tickWant < 0f || seconds < _tickWant) _tickWant = seconds;
    }

    private void QueueTick(float seconds)
    {
        double due = Time.timeAsDouble + seconds;
        if (_tickQueued && due >= _tickDueLocal - 0.02) return;
        _tickQueued = true;
        _tickDueLocal = due;
        SendCustomEventDelayedSeconds(nameof(_Tick), Mathf.Max(0.02f, seconds));
    }

#if VVBC_PROFILING
    public void _Tick()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_Tick();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_Tick()
#else
    public void _Tick()
#endif
    {
        if (Time.timeAsDouble >= _tickDueLocal - 0.02) _tickQueued = false;
        _Decide();
    }

    public int GetChaseRole() { return _chaseRole; }
    public int GetHolderSlot() { return _holderSlot; }
    public int GetOptionKind() { return _optionKind; }
    public int GetOptionArg() { return _optionArg; }

    private static float Flat(Vector3 a, Vector3 b)
    {
        float x = a.x - b.x;
        float z = a.z - b.z;
        return Mathf.Sqrt(x * x + z * z);
    }

#if VVBC_PROFILING
    public void _Decide()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_Decide();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_Decide()
#else
    public void _Decide()
#endif
    {
        _decideQueued = false;
        if (!_started) return;
        if (!IsHost() || source == null)
        {
            catchCount = 0;
            pitchCatchSlot = -1;
            return;
        }
        // The view is rebuilt in this frame or the next (_OnGameViewChanged asks again).
        if (viewPending)
        {
            QueueDecide();
            return;
        }
        decisions++;
        _ReadBall();
        ReadPlayers();
        _applyLocal = Time.timeAsDouble;
        _tickWant = -1f;
        double now = Networking.GetServerTimeInSeconds();
        DecideAt(now);
        if (_chaseNote.Length > 0) WriteChaseNote();
        if (_tickWant >= 0f) QueueTick(_tickWant);
        if (_contactDueKnown && AiPlanRules.Delta(_contactDue, now) >= 0.0) _TellContact();
    }

    // A carried ball's actor stepped on its bag: nothing else tells the engine (no event, no new
    // possession). Public and on its own: the call into the source runs other code.
    public void _TellContact()
    {
        _contactDueKnown = false;
        if (source != null) source.ContactsChanged();
    }

    // Public and on its own: the call into the source runs other code.
    public void _ReadBall()
    {
        if (source == null) return;
        source.ReadBall();
        _ballState = source.ballState;
        _ballHolder = source.ballHolder;
        _ballSerial = source.ballSerial;
        _ballGrounded = source.ballGrounded;
        _ballPosition = source.ballPosition;
        _ballVelocity = source.ballVelocity;
    }

    private void ReadPlayers()
    {
        for (int role = 0; role <= LastRole; role++)
        {
            int id = viewFielders[role];
            bool here = false;
            if (id > 0 && id < AiPlanRules.ActorBase)
            {
                VRCPlayerApi api = VRCPlayerApi.GetPlayerById(id);
                if (Utilities.IsValid(api))
                {
                    _fielderAt[role] = api.GetPosition();
                    here = true;
                }
            }
            _fielderHere[role] = here;
        }
        for (int i = 0; i < 4; i++)
        {
            int id = i < viewRunnerCount ? viewRunnerPlayer[i] : 0;
            bool here = false;
            if (id > 0)
            {
                VRCPlayerApi api = VRCPlayerApi.GetPlayerById(id);
                if (Utilities.IsValid(api))
                {
                    _runnerAt[i] = api.GetPosition();
                    _runnerVelocity[i] = api.GetVelocity();
                    here = true;
                }
            }
            _runnerHere[i] = here;
        }
        _batterHere = false;
        if (viewBatter > 0 && viewBatter < AiPlanRules.ActorBase)
        {
            VRCPlayerApi batter = VRCPlayerApi.GetPlayerById(viewBatter);
            if (Utilities.IsValid(batter))
            {
                _batterAt = batter.GetPosition();
                _batterHere = true;
            }
        }
    }

    public void _ReadPath()
    {
        if (source == null) return;
        source.PredictPath();
        _path = source.pathPoints;
        _pathCount = source.pathCount;
        _pathGround = source.pathGroundHeight;
    }

    // The decision itself, from the view fields and the ball fields as they are, at server
    // time `now`. Every time kept between decisions is a server time, compared by its fold.
    private void DecideAt(double now)
    {
        int state = _ballState;
        int holder = state == AiGameSourceBehaviour.BallHeld ? _ballHolder : 0;
        if (_reactPending)
        {
            _reactPending = false;
            ClearAttempts();
            _reacting = true;
            _reactUntil = AiPlanRules.Add(now, reactionSeconds);
            _battedKnown = true;
            _battedAt = now;
        }
        int holderSlot = AiPlanRules.SlotOf(holder);
        int holderRole = -1;
        int count = 0;
        for (int role = 0; role < AiPlanRules.RoleCount; role++)
        {
            int slot = viewReady && role >= FirstRole && role <= LastRole ? AiPlanRules.SlotOf(viewFielders[role]) : -1;
            _roleSlot[role] = slot;
            _wantKind[role] = AiPlanRules.KindStation;
            _wantArg[role] = 0;
            _wantTo[role] = StationPoint(role);
            _wantAction[role] = false;
            _wantDelay[role] = 0f;
            if (slot < 0) continue;
            count++;
            if (slot == holderSlot) holderRole = role;
        }
        // An AI that holds the ball but fields nothing any more (the lineup changed) lets it go.
        if (holderSlot >= 0 && holderRole < 0)
        {
            _execSlot = holderSlot;
            _execFeet = _slotRow[holderSlot] != 0 ? RowFeet(_slotRow[holderSlot] - 1, now) : _ballPosition;
            _execDrop = true;
            _execNow = now;
            _ExecuteRelease();
            holderSlot = -1;
        }
        if (holderRole < 0)
        {
            _holderSlot = -1;
            _returnReady = false;
        }
        // A player of the defense who holds the ball is played around like an AI holder: the
        // bases stay covered and the relay man lines up for their throw.
        int playerRole = -1;
        if (holder > 0 && holderSlot < 0)
            for (int role = 0; role <= LastRole; role++) if (viewFielders[role] == holder) playerRole = role;
        // The phases around a pitch: no contact from the catch of a pitch to the next pitch or hit.
        if (state == AiGameSourceBehaviour.BallPitch || state == AiGameSourceBehaviour.BallBatted) _noContact = false;
        else if (state == AiGameSourceBehaviour.BallHeld && _lastState == AiGameSourceBehaviour.BallPitch) _noContact = true;
        // Practice: a pitching machine or the automatic knock took the ball for its next one.
        // Nobody walks back: everybody is at their place at once, so the next ball never finds
        // them on their way.
        bool place = viewPractice && viewActive && state == AiGameSourceBehaviour.BallNone && _lastState != AiGameSourceBehaviour.BallNone;
        _lastState = state;
        // Waiting for the pitch (the ball is dead, or the pitcher holds it on the mound) and after
        // a pitch without contact: the runners are held on and nothing else is covered.
        bool waiting = viewActive && count > 0 && (state == AiGameSourceBehaviour.BallNone || _noContact ||
            (playerRole == AiPlanRules.RoleP && _fielderHere[AiPlanRules.RoleP] && Flat(_fielderAt[AiPlanRules.RoleP], StationPoint(AiPlanRules.RoleP)) <= moundRadius));
        NoteRetouch(state);
        bool chase = viewActive && count > 0 && _ballSerial != _ignoreSerial &&
            (state == AiGameSourceBehaviour.BallBatted || state == AiGameSourceBehaviour.BallLoose);
        if (chase && state == AiGameSourceBehaviour.BallLoose) NoteLooseBall(now);
        bool thrown = chase && state == AiGameSourceBehaviour.BallLoose && _thrown;
        // A throw in the air: the bases stay covered as they are and only its receiver may step
        // to it. Once it is on the ground the receiver goes after it like any ball.
        bool throwInAir = thrown && !_ballGrounded;
        _playAt = _ballPosition;
        _yieldRole = -1;
        if (throwInAir)
        {
            _chaseRole = -1;
            _looseSlow = false;
            // Whoever covers a base keeps it (the side of the field the ball is on changes as
            // the throw crosses it); only an open base gets a fielder.
            KeepSupport();
            if (waiting) PlanHolds(-1);
            else PlanCovers(-1, _ballPosition, KeepCovers(-1), now);
            if (_throwRole >= 0 && _roleSlot[_throwRole] >= 0) PlanReceive(_throwRole);
        }
        else if (chase) PlanChase(now, thrown && _throwRole >= 0 && _roleSlot[_throwRole] >= 0 ? _throwRole : -1);
        else
        {
            _chaseRole = -1;
            _looseSlow = false;
        }
        if (chase && state == AiGameSourceBehaviour.BallBatted) PlanAttempts(now);
        else if (_attemptPlay)
        {
            // The ball is no batted ball any more: the attempts are over; the play's covers stay
            // until nobody holds or chases the ball.
            for (int role = AiPlanRules.Role1B; role <= AiPlanRules.RoleSS; role++) _attemptOn[role] = false;
            if (!chase && holderRole < 0) ClearAttempts();
        }
        int busy = holderRole >= 0 ? holderRole : playerRole >= 0 ? playerRole : _chaseRole;
        bool played = !throwInAir && count > 0 && viewActive && (chase || holderRole >= 0 || playerRole >= 0);
        _relayRole = -1;
        if (waiting)
        {
            if (!throwInAir) PlanHolds(busy);
        }
        else
        {
            // A match: while the ball is in the outfield the bases stay covered, runners or not
            // (somebody has to take the throw in).
            bool outfield = played && !viewPractice && Flat(_playAt, StationPoint(AiPlanRules.RoleP)) > infieldRadius;
            if (played && (chase || outfield || RunnersMoving()))
                PlanCovers(busy, _playAt, _attemptPlay ? KeepCovers(busy) : 0, now);
            if (played && busy >= 0) PlanRelay(busy, _playAt);
        }
        if (holderRole >= 0) PlanHolder(holderRole, now);
        // Behind a fly left to a player too: they may miss it.
        if (!waiting && played && (busy >= 0 || _yieldRole >= 0)) PlanBackups(busy, _playAt, holderRole >= 0, now);
        ArmTags(holderRole >= 0 && viewActive);
        // The Ball's catch gate: every AI fielder for a ball in play (not the one who just
        // threw it), the catcher's plane for a pitch.
        int ready = 0;
        if (chase)
            for (int role = FirstRole; role <= LastRole; role++)
            {
                int slot = _roleSlot[role];
                if (slot < 0 || !HasBody(slot) || (slot == _lastThrower && AiPlanRules.Delta(_lastThrowAt, now) < 1.0)) continue;
                // A throw to an AI is caught by that AI only, not by one it passes on its way.
                if (throwInAir && (_throwNobody || (_throwRole >= 0 && role != _throwRole))) continue;
                catchSlots[ready] = slot;
                ready++;
            }
        catchCount = ready;
        int catcher = state == AiGameSourceBehaviour.BallPitch ? _roleSlot[AiPlanRules.RoleC] : -1;
        if (catcher >= 0 && !HasBody(catcher)) catcher = -1;
        if (catcher >= 0)
        {
            Vector3 home = BasePoint(AiPlanRules.BaseHome);
            pitchCatchPoint = AiPlanRules.BehindPlate(home, BasePoint(AiPlanRules.Base2), catcherCatchDepth);
            Vector3 behind = pitchCatchPoint - home;
            pitchCatchNormal = behind.sqrMagnitude > 0.0001f ? behind.normalized : Vector3.back;
        }
        pitchCatchSlot = catcher;
        // A release changes the ball at once and the next decision plans around the ball in the
        // air: the table changes once then, not here and again a frame later.
        if (_releasedNow)
        {
            _releasedNow = false;
            QueueDecide();
            return;
        }
        CommitWants(now, place);
    }

    private bool HasBody(int slot)
    {
        return bodies != null && slot < bodies.Length && bodies[slot] != null;
    }

    // Where the AI of a role stands now: by its row, or at its station before it has one.
    private Vector3 RoleFeet(int role, double now)
    {
        int r = role - FirstRole;
        return AiPlanRules.RowSlot(_rows[r]) == _roleSlot[role] && _roleSlot[role] >= 0 ? RowFeet(r, now) : StationPoint(role);
    }

    // A runner is forced, or a player runner is off the base they hold.
    private bool RunnersMoving()
    {
        for (int i = 0; i < viewRunnerCount && i < 4; i++)
        {
            if (viewRunnerForced[i] || _retouch[i]) return true;
            if (_runnerHere[i] && Flat(_runnerAt[i], BasePoint(viewRunnerBase[i] & 3)) > receiverRadius) return true;
        }
        return false;
    }

    // ---- A ball in play: who goes for it ----

    // Where a role is going by its row (its base, its station, the ball), or its station before
    // it has a row.
    private Vector3 RoleDestination(int role)
    {
        int r = role - FirstRole;
        if (AiPlanRules.RowSlot(_rows[r]) != _roleSlot[role] || _roleSlot[role] < 0) return StationPoint(role);
        int at = r * AiPlanRules.FloatsPerRow;
        return new Vector3(_rowFloats[at + AiPlanRules.FToX], 0f, _rowFloats[at + AiPlanRules.FToZ]);
    }

    // A loose ball seen for the first time: whether it is a throw, and the AI it is thrown to.
    // An AI's own throw: the AI going to the point it was thrown at; a throw at a player (the
    // pitcher, a player on a base) is no AI's, and none takes it out of the air. A player's
    // throw: the AI whose destination lies nearest to the throw's line ahead of the ball, within
    // ThrowReceiveRadius; an AI the throw is still rising past (faster than 1.5 m/s, by the
    // flight without drag) only when it comes down at no other.
    private void NoteLooseBall(double now)
    {
        if (_throwSerial == _ballSerial) return;
        _throwSerial = _ballSerial;
        _throwRole = -1;
        _throwNobody = false;
        bool own = _intentThrow && _lastThrower >= 0 && AiPlanRules.Delta(_lastThrowAt, now) < 1.0;
        _intentThrow = false;
        float vx = _ballVelocity.x;
        float vz = _ballVelocity.z;
        float speed = Mathf.Sqrt(vx * vx + vz * vz);
        _thrown = !_ballGrounded && speed >= ThrowMinSpeed;
        if (!_thrown) return;
        vx /= speed;
        vz /= speed;
        float best = ThrowReceiveRadius;
        float bestPassing = ThrowReceiveRadius;
        int passing = -1;
        for (int role = FirstRole; role <= LastRole; role++)
        {
            int slot = _roleSlot[role];
            if (slot < 0 || (slot == _lastThrower && AiPlanRules.Delta(_lastThrowAt, now) < 1.0)) continue;
            Vector3 to = RoleDestination(role);
            if (own)
            {
                float off = Flat(to, _intentTo);
                if (off >= best) continue;
                best = off;
                _throwRole = role;
                continue;
            }
            float x = to.x - _ballPosition.x;
            float z = to.z - _ballPosition.z;
            float along = x * vx + z * vz;
            if (along < 1f) continue;
            float lateral = Mathf.Abs(x * vz - z * vx);
            if (_ballVelocity.y - 9.81f * (along / speed) > 1.5f)
            {
                if (lateral >= bestPassing) continue;
                bestPassing = lateral;
                passing = role;
                continue;
            }
            if (lateral >= best) continue;
            best = lateral;
            _throwRole = role;
        }
        // A player of the defense who stands at the target as near as the AI going there (two on
        // one bag) is the one it was thrown at: the AI leaves it to them.
        if (own && _throwRole >= 0)
            for (int role = 0; role <= LastRole; role++)
                if (_fielderHere[role] && Flat(_fielderAt[role], _intentTo) <= best + 0.5f) _throwRole = -1;
        if (own) _throwNobody = _throwRole < 0;
        else if (_throwRole < 0) _throwRole = passing;
    }

    // The receiver of a throw in the air stays where it is going when the throw comes within
    // its reach there (on its bag for a force); otherwise it steps to the nearest point of the
    // throw's path.
    private void PlanReceive(int role)
    {
        _ReadPath();
        int n = _pathCount;
        Vector3[] path = _path;
        if (n <= 0 || path == null) return;
        if (n > AiGameSourceBehaviour.PathCapacity) n = AiGameSourceBehaviour.PathCapacity;
        Vector3 to = RoleDestination(role);
        float top = _pathGround + catchShoulder + catchRadius;
        bool found = false;
        float best = 0f;
        float nearX = 0f;
        float nearZ = 0f;
        // The nearest point of the path's segments (the samples of a fast throw are metres apart).
        for (int i = 0; i + 2 < n; i += 2)
        {
            Vector3 a = path[i];
            Vector3 b = path[i + 2];
            if (a.y > top && b.y > top) continue;
            float ax = to.x - a.x;
            float az = to.z - a.z;
            float bx = b.x - a.x;
            float bz = b.z - a.z;
            float length = bx * bx + bz * bz;
            float t = length > 0.0001f ? Mathf.Clamp01((ax * bx + az * bz) / length) : 0f;
            float x = ax - bx * t;
            float z = az - bz * t;
            float gap = x * x + z * z;
            if (found && gap >= best) continue;
            found = true;
            best = gap;
            nearX = a.x + bx * t;
            nearZ = a.z + bz * t;
        }
        float reach = catchRadius * 0.6f;
        if (!found || best <= reach * reach) return;
        _chaseRole = role;
        _wantKind[role] = AiPlanRules.KindField;
        _wantArg[role] = 0;
        _wantTo[role] = new Vector3(nearX, to.y, nearZ);
        _wantDelay[role] = 0f;
    }

    private void ClearAttempts()
    {
        _attemptPlay = false;
        for (int role = AiPlanRules.Role1B; role <= AiPlanRules.RoleSS; role++)
        {
            _attemptOn[role] = false;
            _attemptDone[role] = false;
        }
    }

    // Every free fielder whose plan covers a base keeps it; the bases kept, as bits.
    private int KeepCovers(int busy)
    {
        int kept = 0;
        for (int role = FirstRole; role <= LastRole; role++)
        {
            int packed = _rows[role - FirstRole];
            if (role == busy || _roleSlot[role] < 0 || _wantKind[role] != AiPlanRules.KindStation || AiPlanRules.RowSlot(packed) != _roleSlot[role] || AiPlanRules.RowKind(packed) != AiPlanRules.KindCover) continue;
            int covered = AiPlanRules.RowArg(packed);
            if ((kept & (1 << covered)) != 0) continue;
            _wantKind[role] = AiPlanRules.KindCover;
            _wantArg[role] = covered;
            _wantTo[role] = BasePoint(covered);
            kept |= 1 << covered;
        }
        return kept;
    }

    // A batted ball that stays within reach height and passes an infielder who is not going for
    // it, no more than attemptRange beyond where it can get in time: it steps to the nearest
    // point of the path all the same, and catches the ball if it does come within reach. One
    // infielder on each side of the ball at most; over once the ball has passed that point.
    // After PlanChase (its path, run table and reaction time).
    private void PlanAttempts(double now)
    {
        int n = _pathCount;
        Vector3[] path = _path;
        if (n <= 0 || path == null) return;
        if (n > AiGameSourceBehaviour.PathCapacity) n = AiGameSourceBehaviour.PathCapacity;
        float vx = _ballVelocity.x;
        float vz = _ballVelocity.z;
        float top = _pathGround + catchShoulder + catchRadius;
        float range = attemptRange;
        int sides = 0;
        float soonest = -1f;
        double reacted = AiPlanRules.Add(now, _react);
        for (int role = AiPlanRules.Role1B; role <= AiPlanRules.RoleSS; role++)
        {
            if (!_attemptOn[role]) continue;
            float left = (float)AiPlanRules.Delta(now, _attemptUntil[role]);
            if (_roleSlot[role] < 0 || role == _chaseRole || left <= 0f)
            {
                _attemptOn[role] = false;
                continue;
            }
            sides |= _attemptSide[role];
            if (soonest < 0f || left < soonest) soonest = left;
        }
        if (range > 0f && vx * vx + vz * vz >= 1f)
        {
            int leftRole = -1;
            int rightRole = -1;
            float leftShort = 0f;
            float rightShort = 0f;
            int leftIndex = 0;
            int rightIndex = 0;
            for (int role = AiPlanRules.Role1B; role <= AiPlanRules.RoleSS; role++)
            {
                if (_roleSlot[role] < 0 || role == _chaseRole || _attemptOn[role] || _attemptDone[role]) continue;
                Vector3 feet = RoleFeet(role, reacted);
                int nearIndex = -1;
                float near = 0f;
                for (int i = 0; i < n; i += 2)
                {
                    Vector3 p = path[i];
                    if (p.y > top) break;
                    float x = p.x - feet.x;
                    float z = p.z - feet.z;
                    float gap = x * x + z * z;
                    if (nearIndex >= 0 && gap >= near) continue;
                    near = gap;
                    nearIndex = i;
                }
                // Index 0 is the ball itself: it is already level with the fielder, or past.
                if (nearIndex < 2) continue;
                float shortBy = Mathf.Sqrt(near) - _runTable[nearIndex];
                if (shortBy <= 0f || shortBy > range) continue;
                Vector3 at = path[nearIndex];
                bool onLeft = (feet.x - at.x) * vz - (feet.z - at.z) * vx < 0f;
                if (onLeft)
                {
                    if (leftRole >= 0 && shortBy >= leftShort) continue;
                    leftRole = role;
                    leftShort = shortBy;
                    leftIndex = nearIndex;
                }
                else
                {
                    if (rightRole >= 0 && shortBy >= rightShort) continue;
                    rightRole = role;
                    rightShort = shortBy;
                    rightIndex = nearIndex;
                }
            }
            for (int side = 1; side <= 2; side++)
            {
                int role = side == 1 ? leftRole : rightRole;
                if (role < 0 || (sides & side) != 0) continue;
                int index = side == 1 ? leftIndex : rightIndex;
                float seconds = index * AiGameSourceBehaviour.PathStep;
                _attemptOn[role] = true;
                _attemptDone[role] = true;
                _attemptSide[role] = side;
                _attemptTo[role] = path[index];
                _attemptUntil[role] = AiPlanRules.Add(now, seconds);
                _attemptPlay = true;
                if (soonest < 0f || seconds < soonest) soonest = seconds;
            }
        }
        for (int role = AiPlanRules.Role1B; role <= AiPlanRules.RoleSS; role++)
        {
            if (!_attemptOn[role]) continue;
            _wantKind[role] = AiPlanRules.KindField;
            _wantArg[role] = 0;
            _wantTo[role] = _attemptTo[role];
            _wantDelay[role] = _react;
        }
        if (soonest >= 0f) WantTick(soonest + 0.05f);
    }

    // only: the one role that may go (the receiver of a throw now on the ground), or -1.
    private void PlanChase(double now, int only)
    {
        float speed = _ballVelocity.magnitude;
        if (speed >= 1f) _looseSlow = false;
        else if (!_looseSlow)
        {
            _looseSlow = true;
            _looseSlowSince = now;
        }
        _ReadPath();
        int n = _pathCount;
        Vector3[] path = _path;
        if (n <= 0 || path == null)
        {
            _chaseRole = -1;
            return;
        }
        if (n > AiGameSourceBehaviour.PathCapacity) n = AiGameSourceBehaviour.PathCapacity;
        float react = _reacting ? (float)AiPlanRules.Delta(now, _reactUntil) : 0f;
        if (react <= 0f)
        {
            react = 0f;
            _reacting = false;
        }
        _react = react;
        // The catcher and the outfielders start later (their own times after the hit): their
        // distances are the table's, that many samples on.
        float catcherReact = react;
        float outfieldReact = react;
        if (_battedKnown && _ballState == AiGameSourceBehaviour.BallBatted)
        {
            float since = (float)AiPlanRules.Delta(_battedAt, now);
            catcherReact = Mathf.Max(react, catcherReactionSeconds - since);
            outfieldReact = Mathf.Max(react, outfieldReactionSeconds - since);
        }
        int catcherShift = Mathf.Max(0, Mathf.CeilToInt((catcherReact - react) / AiGameSourceBehaviour.PathStep - 0.001f));
        int outfieldShift = Mathf.Max(0, Mathf.CeilToInt((outfieldReact - react) / AiGameSourceBehaviour.PathStep - 0.001f));
        // Where each fielder starts from: until its reaction time is over it goes on with the
        // run it is on (CommitWants).
        double reacted = AiPlanRules.Add(now, react);
        double catcherReacted = AiPlanRules.Add(now, catcherReact);
        double outfieldReacted = AiPlanRules.Add(now, outfieldReact);
        float top = _pathGround + catchShoulder + catchRadius;
        float reach = catchRadius * 0.6f;
        // Distance covered (reach included) by each path time, the same for every fielder.
        for (int i = 0; i < n; i++)
            _runTable[i] = reach + AiPlanRules.RunDistance(i * AiGameSourceBehaviour.PathStep - react, maximumSpeed, acceleration, initialSpeed);
        int bestRole = -1;
        int bestIndex = n;
        int keptIndex = n;
        // Fielders who meet the ball at the same sample (a fly several can get under in time):
        // the one nearest to that point goes.
        float bestGap = 0f;
        if (only >= 0 && _chaseRole != only) _chaseRole = -1;
        for (int role = FirstRole; role <= LastRole; role++)
        {
            int slot = _roleSlot[role];
            if (slot < 0 || (only >= 0 && role != only)) continue;
            bool outfielder = role >= AiPlanRules.RoleLF;
            Vector3 feet = RoleFeet(role, role == AiPlanRules.RoleC ? catcherReacted : outfielder ? outfieldReacted : reacted);
            int limit = role == _chaseRole || bestIndex >= n ? n : bestIndex + 1;
            int shift = role == AiPlanRules.RoleC ? catcherShift : outfielder ? outfieldShift : 0;
            for (int i = 0; i < limit; i += 2)
            {
                Vector3 p = path[i];
                if (p.y > top) continue;
                float x = p.x - feet.x;
                float z = p.z - feet.z;
                float covered = i >= shift ? _runTable[i - shift] : reach;
                float gap = x * x + z * z;
                if (gap > covered * covered) continue;
                if (role == _chaseRole) keptIndex = i;
                if (i < bestIndex || (i == bestIndex && gap < bestGap))
                {
                    bestIndex = i;
                    bestRole = role;
                    bestGap = gap;
                }
                break;
            }
        }
        // The fielder already going keeps the ball unless another is clearly earlier.
        if (_chaseRole >= 0 && _roleSlot[_chaseRole] >= 0 && keptIndex < n && keptIndex <= bestIndex + 6)
        {
            bestRole = _chaseRole;
            bestIndex = keptIndex;
        }
        if (bestRole < 0)
        {
            // Nobody meets it on the predicted path: the nearest goes to where the path ends.
            bestIndex = n - 1;
            float nearest = 0f;
            for (int role = FirstRole; role <= LastRole; role++)
            {
                int slot = _roleSlot[role];
                if (slot < 0 || (only >= 0 && role != only)) continue;
                float d = Flat(RoleFeet(role, now), path[bestIndex]);
                if (bestRole >= 0 && d >= nearest) continue;
                nearest = d;
                bestRole = role;
            }
        }
        _playAt = path[bestIndex];
        // A fly met before it lands: the fielder waits where it has come down to the shoulder, as
        // far on as it gets in time (at the top of its reach the ball may pass over it).
        bool inAir = _ballState == AiGameSourceBehaviour.BallBatted && !_ballGrounded;
        bool fly = bestRole >= 0 && inAir && AiPlanRules.MetInAir(path, bestIndex, _pathGround, top);
        if (fly)
        {
            float low = _pathGround + catchShoulder;
            int drop = AiPlanRules.DropIndex(path, bestIndex, n, low, top);
            if (drop > bestIndex)
            {
                bool outfielder = bestRole >= AiPlanRules.RoleLF;
                Vector3 feet = RoleFeet(bestRole, bestRole == AiPlanRules.RoleC ? catcherReacted : outfielder ? outfieldReacted : reacted);
                int shift = bestRole == AiPlanRules.RoleC ? catcherShift : outfielder ? outfieldShift : 0;
                while (drop > bestIndex)
                {
                    float covered = drop >= shift ? _runTable[drop - shift] : reach;
                    if (Flat(path[drop], feet) <= covered) break;
                    drop--;
                }
            }
            bestIndex = drop;
            _playAt = AiPlanRules.PointAtHeight(path, drop, low);
        }
        // A player of the defense who gets there no later takes it, unless the ball has lain
        // still for a while (nobody is coming). A fly an AI can catch is left only to a player who
        // has yieldSeconds to spare or is under it already, and then until they would be too late.
        bool yielded = inAir && _yieldSerial == _ballSerial;
        if (bestRole >= 0 && !(fly && _takenSerial == _ballSerial) && !(_looseSlow && AiPlanRules.Delta(_looseSlowSince, now) > 3.0))
        {
            int spare = fly && !yielded ? Mathf.CeilToInt(yieldSeconds / AiGameSourceBehaviour.PathStep - 0.001f) : 0;
            int player = PlayerMeetsBy(path, fly ? bestIndex & 1 : 0, bestIndex, top, spare);
            if (player >= 0)
            {
                bestRole = -1;
                if (inAir && (fly || AiPlanRules.MetInAir(path, _meetIndex, _pathGround, top)))
                {
                    _yieldRole = player;
                    _yieldSerial = _ballSerial;
                    if (!fly) _playAt = path[_meetIndex];
                    WantTick(yieldCheckSeconds);
                }
            }
        }
        if (fly && bestRole >= 0) _takenSerial = _ballSerial;
        if (_ballState == AiGameSourceBehaviour.BallBatted) NoteChase(bestRole, bestIndex * AiGameSourceBehaviour.PathStep, react, yielded && _yieldRole < 0);
        if (yielded && _yieldRole < 0) _yieldSerial = -1;
        _chaseRole = bestRole;
        if (bestRole >= 0)
        {
            _wantKind[bestRole] = AiPlanRules.KindField;
            _wantTo[bestRole] = _playAt;
            _wantDelay[bestRole] = bestRole == AiPlanRules.RoleC ? catcherReact : bestRole >= AiPlanRules.RoleLF ? outfieldReact : react;
        }
        // A fly an AI goes for is known until it lands; a ball on the ground is planned again as it goes.
        if (_ballGrounded || bestIndex >= n - 2) WantTick(replanSeconds);
    }

    // The role of a player of the defense who reaches the path between the samples `first` and
    // `index`, by the same running model, `spare` samples before the ball (one within reach of the
    // path without running always does); -1: none. The sample goes to _meetIndex.
    private int PlayerMeetsBy(Vector3[] path, int first, int index, float top, int spare)
    {
        for (int role = 0; role <= LastRole; role++)
        {
            if (!_fielderHere[role]) continue;
            Vector3 feet = _fielderAt[role];
            for (int i = first; i <= index; i += 2)
            {
                Vector3 p = path[i];
                if (p.y > top) continue;
                float x = p.x - feet.x;
                float z = p.z - feet.z;
                float covered = _runTable[i >= spare ? i - spare : 0];
                if (x * x + z * z > covered * covered) continue;
                _meetIndex = i;
                return role;
            }
        }
        return -1;
    }

    // ---- Bases ----

    // busy: the role that fields or holds the ball; ball: where the ball is played; kept: the
    // bases (bit = base) that already have their fielder.
    private void PlanCovers(int busy, Vector3 ball, int kept, double now)
    {
        Vector3 home = BasePoint(AiPlanRules.BaseHome);
        Vector3 across = BasePoint(AiPlanRules.Base1) - BasePoint(AiPlanRules.Base3);
        bool left = Vector3.Dot(ball - home, across) < 0f;
        if ((kept & (1 << AiPlanRules.Base1)) == 0) Cover(AiPlanRules.Base1, AiPlanRules.Role1B, AiPlanRules.Role2B, busy);
        if ((kept & (1 << AiPlanRules.Base2)) == 0) Cover(AiPlanRules.Base2, left ? AiPlanRules.Role2B : AiPlanRules.RoleSS, left ? AiPlanRules.RoleSS : AiPlanRules.Role2B, busy);
        if ((kept & (1 << AiPlanRules.Base3)) == 0) Cover(AiPlanRules.Base3, AiPlanRules.Role3B, AiPlanRules.RoleSS, busy);
        // Home only when a runner can score (one on second or third, or past second), and not
        // before catcherCoverSeconds after the hit: the catcher stays out of the batter's way.
        if ((kept & (1 << AiPlanRules.BaseHome)) != 0) return;
        bool scoring = false;
        for (int i = 0; i < viewRunnerCount && i < 4; i++) if (viewRunnerBase[i] >= AiPlanRules.Base2 && viewRunnerBase[i] <= AiPlanRules.Base3) scoring = true;
        if (!scoring) return;
        float early = _battedKnown ? catcherCoverSeconds - (float)AiPlanRules.Delta(_battedAt, now) : 0f;
        if (early > 0f)
        {
            WantTick(early + 0.02f);
            return;
        }
        Cover(AiPlanRules.BaseHome, AiPlanRules.RoleC, -1, busy);
    }

    // Waiting for the pitch, and after a pitch without contact: the AI fielder of each base a
    // runner holds stands on the bag (first: 1B; third: 3B; second: the second baseman for a
    // right-handed batter, the shortstop for a left-handed one, the second baseman when the
    // batter's side is not known). No stand-in for a player in that role; the catcher stays.
    private void PlanHolds(int busy)
    {
        for (int i = 0; i < viewRunnerCount && i < 4; i++)
        {
            int on = viewRunnerBase[i];
            if (on < AiPlanRules.Base1 || on > AiPlanRules.Base3) continue;
            int role = on == AiPlanRules.Base1 ? AiPlanRules.Role1B : on == AiPlanRules.Base3 ? AiPlanRules.Role3B : AiPlanRules.Role2B;
            if (on == AiPlanRules.Base2 && BatterLeftHanded()) role = AiPlanRules.RoleSS;
            if (role == busy || _roleSlot[role] < 0 || _wantKind[role] != AiPlanRules.KindStation) continue;
            _wantKind[role] = AiPlanRules.KindCover;
            _wantArg[role] = on;
            _wantTo[role] = BasePoint(on);
        }
    }

    // The batter stands in the box on the first base side of the plate (within 3 m of it, at
    // least 0.2 m off its centre line).
    private bool BatterLeftHanded()
    {
        if (!_batterHere) return false;
        Vector3 home = BasePoint(AiPlanRules.BaseHome);
        if (Flat(_batterAt, home) > 3f) return false;
        Vector3 across = BasePoint(AiPlanRules.Base1) - BasePoint(AiPlanRules.Base3);
        across.y = 0f;
        if (across.sqrMagnitude < 0.0001f) return false;
        return Vector3.Dot(_batterAt - home, across.normalized) > 0.2f;
    }

    // The base's own fielder covers it; when that one plays the ball, or nobody fields there,
    // the second does. A player in the first role is left to cover it themselves.
    private void Cover(int baseIndex, int first, int second, int busy)
    {
        int role = -1;
        if (first != busy && _roleSlot[first] >= 0 && _wantKind[first] == AiPlanRules.KindStation) role = first;
        else if (first != busy && viewFielders[first] > 0 && viewFielders[first] < AiPlanRules.ActorBase) return;
        else if (second >= 0 && second != busy && _roleSlot[second] >= 0 && _wantKind[second] == AiPlanRules.KindStation) role = second;
        if (role < 0) return;
        _wantKind[role] = AiPlanRules.KindCover;
        _wantArg[role] = baseIndex;
        _wantTo[role] = BasePoint(baseIndex);
    }

    // Seconds until somebody other than `holderRole` can take a throw at the base: an AI that
    // covers it, or a player of the defense standing there. NoReceiver when nobody will.
    private float ReceiverDelay(int baseIndex, int holderRole, double now)
    {
        Vector3 point = BasePoint(baseIndex);
        float best = NoReceiver;
        for (int role = 0; role <= LastRole; role++)
        {
            if (role == holderRole) continue;
            int slot = _roleSlot[role];
            float delay = NoReceiver;
            if (slot >= 0)
            {
                if (_wantKind[role] == AiPlanRules.KindCover && _wantArg[role] == baseIndex)
                    delay = AiPlanRules.RunTime(Flat(RoleFeet(role, now), point) - 0.5f, maximumSpeed, acceleration, initialSpeed);
            }
            else if (_fielderHere[role] && Flat(_fielderAt[role], point) <= receiverRadius) delay = 0f;
            if (delay < best) best = delay;
        }
        return best;
    }

    // ---- Relays and back-ups ----

    // A ball played in the outfield, more than relayDistance from the base a throw is expected at
    // (second with nobody on beyond the batter-runner, third with the lead runner on first, else
    // home): the middle infielder who does not cover second goes to the middle of that line, no
    // farther than relayMaxLeg from the ball, when no base needs it (after PlanCovers).
    private void PlanRelay(int busy, Vector3 ball)
    {
        if (!(relayDistance > 0f) || Flat(ball, StationPoint(AiPlanRules.RoleP)) <= infieldRadius) return;
        int lead = 0;
        for (int i = 0; i < viewRunnerCount && i < 4; i++)
        {
            int on = viewRunnerBase[i];
            if (on > lead && on <= 3) lead = on;
        }
        int targetBase = lead == 0 ? AiPlanRules.Base2 : lead == 1 ? AiPlanRules.Base3 : AiPlanRules.BaseHome;
        Vector3 target = BasePoint(targetBase);
        float span = Flat(ball, target);
        if (span <= relayDistance) return;
        Vector3 home = BasePoint(AiPlanRules.BaseHome);
        Vector3 across = BasePoint(AiPlanRules.Base1) - BasePoint(AiPlanRules.Base3);
        int role = Vector3.Dot(ball - home, across) < 0f ? AiPlanRules.RoleSS : AiPlanRules.Role2B;
        if (role == busy || _roleSlot[role] < 0 || _wantKind[role] != AiPlanRules.KindStation) return;
        _wantKind[role] = AiPlanRules.KindRelay;
        _wantArg[role] = targetBase;
        float k = Mathf.Min(0.5f, relayMaxLeg / span);
        _wantTo[role] = new Vector3(ball.x + (target.x - ball.x) * k, target.y, ball.z + (target.z - ball.z) * k);
        _relayRole = role;
    }

    // The free AI fielder of first..last nearest to a point (-1: none).
    private int NearestFree(Vector3 point, int first, int last, int busy, double now)
    {
        int best = -1;
        float nearest = 0f;
        for (int role = first; role <= last; role++)
        {
            if (role == busy || _roleSlot[role] < 0 || _wantKind[role] != AiPlanRules.KindStation) continue;
            float d = Flat(RoleFeet(role, now), point);
            if (best >= 0 && d >= nearest) continue;
            nearest = d;
            best = role;
        }
        return best;
    }

    // Behind a ball played in the outfield (one left to a player: beyond the infield), and behind the base an AI holder throws to. After
    // the covers and the holder's choice: only fielders with nothing else to do go.
    private void PlanBackups(int busy, Vector3 ball, bool holds, double now)
    {
        float behind = backupDistance;
        if (!(behind > 0f)) return;
        Vector3 home = BasePoint(AiPlanRules.BaseHome);
        float depth = Flat(ball, home);
        if (depth > backupFrom || (_yieldRole >= 0 && Flat(ball, StationPoint(AiPlanRules.RoleP)) > infieldRadius))
        {
            int role = NearestFree(ball, AiPlanRules.RoleLF, AiPlanRules.RoleRF, busy, now);
            if (role >= 0)
            {
                float k = behind / depth;
                _wantKind[role] = AiPlanRules.KindBackup;
                _wantArg[role] = AiPlanRules.NoBase;
                _wantTo[role] = new Vector3(ball.x + (ball.x - home.x) * k, home.y, ball.z + (ball.z - home.z) * k);
            }
        }
        int to = _optionArg;
        if (!holds || _optionKind != AiPlanRules.KindThrow || to < AiPlanRules.Base1 || to > AiPlanRules.Base3) return;
        Vector3 point = BasePoint(to);
        float length = Flat(point, ball);
        if (length < 1f) return;
        float along = behind / length;
        Vector3 spot = new Vector3(point.x + (point.x - ball.x) * along, point.y, point.z + (point.z - ball.z) * along);
        int back = NearestFree(spot, AiPlanRules.Role1B, AiPlanRules.RoleRF, busy, now);
        if (back < 0) return;
        _wantKind[back] = AiPlanRules.KindBackup;
        _wantArg[back] = to;
        _wantTo[back] = spot;
    }

    // While a throw is in the air the relay man and the back-ups stay where they are going.
    private void KeepSupport()
    {
        for (int role = FirstRole; role <= LastRole; role++)
        {
            int packed = _rows[role - FirstRole];
            int kind = AiPlanRules.RowKind(packed);
            if (_roleSlot[role] < 0 || AiPlanRules.RowSlot(packed) != _roleSlot[role] || (kind != AiPlanRules.KindRelay && kind != AiPlanRules.KindBackup)) continue;
            _wantKind[role] = kind;
            _wantArg[role] = AiPlanRules.RowArg(packed);
            _wantTo[role] = RoleDestination(role);
        }
    }

    // ---- Retouch after a caught fly ----

    // A batted ball caught before it touched the ground: every player runner off their base at
    // this decision has to retouch, until they are back at it.
    private void NoteRetouch(int state)
    {
        bool caught = state == AiGameSourceBehaviour.BallHeld && _flyOpen;
        _flyOpen = state == AiGameSourceBehaviour.BallBatted && !_ballGrounded;
        bool keep = state == AiGameSourceBehaviour.BallHeld || state == AiGameSourceBehaviour.BallLoose;
        for (int i = 0; i < 4; i++)
        {
            int on = i < viewRunnerCount ? viewRunnerBase[i] : 0;
            bool off = on >= 1 && on <= 3 && _runnerHere[i] && Flat(_runnerAt[i], BasePoint(on)) > 1f;
            if (caught) _retouch[i] = off;
            else if (!keep || !off) _retouch[i] = false;
        }
    }

    // ---- Tags ----

    // The longest display delay a runner's position is read ahead by, in seconds.
    private const float MaxTagDelay = 0.5f;

    // Whether runner i came within reach of the holder's feet just now: one tag per contact.
    private bool TagTouch(int i, Vector3 feet, Vector3 at)
    {
        float x = at.x - feet.x;
        float z = at.z - feet.z;
        float gap = x * x + z * z;
        float reach = tagReach;
        if (_tagTouching[i])
        {
            float free = reach + 0.1f;
            if (gap > free * free) _tagTouching[i] = false;
            return false;
        }
        float up = at.y - feet.y;
        if (gap > reach * reach || up < -2f || up > 2f) return false;
        _tagTouching[i] = true;
        return true;
    }

    // Whether the holder tags runner i now (shown: where this client shows the runner, with the
    // velocity it shows and the runner's display delay in seconds, 0 when not known).
    // The engine judges a tag at the time it is made, so the AI tags where the runner really is
    // by now (AiPlanRules.Ahead), and not before it has held the ball for tagWaitSeconds: a
    // runner in reach when the wait ends is tagged then.
    private bool TagDue(int i, Vector3 feet, Vector3 shown, Vector3 velocity, float delay, double now)
    {
        if (AiPlanRules.Delta(_holdSince, now) < tagWaitSeconds) return false;
        return TagTouch(i, feet, AiPlanRules.Ahead(shown, velocity, delay));
    }

    // The tag check runs every frame while an AI holds the ball and a player runs the bases.
    private void ArmTags(bool holds)
    {
        bool arm = false;
        if (holds && tagReach > 0f)
            for (int i = 0; i < viewRunnerCount && i < 4; i++) if (viewRunnerPlayer[i] > 0) arm = true;
        _tagArmed = arm;
        if (!arm)
        {
            for (int i = 0; i < 4; i++) _tagTouching[i] = false;
            return;
        }
        if (_tagQueued) return;
        _tagQueued = true;
        SendCustomEventDelayedFrames(nameof(_TagTick), 1);
    }

#if VVBC_PROFILING
    public void _TagTick()
    {
        double vvbcStart = VvbcBegin(true);
        VvbcBodyU_TagTick();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_TagTick()
#else
    public void _TagTick()
#endif
    {
        _tagQueued = false;
        int slot = _holderSlot;
        if (!_tagArmed || slot < 0 || !IsHost())
        {
            _tagArmed = false;
            return;
        }
        Vector3 feet = actorFeet[slot];
        double now = Networking.GetServerTimeInSeconds();
        float real = Time.realtimeSinceStartup;
        _tagIndex = -1;
        for (int i = 0; i < viewRunnerCount && i < 4 && _tagIndex < 0; i++)
        {
            int id = viewRunnerPlayer[i];
            // A forced runner is put out at the base, not by a tag.
            if (id <= 0 || viewRunnerForced[i]) continue;
            VRCPlayerApi api = VRCPlayerApi.GetPlayerById(id);
            if (!Utilities.IsValid(api)) continue;
            Vector3 at = api.GetPosition();
            // The runner's display delay on this client; not known (0) outside 0 to 2 s, and no
            // more than MaxTagDelay is read ahead.
            float delay = real - Networking.SimulationTime(api);
            if (delay < 0f || delay > 2f) delay = 0f;
            else if (delay > MaxTagDelay) delay = MaxTagDelay;
            if (!TagDue(i, feet, at, api.GetVelocity(), delay, now)) continue;
            at = AiPlanRules.Ahead(at, api.GetVelocity(), delay);
            _tagIndex = i;
            _tagAt = new Vector3((at.x + feet.x) * 0.5f, feet.y + 1f, (at.z + feet.z) * 0.5f);
        }
        _tagQueued = true;
        SendCustomEventDelayedFrames(nameof(_TagTick), 1);
        if (_tagIndex >= 0) _SubmitTag();
    }

    // The tag in _tagIndex / _tagAt. Public and on its own: the call into the source runs other code.
    public void _SubmitTag()
    {
        int i = _tagIndex;
        if (source == null || i < 0 || i >= 4 || _holderSlot < 0) return;
        source.tagActor = AiPlanRules.ActorId(_holderSlot);
        source.tagTarget = viewRunnerPlayer[i];
        source.tagPosition = _tagAt;
        source.tagRetry = false;
        source.TagRunner();
        if (source.tagRetry) _tagTouching[i] = false;
        else tags++;
    }

    // ---- The AI that holds the ball ----

    private void PlanHolder(int role, double now)
    {
        int slot = _roleSlot[role];
        if (_holderSlot != slot)
        {
            _holderSlot = slot;
            _holdSince = now;
            for (int i = 0; i < 4; i++) _tagTouching[i] = false;
        }
        Vector3 feet = RoleFeet(role, now);
        float held = (float)AiPlanRules.Delta(_holdSince, now);
        ChooseOption(role, feet, Mathf.Max(0f, transferSeconds - held), now);
        // A play, and the way in from the outfield, leave after the transfer time. The ball goes
        // back to the pitcher (or is dropped) after the return time; in a match no sooner than
        // playReturnSeconds after it could first go back (a taken pitch too: the pitcher is still
        // in the follow-through right after it), counted again when the pitcher left the mound.
        bool back = !_optionPlay && _optionArg == AiPlanRules.ThrowToPitcher;
        float wait = transferSeconds - held;
        if (back)
        {
            wait = returnSeconds - held;
            if (_optionKind == AiPlanRules.KindHold) _returnReady = false;
            else if (!viewPractice)
            {
                if (!_returnReady)
                {
                    _returnReady = true;
                    _returnReadyAt = now;
                }
                wait = Mathf.Max(wait, playReturnSeconds - (float)AiPlanRules.Delta(_returnReadyAt, now));
            }
        }
        else _returnReady = false;
        if (_optionKind == AiPlanRules.KindThrow && _relayRole >= 0 && _relayRole != role)
        {
            Vector3 relayAt = _wantTo[_relayRole];
            float direct = Flat(feet, _optionTo);
            float leg = Flat(feet, relayAt);
            float flight = leg / (AiPlanRules.ThrowSpeed(leg, throwNearDistance, throwFarDistance, throwSlowKmh, throwFastKmh) * 0.92f);
            float arrive = AiPlanRules.RunTime(Flat(RoleFeet(_relayRole, now), relayAt) - 0.5f, maximumSpeed, acceleration, initialSpeed);
            if (back)
            {
                // Practice (and a match with nobody to throw in to): the long way back to the
                // pitcher goes by the relay man when that shortens it and he is there before the ball.
                if (direct > PracticeRelayThrow && leg > 10f && Flat(relayAt, _optionTo) < direct - 10f && arrive <= Mathf.Max(0f, wait) + flight)
                {
                    _optionTo = relayAt + Vector3.up * throwHeight;
                    _optionArg = AiPlanRules.ThrowToRole + _relayRole;
                }
            }
            else if (Flat(feet, StationPoint(AiPlanRules.RoleP)) > infieldRadius)
            {
                // From the outfield: to the relay man unless an out is in time at a base within
                // relayDistance and the ball was not caught deep. The throw waits until he is
                // there before the ball, relayWaitSeconds after the catch at most; then it goes
                // straight to the base.
                bool deep = role >= AiPlanRules.RoleLF && Flat(feet, BasePoint(AiPlanRules.BaseHome)) >= Flat(StationPoint(role), BasePoint(AiPlanRules.BaseHome)) + relayDeep;
                if (!_optionPlay || direct > relayDistance || deep)
                {
                    float relayWait = Mathf.Max(wait, arrive - flight);
                    if (_optionOpen || held + relayWait <= relayWaitSeconds + 0.001f)
                    {
                        _optionTo = relayAt + Vector3.up * throwHeight;
                        _optionArg = AiPlanRules.ThrowToRole + _relayRole;
                        wait = relayWait;
                    }
                    else wait = Mathf.Max(wait, relayWaitSeconds - held);
                }
            }
        }
        _wantKind[role] = AiPlanRules.KindHold;
        _wantArg[role] = _optionPlay ? 0 : AiPlanRules.HoldForPitcher;
        _wantTo[role] = feet;
        if (_optionKind == AiPlanRules.KindCarry || _optionKind == AiPlanRules.KindChase)
        {
            _wantKind[role] = _optionKind;
            _wantArg[role] = _optionArg;
            _wantTo[role] = _optionTo;
            WantTick(replanSeconds);
            return;
        }
        if (_optionKind == AiPlanRules.KindHold)
        {
            WantTick(_optionPlay ? replanSeconds : 1f);
            return;
        }
        if (wait > 0.005f)
        {
            if (_optionKind == AiPlanRules.KindThrow)
            {
                _wantKind[role] = AiPlanRules.KindThrow;
                _wantArg[role] = _optionArg;
                _wantAction[role] = true;
                _wantDelay[role] = wait;
            }
            WantTick(wait);
            return;
        }
        _execSlot = slot;
        _execFeet = feet;
        _execTarget = _optionTo;
        _execDrop = _optionKind == OptionDrop;
        _execNow = now;
        _ExecuteRelease();
    }

    // Runner i's speed for an arrival time: at top speed from the start (runnerSpeed times their
    // Max Speed perk factor), which errs on the runner's side.
    private float RunnerSpeedOf(int i)
    {
        float factor = viewRunnerSpeedFactor[i];
        return Mathf.Max(0.1f, runnerSpeed * (factor > 0f ? factor : 1f));
    }

    // What the holder does: _optionKind (KindThrow, KindCarry, KindChase, KindHold or
    // OptionDrop), its base, runner or ThrowToPitcher in _optionArg, the point in _optionTo, and
    // whether an out is played for (_optionPlay). Forces and the bases of runners who have to
    // retouch first: with two outs the surest, else the lead runner's when it can be made, else
    // the surest; then the lead player runner who is off their base (a tag play); then the ball
    // goes back to the pitcher.
    private void ChooseOption(int holderRole, Vector3 feet, float wait, double now)
    {
        int best = -1;
        float bestMargin = 0f;
        bool bestCarry = false;
        int bestBase = 0;
        int lead = -1;
        int leadBase = 0;
        bool leadCarry = false;
        int tag = -1;
        int tagFrom = -1;
        for (int i = 0; i < viewRunnerCount && i < 4; i++)
        {
            int from = viewRunnerBase[i];
            if (from < 0 || from > 3) continue;
            bool forced = viewRunnerForced[i];
            // A runner who has to retouch is played at the base they left.
            bool back = !forced && _retouch[i];
            int target = back ? from : from + 1;
            Vector3 point = BasePoint(target & 3);
            float runnerDistance = Flat(BasePoint(from), point);
            bool advancing = false;
            if (_runnerHere[i])
            {
                Vector3 at = _runnerAt[i];
                runnerDistance = Flat(at, point);
                advancing = Flat(at, BasePoint(from)) > receiverRadius;
            }
            if (!forced && !back)
            {
                if (advancing && from > tagFrom)
                {
                    tag = i;
                    tagFrom = from;
                }
                continue;
            }
            float runnerTime = runnerDistance / RunnerSpeedOf(i);
            float distance = Flat(feet, point);
            float carryTime = AiPlanRules.RunTime(distance - 0.3f, maximumSpeed, acceleration, initialSpeed);
            float receiver = ReceiverDelay(target & 3, holderRole, now);
            float throwTime = receiver >= NoReceiver ? NoReceiver
                : Mathf.Max(receiver, wait + distance / (AiPlanRules.ThrowSpeed(distance, throwNearDistance, throwFarDistance, throwSlowKmh, throwFastKmh) * 0.92f));
            bool carry = carryTime <= throwTime + 0.2f;
            float margin = runnerTime - (carry ? carryTime : throwTime);
            if (best < 0 || margin > bestMargin)
            {
                best = i;
                bestMargin = margin;
                bestCarry = carry;
                bestBase = target;
            }
            if (margin > 0f && target > leadBase)
            {
                lead = i;
                leadBase = target;
                leadCarry = carry;
            }
        }
        int chosen = -1;
        int chosenBase = 0;
        bool chosenCarry = false;
        if (best >= 0 && bestMargin > -0.4f)
        {
            chosen = best;
            chosenBase = bestBase;
            chosenCarry = bestCarry;
            if (viewOuts < 2 && lead >= 0)
            {
                chosen = lead;
                chosenBase = leadBase;
                chosenCarry = leadCarry;
            }
        }
        _optionPlay = true;
        if (chosen >= 0)
        {
            int target = chosenBase & 3;
            _optionKind = chosenCarry ? AiPlanRules.KindCarry : AiPlanRules.KindThrow;
            _optionArg = target;
            _optionTo = chosenCarry ? BasePoint(target) : BasePoint(target) + Vector3.up * throwHeight;
            return;
        }
        if (tag >= 0)
        {
            // The base the runner is heading for: the next when they move toward it, the one
            // behind when they move back, the nearer when they stand.
            Vector3 at = _runnerAt[tag];
            Vector3 velocity = _runnerVelocity[tag];
            Vector3 behind = BasePoint(tagFrom);
            Vector3 next = BasePoint((tagFrom + 1) & 3);
            bool moving = velocity.x * velocity.x + velocity.z * velocity.z >= 1f;
            bool forward = moving ? velocity.x * (next.x - behind.x) + velocity.z * (next.z - behind.z) > 0f : Flat(at, next) < Flat(at, behind);
            int headBase = (forward ? tagFrom + 1 : tagFrom) & 3;
            Vector3 head = forward ? next : behind;
            float runnerTime = Flat(at, head) / RunnerSpeedOf(tag);
            float toHead = Flat(feet, head);
            float gap = Flat(feet, at);
            bool cut = AiPlanRules.RunTime(toHead - 0.3f, maximumSpeed, acceleration, initialSpeed) < runnerTime;
            float receiver = ReceiverDelay(headBase, holderRole, now);
            _optionKind = AiPlanRules.KindChase;
            _optionArg = tag;
            // Where it catches the runner up at full speed (0.3 to 2 s ahead): a point that stays
            // where it is while the runner keeps their course, so the row is not planned anew.
            float dx = at.x - feet.x;
            float dz = at.z - feet.z;
            float dv = dx * velocity.x + dz * velocity.z;
            float faster = maximumSpeed * maximumSpeed - (velocity.x * velocity.x + velocity.z * velocity.z);
            float leadTime = faster > 1f ? (dv + Mathf.Sqrt(dv * dv + faster * gap * gap)) / faster : 2f;
            leadTime = Mathf.Clamp(leadTime, 0.3f, 2f);
            _optionTo = new Vector3(at.x + velocity.x * leadTime, feet.y, at.z + velocity.z * leadTime);
            if (holderRole == AiPlanRules.RoleC)
            {
                // The catcher never runs after a runner: it goes at one within chaseDistance of
                // the plate, waits on the plate for one coming home, throws behind one who can be
                // put out at the base they head for, and otherwise has no play.
                Vector3 plate = BasePoint(AiPlanRules.BaseHome);
                if (Flat(at, plate) <= chaseDistance) return;
                if (headBase == AiPlanRules.BaseHome)
                {
                    bool onPlate = toHead <= 0.5f;
                    _optionKind = onPlate ? AiPlanRules.KindHold : AiPlanRules.KindCarry;
                    _optionArg = onPlate ? 0 : AiPlanRules.BaseHome;
                    _optionTo = onPlate ? feet : plate;
                    return;
                }
                if (receiver < NoReceiver && Mathf.Max(receiver, wait + toHead / (AiPlanRules.ThrowSpeed(toHead, throwNearDistance, throwFarDistance, throwSlowKmh, throwFastKmh) * 0.92f)) <= runnerTime + 0.4f)
                {
                    _optionKind = AiPlanRules.KindThrow;
                    _optionArg = headBase;
                    _optionTo = head + Vector3.up * throwHeight;
                    return;
                }
            }
            else if (gap <= chaseDistance || cut)
            {
                // On the bag the runner is coming to: it waits there and tags.
                if (cut && gap > chaseDistance && moving && toHead <= 0.5f)
                {
                    _optionKind = AiPlanRules.KindHold;
                    _optionArg = 0;
                    _optionTo = feet;
                }
                return;
            }
            // Nobody to throw to: it runs the runner down itself.
            else if (receiver >= NoReceiver) return;
            else
            {
            float throwTime = Mathf.Max(receiver, wait + toHead / (AiPlanRules.ThrowSpeed(toHead, throwNearDistance, throwFarDistance, throwSlowKmh, throwFastKmh) * 0.92f));
            if (throwTime <= runnerTime + 0.4f)
            {
                _optionKind = AiPlanRules.KindThrow;
                _optionArg = headBase;
                _optionTo = head + Vector3.up * throwHeight;
                return;
            }
            // Too late at the heading base: a runner coming forward goes on, so the base after it
            // when somebody receives there (in time for them or not, it stops them there).
            if (forward && headBase != AiPlanRules.BaseHome)
            {
                int farBase = (headBase + 1) & 3;
                Vector3 far = BasePoint(farBase);
                if (Flat(feet, far) > receiverRadius && ReceiverDelay(farBase, holderRole, now) < NoReceiver)
                {
                    _optionKind = AiPlanRules.KindThrow;
                    _optionArg = farBase;
                    _optionTo = far + Vector3.up * throwHeight;
                    return;
                }
            }
            // No play on the runner: the base ahead of them, unless the holder guards it already.
            int aheadBase = (tagFrom + 1) & 3;
            if (Flat(feet, next) > receiverRadius && ReceiverDelay(aheadBase, holderRole, now) < NoReceiver)
            {
                _optionKind = AiPlanRules.KindThrow;
                _optionArg = aheadBase;
                _optionTo = next + Vector3.up * throwHeight;
                return;
            }
            }
        }
        // No play is left. A match, the holder outside the infield: the ball comes in at once, to
        // the base ahead of the lead runner (second with nobody on), where somebody receives; with
        // a relay man out it goes to him (PlanHolder), whoever is on the base.
        _optionPlay = false;
        _optionOpen = false;
        if (!viewPractice && Flat(feet, StationPoint(AiPlanRules.RoleP)) > infieldRadius)
        {
            int leadOn = 0;
            for (int i = 0; i < viewRunnerCount && i < 4; i++)
            {
                int on = viewRunnerBase[i];
                if (on > leadOn && on <= 3) leadOn = on;
            }
            int inBase = leadOn == 0 ? AiPlanRules.Base2 : (leadOn + 1) & 3;
            bool received = ReceiverDelay(inBase, holderRole, now) < NoReceiver;
            if (received || (_relayRole >= 0 && _relayRole != holderRole))
            {
                _optionOpen = !received;
                _optionKind = AiPlanRules.KindThrow;
                _optionArg = inBase;
                _optionTo = BasePoint(inBase) + Vector3.up * throwHeight;
                return;
            }
        }
        // Back to the pitcher on the mound; without one the machine takes it
        // from where it is dropped (practice, or nobody pitches); a pitcher who is away is waited for.
        _optionArg = AiPlanRules.ThrowToPitcher;
        int pitcher = viewFielders[AiPlanRules.RoleP];
        bool pitcherPlays = pitcher > 0 && pitcher < AiPlanRules.ActorBase;
        if (pitcherPlays && _fielderHere[AiPlanRules.RoleP] && Flat(_fielderAt[AiPlanRules.RoleP], StationPoint(AiPlanRules.RoleP)) <= moundRadius)
        {
            _optionKind = AiPlanRules.KindThrow;
            _optionTo = _fielderAt[AiPlanRules.RoleP] + Vector3.up * returnThrowHeight;
            return;
        }
        _optionKind = viewPractice || !pitcherPlays ? OptionDrop : AiPlanRules.KindHold;
        _optionTo = feet;
    }

    // The release decided in _execSlot / _execTarget / _execDrop. Public and on its own: the
    // calls into the source run other code, and nothing else is live here.
    public void _ExecuteRelease()
    {
        releaseRequests++;
        if (source == null || _execSlot < 0 || _execSlot >= AiPlanRules.SlotCount) return;
        Vector3 feet = _execFeet;
        source.throwActor = AiPlanRules.ActorId(_execSlot);
        if (_execDrop)
        {
            source.throwFrom = feet + Vector3.up * 0.3f;
            source.throwVelocity = Vector3.zero;
            source.throwSpin = Vector3.zero;
        }
        else
        {
            Vector3 from = feet + Vector3.up * throwHeight;
            source.throwFrom = from;
            source.throwTarget = _execTarget;
            source.throwSpeed = AiPlanRules.ThrowSpeed(Flat(from, _execTarget), throwNearDistance, throwFarDistance, throwSlowKmh, throwFastKmh);
            source.SolveThrow();
        }
        if (!source.ReleaseBall()) return;
        releases++;
        _releasedNow = true;
        _lastThrower = _execSlot;
        _lastThrowAt = _execNow;
        _intentThrow = !_execDrop;
        _intentTo = _execTarget;
        _holderSlot = -1;
        if (!_execDrop) return;
        source.ReadBall();
        _ignoreSerial = source.ballSerial;
    }
    private double _execNow;

    // ---- The table ----

    // place: everybody stands where they are wanted at once (rows that start where they end).
    private void CommitWants(double now, bool place)
    {
        bool changed = false;
        for (int role = FirstRole; role <= LastRole; role++)
        {
            int r = role - FirstRole;
            int at = r * AiPlanRules.FloatsPerRow;
            int slot = _roleSlot[role];
            int packed = _rows[r];
            if (slot < 0)
            {
                if (packed != 0)
                {
                    _rows[r] = 0;
                    changed = true;
                }
                continue;
            }
            int kind = _wantKind[role];
            int arg = _wantArg[role];
            Vector3 to = _wantTo[role];
            bool placed = AiPlanRules.RowSlot(packed) == slot;
            float oldX = _rowFloats[at + AiPlanRules.FToX] - _rowFloats[at + AiPlanRules.FFromX];
            float oldZ = _rowFloats[at + AiPlanRules.FToZ] - _rowFloats[at + AiPlanRules.FFromZ];
            if (placed && AiPlanRules.RowKind(packed) == kind && AiPlanRules.RowArg(packed) == arg && (!place || Flat(RowFeet(r, now), to) <= 0.05f))
            {
                // Against what was asked for last time (a fence may have cut the row short).
                float dx = to.x - (_sentKnown[r] ? _sentTo[r].x : _rowFloats[at + AiPlanRules.FToX]);
                float dz = to.z - (_sentKnown[r] ? _sentTo[r].z : _rowFloats[at + AiPlanRules.FToZ]);
                // Points that follow the ball or a runner move a little with every decision.
                float tolerance = kind == AiPlanRules.KindField || kind == AiPlanRules.KindChase ? 0.75f
                    : kind == AiPlanRules.KindRelay || kind == AiPlanRules.KindBackup ? 1.5f : 0.05f;
                if (dx * dx + dz * dz <= tolerance * tolerance) continue;
                // A chase whose new point lies ahead on the line the body already runs along, with
                // more than a replan's run left to the old point: the body is on its way there,
                // so the row is not sent again (the tag itself is checked every frame).
                if (kind == AiPlanRules.KindChase)
                {
                    Vector3 here = RowFeet(r, now);
                    float lineX = _rowFloats[at + AiPlanRules.FToX] - here.x;
                    float lineZ = _rowFloats[at + AiPlanRules.FToZ] - here.z;
                    float left = Mathf.Sqrt(lineX * lineX + lineZ * lineZ);
                    if (left > maximumSpeed * replanSeconds * 1.2f)
                    {
                        float aheadX = to.x - here.x;
                        float aheadZ = to.z - here.z;
                        float along = (aheadX * lineX + aheadZ * lineZ) / left;
                        float across = (aheadX * lineZ - aheadZ * lineX) / left;
                        if (along > 0f && across * across <= tolerance * tolerance) continue;
                    }
                }
            }
            // The speed it runs at now on its old row (0: it stands).
            float oldLength = Mathf.Sqrt(oldX * oldX + oldZ * oldZ);
            float running = 0f;
            if (placed && oldLength > 0.01f)
            {
                float elapsed = (float)AiPlanRules.Delta(_rowStart[r], now);
                float startSpeed = _rowFloats[at + AiPlanRules.FStartSpeed];
                if (elapsed > 0f && AiPlanRules.RunDistance(elapsed, maximumSpeed, acceleration, startSpeed) < oldLength)
                    running = AiPlanRules.RunSpeed(elapsed, maximumSpeed, acceleration, startSpeed);
            }
            // The first step to a batted ball comes after the reaction time: until then a fielder
            // on the run goes on as it was, and one that stands waits (its row starts later).
            float delay = kind == AiPlanRules.KindField ? _wantDelay[role] : 0f;
            if (delay > 0f && running > 0f)
            {
                WantTick(delay + 0.02f);
                continue;
            }
            Vector3 from = place ? to : placed ? RowFeet(r, now) : StationPoint(role);
            _sentKnown[r] = true;
            _sentTo[r] = to;
            // No run goes through a fence: it ends fenceMargin short of it.
            if (_fenceMask != 0)
            {
                Vector3 line = new Vector3(to.x - from.x, 0f, to.z - from.z);
                float reach = line.magnitude;
                RaycastHit fence;
                if (reach > 0.01f && Physics.Raycast(new Vector3(from.x, GroundReference() + fenceProbeHeight, from.z), line / reach, out fence, reach, _fenceMask, QueryTriggerInteraction.Ignore))
                    to = AiPlanRules.FenceStop(from, to, fence.distance, fenceMargin);
            }
            float newX = to.x - from.x;
            float newZ = to.z - from.z;
            float length = Mathf.Sqrt(newX * newX + newZ * newZ);
            float speed = 0f;
            if (length > 0.01f)
            {
                // The speed it has now along the new direction; a run starts with the initial speed.
                if (running > 0f) speed = running * Mathf.Max(0f, (oldX * newX + oldZ * newZ) / (oldLength * length));
                if (speed < initialSpeed) speed = initialSpeed;
            }
            else delay = 0f;
            _rows[r] = AiPlanRules.Pack(slot, kind, arg, _wantAction[role]);
            _rowFloats[at + AiPlanRules.FFromX] = from.x;
            _rowFloats[at + AiPlanRules.FFromZ] = from.z;
            _rowFloats[at + AiPlanRules.FToX] = to.x;
            _rowFloats[at + AiPlanRules.FToZ] = to.z;
            _rowFloats[at + AiPlanRules.FStartSpeed] = speed;
            _rowFloats[at + AiPlanRules.FActionDelay] = _wantAction[role] ? _wantDelay[role] : 0f;
            _rowStart[r] = AiPlanRules.Add(now, delay);
            changed = true;
        }
        if (!changed) return;
        _revision++;
        RequestSerialization();
        _applyNow = now;
        ApplyRowsNow();
    }
}
