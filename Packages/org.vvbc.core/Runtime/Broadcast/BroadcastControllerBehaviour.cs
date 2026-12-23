using Tsukimi;
using UnityEngine;
using VRC.SDK3.Persistence;
using VRC.SDK3.Rendering;
using VRC.SDKBase;

// Starts and stops the broadcast camera and holds its output settings
// (docs/development/broadcast-camera.md). Off by default: until START the rig (brain camera,
// virtual cameras, key reader) is inactive, no RenderTexture exists and the fit and full-screen
// renderers are off, so the broadcast costs nothing. Local only, nothing synced.
//
// The graphics camera draws the score bug and captions over the program camera into the same
// RenderTexture while the graphics setting is on.
//
// The program RenderTexture is made at START at the chosen resolution, swapped in the same frame
// when the resolution changes while running, and released at STOP. The fit renderer's transform
// is the fit volume: a VRChat camera inside it shows the feed (VVBC/BroadcastFit shader), and a
// desktop player standing in it with the VRChat camera off gets the feed over the whole screen.
// The settings (resolution, graphics) are kept in PlayerData.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class BroadcastControllerBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "BroadcastControllerBehaviour", "none" };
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
    private const string KeyResolution = "vvbc.broadcast.resolution";
    private const string KeyGraphics = "vvbc.broadcast.graphics";
    public const float CameraCheckSeconds = 0.5f;

    public BroadcastDirectorBehaviour director;
    public BroadcastDeskBehaviour desk;
    public BroadcastGraphicsBehaviour graphics;
    [Tooltip("Brain camera, virtual cameras and the key reader; inactive while the broadcast is off.")]
    public GameObject rig;
    [Tooltip("The desktop key reader under the rig; stays inactive in VR.")]
    public GameObject keys;
    [Tooltip("The Cinemachine brain's camera; renders into the program RenderTexture.")]
    public Camera programCamera;
    [Tooltip("Draws the graphics canvas over the program picture into the same RenderTexture.")]
    public Camera graphicsCamera;
    [Tooltip("Fit renderer: its transform is the fit volume (a unit cube) in the streaming room.")]
    public Renderer fitRenderer;
    [Tooltip("Desktop full-screen renderer; on the PlayerLocal layer, so only the player's own camera draws it.")]
    public Renderer screenRenderer;

    // Read by the desk.
    [HideInInspector] public bool started;
    [HideInInspector] public int resolution = BroadcastRules.DefaultResolution;
    [HideInInspector] public bool graphicsOn = true;
    [HideInInspector] public bool cameraInFrame;
    [HideInInspector] public bool viewerInArea;
    [HideInInspector] public bool inVr;
    [HideInInspector] public RenderTexture feed;

    private bool _restored;
    private bool _checking;
    private Material _fitMaterial;
    private Material _screenMaterial;

#if VVBC_PROFILING
    private void Start() { double vvbcStart = VvbcBegin(false); VvbcBody_Start(); VvbcEnd(vvbcStart); }
    private void VvbcBody_Start()
#else
    private void Start()
#endif
    {
        VRCPlayerApi local = Networking.LocalPlayer;
        inVr = Utilities.IsValid(local) && local.IsUserInVR();
        ApplyOutputs();
        if (rig != null) rig.SetActive(false);
        if (desk != null) desk.Refresh();
    }

    // ---- Start / stop ----

    public void StartBroadcast()
    {
        if (started) return;
        started = true;
        viewerInArea = false;
        MakeFeed();
        if (rig != null) rig.SetActive(true);
        if (keys != null) keys.SetActive(!inVr);
        if (graphics != null) graphics.Begin();
        if (director != null) director.Begin();
        ApplyOutputs();
        cameraInFrame = false;
        if (!_checking)
        {
            _checking = true;
            SendCustomEventDelayedSeconds(nameof(_CheckCamera), CameraCheckSeconds);
        }
        if (desk != null) desk.Refresh();
    }

    public void StopBroadcast()
    {
        if (!started) return;
        started = false;
        viewerInArea = false;
        if (director != null) director.End();
        if (graphics != null) graphics.End();
        if (rig != null) rig.SetActive(false);
        ApplyOutputs();
        ReleaseFeed();
        cameraInFrame = false;
        if (desk != null) desk.Refresh();
    }

    // ---- Settings ----

    public void SetResolution(int value)
    {
        value = BroadcastRules.ClampResolution(value);
        if (value == resolution) return;
        resolution = value;
        if (_restored) PlayerData.SetInt(KeyResolution, value);
        if (started) MakeFeed();
        if (desk != null) desk.Refresh();
    }

    public void SetGraphics(bool value)
    {
        if (value == graphicsOn) return;
        graphicsOn = value;
        if (_restored) PlayerData.SetBool(KeyGraphics, value);
        ApplyOutputs();
        if (desk != null) desk.Refresh();
    }

#if VVBC_PROFILING
    public override void OnPlayerRestored(VRCPlayerApi player) { double vvbcStart = VvbcBegin(false); VvbcBody_OnPlayerRestored(player); VvbcEnd(vvbcStart); }
    private void VvbcBody_OnPlayerRestored(VRCPlayerApi player)
#else
    public override void OnPlayerRestored(VRCPlayerApi player)
#endif
    {
        if (!Utilities.IsValid(player) || !player.isLocal || _restored) return;
        _restored = true;
        int storedResolution = resolution;
        bool storedGraphics = graphicsOn;
        if (PlayerData.TryGetInt(player, KeyResolution, out int r)) storedResolution = BroadcastRules.ClampResolution(r);
        if (PlayerData.TryGetBool(player, KeyGraphics, out bool g)) storedGraphics = g;
        ApplyRestored(storedResolution, storedGraphics);
    }

    // The stored values replace the defaults (or a change made before they were read).
    public void ApplyRestored(int storedResolution, bool storedGraphics)
    {
        bool resized = storedResolution != resolution;
        resolution = storedResolution;
        graphicsOn = storedGraphics;
        if (started && resized) MakeFeed();
        ApplyOutputs();
        if (desk != null) desk.Refresh();
    }

    // ---- VRChat camera and desktop player in the fit volume (2 Hz while started) ----

#if VVBC_PROFILING
    public void _CheckCamera() { double vvbcStart = VvbcBegin(false); VvbcBodyU_CheckCamera(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_CheckCamera()
#else
    public void _CheckCamera()
#endif
    {
        if (!started)
        {
            _checking = false;
            return;
        }
        bool inFrame = false;
        bool inArea = false;
        if (fitRenderer != null)
        {
            Transform volume = fitRenderer.transform;
            VRCCameraSettings camera = VRCCameraSettings.PhotoCamera;
            bool cameraActive = camera != null && camera.Active;
            if (cameraActive) inFrame = BroadcastRules.InsideUnitBox(volume.InverseTransformPoint(camera.Position));
            VRCPlayerApi local = Networking.LocalPlayer;
            if (Utilities.IsValid(local))
                inArea = BroadcastRules.FillsScreen(inVr, cameraActive,
                    volume.InverseTransformPoint(local.GetPosition() + Vector3.up * BroadcastRules.ViewerLift));
        }
        if (inArea != viewerInArea)
        {
            viewerInArea = inArea;
            ApplyOutputs();
        }
        if (inFrame != cameraInFrame)
        {
            cameraInFrame = inFrame;
            if (desk != null) desk.Refresh();
        }
        SendCustomEventDelayedSeconds(nameof(_CheckCamera), CameraCheckSeconds);
    }

    // ---- Output ----

    // A new RenderTexture at the chosen size, assigned everywhere before the old one is released,
    // so no frame renders into nothing.
    private void MakeFeed()
    {
        RenderTexture old = feed;
        int width = BroadcastRules.Width(resolution);
        int height = BroadcastRules.Height(resolution);
        RenderTexture next = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
        next.antiAliasing = 2;
        next.Create();
        feed = next;
        if (programCamera != null) programCamera.targetTexture = next;
        if (graphicsCamera != null) graphicsCamera.targetTexture = next;
        Vector4 size = new Vector4(width, height, 0f, 0f);
        if (_fitMaterial == null && fitRenderer != null) _fitMaterial = fitRenderer.material;
        if (_screenMaterial == null && screenRenderer != null) _screenMaterial = screenRenderer.material;
        if (_fitMaterial != null)
        {
            _fitMaterial.SetTexture("_MainTex", next);
            _fitMaterial.SetVector("_FeedSize", size);
        }
        if (_screenMaterial != null)
        {
            _screenMaterial.SetTexture("_MainTex", next);
            _screenMaterial.SetVector("_FeedSize", size);
        }
        if (old != null)
        {
            old.Release();
            Object.Destroy(old);
        }
    }

    private void ReleaseFeed()
    {
        if (programCamera != null) programCamera.targetTexture = null;
        if (graphicsCamera != null) graphicsCamera.targetTexture = null;
        if (_fitMaterial != null) _fitMaterial.SetTexture("_MainTex", null);
        if (_screenMaterial != null) _screenMaterial.SetTexture("_MainTex", null);
        if (feed == null) return;
        feed.Release();
        Object.Destroy(feed);
        feed = null;
    }

    // The program camera and the fit renderer while started; the full-screen renderer while started
    // and the desktop player stands in the fit volume; the graphics camera while started with graphics on. Both
    // cameras are switched here: the VRChat client turns the program camera's component off when the
    // world loads (device log 2026-12-17), so activating the rig alone leaves it off.
    private void ApplyOutputs()
    {
        if (programCamera != null) programCamera.enabled = started;
        if (graphicsCamera != null) graphicsCamera.enabled = started && graphicsOn;
        if (fitRenderer != null) fitRenderer.enabled = started;
        if (screenRenderer != null) screenRenderer.enabled = started && viewerInArea;
    }
}
