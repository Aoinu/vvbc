// The plates of the broadcast graphics in the teams' colours (docs/development/broadcast-camera.md#graphics).
// The sprite (BroadcastTeams.png, not sRGB) holds amounts: red = Away's colour, green = Home's, blue = white,
// the rest ink. The colours are the table that StadiumColorsBehaviour writes when a pattern changes, so
// nothing is told to the graphics.
Shader "VVBC/Broadcast Team Plate"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite", 2D) = "black" {}
        _Color ("Tint", Color) = (1, 1, 1, 1)
        // Until a team has a colour.
        _Away ("Away", Color) = (0.761, 0.247, 0.180, 1)
        _Home ("Home", Color) = (0.169, 0.396, 0.796, 1)
        _Ink ("Ink", Color) = (0.039, 0.075, 0.106, 1)

        // Masks of the UI system.
        [HideInInspector] _StencilComp ("Stencil Comparison", Float) = 8
        [HideInInspector] _Stencil ("Stencil ID", Float) = 0
        [HideInInspector] _StencilOp ("Stencil Operation", Float) = 0
        [HideInInspector] _StencilWriteMask ("Stencil Write Mask", Float) = 255
        [HideInInspector] _StencilReadMask ("Stencil Read Mask", Float) = 255
        [HideInInspector] _ColorMask ("Color Mask", Float) = 15
    }

    SubShader
    {
        Tags { "Queue" = "Transparent" "IgnoreProjector" = "True" "RenderType" = "Transparent" "PreviewType" = "Plane" "CanUseSpriteAtlas" = "True" }
        Stencil
        {
            Ref [_Stencil]
            Comp [_StencilComp]
            Pass [_StencilOp]
            ReadMask [_StencilReadMask]
            WriteMask [_StencilWriteMask]
        }
        Cull Off
        Lighting Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha
        ColorMask [_ColorMask]

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #pragma multi_compile_instancing
            #pragma multi_compile_local _ UNITY_UI_CLIP_RECT
            #include "UnityCG.cginc"
            #include "UnityUI.cginc"

            // TeamColorRules: team * RoleCount + role; the lit row is the colour that stands behind white letters.
            #define TEAM_ROLES 16
            #define TEAM_ROW 7
            float4 _UdonTeamColors[2 * TEAM_ROLES];

            sampler2D _MainTex;
            float4 _MainTex_ST;
            float4 _ClipRect;
            // The mix is done with the colours as they are seen, like the design.
            fixed4 _Color, _Away, _Home, _Ink;

            struct appdata
            {
                float4 vertex : POSITION;
                float4 color : COLOR;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                fixed4 color : COLOR;
                float2 uv : TEXCOORD0;
                float4 place : TEXCOORD1;
                nointerpolation half3 away : TEXCOORD2;
                nointerpolation half3 home : TEXCOORD3;
                nointerpolation half3 ink : TEXCOORD4;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            half3 Seen(half3 c)
            {
                #ifdef UNITY_COLORSPACE_GAMMA
                return c;
                #else
                return LinearToGammaSpace(c);
                #endif
            }

            half3 TeamRow(int team, half3 own)
            {
                float4 c = _UdonTeamColors[team * TEAM_ROLES + TEAM_ROW];
                return c.w > 0.5 ? (half3)c.rgb : Seen(own);
            }

            v2f vert (appdata v)
            {
                v2f o;
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.place = v.vertex;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
                o.color = v.color * _Color;
                o.away = TeamRow(0, _Away.rgb);
                o.home = TeamRow(1, _Home.rgb);
                o.ink = Seen(_Ink.rgb);
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                half4 amount = tex2D(_MainTex, i.uv);
                half3 c = i.away * amount.r + i.home * amount.g + amount.b + i.ink * saturate(1.0 - amount.r - amount.g - amount.b);
                #ifndef UNITY_COLORSPACE_GAMMA
                c = GammaToLinearSpace(c);
                #endif
                fixed4 seen = fixed4(c, amount.a) * i.color;
                #ifdef UNITY_UI_CLIP_RECT
                seen.a *= UnityGet2DClipping(i.place.xy, _ClipRect);
                #endif
                return seen;
            }
            ENDCG
        }
    }
}
