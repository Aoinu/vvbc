// Draws the row kept by VVBC/Fps History as a line graph on a RawImage of the FPS page
// (docs/development/fps-page.md): the newest frame on the right, a faint fill under the line and
// a grid line every 1 / _GridLines of the height. The line's colour is the RawImage's colour.
Shader "VVBC/Fps Graph"
{
    Properties
    {
        [PerRendererData] _MainTex ("Fps History", 2D) = "black" {}
        _LineHeight ("Half Line Height (share of the graph)", Range(0, 0.05)) = 0.008
        _FillAlpha ("Fill Under The Line", Range(0, 1)) = 0.15
        _GridLines ("Grid Rows", Float) = 5
        _GridAlpha ("Grid", Range(0, 1)) = 0.12
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent"
            "RenderType" = "Transparent"
            "IgnoreProjector" = "True"
            "PreviewType" = "Plane"
        }

        Pass
        {
            Cull Off
            ZWrite Off
            ZTest [unity_GUIZTestMode]
            Blend SrcAlpha OneMinusSrcAlpha

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
                fixed4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                fixed4 color : COLOR;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            sampler2D _MainTex;
            float _LineHeight;
            float _FillAlpha;
            float _GridLines;
            float _GridAlpha;

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                o.color = v.color;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float u = 1 - i.uv.x;
                // From this pixel's rate to its neighbour's, so a jump is a joined line.
                float a = tex2Dlod(_MainTex, float4(u, 0.5, 0, 0)).r;
                float b = tex2Dlod(_MainTex, float4(saturate(u + fwidth(i.uv.x)), 0.5, 0, 0)).r;
                float halfLine = max(_LineHeight, fwidth(i.uv.y));
                float onLine = step(min(a, b) - halfLine, i.uv.y) * step(i.uv.y, max(a, b) + halfLine);
                float fill = step(i.uv.y, a) * _FillAlpha;
                float row = i.uv.y * _GridLines;
                float grid = step(abs(row - round(row)), fwidth(row)) * _GridAlpha;
                fixed4 col = i.color;
                col.a *= max(onLine, max(fill, grid));
                return col;
            }
            ENDCG
        }
    }
}
