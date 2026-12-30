// A player's picture in a back screen movie (docs/development/back-screen-movies.md#introductions): moved and cut
// like the flat shapes, over the team's colour where the picture is transparent.
Shader "VVBC/Back Screen Movie Picture"
{
    Properties
    {
        [NoScaleOffset] _MainTex ("Picture", 2D) = "black" {}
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
            Offset -1, -12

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
                float4 element : TEXCOORD0;  // row
                float4 piece : TEXCOORD1;    // the place in the picture
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                half3 color : COLOR;
                MovieVaryings movie;
                float2 uv : TEXCOORD5;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            sampler2D _MainTex;

            v2f vert (appdata v)
            {
                v2f o;
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                int row = (int)(v.element.x + 0.5);
                float2 p;
                bool shown = MovieMove(row, v.vertex.xy, 0.0, 0.0, p, o.movie);
                o.pos = shown ? UnityObjectToClipPos(float4(p, 0.0, 1.0)) : MOVIE_NOWHERE;
                o.color = MovieColor(MovieTeamColor(row, v.color.rgb));
                o.uv = v.piece.xy;
                return o;
            }

            half4 frag (v2f i) : SV_Target
            {
                half4 picture = tex2D(_MainTex, i.uv);
                return half4(lerp(i.color, picture.rgb * _Brightness, picture.a), MovieCover(i.movie));
            }
            ENDCG
        }
    }
}
