using Tsukimi;
using UnityEngine;
using VRC.SDKBase;

// Development-only frame-rate recorder for real-device profiling (docs/development/runtime-profiling.md).
// Place it only in development scenes. Without the VVBC_PROFILING define the program is empty.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class FrameRateProfilerBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    [Tooltip("Free text written to the META line, e.g. the git commit of the build.")]
    public string buildLabel = "";

    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    // Manual Sync Behaviours also write each send into the send history of the scene's FrameRateProfilerBehaviour
    // (its sendLog and sendObjects arrays, read once; no call crosses Behaviours per send) for the CLOG lines.
    private string[] _vvbcNames = { "FrameRateProfilerBehaviour", "none" };
    private double[] _vvbcStats = new double[14];
    private int _vvbcDepth;
    private double _vvbcWeight;
    private VRC.Udon.UdonBehaviour _vvbcSink;
    private bool _vvbcSinkSought;
    private double[] _vvbcSendLog;
    private int _vvbcSendSource;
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
    private void VvbcSerialized(bool success, int bytes)
    {
        _vvbcStats[3] += 1.0;
        if (success) _vvbcStats[4] += 1.0; else _vvbcStats[5] += 1.0;
        _vvbcStats[6] += bytes;
        if (bytes > _vvbcStats[7]) _vvbcStats[7] = bytes;
        if (!_vvbcSinkSought) VvbcFindSink();
        if (_vvbcSendLog == null || bytes <= 0) return;
        VvbcLogSend(Time.realtimeSinceStartupAsDouble, bytes);
        if (VRC.SDKBase.Networking.IsClogged) _vvbcSink.SendCustomEventDelayedFrames("_VvbcClogged", 0);
    }
    // Looks the profiler up once (it is absent outside development scenes) and registers this GameObject as a sender.
    private void VvbcFindSink()
    {
        _vvbcSinkSought = true;
        GameObject vvbcSink = GameObject.Find("VVBC Frame Rate Profiler");
        if (vvbcSink == null) return;
        _vvbcSink = (VRC.Udon.UdonBehaviour)vvbcSink.GetComponent(typeof(VRC.Udon.UdonBehaviour));
        if (_vvbcSink == null) return;
        double[] vvbcLog = (double[])_vvbcSink.GetProgramVariable("sendLog");
        GameObject[] vvbcSenders = (GameObject[])_vvbcSink.GetProgramVariable("sendObjects");
        if (vvbcLog == null || vvbcSenders == null) return;
        int vvbcCount = (int)vvbcLog[2];
        int vvbcSource = 0;
        while (vvbcSource < vvbcCount && vvbcSenders[vvbcSource] != gameObject) vvbcSource++;
        if (vvbcSource == vvbcCount)
        {
            if (vvbcCount < vvbcSenders.Length)
            {
                vvbcSenders[vvbcCount] = gameObject;
                vvbcLog[2] = vvbcCount + 1;
            }
            else vvbcSource = vvbcSenders.Length - 1;
        }
        _vvbcSendSource = vvbcSource;
        _vvbcSendLog = vvbcLog;
    }
    // sendLog: [0] next slot, [1] sends written, [2] senders registered, then per slot: time, bytes, sender index.
    private void VvbcLogSend(double now, int bytes)
    {
        int vvbcAt = 3 + 3 * (int)_vvbcSendLog[0];
        _vvbcSendLog[vvbcAt] = now;
        _vvbcSendLog[vvbcAt + 1] = bytes;
        _vvbcSendLog[vvbcAt + 2] = _vvbcSendSource;
        _vvbcSendLog[0] = vvbcAt + 3 < _vvbcSendLog.Length ? vvbcAt / 3 : 0;
        _vvbcSendLog[1] += 1.0;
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

    // Network congestion (CLOG lines). The profiled Manual Sync Behaviours of this client write each of their
    // sends into these two arrays (VvbcFindSink, VvbcLogSend); nothing else writes them. sendLog keeps the last
    // SendSlots sends, oldest overwritten: [0] next slot, [1] sends written, [2] senders registered, then per
    // slot: time, bytes, index into sendObjects (the sending GameObjects; past the last slot they share it).
    private const int SendSlots = 128;
    private const int SendSourceSlots = 64;
    private const int TopSources = 3;
    private const float ClogPollSeconds = 0.1f;
    [HideInInspector] public double[] sendLog = new double[3 + 3 * SendSlots];
    [HideInInspector] public GameObject[] sendObjects = new GameObject[SendSourceSlots];
    // Result of SumSends: bytes and sends in the window, whether the history was too short for it, the
    // largest senders (source index, -1 = none) and their bytes.
    private int[] _sumBySource = new int[SendSourceSlots];
    private int _sumBytes, _sumSends;
    private bool _sumTruncated;
    private int[] _topSource = new int[TopSources];
    private int[] _topBytes = new int[TopSources];
    private bool _clogged;
    private double _clogStart;

    void Start()
    {
        double now = Time.realtimeSinceStartupAsDouble;
        Debug.Log("[VVBC-PROF] type=META rt=" + VvbcFixed(now, 3) + " format=3 mode=profiling build="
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
        // Once a second: congestion can start between this client's Udon sends (other traffic adds to it).
        if (!_clogged && Networking.IsClogged) BeginClog(now, "poll");
    }

    // A profiled Behaviour of this client found the network clogged right after one of its sends (sent one frame ago).
    public void _VvbcClogged()
    {
        if (!_clogged) BeginClog(Time.realtimeSinceStartupAsDouble, "send");
    }

    // While clogged only: finds the end of the congestion to 0.1 s.
    public void _ClogPoll()
    {
        if (!_clogged) return;
        if (Networking.IsClogged)
        {
            SendCustomEventDelayedSeconds(nameof(_ClogPoll), ClogPollSeconds);
            return;
        }
        double now = Time.realtimeSinceStartupAsDouble;
        _clogged = false;
        Debug.Log("[VVBC-PROF] type=CLOG rt=" + VvbcFixed(now, 3) + " action=end duration=" + VvbcFixed(now - _clogStart, 3)
            + SendWindowText(now, now - _clogStart, "clog"));
    }

    private void BeginClog(double now, string by)
    {
        _clogged = true;
        _clogStart = now;
        Debug.Log("[VVBC-PROF] type=CLOG rt=" + VvbcFixed(now, 3) + " action=start by=" + by + " sources=" + (int)sendLog[2]
            + SendWindowText(now, 1.0, "1s") + SendWindowText(now, 10.0, "10s"));
        SendCustomEventDelayedSeconds(nameof(_ClogPoll), ClogPollSeconds);
    }

    // Sums the sends of the last `window` seconds before `now` (newest first) into the _sum and _top fields.
    private void SumSends(double now, double window)
    {
        for (int i = 0; i < SendSourceSlots; i++) _sumBySource[i] = 0;
        _sumBytes = 0;
        _sumSends = 0;
        double from = now - window;
        int next = (int)sendLog[0];
        int kept = sendLog[1] < SendSlots ? (int)sendLog[1] : SendSlots;
        int k = 0;
        while (k < kept)
        {
            int at = 3 + 3 * ((next - 1 - k + SendSlots) % SendSlots);
            if (sendLog[at] <= from) break;
            int bytes = (int)sendLog[at + 1];
            _sumBytes += bytes;
            _sumSends++;
            _sumBySource[(int)sendLog[at + 2]] += bytes;
            k++;
        }
        // Every kept send is inside the window and older ones were overwritten: the sums are a lower bound.
        _sumTruncated = k >= SendSlots;
        for (int t = 0; t < TopSources; t++)
        {
            int best = -1;
            int bestBytes = 0;
            for (int i = 0; i < SendSourceSlots; i++)
            {
                if (_sumBySource[i] > bestBytes)
                {
                    best = i;
                    bestBytes = _sumBySource[i];
                }
            }
            _topSource[t] = best;
            _topBytes[t] = bestBytes;
            if (best >= 0) _sumBySource[best] = 0;
        }
    }

    // " sent_<label>=<bytes> sends_<label>=<count> top_<label>=<object>:<bytes>,..." for one window.
    private string SendWindowText(double now, double window, string label)
    {
        SumSends(now, window);
        string top = "";
        for (int t = 0; t < TopSources; t++)
        {
            int source = _topSource[t];
            if (source < 0) break;
            GameObject sender = sendObjects[source];
            top += (t > 0 ? "," : "") + (sender != null ? sender.name.Replace(' ', '_') : "destroyed") + ":" + _topBytes[t];
        }
        return " sent_" + label + "=" + _sumBytes + " sends_" + label + "=" + _sumSends
            + (_sumTruncated ? " truncated_" + label + "=1" : "")
            + " top_" + label + "=" + (top.Length > 0 ? top : "none");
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
    // this Update, or in frame before it. start_ms / end_ms are realtimeSinceStartup in ms, as the CPU lines' t0 / t1 are in s.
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
            double t0 = VvbcBegin(false);
            VvbcEnd(t0);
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
