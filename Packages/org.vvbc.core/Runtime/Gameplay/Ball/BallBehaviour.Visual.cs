using Tsukimi;
using UnityEngine;
using VRC.SDKBase;

// Visual sampling is active only between release and reset. The flight path, the distance
// enlargement, the marker, the outline and the unlit model follow the local player's ball
// visibility settings (docs/development/ball-visibility.md); they are local presentation only.
public partial class BallBehaviour
{
    [Header("Visual Effects")]
    [Tooltip("Speed at or below which the trail is hidden, in km/h. Default 40.")] public float minimumTrailSpeedKmh = 40f;
    [Tooltip("Speed at which the trail reaches its full length, in km/h. Between the two speeds the length scales linearly. Default 80.")] public float fullTrailSpeedKmh = 80f;
    [Tooltip("Minimum distance between world-space path points, in metres.")] public float minimumPathPointDistance = 0.05f;
    [Tooltip("Maximum number of points retained until reset.")] public int maximumPathPoints = 1024;

    [Header("Ball Visibility")]
    [Tooltip("Camera-facing marker ring (VVBC/Ball Marker); shown only while flying and enabled.")] public Renderer flightMarker;
    [Tooltip("Screen-space outline (VVBC/Ball Outline), a child of the model; shown only while flying and enabled.")] public Renderer flightOutline;
    [Tooltip("Distance from the local player's head beyond which the model is drawn larger, in metres. Default 20; the settings store pushes the player's value.")] public float enlargeStartDistance = 20f;
    [Tooltip("Largest model scale of the distance enlargement. Default 4.")] public float enlargeMaxScale = 4f;

    // Object name of the scene's BallVisibilitySettingsBehaviour (the menu's Logic child).
    public const string VisibilitySettingsName = "VVBCBallVisibility";
    private const string MarkerPath = "FlightVisual/Marker";
    private const string OutlinePath = "Visual/BallModel/Outline";
    private const string BroadcastBallPath = "Visual/BallModel/BroadcastBall";
    private const string BroadcastTrailPath = "FlightVisual/BroadcastTrail";
    // The speed trail's own layer, and the one the broadcast does not draw (players still see it).
    private const int DefaultLayer = 0;
    private const int UiLayer = 5;

    // Values pushed by the settings store (on for the main field's ball only). Without a store:
    // today's look (flight path on, nothing else).
    private bool _showPath = true;
    private bool _enlarge;
    private bool _showMarker;
    private bool _showOutline;
    private bool _visibilityLookedUp;
    // Set by the broadcast camera on the streamer's client while it runs: the enlargement scales
    // the model for every camera, so the feed would show it (docs/development/broadcast-camera.md).
    // The feed has a ball of its own instead (_broadcastBall), drawn only while this is set.
    // Kept apart from _enlarge so a push from the settings store does not lift it.
    private bool _enlargeSuspended;
    // The broadcast's ball (VVBC/Broadcast Ball), a child of the model on a layer only the broadcast
    // draws; whether it is on now (kept so that clients without a broadcast do nothing).
    private Renderer _broadcastBall;
    private bool _broadcastBallShown;
    // The trail of the broadcast's ball (VVBC/Broadcast Trail, as wide as that ball), on the same layer;
    // while it is on, the speed trail is on UI, so the feed never shows both.
    private TrailRenderer _broadcastTrail;
    private bool _broadcastTrailShown;
    // The current flight is a pitch: no flight path and no enlargement (marker and outline still apply).
    private bool _pitchFlight;
    // The model's own material, read the first time the unlit material replaces it.
    private Material _litMaterial;
    // Model scale and trail width at scale 1, read once; the scale currently applied.
    private Vector3 _modelBaseScale;
    private float _trailBaseWidth = -1f;
    private float _appliedScale = 1f;

    private int _pathCount;
    private Vector3 _lastPathPoint;
    private bool _trailVisible;
    // Full trail duration read from the renderer; the speed fraction scales it.
    private float _trailFullTime;

    // pitch: the flight is a pitch (a hit on it begins a batted flight with false).
    public void BeginFlight(bool pitch)
    {
        _pitchFlight = pitch;
        if (body == null || speedTrail == null || flightPath == null) return;
        LookUpVisibilitySettings();
        _trailVisible = false;
        speedTrail.emitting = false;
        speedTrail.enabled = false;
        speedTrail.Clear();
        if (pitch) ApplyScale(1f);
        StartPath();
        ApplyFlightRenderers();
    }

    // The settings store pushes the values (also mid-flight).
    public void ApplyVisibility(bool showPath, bool enlarge, bool showMarker, bool showOutline, float enlargeStart)
    {
        bool pathChanged = showPath != _showPath;
        _showPath = showPath;
        _enlarge = enlarge;
        _showMarker = showMarker;
        _showOutline = showOutline;
        enlargeStartDistance = enlargeStart;
        if (pathChanged)
        {
            if (showPath && flying && body != null) StartPath();
            else if (!showPath) ClearPath();
        }
        if (!enlarge) ApplyScale(1f);
        ApplyFlightRenderers();
    }

    // The unlit material replaces the model's own one; null puts the own one back.
    public void ApplyUnlit(Material unlit)
    {
        if (ballRenderer == null) return;
        if (_litMaterial == null) _litMaterial = ballRenderer.sharedMaterial;
        Material material = unlit != null ? unlit : _litMaterial;
        if (material != null && ballRenderer.sharedMaterial != material) ballRenderer.sharedMaterial = material;
    }

    public bool ShowsPath() { return _showPath; }
    public bool Enlarges() { return _enlarge; }
    // The enlargement as applied: the player's setting, unless the broadcast suspends it.
    public bool EnlargesNow() { return _enlarge && !_enlargeSuspended; }
    public bool EnlargementSuspended() { return _enlargeSuspended; }

    // From the broadcast (start: true, stop: false); the model goes back to scale 1 at once and the
    // next flight sample enlarges it again after a stop. The broadcast's own ball comes and goes with it.
    public void SuspendEnlargement(bool suspended)
    {
        _enlargeSuspended = suspended;
        if (suspended) ApplyScale(1f);
        ShowBroadcastBall(BroadcastBallWanted());
        ShowBroadcastTrail(BroadcastTrailWanted());
    }
    // Hits and throws while the broadcast runs; not a pitch, not a held or staged ball.
    public bool BroadcastBallWanted() { return _enlargeSuspended && flying && !_pitchFlight; }
    // Pitches keep the speed trail in the feed, as they keep the real ball.
    public bool BroadcastTrailWanted() { return _trailVisible && BroadcastBallWanted(); }
    public bool ShowsMarker() { return _showMarker; }
    public bool ShowsOutline() { return _showOutline; }
    public bool PitchFlight() { return _pitchFlight; }

    // Once, at Start or at the first flight with renderers (unit tests never get here).
    private void LookUpVisibilitySettings()
    {
        if (_visibilityLookedUp) return;
        _visibilityLookedUp = true;
        // Instances that override the Ball's Udon variables do not get the prefab's references.
        if (flightMarker == null)
        {
            Transform marker = transform.Find(MarkerPath);
            if (marker != null) flightMarker = marker.GetComponent<Renderer>();
        }
        if (flightOutline == null)
        {
            Transform outline = transform.Find(OutlinePath);
            if (outline != null) flightOutline = outline.GetComponent<Renderer>();
        }
        Transform broadcastBall = transform.Find(BroadcastBallPath);
        if (broadcastBall != null) _broadcastBall = broadcastBall.GetComponent<Renderer>();
        Transform broadcastTrail = transform.Find(BroadcastTrailPath);
        if (broadcastTrail != null) _broadcastTrail = broadcastTrail.GetComponent<TrailRenderer>();
        GameObject settingsObject = GameObject.Find(VisibilitySettingsName);
        if (settingsObject == null) return;
        BallVisibilitySettingsBehaviour settings = settingsObject.GetComponent<BallVisibilitySettingsBehaviour>();
        if (settings != null) settings.RegisterBall(this);
    }

    private void StartPath()
    {
        if (flightPath == null) return;
        if (!_showPath || _pitchFlight || body == null)
        {
            ClearPath();
            return;
        }
        _pathCount = 1;
        _lastPathPoint = body.position;
        flightPath.positionCount = 1;
        flightPath.SetPosition(0, _lastPathPoint);
        flightPath.enabled = true;
    }

    private void ClearPath()
    {
        _pathCount = 0;
        if (flightPath == null) return;
        flightPath.positionCount = 0;
        flightPath.enabled = false;
    }

    private void ApplyFlightRenderers()
    {
        if (flightMarker != null) flightMarker.enabled = _showMarker && flying;
        if (flightOutline != null) flightOutline.enabled = _showOutline && flying;
        ShowBroadcastBall(BroadcastBallWanted());
        ShowBroadcastTrail(BroadcastTrailWanted());
    }

    private void ShowBroadcastBall(bool show)
    {
        if (show == _broadcastBallShown) return;
        _broadcastBallShown = show;
        if (_broadcastBall != null) _broadcastBall.enabled = show;
    }

    // Swaps the feed's trail between the speed trail and the broadcast's own. Without the latter (an
    // older Ball) the speed trail stays in the feed.
    private void ShowBroadcastTrail(bool show)
    {
        if (show == _broadcastTrailShown) return;
        _broadcastTrailShown = show;
        if (_broadcastTrail == null || speedTrail == null) return;
        if (show) _broadcastTrail.time = speedTrail.time;
        _broadcastTrail.Clear();
        _broadcastTrail.emitting = show;
        _broadcastTrail.enabled = show;
        speedTrail.gameObject.layer = show ? UiLayer : DefaultLayer;
    }

    private void EndFlight()
    {
        _trailVisible = false;
        _pitchFlight = false;
        if (speedTrail != null)
        {
            speedTrail.emitting = false;
            speedTrail.enabled = false;
            speedTrail.Clear();
        }
        ClearPath();
        ApplyScale(1f);
        if (flightMarker != null) flightMarker.enabled = false;
        if (flightOutline != null) flightOutline.enabled = false;
        ShowBroadcastBall(false);
        ShowBroadcastTrail(false);
    }

    private void UpdateFlightVisual()
    {
        if (body == null || speedTrail == null || flightPath == null || body.isKinematic) return;
        Vector3 position = body.position;
        float speed = body.velocity.magnitude;
        bool showTrail = ShouldShowTrail(speed);
        if (showTrail)
        {
            if (_trailFullTime <= 0f) _trailFullTime = speedTrail.time;
            float trailTime = _trailFullTime * TrailLengthFraction(speed);
            speedTrail.time = trailTime;
            if (_broadcastTrailShown && _broadcastTrail != null) _broadcastTrail.time = trailTime;
        }
        if (showTrail != _trailVisible)
        {
            _trailVisible = showTrail;
            speedTrail.emitting = showTrail;
            speedTrail.enabled = showTrail;
            if (!showTrail) speedTrail.Clear();
            ShowBroadcastTrail(BroadcastTrailWanted());
        }
        AppendPath(position);
        if (_enlarge && !_enlargeSuspended && !_pitchFlight) UpdateEnlargement(position);
    }

    private void UpdateEnlargement(Vector3 position)
    {
        VRCPlayerApi local = Networking.LocalPlayer;
        if (!Utilities.IsValid(local)) return;
        Vector3 head = local.GetTrackingData(VRCPlayerApi.TrackingDataType.Head).position;
        ApplyScale(EnlargeScale((position - head).magnitude));
    }

    // 1 within the start distance; beyond it the model keeps the apparent size it has there,
    // up to the largest scale.
    public float EnlargeScale(float distance)
    {
        float start = Mathf.Max(0.01f, enlargeStartDistance);
        return Mathf.Clamp(distance / start, 1f, Mathf.Max(1f, enlargeMaxScale));
    }

    // Scales the model (never the root: the collider stays; the outline, its child, follows) and
    // the speed trail's width with it.
    private void ApplyScale(float scale)
    {
        if (Mathf.Abs(scale - _appliedScale) < 0.01f && (scale != 1f || _appliedScale == 1f)) return;
        if (ballRenderer != null)
        {
            Transform model = ballRenderer.transform;
            if (_appliedScale == 1f) _modelBaseScale = model.localScale;
            model.localScale = _modelBaseScale * scale;
        }
        if (speedTrail != null)
        {
            if (_trailBaseWidth < 0f) _trailBaseWidth = speedTrail.widthMultiplier;
            speedTrail.widthMultiplier = _trailBaseWidth * scale;
        }
        _appliedScale = scale;
    }

    private bool ShouldShowTrail(float speedMetersPerSecond)
    {
        return TrailLengthFraction(speedMetersPerSecond) > 0f;
    }

    // 0 at or below the minimum speed, 1 at or above the full-length speed.
    private float TrailLengthFraction(float speedMetersPerSecond)
    {
        float low = minimumTrailSpeedKmh / 3.6f;
        float high = Mathf.Max(fullTrailSpeedKmh / 3.6f, low + 0.0001f);
        return Mathf.Clamp01((speedMetersPerSecond - low) / (high - low));
    }

    private void AppendPath(Vector3 position)
    {
        if (_pathCount == 0 || _pathCount >= maximumPathPoints) return;
        float distance = Mathf.Max(0f, minimumPathPointDistance);
        if ((position - _lastPathPoint).sqrMagnitude < distance * distance) return;
        flightPath.positionCount = _pathCount + 1;
        flightPath.SetPosition(_pathCount, position);
        _lastPathPoint = position;
        _pathCount++;
    }
}
