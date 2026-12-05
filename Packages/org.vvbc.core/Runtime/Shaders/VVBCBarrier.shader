// Umpire call barrier and its shards (UmpireCallEffect). Translucent, both faces, emissive: a faint
// body, a brighter rim toward the silhouette and glowing triangle edges. The mesh carries each
// triangle's corners in UV ((0,0), (1,0), (0,1)), so the edge distance is min(u, v, 1 - u - v).
// _Color comes from the effect's MaterialPropertyBlock, the particle colour fades it.
Shader "VVBC/Barrier"
{
    Properties
    {
        _Color ("Tint", Color) = (0.2, 1, 0.4, 1)
        _Emission ("Emission", Float) = 1.5
        _BodyAlpha ("Body Alpha", Range(0, 1)) = 0.12
        _RimAlpha ("Rim Alpha", Range(0, 1)) = 0.55
        _RimPower ("Rim Power", Range(0.5, 8)) = 2.5
        _EdgeAlpha ("Edge Alpha", Range(0, 1)) = 0.9
        _EdgeWidth ("Edge Width (pixels)", Range(0.5, 6)) = 1.6
    }

    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }

        Pass
        {
            Blend One OneMinusSrcAlpha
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
                float3 normal : NORMAL;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 normal : TEXCOORD1;
                float3 view : TEXCOORD2;
                half4 color : COLOR;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            half4 _Color;
            half _Emission, _BodyAlpha, _RimAlpha, _RimPower, _EdgeAlpha, _EdgeWidth;

            v2f vert (appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float3 world = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.pos = UnityWorldToClipPos(world);
                o.uv = v.uv;
                o.normal = UnityObjectToWorldNormal(v.normal);
                o.view = _WorldSpaceCameraPos - world;
                o.color = v.color;
                return o;
            }

            half4 frag (v2f i) : SV_Target
            {
                float3 n = normalize(i.normal);
                float3 vdir = normalize(i.view);
                half rim = pow(1 - abs(dot(n, vdir)), _RimPower);
                float e = min(min(i.uv.x, i.uv.y), 1 - i.uv.x - i.uv.y);
                half edge = 1 - saturate(e / max(fwidth(e) * _EdgeWidth, 1e-5));
                half a = saturate(_BodyAlpha + rim * _RimAlpha + edge * _EdgeAlpha) * _Color.a * i.color.a;
                half3 c = lerp(_Color.rgb, half3(1, 1, 1), edge * 0.45) * i.color.rgb * _Emission;
                return half4(c * a, a);
            }
            ENDCG
        }
    }
}
