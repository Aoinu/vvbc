using Tsukimi;
using UnityEngine;
using VRC.SDK3.UdonNetworkCalling;
using VRC.SDKBase;
using VRC.Udon.Common.Interfaces;

// One player's frame rate for the FPS page (docs/development/fps-page.md), on the `Fps` child of
// VVBCPlayerObjectTemplate. The PlayerObject's owner is the only writer.
//
// Nothing runs until somebody looks: a client showing the page sends RequestFps through its own
// player's object, and every client then measures its own frame rate for LeaseSeconds after the
// last request. There is no "closed" message, so a viewer who leaves or a lost event cannot keep a
// client measuring. Only the local player's object measures, one delayed event per frame; idle
// objects have no Update.
//
// Synced (Manual): syncedFps (PlayerFpsRules.Pack), 0 while not measuring, so a page never shows a
// value from an earlier look. A window of WindowSeconds is sent only when it differs enough
// (PlayerFpsRules.ShouldSend), and waits for the next window while the network is clogged.
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public partial class PlayerFpsBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    // Manual Sync Behaviours also write each send into the send history of the scene's FrameRateProfilerBehaviour
    // (its sendLog and sendObjects arrays, read once; no call crosses Behaviours per send) for the CLOG lines.
    private string[] _vvbcNames = { "PlayerFpsBehaviour", "manual" };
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
    private new void RequestSerialization()
    {
        _vvbcStats[2] += 1.0;
        base.RequestSerialization();
    }
    public override void OnPostSerialization(VRC.Udon.Common.SerializationResult result)
    {
        VvbcSerialized(result.success, result.byteCount);
    }
#endif
    public const float LeaseSeconds = 15f;
    public const float WindowSeconds = 2f;

    // Read by the FPS page as a field; written only here.
    [UdonSynced] [HideInInspector] public int syncedFps;

    private bool _measuring;
    private bool _framePending;
    private float _leaseEnd;
    private int _platform;
    private int _frames;
    private float _elapsed;
    private float _longest;

    // ---- Requests ----

    // From the local player's page (this is the local player's object).
    public void _SendRequest()
    {
        SendCustomNetworkEvent(NetworkEventTarget.All, nameof(RequestFps));
    }

    // Arrives on the viewer's object on every client; each passes it to its own player's object.
    [NetworkCallable(maxEventsPerSecond: 2)]
#if VVBC_PROFILING
    public void RequestFps()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_RequestFps();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_RequestFps()
#else
    public void RequestFps()
#endif
    {
        PlayerFpsBehaviour own = PlayerFpsRules.ForPlayer(Networking.LocalPlayer);
        if (own != null) own._ExtendLease();
    }

    public void _ExtendLease()
    {
        if (!_measuring) _platform = LocalPlatform();
        ExtendLeaseAt(Time.realtimeSinceStartup);
        ScheduleFrame();
    }

    private void ExtendLeaseAt(float now)
    {
        _leaseEnd = now + LeaseSeconds;
        if (_measuring) return;
        _measuring = true;
        ResetWindow();
    }

    private static int LocalPlatform()
    {
        VRCPlayerApi local = Networking.LocalPlayer;
        bool vr = Utilities.IsValid(local) && local.IsUserInVR();
#if UNITY_ANDROID
        return vr ? PlayerFpsRules.PlatformQuest : PlayerFpsRules.PlatformAndroid;
#elif UNITY_IOS
        return PlayerFpsRules.PlatformIos;
#else
        return vr ? PlayerFpsRules.PlatformPcVr : PlayerFpsRules.PlatformDesktop;
#endif
    }

    // ---- Measuring (only the local player's object, only during a lease) ----

    private void ScheduleFrame()
    {
        if (_framePending || !_measuring) return;
        _framePending = true;
        SendCustomEventDelayedFrames(nameof(_Frame), 1);
    }

#if VVBC_PROFILING
    public void _Frame()
    {
        double vvbcStart = VvbcBegin(true);
        VvbcBodyU_Frame();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_Frame()
#else
    public void _Frame()
#endif
    {
        _framePending = false;
        if (!_measuring) return;
        if (FrameAt(Time.unscaledDeltaTime, Time.realtimeSinceStartup)) CloseWindow(Networking.IsClogged);
        ScheduleFrame();
    }

    // Adds one frame; true when the window is full. Ends the measurement when the lease is over.
    private bool FrameAt(float delta, float now)
    {
        if (now >= _leaseEnd)
        {
            _measuring = false;
            Publish(0);
            return false;
        }
        _frames++;
        _elapsed += delta;
        if (delta > _longest) _longest = delta;
        return _elapsed >= WindowSeconds;
    }

    private void CloseWindow(bool clogged)
    {
        int value = PlayerFpsRules.Pack(_platform, PlayerFpsRules.Rate(_frames, _elapsed), PlayerFpsRules.Rate(1, _longest));
        ResetWindow();
        if (!clogged && PlayerFpsRules.ShouldSend(syncedFps, value)) Publish(value);
    }

    private void Publish(int value)
    {
        if (syncedFps == value) return;
        syncedFps = value;
        RequestSerialization();
    }

    private void ResetWindow()
    {
        _frames = 0;
        _elapsed = 0f;
        _longest = 0f;
    }
}
