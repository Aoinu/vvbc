// The speed trail of the broadcast picture (docs/development/broadcast-camera.md#broadcast-ball): as wide at
// the ball as the disc of VVBC/Broadcast Ball, in the same place and at the same depth.
// The TrailRenderer only gives the line the ball flew along (its own width is next to nothing); the vertex
// shader makes the strip about it, tapered to nothing at its end, from the size the ball gets at that depth
// in the camera that draws it. Needs Generate Lighting Data (the direction of the line), texture mode
// Stretch (the place along it) and alignment View.
// The size properties must have the values of the ball's material. Drawn before the ball.
Shader "VVBC/Broadcast Trail"
{
    Properties
    {
        [MainColor] _Color ("Trail Color", Color) = (1, 1, 1, 1)
        _MinSize ("Smallest Diameter (part of the picture height)", Range(0, 0.03)) = 0.006
        _MaxScale ("Largest Scale", Range(1, 12)) = 6
        _OutlineWidth ("Outline Width (part of the picture height)", Range(0, 0.01)) = 0.002
        _FadeRange ("Fade Range (scale above 1)", Range(0.01, 1)) = 0.25
        _BallRadius ("Ball Radius (m)", Float) = 0.0366
        _MaxForward ("Largest Shift Towards The Camera (m)", Range(0, 5)) = 2
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent"
            "RenderType" = "Transparent"
            "IgnoreProjector" = "True"
            "ForceNoShadowCasting" = "True"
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

            #include "VVBCBroadcastBall.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
                float4 tangent : TANGENT;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                half4 color : COLOR;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            half4 _Color;

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                // The place on the line, drawn at the depth of the disc.
                float3 centre = mul(unity_ObjectToWorld, float4(v.vertex.xyz, 1)).xyz;
                float3 view = mul(UNITY_MATRIX_V, float4(centre, 1)).xyz;
                float height = PictureHeight(-view.z);
                float needed = NeededScale(height);
                if (view.z >= 0 || OtherCamera())
                {
                    // Not drawn: outside the view.
                    o.pos = float4(0, 0, -1, 1);
                    return o;
                }
                float fade = FadeIn(needed);
                float radius = _BallRadius * clamp(needed, 1, _MaxScale);
                // Without a disc it stays at the real ball's depth, whose front half then hides its start.
                float nearer = lerp(1, TowardsCamera(centre, radius + _OutlineWidth * fade * height), fade);
                view *= nearer;
                // Across the line, in the picture's plane; uv.x runs from the ball to the end, uv.y across.
                float2 along = mul((float3x3)UNITY_MATRIX_V, mul((float3x3)unity_ObjectToWorld, v.tangent.xyz)).xy;
                float2 across = float2(-along.y, along.x) / max(length(along), 0.0001);
                view.xy += across * ((v.uv.y * 2 - 1) * radius * (1 - v.uv.x) * nearer);
                o.pos = mul(UNITY_MATRIX_P, float4(view, 1));
                o.color = v.color * _Color;
                return o;
            }

            half4 frag(v2f i) : SV_Target
            {
                return i.color;
            }
            ENDCG
        }
    }
}
