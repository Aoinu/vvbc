using Tsukimi;
using UnityEngine;

// Development-only frame-rate recorder for real-device profiling (docs/development/runtime-profiling.md).
// Place it only in development scenes. Without the VVBC_PROFILING define the program is empty.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class FrameRateProfilerBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    [Tooltip("Free text written to the META line, e.g. the git commit of the build.")]
    public string buildLabel = "";

    // Runtime profiling (docs/development/runtime-profiling.md). T# cannot share a helper type across
    // module folders, so every profiled Behaviour carries this same block; keep the copies identical.
    // _vvbcNames: component, sync mode, then the events by VvbcBegin index. _vvbcStats: [0] period start,
    // [1] next flush, [2] requests, [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes,
    // then calls, samples, summed seconds and max seconds per event.
    private string[] _vvbcNames = { "FrameRateProfilerBehaviour", "none", "Calibration" };
    private double[] _vvbcStats = new double[8 + 4 * 1];
    // Counts the call; returns the start time when it is timed (sampled events: one call in 16), else -1.
    private double VvbcBegin(int index, bool sampled)
    {
        int k = 8 + 4 * index;
        double calls = _vvbcStats[k] + 1.0;
        _vvbcStats[k] = calls;
        if (sampled && ((int)calls & 15) != 1) return -1.0;
        return Time.realtimeSinceStartupAsDouble;
    }
    private void VvbcEnd(int index, double start)
    {
        if (start < 0.0) return;
        double now = Time.realtimeSinceStartupAsDouble;
        double elapsed = now - start;
        int k = 8 + 4 * index;
        _vvbcStats[k + 1] += 1.0;
        _vvbcStats[k + 2] += elapsed;
        if (elapsed > _vvbcStats[k + 3]) _vvbcStats[k + 3] = elapsed;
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
    private void VvbcSerialized(bool success, int bytes)
    {
        _vvbcStats[3] += 1.0;
        if (success) _vvbcStats[4] += 1.0; else _vvbcStats[5] += 1.0;
        _vvbcStats[6] += bytes;
        if (bytes > _vvbcStats[7]) _vvbcStats[7] = bytes;
    }
    // Writes one CPU line per event called in the period (and one NET line), then starts the next period.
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
            Debug.Log("[VVBC-PROF] type=CPU" + head + " event=" + _vvbcNames[i] + " calls=" + (int)calls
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

    private const int CalibrationRounds = 1000;
    private double _start, _windowStart, _lastFrame, _maxFrame;
    private int _frames;
    // HITCH records (frames of 30 ms or more): end time, frame time, frame number.
    private const int HitchSlots = 16;
    private double[] _hitches = new double[3 * HitchSlots];
    private int _hitchCount, _hitchDropped;

    void Start()
    {
        double now = Time.realtimeSinceStartupAsDouble;
        Debug.Log("[VVBC-PROF] type=META rt=" + VvbcFixed(now, 3) + " format=2 mode=profiling build="
            + (string.IsNullOrEmpty(buildLabel) ? "unknown" : buildLabel.Replace(' ', '_')));
        LogTimerCalibration();
        _start = Time.realtimeSinceStartupAsDouble;
        _windowStart = _start;
        _lastFrame = _start;
    }

    void Update()
    {
        double now = Time.realtimeSinceStartupAsDouble;
        double frame = now - _lastFrame;
        _lastFrame = now;
        if (frame > _maxFrame) _maxFrame = frame;
        if (frame >= 0.030) RecordHitch(now, frame);
        _frames++;
        double window = now - _windowStart;
        if (window < 1.0) return;
        Debug.Log("[VVBC-PROF] type=FPS t=" + VvbcFixed(now - _start, 3) + " rt=" + VvbcFixed(now, 3)
            + " dt=" + VvbcFixed(window, 3) + " frames=" + _frames
            + " fps=" + VvbcFixed(_frames / window, 2)
            + " avg_frame_ms=" + VvbcFixed(window * 1000.0 / _frames, 2)
            + " max_frame_ms=" + VvbcFixed(_maxFrame * 1000.0, 2));
        WriteHitches();
        _windowStart = now;
        _frames = 0;
        _maxFrame = 0.0;
    }

    private void RecordHitch(double now, double frame)
    {
        if (_hitchCount >= HitchSlots)
        {
            _hitchDropped++;
            return;
        }
        int h = 3 * _hitchCount;
        _hitchCount++;
        _hitches[h] = now;
        _hitches[h + 1] = frame;
        _hitches[h + 2] = Time.frameCount;
    }

    // The slow work ran between the previous Update of this Behaviour and this one: in frame - 1 after
    // this Update, or in frame before it. start_ms / end_ms match the start_ms of SPIKE records.
    private void WriteHitches()
    {
        for (int h = 0; h < 3 * _hitchCount; h += 3)
        {
            Debug.Log("[VVBC-PROF] type=HITCH frame=" + (int)_hitches[h + 2]
                + " start_ms=" + VvbcFixed((_hitches[h] - _hitches[h + 1]) * 1000.0, 3)
                + " end_ms=" + VvbcFixed(_hitches[h] * 1000.0, 3) + " frame_ms=" + VvbcFixed(_hitches[h + 1] * 1000.0, 3));
        }
        if (_hitchDropped > 0) Debug.Log("[VVBC-PROF] type=HITCH dropped=" + _hitchDropped);
        _hitchCount = 0;
        _hitchDropped = 0;
    }

    // Timer resolution and the cost of the per-event Begin/End pair, measured on this client.
    private void LogTimerCalibration()
    {
        double first = Time.realtimeSinceStartupAsDouble;
        double previous = first;
        double minStep = 1.0;
        for (int i = 1; i < CalibrationRounds; i++)
        {
            double now = Time.realtimeSinceStartupAsDouble;
            double step = now - previous;
            if (step > 0.0 && step < minStep) minStep = step;
            previous = now;
        }
        double readUs = (previous - first) / (CalibrationRounds - 1) * 1000000.0;

        double pairStart = Time.realtimeSinceStartupAsDouble;
        for (int i = 0; i < CalibrationRounds; i++)
        {
            double t0 = VvbcBegin(0, false);
            VvbcEnd(0, t0);
        }
        double pairUs = (Time.realtimeSinceStartupAsDouble - pairStart) / CalibrationRounds * 1000000.0;
        double samples = _vvbcStats[8 + 1];
        double emptyUs = samples > 0.0 ? _vvbcStats[8 + 2] / samples * 1000000.0 : 0.0;
        for (int k = 8; k < 12; k++) _vvbcStats[k] = 0.0;
        Debug.Log("[VVBC-PROF] type=TIMER api=realtimeSinceStartupAsDouble rounds=" + CalibrationRounds
            + " read_us=" + VvbcFixed(readUs, 3) + " min_step_us=" + VvbcFixed(minStep * 1000000.0, 3)
            + " pair_us=" + VvbcFixed(pairUs, 3) + " empty_event_us=" + VvbcFixed(emptyUs, 3));
    }
#endif
}
