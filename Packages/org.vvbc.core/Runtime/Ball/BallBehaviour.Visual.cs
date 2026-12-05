using Tsukimi;
using UnityEngine;
using VRC.SDKBase;

// Visual sampling is active only between release and reset. The flight path, the distance
// enlargement and the marker follow the local player's ball visibility settings
// (docs/development/ball-visibility.md); they are local presentation only.
public partial class BallBehaviour
{
    [Header("Visual Effects")]
    [Tooltip("Speed at or below which the trail is hidden, in km/h. Default 40.")] public float minimumTrailSpeedKmh = 40f;
    [Tooltip("Speed at which the trail reaches its full length, in km/h. Between the two speeds the length scales linearly. Default 80.")] public float fullTrailSpeedKmh = 80f;
    [Tooltip("Minimum distance between world-space path points, in metres.")] public float minimumPathPointDistance = 0.05f;
    [Tooltip("Maximum number of points retained until reset.")] public int maximumPathPoints = 1024;

    [Header("Ball Visibility")]
    [Tooltip("Camera-facing marker ring (VVBC/Ball Marker); shown only while flying and enabled.")] public Renderer flightMarker;
    [Tooltip("Distance from the local player's head beyond which the model is drawn larger, in metres. Default 20.")] public float enlargeStartDistance = 20f;
    [Tooltip("Largest model scale of the distance enlargement. Default 4.")] public float enlargeMaxScale = 4f;

    // Object name of the scene's BallVisibilitySettingsBehaviour (the menu's Logic child).
    public const string VisibilitySettingsName = "VVBCBallVisibility";
    private const string MarkerPath = "FlightVisual/Marker";

    // Effective values (setting and eligibility). Without a settings store: today's look.
    private bool _showPath = true;
    private bool _enlarge;
    private bool _showMarker;
    private bool _visibilityLookedUp;
    // Model scale and trail width at scale 1, read once; the scale currently applied.
    private Vector3 _modelBaseScale;
    private float _trailBaseWidth = -1f;
    private float _appliedScale = 1f;

    private int _pathCount;
    private Vector3 _lastPathPoint;
    private bool _trailVisible;
    // Full trail duration read from the renderer; the speed fraction scales it.
    private float _trailFullTime;

    public void BeginFlight()
    {
        if (body == null || speedTrail == null || flightPath == null) return;
        LookUpVisibilitySettings();
        _trailVisible = false;
        speedTrail.emitting = false;
        speedTrail.enabled = false;
        speedTrail.Clear();
        StartPath();
        ApplyMarker();
    }

    // The settings store pushes the effective values (also mid-flight).
    public void ApplyVisibility(bool showPath, bool enlarge, bool showMarker)
    {
        bool pathChanged = showPath != _showPath;
        _showPath = showPath;
        _enlarge = enlarge;
        _showMarker = showMarker;
        if (pathChanged)
        {
            if (showPath && flying && body != null) StartPath();
            else if (!showPath) ClearPath();
        }
        if (!enlarge) ApplyScale(1f);
        ApplyMarker();
    }

    public bool ShowsPath() { return _showPath; }
    public bool Enlarges() { return _enlarge; }
    public bool ShowsMarker() { return _showMarker; }

    // Once, at the first flight with renderers (unit tests never get here).
    private void LookUpVisibilitySettings()
    {
        if (_visibilityLookedUp) return;
        _visibilityLookedUp = true;
        // Instances that override the Ball's Udon variables do not get the prefab's marker reference.
        if (flightMarker == null)
        {
            Transform marker = transform.Find(MarkerPath);
            if (marker != null) flightMarker = marker.GetComponent<Renderer>();
        }
        GameObject settingsObject = GameObject.Find(VisibilitySettingsName);
        if (settingsObject == null) return;
        BallVisibilitySettingsBehaviour settings = settingsObject.GetComponent<BallVisibilitySettingsBehaviour>();
        if (settings != null) settings.RegisterBall(this);
    }

    private void StartPath()
    {
        if (flightPath == null) return;
        if (!_showPath || body == null)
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

    private void ApplyMarker()
    {
        if (flightMarker != null) flightMarker.enabled = _showMarker && flying;
    }

    public void EndFlight()
    {
        _trailVisible = false;
        if (speedTrail != null)
        {
            speedTrail.emitting = false;
            speedTrail.enabled = false;
            speedTrail.Clear();
        }
        ClearPath();
        ApplyScale(1f);
        if (flightMarker != null) flightMarker.enabled = false;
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
            speedTrail.time = _trailFullTime * TrailLengthFraction(speed);
        }
        if (showTrail != _trailVisible)
        {
            _trailVisible = showTrail;
            speedTrail.emitting = showTrail;
            speedTrail.enabled = showTrail;
            if (!showTrail) speedTrail.Clear();
        }
        AppendPath(position);
        if (_enlarge) UpdateEnlargement(position);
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

    // Scales the model (never the root: the collider stays) and the speed trail's width with it.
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
