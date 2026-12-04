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
    // Detailed runtime profiling (docs/development/runtime-profiling.md). Same as the standard block,
    // except: every call is timed (no 1-in-16 sampling), helper methods from index _vvbcFirstSection are
    // measured as sections, and calls of 2 ms or more are kept as SPIKE records with their frame and depth.
    // _vvbcStats: [0] period start, [1] next flush, [2] requests, [3] serializations, [4] successes,
    // [5] failures, [6] bytes, [7] max bytes, then calls, samples, summed seconds and max seconds per event.
    private string[] _vvbcNames = { "UmpirePitchReporterBehaviour", "none", "Start", "_OnPitchCrossingResult", "_OnPitchPlateReached", "_PlateTimeout", "_Report", "ReportWindow", "Measure", "Motion" };
    private double[] _vvbcStats = new double[8 + 4 * 8];
    private int _vvbcFirstSection = 5;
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
    private float _waitLocalTime;
    private Vector3 _waitPosition;
    // A bounced pitch waiting for the plate (or the timeout) before its swing window is known.
    private bool _waitPlate;
    private float _plateDeadline;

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
        double vvbcStart = VvbcBegin(0, false);
        VvbcBody_Start();
        VvbcEnd(0, vvbcStart);
    }
    private void VvbcBody_Start()
#else
    void Start()
#endif
    {
        if (crossing == null) return;
        crossing.resultListener = (UdonBehaviour)(Component)this;
        // The lane's ball: the one its crossing observes, unless set.
        if (ball == null) ball = crossing.flight;
    }

    // PitchCrossing: this pitch's outcome on this client is known.
#if VVBC_PROFILING
    public void _OnPitchCrossingResult()
    {
        double vvbcStart = VvbcBegin(1, false);
        VvbcBodyU_OnPitchCrossingResult();
        VvbcEnd(1, vvbcStart);
    }
    private void VvbcBodyU_OnPitchCrossingResult()
#else
    public void _OnPitchCrossingResult()
#endif
    {
        if (match == null || ball == null || crossing == null || !match.AdjLive()) return;
        // The practice umpire is the main field's only: a reporter elsewhere reports official pitches only.
        if (match.IsPracticeActive() && !practiceField) return;
        VRCPlayerApi local = Networking.LocalPlayer;
        if (!Utilities.IsValid(local) || match.AdjBatterId() != local.playerId) return;
        int pitcher = ball.CurrentLineagePitcher();
        int number = ball.CurrentLineageNumber();
        if (pitcher <= 0 || number <= 0) return;
        if (pitcher == _reportedPitcher && number == _reportedNumber) return;
        if (_waiting && pitcher == _waitPitcher && number == _waitNumber) return;
        // Crossing time on this client's fixed clock, moved onto the server clock.
        float age = crossing.hasResult ? Mathf.Max(0f, Time.fixedTime - crossing.resultTime) : 0f;
        _waiting = true;
        _waitPitcher = pitcher;
        _waitNumber = number;
        _waitFlags = OutcomeFlags(crossing.hasResult, crossing.isStrike, crossing.bounced, crossing.contactEnded);
        _waitBatHeld = BatHeldNow();
        _waitServerTime = Networking.GetServerTimeInSeconds() - age;
        _waitLocalTime = Time.time - age;
        _waitPosition = crossing.hasResult ? crossing.resultCrossing : ball.transform.position;
        _waitPlate = crossing.bounced && crossing.PlateWatching();
        if (_waitPlate)
        {
            // The bounce is not the end of the pitch for the batter: wait for the plate.
            _plateDeadline = Time.time + Mathf.Max(0.1f, bouncePlateTimeoutSeconds);
            SendCustomEventDelayedSeconds(nameof(_PlateTimeout), Mathf.Max(0.1f, bouncePlateTimeoutSeconds));
            return;
        }
        SendCustomEventDelayedSeconds(nameof(_Report), Mathf.Max(0.02f, swingWindowAfterSeconds));
    }

    // PitchCrossing: the bounced pitch passed the plate, or a bat contact ended it first.
#if VVBC_PROFILING
    public void _OnPitchPlateReached()
    {
        double vvbcStart = VvbcBegin(2, false);
        VvbcBodyU_OnPitchPlateReached();
        VvbcEnd(2, vvbcStart);
    }
    private void VvbcBodyU_OnPitchPlateReached()
#else
    public void _OnPitchPlateReached()
#endif
    {
        if (!_waiting || !_waitPlate || crossing == null) return;
        _waitPlate = false;
        if (crossing.contactEnded) _waitFlags |= ContactRules.PitchFlagContact;
        float age = crossing.plateReached ? Mathf.Max(0f, Time.fixedTime - crossing.plateTime) : 0f;
        _waitServerTime = Networking.GetServerTimeInSeconds() - age;
        _waitLocalTime = Time.time - age;
        if (crossing.plateReached) _waitPosition = crossing.platePoint;
        SendCustomEventDelayedSeconds(nameof(_Report), Mathf.Max(0.02f, swingWindowAfterSeconds));
    }

    // The bounced pitch never reached the plate: the swing is measured from before the bounce
    // until now, and the pitch is reported as it is (bounced).
#if VVBC_PROFILING
    public void _PlateTimeout()
    {
        double vvbcStart = VvbcBegin(3, false);
        VvbcBodyU_PlateTimeout();
        VvbcEnd(3, vvbcStart);
    }
    private void VvbcBodyU_PlateTimeout()
#else
    public void _PlateTimeout()
#endif
    {
        if (!_waiting || !_waitPlate || Time.time < _plateDeadline - 0.01f) return;
        _waitPlate = false;
        ReportWindow(_waitLocalTime - swingWindowBeforeSeconds, Time.time);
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

    // The swing's flag: a swing, or the swing could not be told (never a no swing by default).
    public static int SwingFlags(int flags, int swing)
    {
        if (swing == SwingRules.SwingYes) return flags | ContactRules.PitchFlagSwing;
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
        double vvbcStart = VvbcBegin(4, false);
        VvbcBodyU_Report();
        VvbcEnd(4, vvbcStart);
    }
    private void VvbcBodyU_Report()
#else
    public void _Report()
#endif
    {
        if (!_waiting || _waitPlate) return;
        ReportWindow(_waitLocalTime - swingWindowBeforeSeconds, _waitLocalTime + swingWindowAfterSeconds);
    }

    // Measures the swing over [start, end] (Time.time) and records the pitch's one event.
#if VVBC_PROFILING
    private void ReportWindow(float start, float end)
    {
        double vvbcStart = VvbcBegin(5, false);
        VvbcBody_ReportWindow(start, end);
        VvbcEnd(5, vvbcStart);
    }
    private void VvbcBody_ReportWindow(float start, float end)
#else
    private void ReportWindow(float start, float end)
#endif
    {
        _waiting = false;
        _lastMeasure = Measure(start, end);
        _lastSwing = SwingRules.Classify(_lastMeasure, swingMinSpeed, swingMinAngularSpeed, swingMinSweepDegrees, swingMinForward, swingRequireForward);
        // A batter who held no bat at the crossing nor now cannot have swung: that is observed, not
        // a missing measurement. A held bat that cannot be measured stays unknown (the umpire's).
        _lastSwing = SwingWithBat(_lastSwing, _waitBatHeld || BatHeldNow());
        int flags = SwingFlags(_waitFlags, _lastSwing);
        if (_lastSwing == SwingRules.SwingYes)
        {
            _swings++;
            if (crossing != null) crossing.NotifySwing();
        }
        else if (_lastSwing == SwingRules.SwingUnknown) _swingUnknown++;
        PlayerEventCollectorBehaviour collector = Collector();
        int slot = collector != null
            ? collector.RecordWithArg(ContactRules.TypePitchResult, _waitPitcher, ContactRules.NoBase, flags, _waitPosition, 0, 0, 0, _waitNumber, _waitServerTime)
            : -1;
        if (slot < 0)
        {
            _unrecorded++;
            return;
        }
        _reports++;
        _reportedPitcher = _waitPitcher;
        _reportedNumber = _waitNumber;
    }

    // The bat's own history (Bat Motion, recorded during the pitch) over [start, end] (Time.time).
#if VVBC_PROFILING
    private SwingMeasure Measure(float start, float end)
    {
        double vvbcStart = VvbcBegin(6, false);
        SwingMeasure vvbcResult = VvbcBody_Measure(start, end);
        VvbcEnd(6, vvbcStart);
        return vvbcResult;
    }
    private SwingMeasure VvbcBody_Measure(float start, float end)
#else
    private SwingMeasure Measure(float start, float end)
#endif
    {
        SwingMeasure m = new SwingMeasure();
        BatMotionBehaviour motion = Motion();
        if (motion == null) return m;
        m.measured = motion.TryGetMeasuredPeaks(start, end);
        m.speedCovers = m.measured && SwingRules.Covers(motion.measuredOldestTime, motion.measuredLatestTime, start, end);
        m.peakSpeed = motion.measuredPeakReferenceSpeed;
        m.peakAngularSpeed = motion.measuredPeakAngularSpeed;
        float first = Mathf.Max(start, motion.contactOldestTime);
        float last = Mathf.Min(end, motion.contactLatestTime);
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

#if VVBC_PROFILING
    private BatMotionBehaviour Motion()
    {
        double vvbcStart = VvbcBegin(7, false);
        BatMotionBehaviour vvbcResult = VvbcBody_Motion();
        VvbcEnd(7, vvbcStart);
        return vvbcResult;
    }
    private BatMotionBehaviour VvbcBody_Motion()
#else
    private BatMotionBehaviour Motion()
#endif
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
        if (Time.time < _nextLookup) return null;
        _nextLookup = Time.time + 2f;
        _collector = ContactLookup.LocalCollector();
        return _collector;
    }
}
