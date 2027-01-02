using Tsukimi;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

// Local posture recognizer and one pitch result per lineage. Swing sounds also
// work between pitches. Only the match owner changes the count.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class UmpirePitchReporterBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "UmpirePitchReporterBehaviour", "none" };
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
    [Header("References (the HomePlate's own)")]
    public MatchControllerBehaviour match;
    public BallBehaviour ball;
    public PitchCrossingBehaviour crossing;
    [Tooltip("The HomePlate's strike zone: its plate gives the direction toward the pitcher.")]
    public StrikeZoneBehaviour strikeZone;
    [Tooltip("The main field's HomePlate: its pitches are adjudicated by the practice umpire while no official match is in progress. Off for bullpens, batting lanes and every other HomePlate.")]
    public bool practiceField;

    [Header("Swing recognition")]
    [Tooltip("Physical plate width, independent of the adjusted strike zone.")]
    public float plateWidth = 0.4318f;
    [Tooltip("A pitch that bounced before the zone is reported this long after the bounce at the latest, when it never passes the plate. Default 1.")]
    public float bouncePlateTimeoutSeconds = 1f;
    [Tooltip("Seconds after the crossing the measured event may wait while the live play this client knows has no batter up (the previous pitch's play), checked every recordRetrySeconds; then it is recorded anyway.")]
    public float playWaitSeconds = 3f;
    public float recordRetrySeconds = 0.2f;

    private BatMotionBehaviour _motion;
    private PlayerEventCollectorBehaviour _collector;
    private float _nextLookup;
    private bool _waiting;
    private int _waitPitcher;
    private int _waitNumber;
    private int _waitFlags;
    private double _waitServerTime;
    private double _waitLocalTime;
    private Vector3 _waitPosition;
    // A measured event waiting for the live play and its batter on this client.
    private bool _recPending;
    private int _recPitcher;
    private int _recNumber, _recTraceId;
    private int _recFlags;
    private double _recServerTime;
    private Vector3 _recPosition;
    private double _recDeadline;
    private bool _recRetryScheduled;

    // ---- Diagnostics ----
    private int _reports;
    private int _swings;
    private int _unrecorded;
    private int _swingUnknown;
    private int _lastSwing, _recordSwing;
    private float _peakSpeed, _peakAngular;
    private SwingStroke _stroke;
    private int _side, _revision, _grip;
    private Vector3 _origin, _right, _forward;
    private float _depth, _length;
    private Vector2 _barrel;
    private bool _inBox, _tickPending, _missing, _observed, _held, _miss, _contact;
    private double _release, _releaseServer, _plate, _ground, _caught, _close;
    // The bat over the plate at the two observations around the plate crossing (SwingRules.Offers).
    private double _offerAt, _offerBeforeAt;
    private bool _offerNow, _offerBefore, _offer;
    private double _finish, _onset, _start, _lastSample, _ready, _passAt, _deepAt, _releaseSt, _contactAt, _decision;
    private float _sweetFraction, _batScale;
    private int _proof, _sounds, _proofSeq;
    private BattingFeedbackBehaviour _feedback;
    private AudioSource _sound;
    private AudioClip _clip;
    private float _volume;
    // The personal volume of the play sounds (crowd-audio.md#personal-volume-d6).
    private CrowdSoundSettingsBehaviour _soundSettings;
    private UdonBehaviour _self;

    public int GetReportCount() { return _reports; }
    public int GetSwingCount() { return _swings; }
    public int GetUnrecordedCount() { return _unrecorded; }
    public int GetSwingUnknownCount() { return _swingUnknown; }
    public int GetLastSwing() { return _lastSwing; }
    public float GetLastPeakSpeed() { return _peakSpeed; }
    public float GetLastPeakAngularSpeed() { return _peakAngular; }

#if VVBC_PROFILING
    void Start()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_Start();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_Start()
#else
    void Start()
#endif
    {
        _evtOn = true;
        if (crossing == null) return;
        crossing.resultListener = (UdonBehaviour)(Component)this;
        // The lane's ball: the one its crossing observes, unless set.
        if (ball == null) ball = crossing.flight;
        _self = (UdonBehaviour)(Component)this;
        if (ball != null)
        {
            ball.RegisterPresentationListener(_self);
            ball.pitchFactListener = _self;
        }
        if (strikeZone == null) strikeZone = crossing.zone;
        if (strikeZone != null) strikeZone.swingListener = _self;
        _sound = GetComponent<AudioSource>();
        _OnSwingAccess();
    }

    private void PreparePlate()
    {
        if (strikeZone == null) return;
        Transform plate = strikeZone.PlateTransform();
        _origin = plate.position;
        _forward = StrikeZoneGeometry.Forward(plate.forward);
        _right = StrikeZoneGeometry.Right(_forward);
        _depth = strikeZone.plateDepth;
        _side = strikeZone.LocalSwingSide();
    }

    private void BindSwing()
    {
        BatMotionBehaviour motion = Motion();
        if (motion == null)
        {
            if (_inBox) SendCustomEventDelayedSeconds(nameof(_RetrySwingBinding), 0.5f);
            return;
        }
        motion.swingPoseListener = _self;
        if (_sound == null || _clip != null) return;
        GameObject settingsObject = GameObject.Find(CrowdBehaviour.SettingsName);
        if (settingsObject != null) _soundSettings = settingsObject.GetComponent<CrowdSoundSettingsBehaviour>();
        GameObject go = GameObject.Find(VVBCConfigRootBehaviour.ObjectName);
        if (go == null) return;
        VVBCConfigRootBehaviour config = go.GetComponent<VVBCConfigRootBehaviour>();
        if (config == null) return;
        _clip = config.batSwingClip;
        _volume = Mathf.Clamp01(config.batSwingVolume);
    }

    public void _RetrySwingBinding() { if (_inBox && _motion == null) BindSwing(); }

    public void _OnSwingAccess()
    {
        bool before = _inBox;
        _inBox = strikeZone != null && strikeZone.IsLocalOccupant();
        // A pitch being judged keeps its plate, its stroke and the pose stream until it closes
        // (SealTrace catches up with the box): a batter walking off on ball four or running on
        // an uncaught third strike is still measured, not unknown.
        if (_waiting || _tail) return;
        if (_inBox)
        {
            int side = _side;
            PreparePlate();
            if (!before || side != _side) _stroke.BreakTrack();
            BindSwing();
        }
        else if (before)
        {
            _stroke.BreakTrack();
            UnbindSwing();
        }
    }

    private void UnbindSwing()
    {
        if (_motion != null && _motion.swingPoseListener == _self) _motion.swingPoseListener = null;
    }

    private Vector3 LocalVector(Vector3 v)
    {
        return new Vector3(Vector3.Dot(v, _right) * _side, v.y, Vector3.Dot(v, _forward));
    }

    // Published by BatMotion after SolveOwnerPose, even on the first valid frame.
    public void _OnSwingPose()
    {
        if (_motion == null || (!_inBox && !_waiting && !_tail)) return;
        double time = _motion.swingTime;
        int revision = _motion.contactHistoryRevision;
        int grip = _motion.swingGrip;
        Vector3 root = _motion.swingRoot;
        Vector3 sweet = _motion.swingSweet;
        Vector3 axis = _motion.swingRotation * Vector3.up;
        if (_revision != revision || _grip != grip || _length <= 0f)
            BindBat(revision, grip, Vector3.Dot(sweet - root, axis), _motion.sweetSpotNormalized, _motion.batLength,
                _motion.contactStartNormalized, _motion.contactEndNormalized);
        if (ObservePose(time, root, sweet, axis)) CompleteStroke();
        if (_waiting || _tail) RecordFrame(time);
    }

    // A new grip or a reset history only measures the bat again: along is the sweet spot's distance from the
    // root. The stroke goes on, and its own continuity checks decide whether the pose still follows.
    private void BindBat(int revision, int grip, float along, float fraction, float batLength, float contactStart, float contactEnd)
    {
        _revision = revision;
        _grip = grip;
        _sweetFraction = fraction;
        _length = fraction > 0f ? along / fraction : 0f;
        _batScale = batLength > 0f ? _length / batLength : 0f;
        _barrel = new Vector2(_length * Mathf.Max(0.5f, contactStart), _length * contactEnd);
    }

    // One solved pose in world space. True when it completes a stroke.
    private bool ObservePose(double time, Vector3 root, Vector3 sweet, Vector3 axis)
    {
        if (_side == 0)
        {
            float side = Vector3.Dot(root - _origin, _right);
            if (Mathf.Abs(side) > 0.1f) _side = side < 0f ? 1 : -1;
        }
        if (_side == 0 || _depth <= 0f)
        {
            _stroke.BreakTrack();
            return false;
        }
        Vector3 localRoot = LocalVector(root - _origin);
        Vector3 localAxis = LocalVector(axis);
        bool through = _stroke.Observe(time, localRoot, localAxis,
            Vector3.Dot(sweet - _origin, _forward), _length, _barrel, plateWidth, _depth);
        if (_waiting || _tail)
        {
            // The deep pose, or the bat far in front of the plate, is the swing at this pitch, whatever follows
            // it (the follow-through often leaves the measurable range, and a hand leaving the bat turns it back).
            if ((_stroke.reached || (_stroke.deepAt == time && _stroke.phase >= SwingStroke.Deep)) && time >= _release &&
                ((_plate < 0 && _ground < 0 && _caught < 0) || !IsSwing()))
            {
                _ready = _stroke.readyAt;
                // passAt belongs to an earlier stroke, or was never set, while this one has not passed.
                _passAt = _stroke.pass != 0 ? _stroke.passAt : -1;
                _deepAt = time;
                _finish = time;
                _onset = _stroke.motionAt;
                _start = _stroke.startedAt;
                _proof = _stroke.pass;
                _passFrame = _lastPassFrame;
                _proofSeq = _stroke.serial;
            }
            // Keep the last observation not after the plate crossing and the first one after it.
            if (_plate < 0 || _offerAt <= _plate)
            {
                _offerBeforeAt = _offerAt;
                _offerBefore = _offerNow;
                _offerAt = time;
                _offerNow = SwingRules.Offers(localRoot, localAxis, _barrel, plateWidth, _depth);
            }
        }
        return through;
    }

    private void CompleteStroke()
    {
        if (!_inBox || _sound == null || _clip == null || _volume <= 0f) return;
        if (_waiting || _tail) _sounds++;
        _sound.PlayOneShot(_clip, _soundSettings != null ? _volume * _soundSettings.playVolume : _volume);
    }

    // The window opens at the release this client saw: a swing far too early is still a swing.
    private bool IsSwing()
    {
        return _finish >= _release && SwingRules.Eligible(_onset, _start, _finish, _release, _close);
    }

    // The bat was over the plate at an observation next to the plate crossing.
    private bool Offered()
    {
        if (_plate < 0) return false;
        return (_offerNow && _offerAt >= 0 && System.Math.Abs(_offerAt - _plate) <= SwingRules.OfferGap) ||
            (_offerBefore && _offerBeforeAt >= 0 && System.Math.Abs(_offerBeforeAt - _plate) <= SwingRules.OfferGap);
    }

    private void ScheduleTick()
    {
        if (_tickPending) return;
        _tickPending = true;
        SendCustomEventDelayedFrames(nameof(_SwingTick), 1);
    }

    // A scheduled Update evaluates the preceding PostLateUpdate. Callbacks never
    // create poses or move the absolute deadlines, even on a slow frame.
    public void _SwingTick()
    {
        _tickPending = false;
        double now = Time.timeAsDouble;
        if (_waiting) EvaluateWindow(now);
        if (_tail && (!StillSwinging(now) || now >= _release + HistoryHoldSeconds)) SealTrace();
        if (_waiting || _tail) PrepareFrame(now);
        else if (_queued > 0) DrainTrace(now);
        if (_waiting || _tail || _queued > 0) ScheduleTick();
    }

    private bool StillSwinging(double now)
    {
        if (_stroke.phase == SwingStroke.Ready) return _stroke.motionAt >= 0 && now <= _stroke.motionAt + SwingRules.ConfirmLimit;
        return (_stroke.phase == SwingStroke.Started || _stroke.phase == SwingStroke.Deep) &&
            now <= _stroke.startedAt + SwingRules.StrokeLimit;
    }

    private const double HistoryHoldSeconds = 4.0;

    public void _OnBallPitchReleased()
    {
        // First of all: PlayRecordBehaviour tells from them that this Behaviour still runs.
        if (ball != null)
        {
            noticedPitcher = ball.releasedPitchPitcher;
            noticedNumber = ball.releasedPitchNumber;
        }
        if (_watchReceiver != null) _StopWatching();
        if (ball == null || match == null || strikeZone == null) return;
        int pitcher = ball.releasedPitchPitcher;
        int number = ball.releasedPitchNumber;
        if (pitcher > 0 && number > 0 && pitcher == _waitPitcher && number == _waitNumber) return;
        if (_waiting) AbortPitch("Overlap");
        if (_tail) SealTrace();
        if (match.IsPracticeActive() && !practiceField) return;
        if (practiceField) match.NotePitchCandidate(pitcher, number);
        if (!MayBeBatter()) { LogNotBatter(); return; }
        // An unrelated lane must not take over the local player's occupied plate.
        if (!_inBox && !practiceField)
        {
            BatMotionBehaviour held = Motion();
            if (held != null && held.swingPoseListener != null && held.swingPoseListener != _self) return;
        }
        if (_recPending)
        {
            _recDeadline = 0;
            TryRecord();
        }
        _waitPitcher = pitcher;
        _waitNumber = number;
        _waiting = true;
        _release = Time.timeAsDouble;
        _releaseServer = Networking.GetServerTimeInSeconds();
        _releaseSt = ball.releasedPitchServerTime;
        _ready = _passAt = _deepAt = _contactAt = _decision = -1;
        _plate = _ground = _caught = _finish = _start = _onset = _lastSample = -1;
        _close = _release + HistoryHoldSeconds;
        _offerAt = _offerBeforeAt = -1;
        _observed = _held = _missing = _miss = _contact = _offerNow = _offerBefore = _offer = false;
        _proof = _proofSeq = _sounds = 0;
        _peakSpeed = _peakAngular = 0f;
        _waitFlags = ContactRules.PitchFlagNoCrossing;
        _waitLocalTime = _release;
        _waitServerTime = _releaseServer;
        _waitPosition = ball.releasedPitchPosition;
        PreparePlate();
        BindSwing();
        _feedback = ball.feedbackListener != null ? ball.feedbackListener.GetComponent<BattingFeedbackBehaviour>() : null;
        if (_feedback != null) _feedback.BeginSwingPitch(pitcher, number);
        BeginTrace();
        PrepareFrame(_release);
        ScheduleTick();
    }

    private bool SamePitch(int pitcher, int number)
    {
        return _waiting && pitcher == _waitPitcher && number == _waitNumber;
    }

    private void RefreshWindow()
    {
        _close = SwingRules.Close(_plate, _ground, _caught, Mathf.Max(0.1f, bouncePlateTimeoutSeconds));
    }

    private void SaveFact(double time, Vector3 position)
    {
        _waitLocalTime = time;
        _waitServerTime = ServerTimeRules.Add(_releaseServer, time - _release);
        _waitPosition = position;
    }

    public void _OnPitchCaught()
    {
        if (_caught >= 0 || _contact || !SamePitch(ball.factPitcher, ball.factNumber)) return;
        double now = Time.timeAsDouble;
        if (now > _close) return;
        _caught = now;
        if (_plate < 0 && _ground < 0) SaveFact(now, ball.pitchFactPoint);
        RefreshWindow();
    }

    public void _OnPitchContact()
    {
        if (!SamePitch(ball.factPitcher, ball.factNumber)) return;
        _contact = true;
        _contactAt = Time.timeAsDouble;
        if (_plate < 0 && _ground < 0) SaveFact(Time.timeAsDouble, ball.pitchFactPoint);
    }

    public void _OnBallBattedFlightStarted()
    {
        if (ball != null && SamePitch(ball.CurrentLineagePitcher(), ball.CurrentLineageNumber())) _contact = true;
    }

    public void _OnPitchAborted()
    {
        if (ball != null && SamePitch(ball.releasedPitchPitcher, ball.releasedPitchNumber)) AbortPitch("Stale");
    }

    public void _OnPitchCrossingResult()
    {
        if (match == null || ball == null || crossing == null) return;
        // The practice umpire is the main field's only: a reporter elsewhere reports official pitches only.
        if (match.IsPracticeActive() && !practiceField) return;
        int pitcher = ball.CurrentLineagePitcher();
        int number = ball.CurrentLineageNumber();
        // Every client: what this client's crossing saw stands in on the MatchManager Owner when
        // the batter's pitch result never arrives (docs/development/automatic-umpire.md#default-rulings).
        if (pitcher > 0 && number > 0 && StandsIn(SamePitch(pitcher, number), crossing.contactEnded))
            match.ObservePitchOutcome(pitcher, number, OutcomeFlags(crossing.hasResult, crossing.isStrike, crossing.bounced, false));
        if (!SamePitch(pitcher, number))
        {
            if (pitcher > 0 && number > 0 && crossing.hasResult)
            {
                _watchPitcher = pitcher;
                _watchNumber = number;
                _WatchResult();
            }
            return;
        }
        _waitFlags = OutcomeFlags(crossing.hasResult, crossing.isStrike, crossing.bounced, crossing.contactEnded);
        _contact = _contact || crossing.contactEnded;
        if (_contact && _contactAt < 0) _contactAt = Time.timeAsDouble;
        if (!crossing.hasResult) return;
        double time = Time.timeAsDouble - System.Math.Max(0.0, Time.fixedTimeAsDouble - crossing.resultTime);
        if (crossing.bounced)
        {
            _ground = time;
            _waitFlags |= ContactRules.PitchFlagNoCrossing;
        }
        else _plate = time;
        SaveFact(time, crossing.bounced ? ball.transform.position : crossing.resultCrossing);
        RefreshWindow();
    }

    public void _OnPitchPlateReached()
    {
        if (crossing == null || !SamePitch(ball.CurrentLineagePitcher(), ball.CurrentLineageNumber()) || _ground < 0) return;
        _contact = _contact || crossing.contactEnded;
        if (!crossing.plateReached) return;
        double time = Time.timeAsDouble - System.Math.Max(0.0, Time.fixedTimeAsDouble - crossing.plateTime);
        if (time > _ground + Mathf.Max(0.1f, bouncePlateTimeoutSeconds)) return;
        _plate = time;
        _waitFlags &= ~ContactRules.PitchFlagNoCrossing;
        SaveFact(time, crossing.platePoint);
        RefreshWindow();
    }

    private void EvaluateWindow(double now)
    {
        if (!_contact && _plate < 0 && _ground < 0 && _caught < 0)
        {
            if (now >= _release + HistoryHoldSeconds) AbortPitch("NoOutcome");
            return;
        }
        if (JudgeWindow(now)) ReportWindow();
    }

    // False while the swing window of a pitch with an outcome is still open; then _lastSwing is the answer.
    private bool JudgeWindow(double now)
    {
        bool expired = now >= _release + HistoryHoldSeconds;
        double due = _stroke.Deadline(_release, _close);
        _offer = Offered();
        bool yes = _offer || IsSwing();
        if (!_contact && !(yes && _caught >= 0) && !expired && now <= due) return false;
        bool unknown = _missing || (_previousHeld && _slot >= 0 && _frameData[_slot * Columns + 2] == 0) || (_held && (!_observed || _stroke.phase == SwingStroke.Deep ||
            _lastSample < System.Math.Min(_close, now) - SwingRules.Gap)) || (expired && now <= due);
        _lastSwing = yes ? SwingRules.SwingYes : unknown ? SwingRules.SwingUnknown : SwingRules.SwingNo;
        if (!_held && _motion != null && !_missing) _lastSwing = SwingRules.SwingNo;
        return true;
    }

    private void AbortPitch(string reason)
    {
        _waiting = false;
        _lastSwing = SwingRules.SwingUnknown;
        SealTrace();
        Evt("pitch", "drop", "\"id\":" + _traceId + ",\"reason\":\"" + reason + "\",\"pitcher\":" + _waitPitcher + ",\"pitch\":" + _waitNumber);
    }

    // The swing's flag: a swing, or the swing could not be told (the engine then rules no swing
    // and logs it). A pitch the bat made contact with is always a swing, whatever was measured.
    public static int SwingFlags(int flags, int swing)
    {
        if (swing == SwingRules.SwingYes || (flags & ContactRules.PitchFlagContact) != 0)
            return (flags | ContactRules.PitchFlagSwing) & ~ContactRules.PitchFlagSwingUnknown;
        if (swing == SwingRules.SwingUnknown) return flags | ContactRules.PitchFlagSwingUnknown;
        return flags;
    }

    // Whether this client's crossing may stand in for the batter's pitch result: not a crossing
    // predicted for a pitch another player hit, which is for the phantom only.
    public static bool StandsIn(bool ownPitch, bool contactEnded)
    {
        return ownPitch || !contactEnded;
    }

    public static int OutcomeFlags(bool hasResult, bool isStrike, bool bounced, bool contact)
    {
        int flags = 0;
        if (!hasResult) flags |= ContactRules.PitchFlagNoCrossing;
        if (hasResult && isStrike) flags |= ContactRules.PitchFlagZoneStrike;
        if (bounced) flags |= ContactRules.PitchFlagBounced;
        if (contact) flags |= ContactRules.PitchFlagContact;
        return flags;
    }

    private void ReportWindow()
    {
        _waiting = false;
        _decision = Time.timeAsDouble;
        if (_motion != null && _motion.TryGetMeasuredPeaks(_release, _decision))
        {
            _peakSpeed = _motion.measuredPeakReferenceSpeed;
            _peakAngular = _motion.measuredPeakAngularSpeed;
        }
        int flags = SwingFlags(_waitFlags | (_contact ? ContactRules.PitchFlagContact : 0), _lastSwing);
        _paintFlags = flags;
        if (crossing != null) _PaintPhantom();
        if ((flags & ContactRules.PitchFlagSwing) != 0)
        {
            _swings++;
            if (!_contact && _feedback != null) _miss = _feedback.ConfirmSwingMiss(_waitPitcher, _waitNumber);
        }
        else if (_lastSwing == SwingRules.SwingUnknown) _swingUnknown++;
        // Local practice launches without a game pitch ID can still be diagnosed
        // and shown, but must never enter the authoritative collector.
        if (_waitPitcher <= 0 || _waitNumber <= 0)
        {
            Evt("pitch", "drop", "\"reason\":\"NoLineage\",\"id\":" + _traceId);
            _tail = _contact && StillSwinging(_decision);
            if (!_tail) SealTrace();
            return;
        }
        _recordSwing = _lastSwing;
        _recPending = true;
        _recPitcher = _waitPitcher;
        _recNumber = _waitNumber;
        _recTraceId = _traceId;
        _recFlags = flags;
        _recServerTime = _waitServerTime;
        _recPosition = _waitPosition;
        double age = System.Math.Max(0, ServerTimeRules.Delta(_releaseSt, _releaseServer));
        _recDeadline = System.Math.Min(_release + 4.5 - age, _waitLocalTime + Mathf.Max(0f, playWaitSeconds));
        TryRecord();
        _tail = _contact && StillSwinging(_decision);
        if (!_tail) SealTrace();
    }

    // ---- Phantom colour (every client shows the batter's pitch result) ----
    private MatchEventReceiverBehaviour _watchReceiver;
    private PlayerEventCollectorBehaviour _watchFrom;
    private int _watchPitcher, _watchNumber, _paintFlags;
    private bool _painted;

    // These are public and work on fields: calls into other Behaviours stay out of the large
    // methods that need them (docs/development/tsharp-performance.md).
    public void _PaintPhantom()
    {
        crossing.ApplyResult((_paintFlags & ContactRules.PitchFlagZoneStrike) != 0, (_paintFlags & ContactRules.PitchFlagSwing) != 0,
            (_paintFlags & ContactRules.PitchFlagContact) != 0);
    }

    // Not this client's pitch to report: its phantom takes the colour of the batter's pitch result,
    // read from the batter's collector now or when it arrives (the receiver tells this reporter).
    // Only the player in this lane's box counts (a synced field: asking the match for the batter
    // up costs far more code here).
    // For pitch _watchPitcher/_watchNumber.
    public void _WatchResult()
    {
        PlayerEventCollectorBehaviour local = Collector();
        MatchEventReceiverBehaviour receiver = local != null ? local.receiver : null;
        if (receiver == null) return;
        int batter = strikeZone != null ? strikeZone.occupantPlayerId : 0;
        if (batter <= 0) return;
        _watchFrom = receiver.FindCollector(batter);
        _PaintWatched();
        if (_painted) return;
        _watchReceiver = receiver;
        receiver.pitchResultSource = batter;
        receiver.pitchResultListener = _self;
    }

    // Reads _watchFrom; _painted tells whether it held the watched pitch's result.
    public void _PaintWatched()
    {
        _painted = false;
        if (_watchFrom == null) return;
        int flags = ContactRules.FindPitchResult(_watchFrom.GetRecords(), _watchPitcher, _watchNumber);
        if (flags < 0) return;
        _paintFlags = flags;
        _PaintPhantom();
        _painted = true;
    }

    public void _StopWatching()
    {
        if (_watchReceiver.pitchResultListener == _self) _watchReceiver.pitchResultListener = null;
        _watchReceiver = null;
    }

    public void _OnBatterEventsArrived()
    {
        if (_watchReceiver == null || crossing == null) return;
        _watchFrom = _watchReceiver.arrivedCollector;
        _PaintWatched();
        if (_painted) _StopWatching();
    }

    // The local player may be the batter of this pitch: the batter of the live play this client
    // knows, or the player in the main field's box (official or practice: the live play, or its
    // batter, may not have reached this client yet). Whether they are the batter is decided by the
    // receiver, never here (docs/development/automatic-umpire.md#pitch-result-batters-client).
    private bool MayBeBatter()
    {
        VRCPlayerApi local = Networking.LocalPlayer;
        if (!Utilities.IsValid(local)) return false;
        if (match.AdjLive() && match.AdjBatterId() == local.playerId) return true;
        if (!practiceField) return false;
        if (strikeZone == null) return match.IsPracticeActive();
        return strikeZone.occupantPlayerId == local.playerId;
    }

    // Records the event at once: a play not known yet is the collector's to wait for (the event
    // is placed in the play that started no later than it), and a batter other than the one this
    // client knows is the receiver's to refuse (logged there, shown on the console). Only a live
    // play with no batter up (the plate appearance ended in it, e.g. ball four in practice) is the
    // previous pitch's: the event waits up to playWaitSeconds for the next play, then is recorded.
    private void TryRecord()
    {
        if (!_recPending) return;
        bool previousPlay = match != null && match.AdjLive() && match.AdjBatterId() <= 0;
        if (!previousPlay || Time.timeAsDouble >= _recDeadline)
        {
            _recPending = false;
            PlayerEventCollectorBehaviour collector = Collector();
            int slot = collector != null
                ? collector.RecordWithArg(ContactRules.TypePitchResult, _recPitcher, ContactRules.NoBase, _recFlags, _recPosition, 0, 0, 0, _recNumber, _recServerTime)
                : -1;
            if (slot < 0)
            {
                _unrecorded++;
                LogDrop(collector == null ? "NoCollector" : "CollectorRefused");
                return;
            }
            _reports++;
            Evt("pitch", "report", "\"id\":" + _recTraceId + ",\"pitcher\":" + _recPitcher + ",\"pitch\":" + _recNumber + ",\"play\":" + match.AdjPlayId()
                + ",\"live\":" + (match.AdjLive() ? "true" : "false") + ",\"batterUp\":" + (match.AdjLive() ? match.AdjBatterId() : 0)
                + ",\"flags\":" + _recFlags + ",\"flagNames\":\"" + FlagNames(_recFlags) + "\",\"swing\":\"" + SwingName(_recordSwing) + "\"");
            return;
        }
        if (_recRetryScheduled) return;
        _recRetryScheduled = true;
        SendCustomEventDelayedSeconds(nameof(_RetryRecord), Mathf.Min(Mathf.Max(0.05f, recordRetrySeconds),
            (float)(_recDeadline - Time.timeAsDouble)));
    }

#if VVBC_PROFILING
    public void _RetryRecord()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_RetryRecord();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_RetryRecord()
#else
    public void _RetryRecord()
#endif
    {
        _recRetryScheduled = false;
        TryRecord();
    }

    private BatMotionBehaviour Motion()
    {
        if (_motion != null) return _motion;
        VRCPlayerApi player = Networking.LocalPlayer;
        if (!Utilities.IsValid(player)) return null;
        GameObject[] objects = Networking.GetPlayerObjects(player);
        if (objects == null) return null;
        for (int i = 0; i < objects.Length; i++)
        {
            if (objects[i] == null) continue;
            BatMotionBehaviour candidate = objects[i].GetComponentInChildren<BatMotionBehaviour>(true);
            if (candidate != null) { _motion = candidate; break; }
        }
        return _motion;
    }

    private PlayerEventCollectorBehaviour Collector()
    {
        if (_collector != null) return _collector;
        if (Time.timeAsDouble < _nextLookup) return null;
        _nextLookup = Time.time + 2f;
        _collector = ContactLookup.LocalCollector();
        return _collector;
    }

    // ---- Diagnostic log (docs/development/diagnostic-logging.md) ----
    // Written only after Start (Udon runs Start before any other event), so a test that never runs
    // Start reads no clock. The same block is in each logging Behaviour (no shared helper types).

    private bool _evtOn;

    private void Evt(string component, string ev, string fields)
    {
        if (!_evtOn) return;
        VRCPlayerApi local = Networking.LocalPlayer;
        Debug.Log("[VVBC-EVT] {\"fmt\":1,\"comp\":\"" + component + "\",\"ev\":\"" + component + "." + ev
            + "\",\"sv\":1,\"rt\":" + EvtFixed(Time.realtimeSinceStartupAsDouble) + ",\"st\":" + EvtFixed(Networking.GetServerTimeInSeconds())
            + ",\"obs\":" + (Utilities.IsValid(local) ? local.playerId : 0) + (fields.Length > 0 ? "," + fields : "") + "}");
    }

    // Culture-independent fixed point with three decimals.
    private static string EvtFixed(double value)
    {
        bool negative = value < 0.0;
        long scaled = (long)((negative ? -value : value) * 1000.0 + 0.5);
        long whole = scaled / 1000L;
        string fraction = ((int)(scaled - whole * 1000L)).ToString();
        while (fraction.Length < 3) fraction = "0" + fraction;
        return (negative ? "-" : "") + ((int)whole).ToString() + "." + fraction;
    }

    // A pitch this client does not report: the local player is neither the batter it knows nor in
    // the main field's box (logged only for a player in this plate's box).
    private void LogNotBatter()
    {
        if (!_evtOn || strikeZone == null) return;
        VRCPlayerApi local = Networking.LocalPlayer;
        if (!Utilities.IsValid(local) || strikeZone.occupantPlayerId != local.playerId) return;
        bool live = match.AdjLive();
        Evt("pitch", "drop", "\"reason\":\"" + (live ? "NotBatterUp" : "NotLive") + "\",\"batterUp\":" + (live ? match.AdjBatterId() : 0)
            + ",\"play\":" + match.AdjPlayId() + ",\"practice\":" + (match.IsPracticeActive() ? "true" : "false"));
    }

    private void LogDrop(string reason)
    {
        if (!_evtOn) return;
        Evt("pitch", "drop", "\"id\":" + _recTraceId + ",\"reason\":\"" + reason + "\",\"pitcher\":" + _recPitcher + ",\"pitch\":" + _recNumber
            + ",\"play\":" + match.AdjPlayId() + ",\"batterUp\":" + (match.AdjLive() ? match.AdjBatterId() : 0));
    }

    public static string FlagNames(int flags)
    {
        string names = "";
        if ((flags & ContactRules.PitchFlagZoneStrike) != 0) names += "zone ";
        if ((flags & ContactRules.PitchFlagBounced) != 0) names += "bounced ";
        if ((flags & ContactRules.PitchFlagSwing) != 0) names += "swing ";
        if ((flags & ContactRules.PitchFlagContact) != 0) names += "contact ";
        if ((flags & ContactRules.PitchFlagNoCrossing) != 0) names += "noCrossing ";
        if ((flags & ContactRules.PitchFlagSwingUnknown) != 0) names += "swingUnknown ";
        return names.Trim();
    }

    public static string SwingName(int swing)
    {
        if (swing == SwingRules.SwingYes) return "yes";
        if (swing == SwingRules.SwingNo) return "no";
        return "unknown";
    }
}
