using TMPro;
using Tsukimi;
using UnityEngine;
using VRC.Udon;

// The speed of the main field's last hand pitch on a screen
// (docs/development/automatic-umpire.md#scoreboard-and-displays): "148 km/h", the release speed
// rounded to a whole km/h, shown showDelaySeconds after the pitch was launched on this client and
// kept until the next one replaces it. Local only, nothing synced: every client reads the pitch its
// own Ball launched (the HandPitch already carries the velocity).
//
// It listens to its ball's presentation events and takes _OnBallPitchReleased only for a pitch whose
// pitcher is a player (releasedPitchPitcher between 1 and PitchLineage.MachineBase): batting
// pitcher and knock flights are never shown.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class PitchSpeedDisplayBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "PitchSpeedDisplayBehaviour", "none" };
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
    [Tooltip("The main field's Ball (the main HomePlateSet's shared Ball).")]
    public BallBehaviour ball;
    [Tooltip("The text the speed is written to.")]
    public TextMeshProUGUI speedText;
    [Tooltip("Seconds between the launch of a pitch on this client and its speed being shown.")]
    public float showDelaySeconds = 1f;

    // The speed waiting to be shown (km/h, whole) and when (Time.time); -1 = nothing waiting.
    private int _pendingKmh = -1;
    private float _dueTime;
    private int _shownKmh = -1;

#if VVBC_PROFILING
    private void Start()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_Start();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_Start()
#else
    private void Start()
#endif
    {
        if (speedText != null) speedText.text = "";
        if (ball != null) ball.RegisterPresentationListener((UdonBehaviour)(Component)this);
    }

    public int ShownKmh() { return _shownKmh; }
    public int PendingKmh() { return _pendingKmh; }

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
        if (ball == null) return;
        int pitcher = ball.releasedPitchPitcher;
        Vector3 velocity = ball.releasedPitchVelocity;
        if (!Take(pitcher, velocity, Time.time)) return;
        SendCustomEventDelayedSeconds(nameof(_ShowDue), Mathf.Max(0f, showDelaySeconds));
    }

    // Keeps a hand pitch's speed to show at now + the delay. False for any other pitch.
    public bool Take(int pitcher, Vector3 velocity, float now)
    {
        if (!IsHandPitcher(pitcher)) return false;
        _pendingKmh = SpeedKmh(velocity);
        _dueTime = now + Mathf.Max(0f, showDelaySeconds);
        return true;
    }

#if VVBC_PROFILING
    public void _ShowDue()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_ShowDue();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_ShowDue()
#else
    public void _ShowDue()
#endif
    {
        ShowDueAt(Time.time);
    }

    // A newer pitch moves the due time on, so the event of an older one shows nothing early: each
    // pitch is shown by the event scheduled for it. Frame timing may bring an event a little early.
    public bool ShowDueAt(float now)
    {
        if (_pendingKmh < 0 || now < _dueTime - 0.02f) return false;
        _shownKmh = _pendingKmh;
        _pendingKmh = -1;
        if (speedText != null) speedText.text = SpeedText(_shownKmh);
        return true;
    }

    public static bool IsHandPitcher(int pitcher)
    {
        return pitcher > 0 && pitcher < PitchLineage.MachineBase;
    }

    public static int SpeedKmh(Vector3 velocity)
    {
        return Mathf.RoundToInt(velocity.magnitude * 3.6f);
    }

    public static string SpeedText(int kmh)
    {
        return kmh.ToString() + " km/h";
    }
}
