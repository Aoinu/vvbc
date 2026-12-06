// Ball outline (docs/development/ball-visibility.md#outline): a black ring just outside the ball's
// silhouette, of a fixed angular width, so it reads at the same thickness on screen at every
// distance. Drawn on one Quad (a child of the ball model, centred on it): the vertex shader turns it
// to face the viewer's centre eye, puts it at the ball's front surface and sizes it to the ring's
// outer edge; the fragment shader keeps the band between the silhouette (asin(R / d)) and
// the player's outline width (the global _UdonVVBCBallOutlineWidth, degrees) beyond it. R follows the model's scale (the distance enlargement).
// Nearer than the player's outline distance (the global _UdonVVBCBallOutlineDistance, set by
// BallVisibilitySettingsBehaviour) it is not drawn; it fades in over _FadeDistance.
// Depth-tested (hidden behind walls, unlike the marker), unlit, alpha-blended, no depth write,
// no shadows, and not in VRChat mirrors.
Shader "VVBC/Ball Outline"
{
    Properties
    {
        [MainColor] _Color ("Color", Color) = (0, 0, 0, 1)
        _BallRadius ("Ball Radius (object units)", Float) = 0.0366
        _FadeDistance ("Fade Distance (m)", Float) = 2
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent+10"
            "RenderType" = "Transparent"
            "IgnoreProjector" = "True"
            "ForceNoShadowCasting" = "True"
            "DisableBatching" = "True"
        }

        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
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
                // Silhouette angle, outer angle (radians) and fade.
                float3 ring : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            half4 _Color;
            // The player's outline width in degrees (BallVisibilitySettingsBehaviour.OutlineWidthGlobal).
            float _UdonVVBCBallOutlineWidth;
            float _BallRadius;
            float _FadeDistance;
            // The player's outline distance (BallVisibilitySettingsBehaviour.OutlineDistanceGlobal).
            float _UdonVVBCBallOutlineDistance;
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
                float scale = length(float3(unity_ObjectToWorld[0].x, unity_ObjectToWorld[1].x, unity_ObjectToWorld[2].x));
                float radius = _BallRadius * scale;
                float3 toEye = CentreEye() - centre;
                float distance = length(toEye);
                float fade = saturate((distance - _UdonVVBCBallOutlineDistance) / max(_FadeDistance, 0.0001));
                if (fade <= 0 || _VRChatMirrorMode > 0 || distance <= radius * 1.01)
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

                float silhouette = asin(saturate(radius / distance));
                float outer = silhouette + radians(max(_UdonVVBCBallOutlineWidth, 0.0));
                // The plane through the ball's front surface, facing the eye.
                float planeDistance = distance - radius;
                // Half-size of the quad: the outer edge plus a margin for the edge's smoothing.
                float halfSize = planeDistance * tan(min(outer * 1.1, 1.5));
                float2 offset = v.vertex.xy * 2.0 * halfSize;
                float3 world = centre + forward * radius + right * offset.x + up * offset.y;
                o.pos = mul(UNITY_MATRIX_VP, float4(world, 1));
                o.plane = float3(offset, planeDistance);
                o.ring = float3(silhouette, outer, fade);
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
