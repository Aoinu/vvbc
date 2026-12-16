using TMPro;
using Tsukimi;
using UnityEngine;
using UnityEngine.UI;

// The switcher desk in the streaming room (docs/development/broadcast-camera.md#switcher-desk-ui):
// draws the controller's and the director's state and forwards presses. The toggles are sent
// back to the state on every Refresh, so two cameras are never lit. Drawn only on changes.
// While the broadcast is off only START and the output settings react.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class BroadcastDeskBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "BroadcastDeskBehaviour", "none" };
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
    // By camera (BroadcastDirectorBehaviour.CameraAuto ... CameraC14).
    public static readonly string[] CameraNames =
    {
        "", "C1 CENTER", "C2 HIGH 1B", "C3 LOW 1B", "C4 LOW 3B", "C5 HIGH HOME", "C6 HIGH 3B", "C7 LF STAND", "C8 RF STAND",
        "C11 WIDE", "C1W CENTER WIDE", "C9 DUGOUT 1B", "C10 DUGOUT 3B", "C12 DIRT", "C13 SKY", "C14 DOLLY",
    };
    private static readonly string[] ResolutionNames = { "720p", "1080p", "4K" };
    private static readonly Color OnAirColor = new Color(0.94f, 0.22f, 0.20f, 1f);
    private static readonly Color OffColor = new Color(0.40f, 0.45f, 0.48f, 1f);
    private static readonly Color YesColor = new Color(0.30f, 0.85f, 0.45f, 1f);

    public BroadcastControllerBehaviour controller;
    public BroadcastDirectorBehaviour director;

    [Header("Header")]
    public TextMeshProUGUI statusText;
    public Image onAirDot;
    public TextMeshProUGUI summaryText;
    public GameObject startButton;
    public GameObject stopButton;
    public GameObject stopConfirm;

    [Header("Program monitor")]
    public RawImage monitor;
    public GameObject monitorOff;
    public TextMeshProUGUI shotText;
    public TextMeshProUGUI modeText;

    [Header("Cameras")]
    public Toggle autoToggle;
    [Tooltip("BroadcastDirectorBehaviour.CameraC1 ... CameraC14 in order (toggle i = camera i + 1).")]
    public Toggle[] cameraToggles = new Toggle[0];

    [Header("Output")]
    [Tooltip("720p, 1080p, 4K.")]
    public Toggle[] resolutionToggles = new Toggle[0];
    public Toggle graphicsToggle;
    public Toggle fullScreenToggle;
    public TextMeshProUGUI cameraInFrameText;
    public Image cameraInFrameDot;

    private bool _applying;

#if VVBC_PROFILING
    private void Start() { double vvbcStart = VvbcBegin(false); VvbcBody_Start(); VvbcEnd(vvbcStart); }
    private void VvbcBody_Start()
#else
    private void Start()
#endif
    {
        Refresh();
    }

    public void Refresh()
    {
        if (controller == null || director == null) return;
        _applying = true;
        bool started = controller.started;
        int resolution = controller.resolution;
        int onAir = director.onAir;
        bool manual = director.manual;
        int onAirCamera = started ? BroadcastRules.CameraOfShot(onAir) : BroadcastDirectorBehaviour.CameraAuto;
        int lit = !started ? -1 : manual ? director.manualCamera : onAirCamera;

        if (statusText != null) statusText.text = started ? "ON AIR" : "OFF";
        if (onAirDot != null) onAirDot.color = started ? OnAirColor : OffColor;
        if (summaryText != null) summaryText.text = ResolutionNames[resolution] + (started ? (manual ? "  |  MANUAL" : "  |  AUTO") : "");
        if (shotText != null) shotText.text = CameraNames[onAirCamera];
        if (modeText != null) modeText.text = started ? (manual ? "MANUAL" : "AUTO") : "";
        if (monitor != null)
        {
            monitor.texture = controller.feed;
            monitor.enabled = started;
        }
        if (cameraInFrameText != null) cameraInFrameText.text = started && controller.cameraInFrame ? "YES" : "NO";
        if (cameraInFrameDot != null) cameraInFrameDot.color = started && controller.cameraInFrame ? YesColor : OffColor;

        if (autoToggle != null)
        {
            autoToggle.interactable = started;
            if (autoToggle.isOn != (started && !manual)) autoToggle.isOn = started && !manual;
        }
        for (int i = 0; i < cameraToggles.Length; i++)
        {
            Toggle toggle = cameraToggles[i];
            if (toggle == null) continue;
            toggle.interactable = started;
            bool on = lit == i + 1;
            if (toggle.isOn != on) toggle.isOn = on;
        }
        for (int i = 0; i < resolutionToggles.Length; i++)
        {
            Toggle toggle = resolutionToggles[i];
            if (toggle != null && toggle.isOn != (i == resolution)) toggle.isOn = i == resolution;
        }
        if (graphicsToggle != null && graphicsToggle.isOn != controller.graphicsOn) graphicsToggle.isOn = controller.graphicsOn;
        if (fullScreenToggle != null)
        {
            fullScreenToggle.interactable = !controller.inVr;
            if (fullScreenToggle.isOn != controller.desktopFullScreen) fullScreenToggle.isOn = controller.desktopFullScreen;
        }
        _applying = false;
        ShowObjects(started);
    }

    // The objects that follow the start state (kept out of Refresh: SetActive can run other code).
    public void ShowObjects(bool started)
    {
        if (startButton != null) startButton.SetActive(!started);
        if (stopButton != null) stopButton.SetActive(started);
        if (monitorOff != null) monitorOff.SetActive(!started);
        if (!started && stopConfirm != null) stopConfirm.SetActive(false);
    }

    // ---- Presses ----

#if VVBC_PROFILING
    public void _StartPressed() { double vvbcStart = VvbcBegin(false); VvbcBodyU_StartPressed(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_StartPressed()
#else
    public void _StartPressed()
#endif
    {
        if (controller != null) controller.StartBroadcast();
    }

    // STOP asks first, so a stray press does not cut a live stream.
#if VVBC_PROFILING
    public void _StopPressed() { double vvbcStart = VvbcBegin(false); VvbcBodyU_StopPressed(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_StopPressed()
#else
    public void _StopPressed()
#endif
    {
        if (stopConfirm != null) stopConfirm.SetActive(true);
    }

#if VVBC_PROFILING
    public void _StopConfirmed() { double vvbcStart = VvbcBegin(false); VvbcBodyU_StopConfirmed(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_StopConfirmed()
#else
    public void _StopConfirmed()
#endif
    {
        if (stopConfirm != null) stopConfirm.SetActive(false);
        if (controller != null) controller.StopBroadcast();
    }

#if VVBC_PROFILING
    public void _StopCancelled() { double vvbcStart = VvbcBegin(false); VvbcBodyU_StopCancelled(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_StopCancelled()
#else
    public void _StopCancelled()
#endif
    {
        if (stopConfirm != null) stopConfirm.SetActive(false);
    }

// A toggle of a group turned off by that group is not a press: only the one turned on is.
#if VVBC_PROFILING
    public void _AutoToggled() { double vvbcStart = VvbcBegin(false); VvbcBodyU_AutoToggled(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_AutoToggled()
#else
    public void _AutoToggled()
#endif
    {
        if (_applying || autoToggle == null || !autoToggle.isOn || director == null) return;
        director.SelectCamera(BroadcastDirectorBehaviour.CameraAuto);
    }

#if VVBC_PROFILING
    public void _CameraToggled() { double vvbcStart = VvbcBegin(false); VvbcBodyU_CameraToggled(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_CameraToggled()
#else
    public void _CameraToggled()
#endif
    {
        if (_applying || director == null) return;
        for (int i = 0; i < cameraToggles.Length; i++)
        {
            Toggle toggle = cameraToggles[i];
            if (toggle == null || !toggle.isOn) continue;
            director.SelectCamera(i + 1);
            return;
        }
    }

#if VVBC_PROFILING
    public void _ResolutionToggled() { double vvbcStart = VvbcBegin(false); VvbcBodyU_ResolutionToggled(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_ResolutionToggled()
#else
    public void _ResolutionToggled()
#endif
    {
        if (_applying || controller == null) return;
        for (int i = 0; i < resolutionToggles.Length; i++)
        {
            Toggle toggle = resolutionToggles[i];
            if (toggle == null || !toggle.isOn) continue;
            controller.SetResolution(i);
            return;
        }
    }

#if VVBC_PROFILING
    public void _GraphicsToggled() { double vvbcStart = VvbcBegin(false); VvbcBodyU_GraphicsToggled(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_GraphicsToggled()
#else
    public void _GraphicsToggled()
#endif
    {
        if (_applying || controller == null || graphicsToggle == null) return;
        controller.SetGraphics(graphicsToggle.isOn);
    }

#if VVBC_PROFILING
    public void _FullScreenToggled() { double vvbcStart = VvbcBegin(false); VvbcBodyU_FullScreenToggled(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_FullScreenToggled()
#else
    public void _FullScreenToggled()
#endif
    {
        if (_applying || controller == null || fullScreenToggle == null) return;
        controller.SetDesktopFullScreen(fullScreenToggle.isOn);
    }
}
