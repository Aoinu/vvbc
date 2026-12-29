using UnityEngine;

// The width of the follow shots C2Follow and C5Follow (docs/development/broadcast-camera.md#follow-framing).
// Framed anew every frame, a throw zoomed out and its catch in again within a second or two. So the shot
// zooms in once after its cut and then holds its width: it widens when the ball and the fielders need
// clearly more, and narrows only when they have needed clearly less for a while.
//
// Udon cannot set a composer, so the director gives it two points, one above the other round the middle
// of the picture: the composer aims between them and keeps them FrameShare of the picture apart.
public partial class BroadcastDirectorBehaviour
{
    // Vertical field of view, degrees.
    public const float FollowMinFov = 12f;
    public const float C2FollowMaxFov = 35f;
    public const float C5FollowMaxFov = 40f;
    public const float FrameShare = 0.5f;
    // The ball and the fielders fill this much of the picture when its width is chosen.
    public const float FollowFill = 0.45f;
    // After a cut the width follows them this long (the entry zoom).
    public const float WidthSettleSeconds = 1f;
    // Then it widens when they need WidenAt times of it, and narrows when they need less than
    // 1 / NarrowAt of it for NarrowSeconds.
    public const float WidenAt = 1.5f;
    public const float NarrowAt = 1.8f;
    public const float NarrowSeconds = 1.5f;
    private const float Aspect = 16f / 9f;
    private const float BallRadius = 1f;
    private const float FielderRadius = 0.5f;

    [Header("Follow shots")]
    [Tooltip("The two points C2Follow and C5Follow frame: above and below the middle of the picture.")]
    public Transform frameTop;
    public Transform frameBottom;

    // Half the picture's height at 1 m (the tangent of half the field of view).
    private float _width;
    private float _narrowest;
    private float _widest;
    private float _widthAge;
    private float _narrowFor;
    // What the points looked at span, in the plane 1 m before the camera, across the direction of the ball.
    private Vector3 _viewFrom;
    private Vector3 _viewForward;
    private Vector3 _viewRight;
    private Vector3 _viewUp;
    private float _left;
    private float _right;
    private float _bottom;
    private float _top;

    // The follow shot is about to go on air: its width is chosen anew, from the ball alone while the
    // fielder's point is not up to date.
    private void StartWidth(int shot)
    {
        _narrowest = Mathf.Tan(FollowMinFov * 0.5f * Mathf.Deg2Rad);
        _widest = Mathf.Tan((shot == ShotC5Follow ? C5FollowMaxFov : C2FollowMaxFov) * 0.5f * Mathf.Deg2Rad);
        _widthAge = 0f;
        _narrowFor = 0f;
        if (ball == null || shot >= shots.Length || shots[shot] == null) return;
        FrameWidth(shots[shot].transform.position, ball.position, _ballKnown, 0f);
    }

    // One frame: the width, and the two points the composer frames.
    private void FrameWidth(Vector3 camera, Vector3 ballPosition, bool fielders, float seconds)
    {
        Vector3 toBall = ballPosition - camera;
        float distance = toBall.magnitude;
        if (distance < 1f) return;
        _viewFrom = camera;
        _viewForward = toBall / distance;
        _viewRight = Vector3.Cross(Vector3.up, _viewForward).normalized;
        _viewUp = Vector3.Cross(_viewForward, _viewRight);
        float margin = BallRadius / distance;
        _left = -margin;
        _right = margin;
        _bottom = -margin;
        _top = margin;
        if (fielders)
        {
            if (_inKey != 0) Span(_focusPoint, FielderRadius);
            if (_outKey != 0) Span(_focusOutPoint, FielderRadius);
        }
        WidthStep(Mathf.Max((_right - _left) / Aspect, _top - _bottom) * 0.5f / FollowFill, seconds);
        // The lead moves the picture, not its width.
        if (fielders) Span(_leadPoint, FielderRadius);
        if (frameTop == null || frameBottom == null) return;
        Vector3 middle = _viewForward + _viewRight * ((_left + _right) * 0.5f) + _viewUp * ((_bottom + _top) * 0.5f);
        Vector3 half = _viewUp * (_width * FrameShare);
        frameTop.position = camera + (middle + half) * distance;
        frameBottom.position = camera + (middle - half) * distance;
    }

    private void Span(Vector3 point, float radius)
    {
        Vector3 to = point - _viewFrom;
        float depth = Vector3.Dot(to, _viewForward);
        if (depth < 1f) return;
        float x = Vector3.Dot(to, _viewRight) / depth;
        float y = Vector3.Dot(to, _viewUp) / depth;
        float margin = radius / depth;
        if (x - margin < _left) _left = x - margin;
        if (x + margin > _right) _right = x + margin;
        if (y - margin < _bottom) _bottom = y - margin;
        if (y + margin > _top) _top = y + margin;
    }

    // `needed`: the width at which the ball and the fielders fill FollowFill of the picture.
    private void WidthStep(float needed, float seconds)
    {
        float wanted = Mathf.Clamp(needed, _narrowest, _widest);
        _widthAge += seconds;
        if (_widthAge < WidthSettleSeconds || wanted > _width * WidenAt)
        {
            _width = wanted;
            _narrowFor = 0f;
            return;
        }
        if (wanted * NarrowAt >= _width)
        {
            _narrowFor = 0f;
            return;
        }
        _narrowFor += seconds;
        if (_narrowFor < NarrowSeconds) return;
        _width = wanted;
        _narrowFor = 0f;
    }
}
