// Ball marker (docs/development/ball-visibility.md#marker): a ring around the ball drawn by the
// shader on one Quad (1 x 1, centred on the ball), so it stays a solid line at every size on screen.
// The vertex shader turns the quad to face the viewer's centre eye and sizes it to the ring's outer
// edge; the fragment shader keeps the band whose angle from the ball is within _RingWidth / 2 of
// _RingRadius (degrees), with a one-pixel smoothed edge. It covers the same angle at every distance.
// Nearer than the player's marker distance (the global _UdonVVBCBallMarkerDistance, set by
// BallVisibilitySettingsBehaviour) it is not drawn; it fades in over _FadeDistance. Drawn over
// everything (no depth test), unlit, alpha-blended, no shadows, and not in VRChat mirrors.
Shader "VVBC/Ball Marker"
{
    Properties
    {
        [MainColor] _Color ("Color", Color) = (0.898, 0.004, 0, 1)
        _RingRadius ("Ring Radius (deg, line centre)", Float) = 1.19
        _RingWidth ("Ring Width (deg)", Float) = 0.1
        _FadeDistance ("Fade Distance (m)", Float) = 5
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Overlay"
            "RenderType" = "Transparent"
            "IgnoreProjector" = "True"
            "ForceNoShadowCasting" = "True"
            "DisableBatching" = "True"
        }

        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest Always
            Cull Off

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_instancing

            #include "UnityCG.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                // Position on the quad's plane (metres from the ball's axis) and the plane's distance.
                float3 plane : TEXCOORD0;
                // Inner and outer angle of the ring (radians) and fade.
                float3 ring : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            half4 _Color;
            float _RingRadius;
            float _RingWidth;
            float _FadeDistance;
            // The player's marker distance (BallVisibilitySettingsBehaviour.MarkerDistanceGlobal).
            float _UdonVVBCBallMarkerDistance;
            // Set by VRChat: 0 for the normal view, 1 / 2 while a mirror renders (VR / desktop).
            float _VRChatMirrorMode;

            float3 CentreEye()
            {
                #if defined(USING_STEREO_MATRICES)
                    return (unity_StereoWorldSpaceCameraPos[0] + unity_StereoWorldSpaceCameraPos[1]) * 0.5;
                #else
                    return _WorldSpaceCameraPos;
                #endif
            }

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                float3 centre = mul(unity_ObjectToWorld, float4(0, 0, 0, 1)).xyz;
                float3 toEye = CentreEye() - centre;
                float distance = length(toEye);
                float fade = saturate((distance - _UdonVVBCBallMarkerDistance) / max(_FadeDistance, 0.0001));
                if (fade <= 0 || _VRChatMirrorMode > 0 || distance < 0.0001)
                {
                    // Not drawn: every vertex on one point outside the view.
                    o.pos = float4(0, 0, -1, 1);
                    return o;
                }
                float3 forward = toEye / distance;
                // The view's up, so the quad stays upright on screen.
                float3 viewUp = normalize(mul((float3x3)UNITY_MATRIX_I_V, float3(0, 1, 0)));
                float3 right = cross(viewUp, forward);
                float rightLength = length(right);
                right = rightLength > 0.0001 ? right / rightLength : float3(1, 0, 0);
                float3 up = cross(forward, right);

                float halfWidth = radians(max(_RingWidth, 0.0)) * 0.5;
                float inner = max(radians(_RingRadius) - halfWidth, 0.0);
                float outer = radians(_RingRadius) + halfWidth;
                // Half-size of the quad: the outer edge plus a margin for the edge's smoothing.
                float halfSize = distance * tan(min(outer * 1.1, 1.5));
                float2 offset = v.vertex.xy * 2.0 * halfSize;
                float3 world = centre + right * offset.x + up * offset.y;
                o.pos = mul(UNITY_MATRIX_VP, float4(world, 1));
                o.plane = float3(offset, distance);
                o.ring = float3(inner, outer, fade);
                return o;
            }

            half4 frag(v2f i) : SV_Target
            {
                float angle = atan(length(i.plane.xy) / i.plane.z);
                float edge = max(fwidth(angle), 1e-6);
                float coverage = saturate((angle - i.ring.x) / edge + 0.5) * saturate((i.ring.y - angle) / edge + 0.5);
                half4 c = _Color;
                c.a *= (half)(coverage * i.ring.z);
                clip(c.a - 0.001);
                return c;
            }
            ENDCG
        }
    }
}
