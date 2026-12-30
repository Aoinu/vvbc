using TMPro;
using Tsukimi;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Persistence;
using VRC.SDKBase;

// The local player's visibility settings (docs/development/ball-visibility.md): the flight
// path, the distance enlargement, the marker, the outline (each with its distance where it has one,
// and the outline's width), the unlit ball and the strike zone frame's black border. One per scene, on the menu's Logic object named
// BallBehaviour.VisibilitySettingsName; local only, nothing synced. It is also the view of the
// menu's Settings / Ball page.
//
// The settings are kept in PlayerData and apply to everyone. The aids are drawn on the main field's
// ball only (mainFieldBall, set by Connect Unified Menu); every other ball gets them off. The unlit
// setting applies to every ball and to the extra ball renderers (the knock's waiting ball). Every
// ball registers at its Start and is pushed its values whenever a setting changes.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class BallVisibilitySettingsBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "BallVisibilitySettingsBehaviour", "none" };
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
    public const bool DefaultPath = false;
    public const bool DefaultEnlarge = true;
    public const bool DefaultMarker = true;
    public const bool DefaultOutline = true;
    public const bool DefaultUnlit = false;
    public const bool DefaultZoneBorder = false;
    public const float DefaultEnlargeDistance = 20f;
    public const float DefaultMarkerDistance = 25f;
    public const float DefaultOutlineDistance = 15f;
    public const float MinEnlargeDistance = 5f;
    public const float MinMarkerDistance = 0f;
    public const float MinOutlineDistance = 0f;
    public const float MaxDistance = 60f;
    public const float DefaultOutlineWidth = 0.05f;
    public const float MinOutlineWidth = 0.01f;
    public const float MaxOutlineWidth = 0.2f;

    private const string KeyPath = "vvbc.view.ballPath";
    private const string KeyEnlarge = "vvbc.view.ballEnlarge";
    private const string KeyMarker = "vvbc.view.ballMarker";
    private const string KeyOutline = "vvbc.view.ballOutline";
    private const string KeyUnlit = "vvbc.view.ballUnlit";
    private const string KeyZoneBorder = "vvbc.view.zoneBorder";
    private const string KeyEnlargeDistance = "vvbc.view.ballEnlargeDistance";
    private const string KeyMarkerDistance = "vvbc.view.ballMarkerDistance";
    private const string KeyOutlineDistance = "vvbc.view.ballOutlineDistance";
    private const string KeyOutlineWidth = "vvbc.view.ballOutlineWidth";
    // Shader globals read by VVBC/Ball Marker and VVBC/Ball Outline (VRChat allows _Udon names only).
    public const string MarkerDistanceGlobal = "_UdonVVBCBallMarkerDistance";
    public const string OutlineDistanceGlobal = "_UdonVVBCBallOutlineDistance";
    public const string OutlineWidthGlobal = "_UdonVVBCBallOutlineWidth";

    [Header("Balls")]
    [Tooltip("The main field's ball (the main HomePlateSet's shared Ball, also the knock's). Only this ball draws the aids. Set by Connect Unified Menu.")]
    public BallBehaviour mainFieldBall;
    [Tooltip("Unlit ball material (VVBC/Ball Unlit) used while the unlit setting is on.")]
    public Material unlitBallMaterial;
    [Tooltip("Other ball models that follow the unlit setting (the knock's waiting ball). Set by Connect Unified Menu.")]
    public Renderer[] extraBallRenderers;

    [Header("Page (Settings / Ball)")]
    [Tooltip("Flight path switch (sends _PathToggled).")]
    public Toggle pathToggle;
    [Tooltip("Distance enlargement switch (sends _EnlargeToggled).")]
    public Toggle enlargeToggle;
    [Tooltip("Marker switch (sends _MarkerToggled).")]
    public Toggle markerToggle;
    [Tooltip("Outline switch (sends _OutlineToggled).")]
    public Toggle outlineToggle;
    [Tooltip("Unlit ball switch (sends _UnlitToggled).")]
    public Toggle unlitToggle;
    [Tooltip("Strike zone frame border switch (sends _ZoneBorderToggled).")]
    public Toggle zoneBorderToggle;
    [Tooltip("Enlargement start distance slider (sends _EnlargeDistanceChanged).")]
    public Slider enlargeDistanceSlider;
    [Tooltip("Marker distance slider (sends _MarkerDistanceChanged).")]
    public Slider markerDistanceSlider;
    [Tooltip("Outline distance slider (sends _OutlineDistanceChanged).")]
    public Slider outlineDistanceSlider;
    [Tooltip("Outline width slider, in degrees (sends _OutlineWidthChanged).")]
    public Slider outlineWidthSlider;
    public TextMeshProUGUI enlargeDistanceText;
    public TextMeshProUGUI markerDistanceText;
    public TextMeshProUGUI outlineDistanceText;
    public TextMeshProUGUI outlineWidthText;

    private bool _path = DefaultPath;
    private bool _enlarge = DefaultEnlarge;
    private bool _marker = DefaultMarker;
    private bool _outline = DefaultOutline;
    private bool _unlit = DefaultUnlit;
    private bool _zoneBorder = DefaultZoneBorder;
    private float _enlargeDistance = DefaultEnlargeDistance;
    private float _markerDistance = DefaultMarkerDistance;
    private float _outlineDistance = DefaultOutlineDistance;
    private float _outlineWidth = DefaultOutlineWidth;
    private bool _restored;
    private bool _started;
    private BallBehaviour[] _balls = new BallBehaviour[8];
    private int _ballCount;
    private StrikeZoneFrameBehaviour[] _zoneFrames = new StrikeZoneFrameBehaviour[8];
    private int _zoneFrameCount;
    private bool _applying;
    private int _markerDistanceId;
    private int _outlineDistanceId;
    private int _outlineWidthId;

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
        _started = true;
        _markerDistanceId = VRCShader.PropertyToID(MarkerDistanceGlobal);
        _outlineDistanceId = VRCShader.PropertyToID(OutlineDistanceGlobal);
        _outlineWidthId = VRCShader.PropertyToID(OutlineWidthGlobal);
        Changed();
    }

    public bool PathEnabled() { return _path; }
    public bool EnlargeEnabled() { return _enlarge; }
    public bool MarkerEnabled() { return _marker; }
    public bool OutlineEnabled() { return _outline; }
    public bool UnlitEnabled() { return _unlit; }
    public bool ZoneBorderEnabled() { return _zoneBorder; }
    public float EnlargeDistance() { return _enlargeDistance; }
    public float MarkerDistance() { return _markerDistance; }
    public float OutlineDistance() { return _outlineDistance; }
    public float OutlineWidth() { return _outlineWidth; }

    // ---- Settings ----

    // Before the stored values are read a change applies here only: the stored values replace it.
    public void SetPath(bool value)
    {
        if (value == _path) return;
        _path = value;
        if (_restored) PlayerData.SetBool(KeyPath, value);
        Changed();
    }

    public void SetEnlarge(bool value)
    {
        if (value == _enlarge) return;
        _enlarge = value;
        if (_restored) PlayerData.SetBool(KeyEnlarge, value);
        Changed();
    }

    public void SetMarker(bool value)
    {
        if (value == _marker) return;
        _marker = value;
        if (_restored) PlayerData.SetBool(KeyMarker, value);
        Changed();
    }

    public void SetOutline(bool value)
    {
        if (value == _outline) return;
        _outline = value;
        if (_restored) PlayerData.SetBool(KeyOutline, value);
        Changed();
    }

    public void SetUnlit(bool value)
    {
        if (value == _unlit) return;
        _unlit = value;
        if (_restored) PlayerData.SetBool(KeyUnlit, value);
        Changed();
    }

    // The black border around the strike zone frames this player sees (not the broadcast's).
    public void SetZoneBorder(bool value)
    {
        if (value == _zoneBorder) return;
        _zoneBorder = value;
        if (_restored) PlayerData.SetBool(KeyZoneBorder, value);
        PushZoneFrames();
        Refresh();
    }

    public void SetEnlargeDistance(float value)
    {
        value = ClampDistance(value, MinEnlargeDistance);
        if (value == _enlargeDistance) return;
        _enlargeDistance = value;
        if (_restored) PlayerData.SetFloat(KeyEnlargeDistance, value);
        Changed();
    }

    public void SetMarkerDistance(float value)
    {
        value = ClampDistance(value, MinMarkerDistance);
        if (value == _markerDistance) return;
        _markerDistance = value;
        if (_restored) PlayerData.SetFloat(KeyMarkerDistance, value);
        Changed();
    }

    public void SetOutlineDistance(float value)
    {
        value = ClampDistance(value, MinOutlineDistance);
        if (value == _outlineDistance) return;
        _outlineDistance = value;
        if (_restored) PlayerData.SetFloat(KeyOutlineDistance, value);
        Changed();
    }

    public void SetOutlineWidth(float value)
    {
        value = ClampWidth(value);
        if (value == _outlineWidth) return;
        _outlineWidth = value;
        if (_restored) PlayerData.SetFloat(KeyOutlineWidth, value);
        Changed();
    }

    // Steps of 0.005 degree within the slider's range (a stored value from another build is clamped too).
    public static float ClampWidth(float value)
    {
        return Mathf.Clamp(Mathf.Round(value * 200f) / 200f, MinOutlineWidth, MaxOutlineWidth);
    }

    // Whole metres within the slider's range (a stored value from another build is clamped too).
    public static float ClampDistance(float value, float min)
    {
        return Mathf.Clamp(Mathf.Round(value), min, MaxDistance);
    }

#if VVBC_PROFILING
    public override void OnPlayerRestored(VRCPlayerApi player)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_OnPlayerRestored(player);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_OnPlayerRestored(VRCPlayerApi player)
#else
    public override void OnPlayerRestored(VRCPlayerApi player)
#endif
    {
        if (!Utilities.IsValid(player) || !player.isLocal || _restored) return;
        _restored = true;
        if (PlayerData.TryGetBool(player, KeyPath, out bool path)) _path = path;
        if (PlayerData.TryGetBool(player, KeyEnlarge, out bool enlarge)) _enlarge = enlarge;
        if (PlayerData.TryGetBool(player, KeyMarker, out bool marker)) _marker = marker;
        if (PlayerData.TryGetBool(player, KeyOutline, out bool outline)) _outline = outline;
        if (PlayerData.TryGetBool(player, KeyUnlit, out bool unlit)) _unlit = unlit;
        if (PlayerData.TryGetBool(player, KeyZoneBorder, out bool zoneBorder)) _zoneBorder = zoneBorder;
        if (PlayerData.TryGetFloat(player, KeyEnlargeDistance, out float enlargeDistance))
            _enlargeDistance = ClampDistance(enlargeDistance, MinEnlargeDistance);
        if (PlayerData.TryGetFloat(player, KeyMarkerDistance, out float markerDistance))
            _markerDistance = ClampDistance(markerDistance, MinMarkerDistance);
        if (PlayerData.TryGetFloat(player, KeyOutlineDistance, out float outlineDistance))
            _outlineDistance = ClampDistance(outlineDistance, MinOutlineDistance);
        if (PlayerData.TryGetFloat(player, KeyOutlineWidth, out float outlineWidth)) _outlineWidth = ClampWidth(outlineWidth);
        PushZoneFrames();
        Changed();
    }

    // ---- Balls ----

    // The main field's ball draws the aids; every other ball draws none of them.
    public bool IsMainFieldBall(BallBehaviour ball) { return ball != null && ball == mainFieldBall; }

    // A ball registers once, at its Start, and gets the current values at once. Entries of
    // destroyed balls (an ended LocalRig) are reused.
    public void RegisterBall(BallBehaviour ball)
    {
        if (ball == null) return;
        int free = -1;
        for (int i = 0; i < _ballCount; i++)
        {
            if (_balls[i] == ball) { Push(ball); return; }
            if (free < 0 && _balls[i] == null) free = i;
        }
        if (free < 0)
        {
            if (_ballCount == _balls.Length)
            {
                BallBehaviour[] grown = new BallBehaviour[_balls.Length * 2];
                for (int i = 0; i < _ballCount; i++) grown[i] = _balls[i];
                _balls = grown;
            }
            free = _ballCount;
            _ballCount++;
        }
        _balls[free] = ball;
        Push(ball);
    }

    public int RegisteredBallCount() { return _ballCount; }

    // ---- Strike zone frames ----

    // A frame registers once, at its Start, like a ball, and gets the current value at once.
    public void RegisterZoneFrame(StrikeZoneFrameBehaviour frame)
    {
        if (frame == null) return;
        int slot = 0;
        while (slot < _zoneFrameCount && _zoneFrames[slot] != null && _zoneFrames[slot] != frame) slot++;
        if (slot == _zoneFrames.Length)
        {
            StrikeZoneFrameBehaviour[] grown = new StrikeZoneFrameBehaviour[slot * 2];
            for (int i = 0; i < slot; i++) grown[i] = _zoneFrames[i];
            _zoneFrames = grown;
        }
        _zoneFrames[slot] = frame;
        if (slot == _zoneFrameCount) _zoneFrameCount++;
        frame.ApplyBorder(_zoneBorder);
    }

    public int RegisteredZoneFrameCount() { return _zoneFrameCount; }

    private void PushZoneFrames()
    {
        for (int i = 0; i < _zoneFrameCount; i++)
            if (_zoneFrames[i] != null) _zoneFrames[i].ApplyBorder(_zoneBorder);
    }

    private void Changed()
    {
        PushAll();
        Refresh();
    }

    private void PushAll()
    {
        for (int i = 0; i < _ballCount; i++)
            if (_balls[i] != null) Push(_balls[i]);
        // Shader globals and the extra models are scene state: written from Start on (tests never start).
        if (!_started) return;
        VRCShader.SetGlobalFloat(_markerDistanceId, _markerDistance);
        VRCShader.SetGlobalFloat(_outlineDistanceId, _outlineDistance);
        VRCShader.SetGlobalFloat(_outlineWidthId, _outlineWidth);
        if (extraBallRenderers == null) return;
        for (int i = 0; i < extraBallRenderers.Length; i++) ApplyUnlitTo(extraBallRenderers[i], i);
    }

    private void Push(BallBehaviour ball)
    {
        bool main = IsMainFieldBall(ball);
        ball.ApplyVisibility(main && _path, main && _enlarge, main && _marker, main && _outline, _enlargeDistance);
        ball.ApplyUnlit(_unlit ? unlitBallMaterial : null);
    }

    // The extra renderers' own materials, read the first time one is switched.
    private Material[] _extraLitMaterials;

    private void ApplyUnlitTo(Renderer target, int index)
    {
        if (target == null) return;
        if (_extraLitMaterials == null) _extraLitMaterials = new Material[extraBallRenderers.Length];
        if (_extraLitMaterials[index] == null) _extraLitMaterials[index] = target.sharedMaterial;
        Material material = _unlit && unlitBallMaterial != null ? unlitBallMaterial : _extraLitMaterials[index];
        if (target.sharedMaterial != material) target.sharedMaterial = material;
    }

    // ---- Page ----

    public void _OnPageShown() { Refresh(); }
    public void _OnPageHidden() { }

#if VVBC_PROFILING
    public void _PathToggled()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_PathToggled();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_PathToggled()
#else
    public void _PathToggled()
#endif
    {
        if (!_applying && pathToggle != null) SetPath(pathToggle.isOn);
    }

#if VVBC_PROFILING
    public void _EnlargeToggled()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_EnlargeToggled();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_EnlargeToggled()
#else
    public void _EnlargeToggled()
#endif
    {
        if (!_applying && enlargeToggle != null) SetEnlarge(enlargeToggle.isOn);
    }

#if VVBC_PROFILING
    public void _MarkerToggled()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_MarkerToggled();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_MarkerToggled()
#else
    public void _MarkerToggled()
#endif
    {
        if (!_applying && markerToggle != null) SetMarker(markerToggle.isOn);
    }

#if VVBC_PROFILING
    public void _OutlineToggled()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OutlineToggled();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OutlineToggled()
#else
    public void _OutlineToggled()
#endif
    {
        if (!_applying && outlineToggle != null) SetOutline(outlineToggle.isOn);
    }

#if VVBC_PROFILING
    public void _UnlitToggled()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_UnlitToggled();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_UnlitToggled()
#else
    public void _UnlitToggled()
#endif
    {
        if (!_applying && unlitToggle != null) SetUnlit(unlitToggle.isOn);
    }

#if VVBC_PROFILING
    public void _ZoneBorderToggled()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_ZoneBorderToggled();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_ZoneBorderToggled()
#else
    public void _ZoneBorderToggled()
#endif
    {
        if (!_applying && zoneBorderToggle != null) SetZoneBorder(zoneBorderToggle.isOn);
    }

#if VVBC_PROFILING
    public void _EnlargeDistanceChanged()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_EnlargeDistanceChanged();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_EnlargeDistanceChanged()
#else
    public void _EnlargeDistanceChanged()
#endif
    {
        if (!_applying && enlargeDistanceSlider != null) SetEnlargeDistance(enlargeDistanceSlider.value);
    }

#if VVBC_PROFILING
    public void _MarkerDistanceChanged()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_MarkerDistanceChanged();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_MarkerDistanceChanged()
#else
    public void _MarkerDistanceChanged()
#endif
    {
        if (!_applying && markerDistanceSlider != null) SetMarkerDistance(markerDistanceSlider.value);
    }

#if VVBC_PROFILING
    public void _OutlineDistanceChanged()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OutlineDistanceChanged();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OutlineDistanceChanged()
#else
    public void _OutlineDistanceChanged()
#endif
    {
        if (!_applying && outlineDistanceSlider != null) SetOutlineDistance(outlineDistanceSlider.value);
    }

#if VVBC_PROFILING
    public void _OutlineWidthChanged()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OutlineWidthChanged();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OutlineWidthChanged()
#else
    public void _OutlineWidthChanged()
#endif
    {
        if (!_applying && outlineWidthSlider != null) SetOutlineWidth(outlineWidthSlider.value);
    }

    // The controls show the saved settings.
    private void Refresh()
    {
        _applying = true;
        SetOn(pathToggle, _path);
        SetOn(enlargeToggle, _enlarge);
        SetOn(markerToggle, _marker);
        SetOn(outlineToggle, _outline);
        SetOn(unlitToggle, _unlit);
        SetOn(zoneBorderToggle, _zoneBorder);
        SetValue(enlargeDistanceSlider, enlargeDistanceText, _enlargeDistance);
        SetValue(markerDistanceSlider, markerDistanceText, _markerDistance);
        SetValue(outlineDistanceSlider, outlineDistanceText, _outlineDistance);
        if (outlineWidthSlider != null && outlineWidthSlider.value != _outlineWidth) outlineWidthSlider.value = _outlineWidth;
        if (outlineWidthText != null) outlineWidthText.text = WidthText(_outlineWidth);
        _applying = false;
    }

    // Set with its notification, so the switch's own animation follows; _applying keeps the
    // notification from coming back here as a press.
    private static void SetOn(Toggle toggle, bool on)
    {
        if (toggle != null && toggle.isOn != on) toggle.isOn = on;
    }

    private static void SetValue(Slider slider, TextMeshProUGUI text, float metres)
    {
        if (slider != null && slider.value != metres) slider.value = metres;
        if (text != null) text.text = DistanceText(metres);
    }

    public static string DistanceText(float metres)
    {
        return ((int)metres).ToString() + " m";
    }

    // Culture-independent "0.15 deg" (a client locale may use a decimal comma).
    public static string WidthText(float degrees)
    {
        int thousandths = Mathf.RoundToInt(degrees * 1000f);
        int fraction = thousandths % 1000;
        return (thousandths / 1000).ToString() + "." + (fraction < 100 ? "0" : "") + (fraction < 10 ? "0" : "") + fraction.ToString() + " deg";
    }
}
