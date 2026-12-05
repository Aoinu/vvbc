// Umpire call text (OUT / SAFE, UmpireCallEffect). The texture is grey: its luminance is mapped to
// colour (dark -> deep tint, mid -> tint, bright -> white), so one texture glows in any colour.
// _Color comes from the effect's MaterialPropertyBlock, the particle colour fades it.
Shader "VVBC/Call Text"
{
    Properties
    {
        [NoScaleOffset] _MainTex ("Luminance (R) and Alpha", 2D) = "white" {}
        _Color ("Tint", Color) = (1, 0.2, 0.15, 1)
        _Emission ("Emission", Float) = 1.5
    }

    SubShader
    {
        Tags { "Queue" = "Transparent+10" "RenderType" = "Transparent" "IgnoreProjector" = "True" "PreviewType" = "Plane" }

        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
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

            sampler2D _MainTex;
            half4 _Color;
            half _Emission;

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
                half4 t = tex2D(_MainTex, i.uv);
                half l = t.r;
                half3 tint = _Color.rgb * i.color.rgb;
                half3 deep = tint * 0.3;
                half3 c = l < 0.6 ? lerp(deep, tint, saturate(l / 0.6)) : lerp(tint, half3(1, 1, 1), saturate((l - 0.6) / 0.4));
                return half4(c * _Emission, t.a * _Color.a * i.color.a);
            }
            ENDCG
        }
    }
}
