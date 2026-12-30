// The flat shapes of a back screen movie (docs/development/back-screen-movies.md): one mesh per movie, its
// surfaces in the order they are painted. Drawn before the boards' transparent texts and into the depth
// buffer, so that a movie in front of a board covers its texts.
Shader "VVBC/Back Screen Movie Flat"
{
    Properties
    {
        [NoScaleOffset] _Motion ("Motion Table", 2D) = "black" {}
        _Brightness ("Brightness", Range(0, 2)) = 1
    }

    SubShader
    {
        Tags { "Queue" = "AlphaTest+10" "RenderType" = "TransparentCutout" "IgnoreProjector" = "True" "DisableBatching" = "True" }
        Cull Off
        ZTest LEqual
        Offset -1, -10

        CGINCLUDE
        #include "VVBCBackScreenMovie.cginc"

        struct appdata
        {
            float4 vertex : POSITION;
            half4 color : COLOR;
            float4 element : TEXCOORD0;  // row; progress along a drawn line; 1 = confetti
            float4 piece : TEXCOORD1;
            float4 shape : TEXCOORD2;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };

        struct v2f
        {
            float4 pos : SV_POSITION;
            half3 color : COLOR;
            MovieVaryings movie;
            UNITY_VERTEX_OUTPUT_STEREO
        };

        v2f vert (appdata v)
        {
            v2f o;
            UNITY_INITIALIZE_OUTPUT(v2f, o);
            UNITY_SETUP_INSTANCE_ID(v);
            UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
            int row = (int)(v.element.x + 0.5);
            float2 p;
            bool shown;
            if (v.element.z > 0.5) shown = MovieFall(row, v.piece, v.shape, p, o.movie);
            else shown = MovieMove(row, v.vertex.xy, v.element.y, 0.0, p, o.movie);
            o.pos = shown ? UnityObjectToClipPos(float4(p, 0.0, 1.0)) : MOVIE_NOWHERE;
            o.color = MovieColor(MovieTeamColor(row, v.color.rgb));
            return o;
        }
        ENDCG

        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #pragma multi_compile_instancing

            half4 frag (v2f i) : SV_Target
            {
                return half4(i.color, MovieCover(i.movie));
            }
            ENDCG
        }

        Pass
        {
            ColorMask 0
            ZWrite On

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #pragma multi_compile_instancing

            half4 frag (v2f i) : SV_Target
            {
                clip(MovieCover(i.movie) - 0.5);
                return 0;
            }
            ENDCG
        }
    }
}
