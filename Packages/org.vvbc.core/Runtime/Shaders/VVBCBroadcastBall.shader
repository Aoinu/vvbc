// The ball of the broadcast picture (docs/development/broadcast-camera.md#broadcast-ball): a flat white
// disc with a black line around it, laid over the real ball while that would be too small to follow.
// All sizes are parts of the picture's height, taken from the projection of the camera that draws it,
// so they hold at every distance, lens and resolution, and Udon only switches the renderer.
//   size    = the real ball's diameter / picture height; below _MinSize the disc is drawn at
//             _MinSize, but never more than _MaxScale times the real ball
//   fade    = 0 where the real ball has _MinSize or more, 1 once it needs 1 + _FadeRange times its
//             size: disc and line come and go smoothly, and a large ball looks as it is
//   raised  so that its lowest point is the real ball's: a ball on the ground does not sink into it
// Drawn on a Cube used only for its bounds (the disc is larger than the ball and beside its centre):
// the vertex shader flattens it to a square parallel to the picture. Depth-tested (hidden behind walls
// and players), no depth write, no shadows. The layer (MirrorReflection) keeps it out of the players'
// own view; mirrors and VRChat's camera are left out here.
Shader "VVBC/Broadcast Ball"
{
    Properties
    {
        [MainColor] _Color ("Ball Color", Color) = (1, 1, 1, 1)
        _OutlineColor ("Outline Color", Color) = (0, 0, 0, 1)
        _MinSize ("Smallest Diameter (part of the picture height)", Range(0, 0.03)) = 0.006
        _MaxScale ("Largest Scale", Range(1, 12)) = 6
        _OutlineWidth ("Outline Width (part of the picture height)", Range(0, 0.01)) = 0.002
        _FadeRange ("Fade Range (scale above 1)", Range(0.01, 1)) = 0.25
        _BallRadius ("Ball Radius (m)", Float) = 0.0366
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
            // The cube's two faces along z become the same square, wound both ways: one is culled.
            Cull Back

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_instancing

            #include "UnityCG.cginc"

            // Two cameras nearer than this (m) are the same one, as in VVBC/Broadcast Fit.
            static const float SameCamera = 0.05;

            struct appdata
            {
                float4 vertex : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                // Position on the square, from the disc's centre (m).
                float2 plane : TEXCOORD0;
                // Disc radius, outer radius of the line, size of a pixel (m) and fade.
                float4 disc : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            half4 _Color;
            half4 _OutlineColor;
            float _MinSize;
            float _MaxScale;
            float _OutlineWidth;
            float _FadeRange;
            float _BallRadius;
            // Set by VRChat: not 0 while a mirror renders; the place of the user's camera.
            float _VRChatMirrorMode;
            float3 _VRChatPhotoCameraPos;

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                float3 centre = mul(unity_ObjectToWorld, float4(0, 0, 0, 1)).xyz;
                float depth = -mul(UNITY_MATRIX_V, float4(centre, 1)).z;
                // The picture's height (m) at the ball.
                float height = 2 * depth / abs(UNITY_MATRIX_P._m11);
                float needed = _MinSize * height / (2 * _BallRadius);
                float fade = saturate((needed - 1) / max(_FadeRange, 0.0001));
                bool otherCamera = _VRChatMirrorMode != 0 || unity_OrthoParams.w != 0
                    || distance(_WorldSpaceCameraPos, _VRChatPhotoCameraPos) < SameCamera;
                if (fade <= 0 || depth <= 0 || otherCamera)
                {
                    // Not drawn: every vertex on one point outside the view.
                    o.pos = float4(0, 0, -1, 1);
                    return o;
                }

                float radius = _BallRadius * min(needed, _MaxScale);
                float outer = radius + _OutlineWidth * fade * height;
                float pixel = height / _ScreenParams.y;
                centre.y += outer - _BallRadius;
                float3 view = mul(UNITY_MATRIX_V, float4(centre, 1)).xyz;
                // Towards the camera by its own radius, so that it covers the real ball; everything
                // shrinks with the distance, which leaves the picture as it is.
                float nearer = 1 - outer / max(length(view), outer * 2);
                view *= nearer;
                o.disc = float4(radius, outer, pixel, fade);
                // A margin of one and a half pixels for the smoothed edge.
                o.plane = v.vertex.xy * 2 * (outer + 1.5 * pixel);
                view.xy += o.plane * nearer;
                o.pos = mul(UNITY_MATRIX_P, float4(view, 1));
                return o;
            }

            half4 frag(v2f i) : SV_Target
            {
                float r = length(i.plane);
                float inside = saturate((i.disc.x - r) / i.disc.z + 0.5);
                float covered = saturate((i.disc.y - r) / i.disc.z + 0.5);
                half4 c = lerp(_OutlineColor, _Color, (half)inside);
                c.a *= (half)(covered * i.disc.w);
                clip(c.a - 0.001);
                return c;
            }
            ENDCG
        }
    }
}
