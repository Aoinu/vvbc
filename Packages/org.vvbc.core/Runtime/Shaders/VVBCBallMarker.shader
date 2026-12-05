// Ball marker (docs/development/ball-visibility.md#marker): a textured ring around the ball drawn on
// one Quad (1 x 1, centred on the ball). The vertex shader turns it to face the viewer's centre eye
// and sizes it so that it covers the same angle at every distance (_AngularSize, full width, in
// degrees). Nearer than _ShowDistance it is not drawn; it fades in over _FadeDistance. Drawn over
// everything (no depth test), unlit, alpha-blended, no shadows, and not in VRChat mirrors.
Shader "VVBC/Ball Marker"
{
    Properties
    {
        [MainTexture] _MainTex ("Texture", 2D) = "white" {}
        [MainColor] _Color ("Tint", Color) = (1, 1, 1, 1)
        _AngularSize ("Angular Size (deg)", Float) = 2.5
        _ShowDistance ("Show Distance (m)", Float) = 25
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
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                half fade : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            sampler2D _MainTex;
            float4 _MainTex_ST;
            half4 _Color;
            float _AngularSize;
            float _ShowDistance;
            float _FadeDistance;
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
                half fade = (half)saturate((distance - _ShowDistance) / max(_FadeDistance, 0.0001));
                if (fade <= 0 || _VRChatMirrorMode > 0 || distance < 0.0001)
                {
                    // Not drawn: every vertex on one point outside the view.
                    o.pos = float4(0, 0, -1, 1);
                    return o;
                }
                float3 forward = toEye / distance;
                // The view's up, so the ring stays upright on screen.
                float3 viewUp = normalize(mul((float3x3)UNITY_MATRIX_I_V, float3(0, 1, 0)));
                float3 right = cross(viewUp, forward);
                float rightLength = length(right);
                right = rightLength > 0.0001 ? right / rightLength : float3(1, 0, 0);
                float3 up = cross(forward, right);
                float size = 2.0 * distance * tan(radians(_AngularSize) * 0.5);
                float3 world = centre + (right * v.vertex.x + up * v.vertex.y) * size;
                o.pos = mul(UNITY_MATRIX_VP, float4(world, 1));
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
                o.fade = fade;
                return o;
            }

            half4 frag(v2f i) : SV_Target
            {
                half4 c = tex2D(_MainTex, i.uv) * _Color;
                c.a *= i.fade;
                return c;
            }
            ENDCG
        }
    }
}
