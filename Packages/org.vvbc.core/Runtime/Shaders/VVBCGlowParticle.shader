// Soft additive dots for the umpire call effects' motes and sparks (no texture: a round falloff
// from the quad's UV). _Color comes from the effect's MaterialPropertyBlock, the particle colour
// fades it.
Shader "VVBC/Glow Particle"
{
    Properties
    {
        _Color ("Tint", Color) = (1, 1, 1, 1)
        _Emission ("Emission", Float) = 1.5
        _Core ("Core Size", Range(0, 1)) = 0.25
    }

    SubShader
    {
        Tags { "Queue" = "Transparent+5" "RenderType" = "Transparent" "IgnoreProjector" = "True" "PreviewType" = "Plane" }

        Pass
        {
            Blend One One
            ZWrite Off
            Cull Off

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            half4 _Color;
            half _Emission, _Core;

            v2f vert (appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                o.color = v.color;
                return o;
            }

            half4 frag (v2f i) : SV_Target
            {
                half d = length(i.uv - 0.5) * 2;
                half glow = saturate(1 - d);
                glow *= glow;
                half core = saturate(1 - d / max(_Core, 1e-3));
                half3 c = (_Color.rgb * glow + core * 0.6) * i.color.rgb * i.color.a * _Emission;
                return half4(c, 0);
            }
            ENDCG
        }
    }
}
