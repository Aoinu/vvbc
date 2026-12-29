// The texts of a back screen movie (docs/development/back-screen-movies.md): TextMeshPro (3D) letters moved like
// the flat shapes. The row of the motion table is the alpha of the text's colour. The properties have
// TextMeshPro's names: its copies of the material for fallback fonts (Japanese names) work as well.
Shader "VVBC/Back Screen Movie Text"
{
    Properties
    {
        _FaceColor ("Face Color", Color) = (1, 1, 1, 1)
        _FaceDilate ("Face Dilate", Range(-1, 1)) = 0
        _OutlineWidth ("Outline Thickness (unused)", Range(0, 1)) = 0
        _OutlineSoftness ("Outline Softness (unused)", Range(0, 1)) = 0
        _WeightNormal ("Weight Normal", Float) = 0
        _WeightBold ("Weight Bold", Float) = 0
        _ShaderFlags ("Flags", Float) = 0
        _ScaleRatioA ("Scale Ratio A", Float) = 1
        _ScaleRatioB ("Scale Ratio B", Float) = 1
        _ScaleRatioC ("Scale Ratio C", Float) = 1
        _MainTex ("Font Atlas", 2D) = "white" {}
        _TextureWidth ("Texture Width", Float) = 1024
        _TextureHeight ("Texture Height", Float) = 1024
        _GradientScale ("Gradient Scale", Float) = 10
        _ScaleX ("Scale X", Float) = 1
        _ScaleY ("Scale Y", Float) = 1
        _PerspectiveFilter ("Perspective Correction", Range(0, 1)) = 0
        _Sharpness ("Sharpness", Range(-1, 1)) = 0
        _VertexOffsetX ("Vertex Offset X", Float) = 0
        _VertexOffsetY ("Vertex Offset Y", Float) = 0
        _ClipRect ("Clip Rect", Vector) = (-32767, -32767, 32767, 32767)
        _MaskSoftnessX ("Mask Softness X", Float) = 0
        _MaskSoftnessY ("Mask Softness Y", Float) = 0
        _CullMode ("Cull Mode", Float) = 0
        [NoScaleOffset] _Motion ("Motion Table", 2D) = "black" {}
        _Brightness ("Brightness", Range(0, 2)) = 1
    }

    SubShader
    {
        Tags { "Queue" = "AlphaTest+10" "RenderType" = "TransparentCutout" "IgnoreProjector" = "True" "DisableBatching" = "True" }

        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            Cull Off
            ZWrite Off
            ZTest LEqual
            Offset -1, -14

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #pragma multi_compile_instancing
            #include "VVBCBackScreenMovie.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
                float2 style : TEXCOORD1;   // y: below 0 for bold
                uint id : SV_VertexID;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                half3 color : COLOR;
                MovieVaryings movie;
                float3 uv : TEXCOORD5;      // the atlas; the weight
                UNITY_VERTEX_OUTPUT_STEREO
            };

            sampler2D _MainTex;
            half4 _FaceColor;
            float _FaceDilate, _WeightNormal, _WeightBold, _ScaleRatioA;
            float _TextureWidth, _TextureHeight, _GradientScale, _Sharpness;

            v2f vert (appdata v)
            {
                v2f o;
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float2 p;
                bool shown = MovieMove((int)(v.color.a * 255.0 + 0.5), v.vertex.xy, 0.0, (float)(v.id / 4), p, o.movie);
                o.pos = shown ? UnityObjectToClipPos(float4(p, 0.0, 1.0)) : MOVIE_NOWHERE;
                o.color = MovieColor(MovieTeamColor((int)(v.color.a * 255.0 + 0.5), v.color.rgb)) * _FaceColor.rgb;
                float weight = (v.style.y <= 0.0 ? _WeightBold : _WeightNormal) / 4.0;
                o.uv = float3(v.uv, (weight + _FaceDilate) * _ScaleRatioA * 0.5);
                return o;
            }

            half4 frag (v2f i) : SV_Target
            {
                // As TextMeshPro/Mobile/Distance Field, the size on the screen taken from the picture itself.
                float2 texel = i.uv.xy * float2(_TextureWidth, _TextureHeight);
                float2 across = ddx(texel);
                float2 up = ddy(texel);
                float scale = _GradientScale * (_Sharpness + 1.0) / sqrt(max(dot(across, across) + dot(up, up), 0.0001));
                float face = saturate(tex2D(_MainTex, i.uv.xy).a * scale - (0.5 - i.uv.z) * scale + 0.5);
                return half4(i.color, face * _FaceColor.a * MovieCover(i.movie));
            }
            ENDCG
        }
    }
}
