using Tsukimi;
using UnityEngine;
using VRC.SDK3.UdonNetworkCalling;
using VRC.SDKBase;
using VRC.Udon;
using VRC.Udon.Common.Interfaces;

// Fair / foul markers (docs/development/fair-foul-markers.md): three discs on the main field's
// ground for the batted ball of the main Ball. Blue: its first ground or fence contact; yellow: its
// first crossing of the line through first and third base; both from the batter's view, sent by the
// batter as network events. Orange: its first possession, from the ball's own accepted Possession.
// Every client also logs its own landing and crossing, so the logs measure how far the clients'
// copies drift apart (issue #64). Presentation and diagnostics only: nothing here changes the
// ball, a ruling or any synced state.
[UdonBehaviourSyncMode(BehaviourSyncMode.NoVariableSync)]
public partial class FairFoulMarkerBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "FairFoulMarkerBehaviour", "novariablesync" };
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
    // Point kinds (also on the wire).
    public const int KindLanding = 0;   // the first ground contact
    public const int KindFence = 1;     // a fence, wall or net touched before the ground
    public const int KindCrossing = 2;  // the first crossing of the first-third base line

    // Slots of the batter's points: the landing (ground or fence) and the crossing.
    private const int SlotLanding = 0;
    private const int SlotCrossing = 1;

    private const int HistoryEntries = BallBehaviour.PossessionHistoryCapacity;
    private const int Stride = BallBehaviour.PossessionHistoryStride;

    [Header("References (wired in the scene)")]
    [Tooltip("The main field's Ball. Empty = no markers.")]
    public BallBehaviour ball;
    [Tooltip("The main field's home plate: its world height is the ground plane, and it is the home side of the first-third base line.")]
    public Transform groundReference;
    [Tooltip("First base (the same Transform as the field's FairFoulFieldGeometryBehaviour). Empty = no crossing.")]
    public Transform firstBase;
    [Tooltip("Third base (the same Transform as the field's FairFoulFieldGeometryBehaviour). Empty = no crossing.")]
    public Transform thirdBase;
    [Tooltip("Blue disc: the batted ball's first ground or fence contact. Horizontal Quad (1 x 1 in local XY), no collider, drawn with MT_LandingMarker.")]
    public MeshRenderer landingMarker;
    [Tooltip("Yellow disc: where the batted ball first crossed the first-third base line.")]
    public MeshRenderer crossingMarker;
    [Tooltip("Orange disc: where the batted ball was first caught or fielded.")]
    public MeshRenderer catchMarker;

    [Header("Fair / Foul Markers")]
    [Tooltip("Height of the discs above the ground plane, in metres (against Z-fighting).")]
    public float groundOffset = 0.01f;
    [Tooltip("A catch no later than the landing by more than this hides the landing, in seconds. Keep equal to the umpire engine's Catch Ground Tolerance Seconds.")]
    public float catchGroundToleranceSeconds = 0.08f;
    [Tooltip("After touching the ground, a ball slower than this (m/s) for Rest Seconds can no longer cross the line.")]
    public float restSpeed = 0.05f;
    [Tooltip("Seconds below Rest Speed before the crossing watch stops.")]
    public float restSeconds = 0.5f;
    [Tooltip("The crossing watch stops this many seconds after the batted flight started.")]
    public float trackMaxSeconds = 20f;
    [Tooltip("Seconds between two send attempts while the network is clogged.")]
    public float sendRetrySeconds = 0.25f;
    public Color landingColor = new Color(0.10f, 0.45f, 1.00f, 1f);
    public Color crossingColor = new Color(1.00f, 0.90f, 0.10f, 1f);
    public Color catchColor = new Color(1.00f, 0.50f, 0.05f, 1f);
    [Range(0f, 1f), Tooltip("Alpha of the discs' outline.")]
    public float outlineAlpha = 1f;
    [Range(0f, 1f), Tooltip("Alpha of the discs' interior.")]
    public float interiorAlpha = 1f;
    [Tooltip("Width of the discs' outline, in metres.")]
    public float outlineWidth = 0.01f;
    // [VVBC-EVT] lines (always on in the world; tests switch them off, as the test runner has no clocks).
    [HideInInspector] public bool eventLogging = true;

    // ---- The batted ball (explicit values; tested directly) ----

    // A batted ball is open from its flight start until the clear (a pitch, another batted ball).
    [HideInInspector] public bool open;
    // Its lineage as this client flies it (0 / 0 for a knock).
    [HideInInspector] public int lineagePitcher;
    [HideInInspector] public int lineageNumber;
    // Its accepted Hit (publisher = the batter, time = the synced Hit stamp); unknown until the
    // Hit is in this client's history.
    [HideInInspector] public bool hitKnown;
    [HideInInspector] public int hitPublisher;
    [HideInInspector] public double hitTime;
    // The previous batted ball's Hit: never taken for a new one (a knock after a knock has the
    // same lineage).
    private bool _lastHitKnown;
    private int _lastHitPublisher;
    private double _lastHitTime;
    // This client's flight of it.
    private int _flightSequence = -1;
    private double _flightStart;

    // This client's own points (logged; shown only on the batter's client).
    [HideInInspector] public bool localLandingSeen;
    [HideInInspector] public int localLandingKind;
    [HideInInspector] public Vector3 localLanding;
    [HideInInspector] public double localLandingTime;
    [HideInInspector] public bool localCrossingSeen;
    [HideInInspector] public Vector3 localCrossing;
    [HideInInspector] public double localCrossingTime;

    // The batter's points (shown) and the catch.
    [HideInInspector] public bool landingKnown;
    [HideInInspector] public int landingKind;
    [HideInInspector] public Vector3 landingPoint;
    [HideInInspector] public double landingTime;
    [HideInInspector] public bool crossingKnown;
    [HideInInspector] public Vector3 crossingPoint;
    [HideInInspector] public double crossingTime;
    [HideInInspector] public bool catchKnown;
    [HideInInspector] public Vector3 catchPoint;
    [HideInInspector] public double catchTime;
    [HideInInspector] public int catchHolder;
    [HideInInspector] public int catchPublisher;
    // What the discs show now.
    [HideInInspector] public bool landingShown;
    [HideInInspector] public bool crossingShown;
    [HideInInspector] public bool catchShown;
    private bool _landingHideLogged;
    private bool _crossingHideLogged;

    // The batter's points still to send.
    [HideInInspector] public bool sendLanding;
    [HideInInspector] public bool sendCrossing;
    private bool _sendScheduled;

    // Received points for a batted ball not known here yet (one per slot).
    private readonly bool[] _waitHas = new bool[2];
    private readonly int[] _waitBy = new int[2];
    private readonly int[] _waitKind = new int[2];
    private readonly Vector3[] _waitPosition = new Vector3[2];
    private readonly double[] _waitTime = new double[2];
    private readonly double[] _waitHit = new double[2];

    // Crossing watch: the line through first and third base (point, normal away from home).
    [HideInInspector] public bool lineValid;
    private float _lineX, _lineZ, _normalX, _normalZ;
    [HideInInspector] public bool tracking;
    private bool _hasPrevious;
    private Vector3 _previous;
    private double _previousTime;
    private float _trackStart;
    private float _restStart = -1f;

    // The ball's possession history (copied only when it changed).
    private readonly int[] _histFields = new int[HistoryEntries * Stride];
    private readonly double[] _histTimes = new double[HistoryEntries];
    private readonly Vector3[] _histPositions = new Vector3[HistoryEntries];
    private int _histCount;
    private int _histRevision = -1;

    private float _ground;
    private float _ballRadius = -1f;
    private float _loggedStep = -1f;
    // Mirrors `enabled`: FixedUpdate runs only while the crossing is watched.
    private bool _running;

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
        HideAll();
        ApplyStyle(landingMarker, landingColor);
        ApplyStyle(crossingMarker, crossingColor);
        ApplyStyle(catchMarker, catchColor);
        _ground = groundReference != null ? groundReference.position.y : 0f;
        BuildLine();
        LogStep(Time.fixedDeltaTime);
        _running = true;
        SetRunning(false);
        if (ball != null) ball.RegisterPresentationListener((UdonBehaviour)(Component)this);
    }

    // ---- Ball events (BallBehaviour presentation listener) ----

    // A batted flight flies with its origin set (local contact, received Hit, knock launch).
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
        if (ball == null || !ball.BattedFlight()) return;
        int sequence = ball.flightSequence;
        int pitcher = ball.CurrentLineagePitcher();
        int number = ball.CurrentLineageNumber();
        Vector3 position = ball.transform.position;
        ReadHistory();
        double now = Networking.GetServerTimeInSeconds();
        LogStep(Time.fixedDeltaTime);
        BeginFlight(sequence, pitcher, number, now, position, Time.time);
        _AfterChange();
    }

    // Every ground bounce: the first one of the batted flight is its landing.
#if VVBC_PROFILING
    public void _OnBallGroundContact()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnBallGroundContact();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnBallGroundContact()
#else
    public void _OnBallGroundContact()
#endif
    {
        if (!open || localLandingSeen || ball == null) return;
        if (ball.flightSequence != _flightSequence || !ball.BattedFlight()) return;
        NoteLocalLanding(KindLanding, ball.transform.position, Networking.GetServerTimeInSeconds());
        _AfterChange();
    }

    // A fence, wall or net touched by the batted flight: a landing when it is the first contact.
#if VVBC_PROFILING
    public void _OnBallObstacleContact()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnBallObstacleContact();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnBallObstacleContact()
#else
    public void _OnBallObstacleContact()
#endif
    {
        if (!open || localLandingSeen || ball == null) return;
        if (ball.flightSequence != _flightSequence || !ball.BattedFlight()) return;
        NoteLocalLanding(KindFence, ball.transform.position, Networking.GetServerTimeInSeconds());
        _AfterChange();
    }

    // Every change of the Ball's accepted state: the batted ball's Hit, its first possession.
#if VVBC_PROFILING
    public void _OnBallPresentationChanged()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnBallPresentationChanged();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnBallPresentationChanged()
#else
    public void _OnBallPresentationChanged()
#endif
    {
        if (!open || ball == null) return;
        if (hitKnown && catchKnown && !_waitHas[SlotLanding] && !_waitHas[SlotCrossing]) return;
        if (ball.GetPossessionHistoryRevision() == _histRevision) return;
        ReadHistory();
        _AfterChange();
    }

    // The next pitch: everything clears.
#if VVBC_PROFILING
    public void _OnBallPitchReleased()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnBallPitchReleased();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnBallPitchReleased()
#else
    public void _OnBallPitchReleased()
#endif
    {
        if (!open) return;
        _ClearMarkers();
        _AfterChange();
    }

    // The crossing watch: one step of the ball per fixed step.
#if VVBC_PROFILING
    public void FixedUpdate()
    {
        double vvbcStart = VvbcBegin(true);
        VvbcBody_FixedUpdate();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_FixedUpdate()
#else
    public void FixedUpdate()
#endif
    {
        if (!tracking || ball == null || !ball.flying || ball.flightSequence != _flightSequence)
        {
            tracking = false;
            SetRunning(false);
            return;
        }
        Rigidbody body = ball.body;
        Vector3 position = ball.transform.position;
        float speed = body != null ? body.velocity.magnitude : 0f;
        TrackStep(position, Networking.GetServerTimeInSeconds(), speed, Time.time);
        if (localCrossingSeen) _AfterChange();
        else if (!tracking) SetRunning(false);
    }

    // ---- Network ----

    // A point of the batted ball from its batter.
    [NetworkCallable(maxEventsPerSecond: 5)]
#if VVBC_PROFILING
    public void MarkerPoint(int kind, Vector3 position, double time, double hit)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_MarkerPoint(kind, position, time, hit);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_MarkerPoint(int kind, Vector3 position, double time, double hit)
#else
    public void MarkerPoint(int kind, Vector3 position, double time, double hit)
#endif
    {
        VRCPlayerApi caller = NetworkCalling.CallingPlayer;
        int by = Utilities.IsValid(caller) ? caller.playerId : 0;
        if (open && !hitKnown && ball != null && ball.GetPossessionHistoryRevision() != _histRevision) ReadHistory();
        string result = ReceivePoint(by, kind, position, time, hit);
        Evt("recv", "\"by\":" + by + ",\"kind\":\"" + KindName(kind) + "\"," + VecFields(position) + ",\"t\":" + Fixed(time) +
            ",\"hitT\":" + Fixed(hit) + ",\"result\":\"" + result + "\"");
        _AfterChange();
    }

    // Sends the batter's points while the network has room; retried while it is clogged.
    public void _SendPoints()
    {
        _sendScheduled = false;
        if (!open || !hitKnown || hitPublisher != LocalId() || (!sendLanding && !sendCrossing)) return;
        if (Networking.IsClogged)
        {
            _sendScheduled = true;
            SendCustomEventDelayedSeconds(nameof(_SendPoints), Mathf.Max(0.05f, sendRetrySeconds));
            return;
        }
        if (sendLanding)
        {
            sendLanding = false;
            SendCustomNetworkEvent(NetworkEventTarget.Others, nameof(MarkerPoint), landingKind, landingPoint, landingTime, hitTime);
            Evt("send", "\"kind\":\"" + KindName(landingKind) + "\"," + VecFields(landingPoint) + ",\"t\":" + Fixed(landingTime));
        }
        if (sendCrossing)
        {
            sendCrossing = false;
            SendCustomNetworkEvent(NetworkEventTarget.Others, nameof(MarkerPoint), KindCrossing, crossingPoint, crossingTime, hitTime);
            Evt("send", "\"kind\":\"crossing\"," + VecFields(crossingPoint) + ",\"t\":" + Fixed(crossingTime));
        }
    }

    // ---- Applying a change (side effects only: few locals) ----

    // After any change of the state: the discs, the crossing watch and the sending follow it.
    public void _AfterChange()
    {
        if (TakeLocalPointsAsBatter()) ScheduleSend();
        UpdateDiscs();
        SetRunning(tracking);
    }

    private void ScheduleSend()
    {
        if (_sendScheduled || (!sendLanding && !sendCrossing)) return;
        _sendScheduled = true;
        SendCustomEventDelayedFrames(nameof(_SendPoints), 1);
    }

    private void UpdateDiscs()
    {
        bool landing = LandingVisible();
        bool crossing = CrossingVisible();
        if (landingKnown && catchKnown && !landing && !_landingHideLogged)
        {
            _landingHideLogged = true;
            Evt("hide", "\"kind\":\"" + KindName(landingKind) + "\",\"gap\":" + Fixed(Delta(landingTime, catchTime)));
        }
        if (crossingKnown && catchKnown && !crossing && !_crossingHideLogged)
        {
            _crossingHideLogged = true;
            Evt("hide", "\"kind\":\"crossing\",\"gap\":" + Fixed(Delta(crossingTime, catchTime)));
        }
        landingShown = landing;
        crossingShown = crossing;
        catchShown = open && catchKnown;
        PlaceDisc(landingMarker, landingShown, landingPoint);
        PlaceDisc(crossingMarker, crossingShown, crossingPoint);
        PlaceDisc(catchMarker, catchShown, catchPoint);
    }

    private void PlaceDisc(MeshRenderer disc, bool visible, Vector3 point)
    {
        if (disc == null) return;
        if (!visible)
        {
            disc.enabled = false;
            return;
        }
        float size = Mathf.Max(DiscSize(), 0.001f);
        disc.transform.SetPositionAndRotation(DiscCenter(point), Quaternion.Euler(90f, 0f, 0f));
        disc.transform.localScale = new Vector3(size, size, 1f);
        disc.enabled = true;
    }

    private void HideAll()
    {
        if (landingMarker != null) landingMarker.enabled = false;
        if (crossingMarker != null) crossingMarker.enabled = false;
        if (catchMarker != null) catchMarker.enabled = false;
    }

    private void SetRunning(bool running)
    {
        if (_running == running) return;
        _running = running;
        enabled = running;
    }

    // Colour and alphas go to the disc through a property block; the material stays shared.
    private void ApplyStyle(MeshRenderer disc, Color color)
    {
        if (disc == null) return;
        MaterialPropertyBlock block = new MaterialPropertyBlock();
        block.SetColor("_Color", color);
        block.SetFloat("_OutlineAlpha", outlineAlpha);
        block.SetFloat("_InteriorAlpha", interiorAlpha);
        block.SetFloat("_OutlineWidth", outlineWidth);
        disc.SetPropertyBlock(block);
    }

    // Copies the ball's possession history (entry 0 the newest) and takes the batted ball's Hit
    // and first possession from it.
    private void ReadHistory()
    {
        if (ball == null) return;
        _histRevision = ball.GetPossessionHistoryRevision();
        _histCount = ball.CopyPossessionHistory(_histFields, _histTimes, _histPositions);
        if (open) _ApplyHistory();
    }

    // ---- Decisions (explicit values only; tested directly) ----

    // A batted flight started on this client. The same batted ball flown again (a resent Hit
    // launched once more) keeps its markers; another one clears them first. A pitch is hit once,
    // so its lineage names its batted ball; a knock (no lineage) is a new batted ball every time
    // (a knock's Hit never launches it again).
    public void BeginFlight(int sequence, int pitcher, int number, double now, Vector3 position, float clock)
    {
        bool same = open && pitcher > 0 && pitcher == lineagePitcher && number == lineageNumber;
        if (!same)
        {
            if (open) _ClearMarkers();
            open = true;
            lineagePitcher = pitcher;
            lineageNumber = number;
            _flightStart = now;
        }
        _flightSequence = sequence;
        if (!localCrossingSeen && !catchKnown && lineValid)
        {
            tracking = true;
            _hasPrevious = true;
            _previous = position;
            _previousTime = now;
            _trackStart = clock;
            _restStart = -1f;
        }
        _ApplyHistory();
    }

    // The newest Hit of the history with this lineage that is not the previous batted ball's; -1
    // for none.
    public int FindHit(int pitcher, int number)
    {
        for (int e = 0; e < _histCount; e++)
        {
            if (HistField(e, BallBehaviour.HistoryKind) != BallBehaviour.HistoryKindHit) continue;
            if (HistField(e, BallBehaviour.HistoryPitcher) != pitcher || HistField(e, BallBehaviour.HistoryPitchNumber) != number) return -1;
            if (_lastHitKnown && HistField(e, BallBehaviour.HistoryPublisher) == _lastHitPublisher && _histTimes[e] == _lastHitTime) return -1;
            return e;
        }
        return -1;
    }

    // The batted ball's Hit (once it is in the history) and its first possession after it.
    public void _ApplyHistory()
    {
        if (!open) return;
        int hit = -1;
        if (!hitKnown)
        {
            hit = FindHit(lineagePitcher, lineageNumber);
            if (hit < 0) return;
            hitKnown = true;
            hitPublisher = HistField(hit, BallBehaviour.HistoryPublisher);
            hitTime = _histTimes[hit];
            TakeWaitingPoints();
        }
        else
        {
            for (int e = 0; e < _histCount; e++)
                if (HistField(e, BallBehaviour.HistoryKind) == BallBehaviour.HistoryKindHit &&
                    HistField(e, BallBehaviour.HistoryPublisher) == hitPublisher && _histTimes[e] == hitTime) { hit = e; break; }
        }
        if (hit < 0 || catchKnown) return;
        // Entries newer than the Hit, oldest first: the first possession of its lineage.
        for (int e = hit - 1; e >= 0; e--)
        {
            if (HistField(e, BallBehaviour.HistoryIsPossession) != 1) continue;
            if (HistField(e, BallBehaviour.HistoryPitcher) != lineagePitcher || HistField(e, BallBehaviour.HistoryPitchNumber) != lineageNumber) continue;
            NoteCatch(_histPositions[e], _histTimes[e], HistField(e, BallBehaviour.HistoryHolder), HistField(e, BallBehaviour.HistoryPublisher));
            return;
        }
    }

    public void NoteCatch(Vector3 position, double time, int holder, int publisher)
    {
        if (catchKnown) return;
        catchKnown = true;
        catchPoint = position;
        catchTime = time;
        catchHolder = holder;
        catchPublisher = publisher;
        tracking = false;
        Evt("catch", "\"holder\":" + holder + ",\"publisher\":" + publisher + "," + VecFields(position) + ",\"t\":" + Fixed(time));
    }

    // This client's own first ground or fence contact of the batted flight.
    public void NoteLocalLanding(int kind, Vector3 position, double time)
    {
        if (!open || localLandingSeen) return;
        localLandingSeen = true;
        localLandingKind = kind;
        localLanding = position;
        localLandingTime = time;
        LogLocal(kind, position, time);
    }

    // One fixed step of the crossing watch: the ball at `position` at server time `time` moving at
    // `speed`, `clock` the local game time.
    public void TrackStep(Vector3 position, double time, float speed, float clock)
    {
        if (!tracking) return;
        if (_hasPrevious)
        {
            float before = LineSide(_previous);
            float after = LineSide(position);
            if (before < 0f && after >= 0f)
            {
                float f = before / (before - after);
                Vector3 point = Vector3.Lerp(_previous, position, f);
                double at = _previousTime + Delta(_previousTime, time) * f;
                tracking = false;
                localCrossingSeen = true;
                localCrossing = point;
                localCrossingTime = Fold(at);
                LogLocal(KindCrossing, point, localCrossingTime);
                return;
            }
        }
        _previous = position;
        _previousTime = time;
        _hasPrevious = true;
        if (clock - _trackStart > trackMaxSeconds) { tracking = false; return; }
        if (localLandingSeen && speed < restSpeed)
        {
            if (_restStart < 0f) _restStart = clock;
            else if (clock - _restStart >= restSeconds) tracking = false;
        }
        else _restStart = -1f;
    }

    // Distance of a point from the first-third base line on the plane: negative on home's side.
    public float LineSide(Vector3 point)
    {
        return (point.x - _lineX) * _normalX + (point.z - _lineZ) * _normalZ;
    }

    // The line through first and third base, its normal turned away from home.
    public bool SetLine(Vector3 home, Vector3 first, Vector3 third)
    {
        float dx = third.x - first.x, dz = third.z - first.z;
        float length = Mathf.Sqrt(dx * dx + dz * dz);
        lineValid = false;
        if (!(length > 0.01f)) return false;
        _lineX = first.x;
        _lineZ = first.z;
        _normalX = -dz / length;
        _normalZ = dx / length;
        float side = LineSide(home);
        if (side == 0f) return false;
        if (side > 0f)
        {
            _normalX = -_normalX;
            _normalZ = -_normalZ;
        }
        lineValid = true;
        return true;
    }

    private void BuildLine()
    {
        if (groundReference == null || firstBase == null || thirdBase == null)
        {
            lineValid = false;
            return;
        }
        SetLine(groundReference.position, firstBase.position, thirdBase.position);
    }

    // On the batter's client its own points become the batter's points (to show and to send).
    // True when something new is to be sent.
    public bool TakeLocalPointsAsBatter()
    {
        if (!open || !hitKnown || hitPublisher != LocalId()) return false;
        bool any = false;
        if (localLandingSeen && !landingKnown)
        {
            SetPoint(SlotLanding, localLandingKind, localLanding, localLandingTime);
            sendLanding = true;
            any = true;
        }
        if (localCrossingSeen && !crossingKnown)
        {
            SetPoint(SlotCrossing, KindCrossing, localCrossing, localCrossingTime);
            sendCrossing = true;
            any = true;
        }
        return any;
    }

    // A point from `by` for the batted ball whose Hit is at `hit`: "shown", "waiting" (the batted
    // ball is not known here yet) or "stale".
    public string ReceivePoint(int by, int kind, Vector3 position, double time, double hit)
    {
        if (kind < KindLanding || kind > KindCrossing) return "stale";
        int slot = kind == KindCrossing ? SlotCrossing : SlotLanding;
        if (open && hitKnown)
        {
            if (by != hitPublisher || hit != hitTime) return "stale";
            SetPoint(slot, kind, position, time);
            return "shown";
        }
        if (_lastHitKnown && by == _lastHitPublisher && hit == _lastHitTime) return "stale";
        _waitHas[slot] = true;
        _waitBy[slot] = by;
        _waitKind[slot] = kind;
        _waitPosition[slot] = position;
        _waitTime[slot] = time;
        _waitHit[slot] = hit;
        return "waiting";
    }

    private void TakeWaitingPoints()
    {
        for (int slot = 0; slot < 2; slot++)
        {
            if (!_waitHas[slot]) continue;
            _waitHas[slot] = false;
            if (_waitBy[slot] != hitPublisher || _waitHit[slot] != hitTime) continue;
            SetPoint(slot, _waitKind[slot], _waitPosition[slot], _waitTime[slot]);
        }
    }

    private void SetPoint(int slot, int kind, Vector3 position, double time)
    {
        if (slot == SlotLanding)
        {
            landingKnown = true;
            landingKind = kind;
            landingPoint = position;
            landingTime = time;
        }
        else
        {
            crossingKnown = true;
            crossingPoint = position;
            crossingTime = time;
        }
    }

    // The engine's rule (GroundRelation): a catch later than the contact by more than the
    // tolerance was after the ground; otherwise the catch stands and the landing is not shown.
    public bool LandingVisible()
    {
        if (!open || !landingKnown) return false;
        if (!catchKnown) return true;
        return Delta(landingTime, catchTime) > catchGroundToleranceSeconds;
    }

    // A crossing at or after the catch did not happen.
    public bool CrossingVisible()
    {
        if (!open || !crossingKnown) return false;
        return !catchKnown || Delta(crossingTime, catchTime) > 0.0;
    }

    // Clears every marker of the batted ball (a pitch, another batted ball). Unsent points are
    // dropped and logged; the batted ball is remembered so its late points are stale.
    public void _ClearMarkers()
    {
        if (sendLanding || sendCrossing)
            Evt("drop", "\"kinds\":\"" + (sendLanding ? KindName(landingKind) : "") + (sendLanding && sendCrossing ? "," : "") +
                (sendCrossing ? "crossing" : "") + "\"");
        if (hitKnown)
        {
            _lastHitKnown = true;
            _lastHitPublisher = hitPublisher;
            _lastHitTime = hitTime;
        }
        open = false;
        hitKnown = false;
        hitPublisher = 0;
        hitTime = 0.0;
        lineagePitcher = 0;
        lineageNumber = 0;
        _flightSequence = -1;
        localLandingSeen = false;
        localCrossingSeen = false;
        landingKnown = false;
        crossingKnown = false;
        catchKnown = false;
        catchHolder = 0;
        catchPublisher = 0;
        _landingHideLogged = false;
        _crossingHideLogged = false;
        sendLanding = false;
        sendCrossing = false;
        _waitHas[SlotLanding] = false;
        _waitHas[SlotCrossing] = false;
        tracking = false;
        _hasPrevious = false;
    }

    // The disc's centre: the point on the ground plane.
    public Vector3 DiscCenter(Vector3 point)
    {
        return new Vector3(point.x, _ground + groundOffset, point.z);
    }

    // The Quad is 1 x 1: its scale is the ball's diameter.
    public float DiscSize()
    {
        if (_ballRadius < 0f) _ballRadius = BallRadius();
        return 2f * _ballRadius;
    }

    private float BallRadius()
    {
        SphereCollider collider = ball != null ? ball.ballCollider : null;
        if (collider == null) return 0.0366f;
        Vector3 scale = collider.transform.lossyScale;
        return collider.radius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Max(Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
    }

    private int HistField(int entry, int field)
    {
        return _histFields[entry * Stride + field];
    }

    // ---- Server time (docs/development/server-time.md; ServerTimeRules is in Match/) ----

    private const double Period = 4294967.296;
    private const double HalfPeriod = 2147483.648;

    private static double Fold(double time)
    {
        if (time >= -HalfPeriod && time < HalfPeriod) return time;
        return time - System.Math.Floor((time + HalfPeriod) / Period) * Period;
    }

    // to - from, folded: positive when `to` is later.
    public static double Delta(double from, double to) { return Fold(to - from); }

    // ---- Logs (docs/development/diagnostic-logging.md, comp "marker") ----

    private void LogLocal(int kind, Vector3 position, double time)
    {
        if (!eventLogging) return;
        Evt("local", "\"kind\":\"" + KindName(kind) + "\"," + VecFields(position) + ",\"t\":" + Fixed(time) +
            ",\"ft\":" + Fixed(Delta(_flightStart, time)) + ",\"dt\":" + FixedStep(Time.fixedDeltaTime));
    }

    // Logs the fixed time step at Start and whenever it changed.
    private void LogStep(float step)
    {
        if (step == _loggedStep) return;
        _loggedStep = step;
        Evt("physics", "\"dt\":" + FixedStep(step));
    }

    private void Evt(string ev, string fields)
    {
        if (!eventLogging) return;
        Debug.Log("[VVBC-EVT] {\"fmt\":1,\"comp\":\"marker\",\"ev\":\"marker." + ev + "\",\"sv\":1,\"rt\":" +
            Fixed(Time.realtimeSinceStartupAsDouble) + ",\"st\":" + Fixed(Networking.GetServerTimeInSeconds()) +
            ",\"obs\":" + LocalId() + ",\"pitcher\":" + lineagePitcher + ",\"pitch\":" + lineageNumber +
            ",\"hitBy\":" + hitPublisher + ",\"hitT\":" + Fixed(hitTime) + (fields.Length > 0 ? "," + fields : "") + "}");
    }

    public static string KindName(int kind)
    {
        if (kind == KindLanding) return "landing";
        if (kind == KindFence) return "fence";
        if (kind == KindCrossing) return "crossing";
        return "unknown";
    }

    private static string VecFields(Vector3 v)
    {
        return "\"x\":" + Fixed(v.x) + ",\"y\":" + Fixed(v.y) + ",\"z\":" + Fixed(v.z);
    }

    // Culture-independent fixed point with three decimals.
    private static string Fixed(double value)
    {
        bool negative = value < 0.0;
        long scaled = (long)((negative ? -value : value) * 1000.0 + 0.5);
        long whole = scaled / 1000L;
        string fraction = ((int)(scaled - whole * 1000L)).ToString();
        while (fraction.Length < 3) fraction = "0" + fraction;
        return (negative ? "-" : "") + ((int)whole).ToString() + "." + fraction;
    }

    // A fixed time step with six decimals: 200 Hz and 200.1 Hz are told apart.
    private static string FixedStep(float step)
    {
        string micros = ((int)(step * 1000000.0 + 0.5)).ToString();
        while (micros.Length < 7) micros = "0" + micros;
        return micros.Substring(0, micros.Length - 6) + "." + micros.Substring(micros.Length - 6);
    }

    private int LocalId()
    {
        VRCPlayerApi local = Networking.LocalPlayer;
        return Utilities.IsValid(local) ? local.playerId : 0;
    }
}
