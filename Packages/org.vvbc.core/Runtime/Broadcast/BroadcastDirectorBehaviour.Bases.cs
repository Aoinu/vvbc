using UnityEngine;

// The bases in the picture (docs/development/broadcast-camera.md#steals-and-runs): a steal, a pick-off
// and a run coming in, judged from where the runners and the ball are.
// - Between pitches of a live play with runners on, and while a pitch flies, the runners are looked at
//   10 times a second. One who goes for the next base is cut to once the pitch has arrived at the
//   catcher (whether he throws or not): 2B from C5, 3B from C2, home from C3; wide, then zoomed in on
//   the base. A throw from the mound or from the catcher towards an occupied base is a pick-off (C5).
//   Two runners at once, or a runner who goes on: the ball is followed from C5.
// - A runner who comes home on the last metres is shown from C3 with the plate until a moment after his
//   touch; then the play is followed again if it goes on. Not during a home run.
public partial class BroadcastDirectorBehaviour
{
    // A runner goes for the next base: this far along, or less far and this fast. Running out to a lead
    // of up to GoingNear is no start.
    public const float GoingDistance = 6f;
    public const float GoingNear = 4.5f;
    public const float GoingSpeed = 4f;
    public const float LaneWidth = 6f;
    // The pitch is with the catcher this long before the cut; it is given up after PitchGoneSeconds.
    public const float ArrivedSeconds = 0.15f;
    public const float PitchGoneSeconds = 1.5f;
    // A forced cut leaves the shot before it at least this long.
    public const float QuickCutSeconds = 1f;
    public const float StealWideSeconds = 0.6f;
    public const float PickoffWideSeconds = 0.25f;
    public const float StealHoldSeconds = 2f;
    public const float BackHoldSeconds = 1f;
    public const float StealTimeoutSeconds = 5f;
    public const float BackRadius = 2.5f;
    public const float GoesOnDistance = 5f;
    // A pick-off throw: from the mound or from the catcher, this fast, this well aimed at the base,
    // and nearer to it than the mound is.
    public const float PickoffSpeed = 10f;
    public const float PickoffDegrees = 12f;
    public const float PickoffNearer = 1.5f;
    // From the catcher second base is right behind the mound, and the return throw is seen to fly on past
    // the pitcher until his catch arrives: a throw to second base only counts this near to it.
    public const float CatcherToSecondNear = 8f;
    public const float CatcherRadius = 4f;
    // Home: cut to within HomeCutDistance of the plate, also a cut just made within HomeLateDistance.
    public const float HomeCutDistance = 11f;
    public const float HomeLateDistance = 5f;
    public const float HomeApproachSpeed = 2f;
    public const float HomeHoldAfterTouch = 1f;
    public const float WalkOffHoldSeconds = 3f;
    public const float HomeGiveUpDistance = 15f;
    public const float HomeTimeoutSeconds = 6f;
    public const float NextRunnerDistance = 20f;

    [Header("Bases")]
    [Tooltip("Members of the groups of the steal shots and of the shot at home: the base of the play and its runner.")]
    public Transform playBase;
    public Transform playRunner;

    // The runners on 1B, 2B, 3B as last looked at.
    private int[] _onBase = new int[3];
    private bool[] _onBaseSeen = new bool[3];
    private Vector3[] _onBaseAt = new Vector3[3];
    private int[] _wayOf = new int[3];
    private float[] _way = new float[3];
    private float[] _waySpeed = new float[3];
    private float _basesAt = -100f;
    private Vector3 _basesBall;
    private float _pitchAt = -1f;
    private float _arrivedAt = -100f;
    private bool _throwable;
    private bool _fromCatcher;
    // The steal on air: his bases (1..4), when it was settled (-1 = open).
    private int _stealRunner;
    private int _stealFrom;
    private int _stealTarget;
    private int _stealZoom;
    private bool _pickoff;
    private float _stealStart;
    private float _settledAt = -1f;
    private float _backSince = -1f;
    // Who may come home: the runners at the last pitch and the batter who hit it.
    private int[] _homeIds = new int[4];
    private float[] _homeWas = new float[4];
    private float _homeLooked = -100f;
    private int _scoringId;
    private bool _scoringBack;
    private float _scoringStart;
    private float _touchedAt = -1f;

    // ---- Looking ----

    // A pitch may be followed by a steal: only then the bases are looked at while nothing is shown.
    private bool Watching()
    {
        return _phase == PhaseIdle && source != null && _lastLive && source.runnerMask != 0;
    }

    private void ReadRunners()
    {
        int[] ids = source.runnerIds;
        for (int b = 0; b < 3; b++)
        {
            int id = ids[b];
            _onBase[b] = id;
            bool seen = FindPlayer(id);
            _onBaseSeen[b] = seen;
            if (seen) _onBaseAt[b] = _found;
        }
    }

    // The base (1..3) a player is on in the match state, 0 = none (out, or home).
    private int BaseOf(int player)
    {
        for (int b = 0; b < 3; b++) if (_onBase[b] == player) return b + 1;
        return 0;
    }

    // The runners at the pitch, for the runs it may bring.
    private void RememberRunners()
    {
        for (int i = 0; i < _homeIds.Length; i++) _homeIds[i] = 0;
        _homeLooked = -100f;
        if (source == null) return;
        int[] ids = source.runnerIds;
        for (int b = 0; b < 3; b++) _homeIds[b] = ids[b];
    }

    // One look at the bases between pitches (positions in _onBase*); true once a shot was chosen.
    public bool BasesStep(float now, bool held, Vector3 ballPosition)
    {
        float seconds = now - _basesAt;
        bool known = seconds > 0f && seconds < 0.5f;
        _basesAt = now;
        if (_pitchAt >= 0f && (held || now - _pitchAt >= PitchGoneSeconds))
        {
            _pitchAt = -1f;
            _arrivedAt = now;
        }
        int going = -1;
        int goers = 0;
        for (int b = 2; b >= 0; b--)
        {
            if (!MeasureWay(b, known ? seconds : 0f)) continue;
            goers++;
            if (going < 0) going = b;
        }
        Vector3 moved = ballPosition - _basesBall;
        _basesBall = ballPosition;
        if (held)
        {
            _fromCatcher = BroadcastRules.AtPlate(ballPosition, homePlate, CatcherRadius);
            _throwable = _fromCatcher || BroadcastRules.AtPlate(ballPosition, pitchingPlate, PlateRadius);
        }
        if (_pitchAt >= 0f || now - _arrivedAt < ArrivedSeconds) return false;
        if (goers > 1 && going < 2)
        {
            FollowFromHome(now, Quick(now));
            return true;
        }
        if (going >= 0)
        {
            StartSteal(now, going, false);
            return true;
        }
        if (held || !known || !_throwable) return false;
        int thrown = PickoffBase(ballPosition, moved / seconds);
        if (thrown < 0) return false;
        StartSteal(now, thrown, true);
        return true;
    }

    // How far the runner of base b + 1 is on the way to the next one; true when he goes for it.
    private bool MeasureWay(int b, float seconds)
    {
        int id = _onBase[b];
        if (id <= 0 || !_onBaseSeen[b])
        {
            _wayOf[b] = 0;
            return false;
        }
        Vector3 from = BroadcastRules.BasePoint(b + 1);
        Vector3 lane = BroadcastRules.BasePoint(b + 2) - from;
        lane = lane.normalized;
        Vector3 off = _onBaseAt[b] - from;
        off.y = 0f;
        float way = Vector3.Dot(off, lane);
        bool same = _wayOf[b] == id && seconds > 0f;
        // Half of it from before: a single late position is no start.
        _waySpeed[b] = same ? (_waySpeed[b] + (way - _way[b]) / seconds) * 0.5f : 0f;
        _wayOf[b] = id;
        _way[b] = way;
        if ((off - lane * way).magnitude > LaneWidth) return false;
        return way > GoingDistance ? _waySpeed[b] > 0f : way > GoingNear && _waySpeed[b] >= GoingSpeed;
    }

    // The occupied base (0..2) a throw goes to, -1 = none.
    private int PickoffBase(Vector3 ballPosition, Vector3 velocity)
    {
        velocity.y = 0f;
        if (velocity.magnitude < PickoffSpeed) return -1;
        for (int b = 0; b < 3; b++)
        {
            if (_onBase[b] <= 0) continue;
            Vector3 at = BroadcastRules.BasePoint(b + 1);
            Vector3 way = at - ballPosition;
            way.y = 0f;
            Vector3 fromMound = at - pitchingPlate;
            fromMound.y = 0f;
            float near = _fromCatcher && b == 1 ? CatcherToSecondNear : fromMound.magnitude - PickoffNearer;
            if (way.magnitude < near && Vector3.Angle(velocity, way) < PickoffDegrees) return b;
        }
        return -1;
    }

    private bool Quick(float now) { return now - _cutAt >= QuickCutSeconds; }

    // ---- Steal and pick-off ----

    // The runner of base b + 1 goes for the next base, or the ball is thrown to his.
    private void StartSteal(float now, int b, bool pickoff)
    {
        _stealRunner = _onBase[b];
        _stealFrom = b + 1;
        _stealTarget = pickoff ? b + 1 : b + 2;
        if (_stealTarget == 4)
        {
            StartScoring(now, _stealRunner, _onBaseAt[b], false);
            return;
        }
        _phase = PhaseSteal;
        _pickoff = pickoff;
        _stealStart = now;
        _settledAt = -1f;
        _backSince = -1f;
        PlaceTargets(_stealTarget, _onBaseAt[b]);
        bool third = _stealTarget == 3 && !pickoff;
        _stealZoom = third ? ShotStealC2 : ShotStealC5;
        bool quick = Quick(now);
        float delay = manual || quick || onAir < 0 ? 0f : Mathf.Max(0f, _cutAt + MinShotSeconds - now);
        Choose(third ? ShotStealC2Wide : ShotStealC5Wide, now, quick);
        Schedule(ActStealZoom, delay + (pickoff ? PickoffWideSeconds : StealWideSeconds), now);
        EnsureTick();
    }

    private void PlaceTargets(int at, Vector3 runner)
    {
        if (playBase != null) playBase.position = BroadcastRules.BasePoint(at) + new Vector3(0f, FocusHeight, 0f);
        if (playRunner != null) playRunner.position = runner + new Vector3(0f, FocusHeight, 0f);
    }

    // One tick of a steal: `at` is where the runner is, `onBaseNow` his base in the match state (0 =
    // out, or home). The shot stays StealHoldSeconds after the ruling. False once it is over.
    public bool StealStep(float now, bool held, bool found, Vector3 at, int onBaseNow)
    {
        if (!running || _phase != PhaseSteal) return false;
        if (_settledAt >= 0f)
        {
            // He goes on (a bad throw): the ball tells the rest.
            if (onBaseNow == 0 || !found || BroadcastRules.AtPlate(at, BroadcastRules.BasePoint(onBaseNow), GoesOnDistance)) return true;
            FollowFromHome(now, false);
            return false;
        }
        bool back = onBaseNow == _stealFrom && found && (held || !_pickoff) && BroadcastRules.AtPlate(at, BroadcastRules.BasePoint(_stealFrom), BackRadius);
        if (!back) _backSince = -1f;
        else if (_backSince < 0f) _backSince = now;
        if (onBaseNow == 0 || (!_pickoff && onBaseNow >= _stealTarget))
        {
            SettleSteal(now, StealHoldSeconds);
            return true;
        }
        if (back && now - _backSince >= BackHoldSeconds - Early)
        {
            SettleSteal(now, BackHoldSeconds);
            return true;
        }
        if (now - _stealStart < StealTimeoutSeconds) return true;
        FollowFromHome(now, false);
        return false;
    }

    private void SettleSteal(float now, float hold)
    {
        _settledAt = now;
        // The zoom goes on air even when the ruling came first.
        if (_action == ActStealZoom && now >= _actionAt - Early) Choose(_stealZoom, now, true);
        Schedule(ActNext, hold, now);
    }

    // The ball and the nearest fielder from high home: a rundown, two runners at once.
    private void FollowFromHome(float now, bool forced)
    {
        _wideShot = ShotC5Wide;
        _followShot = ShotC5Follow;
        BeginFollow(now);
        _phase = PhaseFollow;
        _action = ActNone;
        Choose(ShotC5Follow, now, forced);
        EnsureTick();
    }

    // ---- A run comes in ----

    // Every runner who may come home, looked at once per tick; true once the shot was chosen.
    private bool WatchHome(float now)
    {
        float seconds = now - _homeLooked;
        _homeLooked = now;
        for (int i = 0; i < _homeIds.Length; i++)
        {
            if (_homeIds[i] <= 0) continue;
            // Between pitches only one still on base, or one a run was counted for (a walk forces him in).
            if (_phase == PhaseIdle && BaseOf(_homeIds[i]) == 0 && !RunsToShow()) continue;
            if (!FindPlayer(_homeIds[i])) continue;
            if (HomeStep(now, i, _found, seconds)) return true;
        }
        return false;
    }

    // `seconds` since the look before (more than half a second: no speed is known yet).
    public bool HomeStep(float now, int i, Vector3 at, float seconds)
    {
        Vector3 off = at - homePlate;
        off.y = 0f;
        float distance = off.magnitude;
        bool nearer = seconds > 0f && seconds < 0.5f && _homeWas[i] - distance >= HomeApproachSpeed * seconds;
        _homeWas[i] = distance;
        if (!nearer || distance > HomeCutDistance || !OnTheWayHome(off)) return false;
        int id = _homeIds[i];
        _homeIds[i] = 0;
        StartScoring(now, id, at, _phase == PhaseWide || _phase == PhaseFollow);
        return true;
    }

    // From third base towards the plate, not across it from the first-base side.
    private static bool OnTheWayHome(Vector3 fromHome)
    {
        Vector3 lane = BroadcastRules.BasePoint(3).normalized;
        float along = Vector3.Dot(fromHome, lane);
        return along > 0f && (fromHome - lane * along).magnitude < LaneWidth;
    }

    private void StartScoring(float now, int runner, Vector3 at, bool back)
    {
        _phase = PhaseScoring;
        _action = ActNone;
        for (int i = 0; i < _homeIds.Length; i++) if (_homeIds[i] == runner) _homeIds[i] = 0;
        _scoringId = runner;
        _scoringBack = back;
        _scoringStart = now;
        _touchedAt = -1f;
        PlaceTargets(4, at);
        Choose(ShotC3Home, now, Quick(now) || BroadcastRules.AtPlate(at, homePlate, HomeLateDistance));
        EnsureTick();
    }

    // One tick of the shot at home; `next` = another runner is on his way right behind him.
    public bool ScoringStep(float now, bool found, Vector3 at, bool next)
    {
        if (!running || _phase != PhaseScoring) return false;
        if (_touchedAt < 0f)
        {
            if (!found || BroadcastRules.AtPlate(at, homePlate, HomeTouchRadius)) _touchedAt = now;
            // He turned back, or stands: no run to wait for.
            else if (now - _scoringStart >= HomeTimeoutSeconds || !BroadcastRules.AtPlate(at, homePlate, HomeGiveUpDistance))
            {
                LeaveHome(now);
                return false;
            }
            else return true;
        }
        if (next && now - _scoringStart < HomeTimeoutSeconds * 2f) return true;
        if (now - _touchedAt < (_pendingEnd ? WalkOffHoldSeconds : HomeHoldAfterTouch) - Early) return true;
        LeaveHome(now);
        return false;
    }

    // Back to the ball while the play goes on; otherwise the play is over (and the runs are shown).
    private void LeaveHome(float now)
    {
        if (!_scoringBack || !_lastLive)
        {
            BeginPlayOver(now);
            return;
        }
        _phase = PhaseFollow;
        _heldSince = -1f;
        _ballKnown = false;
        Choose(_followShot, now, false);
        EnsureTick();
    }

    // The nearest of the others on the last metres of the way home, -1 = none.
    private int NextRunnerHome(float now)
    {
        float seconds = now - _homeLooked;
        _homeLooked = now;
        int next = -1;
        for (int i = 0; i < _homeIds.Length; i++)
        {
            if (_homeIds[i] <= 0 || !FindPlayer(_homeIds[i])) continue;
            Vector3 off = _found - homePlate;
            off.y = 0f;
            float distance = off.magnitude;
            bool nearer = seconds > 0f && seconds < 0.5f && _homeWas[i] - distance >= HomeApproachSpeed * seconds;
            _homeWas[i] = distance;
            if (nearer && distance < NextRunnerDistance && OnTheWayHome(off) && (next < 0 || distance < _homeWas[next])) next = i;
        }
        return next;
    }

    // ---- Ticks and frames ----

    private void TickSteal(float now, bool held)
    {
        ReadRunners();
        if (WatchHome(now)) return;
        StealStep(now, held, FindPlayer(_stealRunner), _found, BaseOf(_stealRunner));
    }

    private void TickScoring(float now)
    {
        int next = NextRunnerHome(now);
        // The one behind him takes over the picture once he is home.
        if (next >= 0 && _touchedAt >= 0f && _homeWas[next] <= HomeCutDistance)
        {
            _scoringId = _homeIds[next];
            _homeIds[next] = 0;
            _touchedAt = -1f;
            if (FindPlayer(_scoringId)) PlaceTargets(4, _found);
            return;
        }
        ScoringStep(now, FindPlayer(_scoringId), _found, next >= 0);
    }

    // Every frame: the runner in the picture; at home only until his touch.
    private void FramePlayRunner()
    {
        if (playRunner == null || (_phase == PhaseScoring && _touchedAt >= 0f)) return;
        if (!FindPlayer(_phase == PhaseScoring ? _scoringId : _stealRunner)) return;
        Vector3 at = _found + new Vector3(0f, FocusHeight, 0f);
        // A teleport (out, back to the bench) is not followed.
        if ((at - playRunner.position).sqrMagnitude <= OutTeleportDistance * OutTeleportDistance) playRunner.position = at;
    }
}
