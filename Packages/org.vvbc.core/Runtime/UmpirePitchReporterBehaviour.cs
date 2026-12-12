using Tsukimi;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

// The batter's own observation of a manual pitch, sent to the umpire engine as one PitchResult
// event of the batter's PlayerObject event stream (docs/development/automatic-umpire.md#pitch-result).
// It sits on the HomePlate (one per lane) and acts only on the client of the batter of the plate
// appearance in progress, during a live play, for a pitch with a PitchLineage (a manual pitch;
// batting-pitcher pitches have none and are never reported).
//
// When the lane's PitchCrossing has this pitch's outcome on this client (the crossing at the
// zone snapshot the pitch was released with, or the bat contact), the swing is measured from the
// bat's own motion history around the crossing after a short window, and the event is recorded:
// zone strike, bounced, swing (or swing unknown), local contact, no crossing. A pitch that touched
// the ground before the zone is a bounce, but the batter can still swing at it: the report then
// waits for the ball to pass the plate (PitchCrossing watches the flight on) and measures the
// swing there, or, when it never gets there within bouncePlateTimeoutSeconds, over the whole
// time since the bounce. One event per pitch. It is a fact, never a call; the engine decides on
// the MatchManager Owner. It lives in Runtime/ because it reads the Ball, the Bat and the match
// (T# sees the own folder and below).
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
    [Tooltip("Seconds before the plate crossing the swing window starts. Default 0.25.")]
    public float swingWindowBeforeSeconds = 0.25f;
    [Tooltip("Seconds after the crossing the window ends (the report waits for it). Default 0.12.")]
    public float swingWindowAfterSeconds = 0.12f;
    [Tooltip("Lowest peak sweet-spot speed of a swing, in m/s. Default 9.")]
    public float swingMinSpeed = 9f;
    [Tooltip("Lowest peak bat angular speed of a swing, in degrees per second. Default 360.")]
    public float swingMinAngularSpeed = 360f;
    [Tooltip("Lowest turn of the bat's horizontal direction within the window, in degrees. Default 45.")]
    public float swingMinSweepDegrees = 45f;
    [Tooltip("Require the sweet spot to come toward the pitcher within the window.")]
    public bool swingRequireForward = true;
    [Tooltip("Lowest forward motion of the sweet spot toward the pitcher, in metres. Default 0.1.")]
    public float swingMinForward = 0.1f;
    [Tooltip("A pitch that bounced before the zone is reported this long after the bounce at the latest, when it never passes the plate. Default 1.")]
    public float bouncePlateTimeoutSeconds = 1f;
    [Tooltip("Seconds after the crossing the measured event may wait while the live play this client knows has no batter up (the previous pitch's play), checked every recordRetrySeconds; then it is recorded anyway.")]
    public float playWaitSeconds = 3f;
    public float recordRetrySeconds = 0.2f;

    private BatMotionBehaviour _motion;
    private PlayerEventCollectorBehaviour _collector;
    private float _nextLookup;
    private int _reportedPitcher;
    private int _reportedNumber;
    private bool _waiting;
    private int _waitPitcher;
    private int _waitNumber;
    private int _waitFlags;
    private double _waitServerTime;
    private double _waitLocalTime;
    private Vector3 _waitPosition;
    // A bounced pitch waiting for the plate (or the timeout) before its swing window is known.
    private bool _waitPlate;
    private double _plateDeadline;
    // A measured event waiting for the live play and its batter on this client.
    private bool _recPending;
    private int _recPitcher;
    private int _recNumber;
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
    private SwingMeasure _lastMeasure;
    private int _lastSwing;

    public int GetReportCount() { return _reports; }
    public int GetSwingCount() { return _swings; }
    public int GetUnrecordedCount() { return _unrecorded; }
    public int GetSwingUnknownCount() { return _swingUnknown; }
    public int GetLastSwing() { return _lastSwing; }
    public float GetLastPeakSpeed() { return _lastMeasure.peakSpeed; }
    public float GetLastPeakAngularSpeed() { return _lastMeasure.peakAngularSpeed; }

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
        // Pitch releases: the bat's history is kept from the release to the report.
        if (ball != null) ball.RegisterPresentationListener((UdonBehaviour)(Component)this);
    }

    // ---- The bat's motion history over the whole pitch ----
    // Bat Motion records the bat only while a contact listener is active, and the lane's contact
    // zone stops listening when the pitch stops (a catch right behind the plate), before the swing
    // window is over. The reporter therefore listens itself from the release of a pitch until its
    // report (or historyHoldSeconds), while the local player holds their bat, so the swing can
    // always be measured (it handles no contact pose event).
    private const float HistoryHoldSeconds = 4f;
    private bool _historyHeld;
    private double _historyDeadline;

    // The ball: a pitch was launched on this client.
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
        BatMotionBehaviour motion = Motion();
        if (motion == null || !motion.IsLocallyHeld()) return;
        _historyDeadline = Time.timeAsDouble + HistoryHoldSeconds;
        if (_historyHeld) return;
        _historyHeld = true;
        motion.RegisterContactListener((UdonBehaviour)(Component)this, true);
        SendCustomEventDelayedSeconds(nameof(_ReleaseBatHistory), HistoryHoldSeconds);
    }

    // The hold's time limit (a pitch never reported here: not the batter, no crossing event).
#if VVBC_PROFILING
    public void _ReleaseBatHistory()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_ReleaseBatHistory();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_ReleaseBatHistory()
#else
    public void _ReleaseBatHistory()
#endif
    {
        if (!_historyHeld) return;
        float remaining = (float)(_historyDeadline - Time.timeAsDouble);
        if (remaining > 0.01f)
        {
            // A newer pitch moved the limit.
            SendCustomEventDelayedSeconds(nameof(_ReleaseBatHistory), remaining);
            return;
        }
        ReleaseBatHistory();
    }

    private void ReleaseBatHistory()
    {
        if (!_historyHeld) return;
        _historyHeld = false;
        if (_motion != null) _motion.SetContactListenerActive((UdonBehaviour)(Component)this, false);
    }

    // PitchCrossing: this pitch's outcome on this client is known.
#if VVBC_PROFILING
    public void _OnPitchCrossingResult()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnPitchCrossingResult();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnPitchCrossingResult()
#else
    public void _OnPitchCrossingResult()
#endif
    {
        if (match == null || ball == null || crossing == null) return;
        // The practice umpire is the main field's only: a reporter elsewhere reports official pitches only.
        if (match.IsPracticeActive() && !practiceField) return;
        int pitcher = ball.CurrentLineagePitcher();
        int number = ball.CurrentLineageNumber();
        // Every client: what this client's crossing saw stands in on the MatchManager Owner when
        // the batter's pitch result never arrives (docs/development/automatic-umpire.md#default-rulings).
        if (pitcher > 0 && number > 0)
            match.ObservePitchOutcome(pitcher, number, OutcomeFlags(crossing.hasResult, crossing.isStrike, crossing.bounced, false));
        // The live play and its batter are checked when the event is recorded: a practice play
        // begins at the release, and this client may hear of it only after the crossing.
        if (!MayBeBatter())
        {
            LogNotBatter();
            return;
        }
        if (pitcher <= 0 || number <= 0)
        {
            Evt("pitch", "drop", "\"reason\":\"NoLineage\",\"pitcher\":" + pitcher + ",\"pitch\":" + number);
            return;
        }
        if (pitcher == _reportedPitcher && number == _reportedNumber) return;
        if (_recPending && pitcher == _recPitcher && number == _recNumber) return;
        if (_waiting && pitcher == _waitPitcher && number == _waitNumber) return;
        // Crossing time on this client's fixed clock, moved onto the server clock.
        float age = crossing.hasResult ? Mathf.Max(0f, (float)(Time.fixedTimeAsDouble - crossing.resultTime)) : 0f;
        _waiting = true;
        _waitPitcher = pitcher;
        _waitNumber = number;
        _waitFlags = OutcomeFlags(crossing.hasResult, crossing.isStrike, crossing.bounced, crossing.contactEnded);
        _waitBatHeld = BatHeldNow();
        _waitServerTime = ServerTimeRules.Add(Networking.GetServerTimeInSeconds(), -age);
        _waitLocalTime = Time.timeAsDouble - age;
        _waitPosition = crossing.hasResult ? crossing.resultCrossing : ball.transform.position;
        _waitPlate = crossing.bounced && crossing.PlateWatching();
        if (_waitPlate)
        {
            // The bounce is not the end of the pitch for the batter: wait for the plate.
            _plateDeadline = Time.timeAsDouble + Mathf.Max(0.1f, bouncePlateTimeoutSeconds);
            SendCustomEventDelayedSeconds(nameof(_PlateTimeout), Mathf.Max(0.1f, bouncePlateTimeoutSeconds));
            return;
        }
        SendCustomEventDelayedSeconds(nameof(_Report), Mathf.Max(0.02f, swingWindowAfterSeconds));
    }

    // PitchCrossing: the bounced pitch passed the plate, or a bat contact ended it first.
#if VVBC_PROFILING
    public void _OnPitchPlateReached()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnPitchPlateReached();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnPitchPlateReached()
#else
    public void _OnPitchPlateReached()
#endif
    {
        if (!_waiting || !_waitPlate || crossing == null) return;
        _waitPlate = false;
        if (crossing.contactEnded) _waitFlags |= ContactRules.PitchFlagContact;
        float age = crossing.plateReached ? Mathf.Max(0f, (float)(Time.fixedTimeAsDouble - crossing.plateTime)) : 0f;
        _waitServerTime = ServerTimeRules.Add(Networking.GetServerTimeInSeconds(), -age);
        _waitLocalTime = Time.timeAsDouble - age;
        if (crossing.plateReached) _waitPosition = crossing.platePoint;
        SendCustomEventDelayedSeconds(nameof(_Report), Mathf.Max(0.02f, swingWindowAfterSeconds));
    }

    // The bounced pitch never reached the plate: the swing is measured from before the bounce
    // until now, and the pitch is reported as it is (bounced).
#if VVBC_PROFILING
    public void _PlateTimeout()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_PlateTimeout();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_PlateTimeout()
#else
    public void _PlateTimeout()
#endif
    {
        if (!_waiting || !_waitPlate) return;
        // Fired early (or left over from an earlier pitch): wait out the rest, or the pitch would
        // never be reported.
        float remaining = (float)(_plateDeadline - Time.timeAsDouble);
        if (remaining > 0.01f)
        {
            SendCustomEventDelayedSeconds(nameof(_PlateTimeout), remaining);
            return;
        }
        _waitPlate = false;
        ReportWindow(_waitLocalTime - swingWindowBeforeSeconds, Time.timeAsDouble);
    }

    private bool _waitBatHeld;

    // Whether the local player holds their bat now (no Bat Motion found: no bat).
    private bool BatHeldNow()
    {
        BatMotionBehaviour motion = Motion();
        return motion != null && motion.IsLocallyHeld();
    }

    // No bat in the batter's hands around the pitch: no swing, whatever the (absent) measurement says.
    public static int SwingWithBat(int swing, bool batHeld) { return batHeld ? swing : SwingRules.SwingNo; }

    // The swing's flag: a swing, or the swing could not be told (the engine then rules no swing
    // and logs it). A pitch the bat made contact with is always a swing, whatever was measured.
    public static int SwingFlags(int flags, int swing)
    {
        if (swing == SwingRules.SwingYes || (flags & ContactRules.PitchFlagContact) != 0)
            return (flags | ContactRules.PitchFlagSwing) & ~ContactRules.PitchFlagSwingUnknown;
        if (swing == SwingRules.SwingUnknown) return flags | ContactRules.PitchFlagSwingUnknown;
        return flags;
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

#if VVBC_PROFILING
    public void _Report()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_Report();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_Report()
#else
    public void _Report()
#endif
    {
        if (!_waiting || _waitPlate) return;
        ReportWindow(_waitLocalTime - swingWindowBeforeSeconds, _waitLocalTime + swingWindowAfterSeconds);
    }

    // Measures the swing over [start, end] (Time.timeAsDouble) and records the pitch's one event.
    private void ReportWindow(double start, double end)
    {
        _waiting = false;
        _lastMeasure = Measure(start, end);
        _lastSwing = SwingRules.Classify(_lastMeasure, swingMinSpeed, swingMinAngularSpeed, swingMinSweepDegrees, swingMinForward, swingRequireForward);
        // A batter who held no bat at the crossing nor now cannot have swung: that is observed, not
        // a missing measurement. A held bat that cannot be measured stays unknown (the umpire's).
        _lastSwing = SwingWithBat(_lastSwing, _waitBatHeld || BatHeldNow());
        ReleaseBatHistory();
        int flags = _waitFlags;
        // A contact just after the crossing (a late swing): this pitch is already a batted flight
        // here, so the engine waits for its Hit instead of calling the pitch from the crossing.
        if (ball != null && ball.BattedFlight() && ball.CurrentLineagePitcher() == _waitPitcher && ball.CurrentLineageNumber() == _waitNumber)
            flags |= ContactRules.PitchFlagContact;
        flags = SwingFlags(flags, _lastSwing);
        if (_lastSwing == SwingRules.SwingYes)
        {
            _swings++;
            if (crossing != null) crossing.NotifySwing();
        }
        else if (_lastSwing == SwingRules.SwingUnknown) _swingUnknown++;
        // A newer pitch replaces an event still waiting for its play.
        if (_recPending) _unrecorded++;
        _recPending = true;
        _recPitcher = _waitPitcher;
        _recNumber = _waitNumber;
        _recFlags = flags;
        _recServerTime = _waitServerTime;
        _recPosition = _waitPosition;
        _recDeadline = _waitLocalTime + Mathf.Max(0f, playWaitSeconds);
        TryRecord();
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
            Evt("pitch", "report", "\"pitcher\":" + _recPitcher + ",\"pitch\":" + _recNumber + ",\"play\":" + match.AdjPlayId()
                + ",\"live\":" + (match.AdjLive() ? "true" : "false") + ",\"batterUp\":" + (match.AdjLive() ? match.AdjBatterId() : 0)
                + ",\"flags\":" + _recFlags + ",\"flagNames\":\"" + FlagNames(_recFlags) + "\",\"swing\":\"" + SwingName(_lastSwing) + "\"");
            _reportedPitcher = _recPitcher;
            _reportedNumber = _recNumber;
            return;
        }
        if (_recRetryScheduled) return;
        _recRetryScheduled = true;
        SendCustomEventDelayedSeconds(nameof(_RetryRecord), Mathf.Max(0.05f, recordRetrySeconds));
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

    // The bat's own history (Bat Motion, recorded during the pitch) over [start, end] (Time.timeAsDouble).
    private SwingMeasure Measure(double start, double end)
    {
        SwingMeasure m = new SwingMeasure();
        BatMotionBehaviour motion = Motion();
        if (motion == null) return m;
        m.measured = motion.TryGetMeasuredPeaks(start, end);
        m.speedCovers = m.measured && SwingRules.Covers(motion.measuredOldestTime, motion.measuredLatestTime, start, end);
        m.peakSpeed = motion.measuredPeakReferenceSpeed;
        m.peakAngularSpeed = motion.measuredPeakAngularSpeed;
        double first = System.Math.Max(start, motion.contactOldestTime);
        double last = System.Math.Min(end, motion.contactLatestTime);
        if (last > first && motion.TrySampleContactPose(first, 0f))
        {
            m.axisStart = motion.contactSampleRotation * Vector3.up;
            m.sweetStart = motion.contactSamplePosition + m.axisStart * motion.SweetSpotLocalY();
            if (motion.TrySampleContactPose(last, 0f))
            {
                m.axisEnd = motion.contactSampleRotation * Vector3.up;
                m.sweetEnd = motion.contactSamplePosition + m.axisEnd * motion.SweetSpotLocalY();
                m.poseKnown = true;
                m.poseCovers = SwingRules.Covers(motion.contactOldestTime, motion.contactLatestTime, start, end);
            }
        }
        m.towardPitcher = strikeZone != null ? StrikeZoneGeometry.Forward(strikeZone.PlateTransform().forward) : Vector3.forward;
        return m;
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
        Evt("pitch", "drop", "\"reason\":\"" + reason + "\",\"pitcher\":" + _recPitcher + ",\"pitch\":" + _recNumber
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
