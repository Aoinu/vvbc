// Shared by VVBC/Broadcast Ball and VVBC/Broadcast Trail, so that the ball of the broadcast picture and its
// trail have the same size, centre and depth (docs/development/broadcast-camera.md#broadcast-ball).
#ifndef VVBC_BROADCAST_BALL_INCLUDED
#define VVBC_BROADCAST_BALL_INCLUDED

#include "UnityCG.cginc"

// Two cameras nearer than this (m) are the same one, as in VVBC/Broadcast Fit.
static const float SameCamera = 0.05;

float _MinSize;
float _MaxScale;
float _OutlineWidth;
float _FadeRange;
float _BallRadius;
float _MaxForward;
// Set by VRChat: not 0 while a mirror renders; the place of the user's camera.
float _VRChatMirrorMode;
float3 _VRChatPhotoCameraPos;

// Mirrors, VRChat's own camera and flat cameras do not draw the broadcast's ball.
bool OtherCamera()
{
    return _VRChatMirrorMode != 0 || unity_OrthoParams.w != 0
        || distance(_WorldSpaceCameraPos, _VRChatPhotoCameraPos) < SameCamera;
}

// The picture's height (m) at a depth.
float PictureHeight(float depth)
{
    return 2 * depth / abs(UNITY_MATRIX_P._m11);
}

// How many times its size the ball needs to reach the smallest diameter.
float NeededScale(float height)
{
    return _MinSize * height / (2 * _BallRadius);
}

// 0 where the real ball is large enough, 1 once it needs 1 + _FadeRange times its size.
float FadeIn(float needed)
{
    return saturate((needed - 1) / max(_FadeRange, 0.0001));
}

// The factor that moves a point at `centre` (world) towards the camera along its line of sight. Applied
// to the view position it changes the depth only, never the place or the size in the picture.
// At least `outer`, so that a disc of that radius covers the real ball. Seen from above further, until
// the lowest point of the disc is no lower than the real ball's: a ball on the grass does not sink into
// it. At most _MaxForward (m), or walls and players in front of the ball would no longer hide it.
float TowardsCamera(float3 centre, float outer)
{
    float3 toCamera = _WorldSpaceCameraPos - centre;
    float distance = max(length(toCamera), 0.0001);
    float below = outer * length(float2(UNITY_MATRIX_V._m01, UNITY_MATRIX_V._m11)) - _BallRadius;
    float needed = below / max(toCamera.y / distance, 0.0001);
    float forward = max(outer, min(max(needed, 0), _MaxForward));
    return 1 - forward / max(distance, forward * 2);
}

#endif
