// Broadcast feed output (docs/development/broadcast-camera.md#output): draws _MainTex (the
// program RenderTexture) over the whole frame of one camera only, letterboxed to _FeedSize.
// The mesh is a quad whose UVs span 0..1; the vertex shader places it over the whole clip space
// (its position is ignored) and collapses it to nothing for every other camera, so the renderer
// costs one degenerate quad there. Give the mesh very large bounds so it is never culled.
//
// _Mode 0, fit volume: the VRChat camera (photo / stream camera, any camera mode) while it is
//   inside this renderer's unit cube (the transform is the volume). Only the camera that sits at
//   _VRChatPhotoCameraPos draws it, so the player's own view and other cameras do not.
// _Mode 1, desktop full screen: every camera that draws the renderer's layer. The renderer sits on
//   PlayerLocal, which the player's own camera draws and the broadcast cameras do not, and the
//   controller enables it only while a desktop player stands in the fit volume.
// Never in mirrors.
Shader "VVBC/Broadcast Fit"
{
    Properties
    {
        _MainTex ("Feed", 2D) = "black" {}
        _FeedSize ("Feed Size (px)", Vector) = (1920, 1080, 0, 0)
        [Enum(Fit Volume, 0, Desktop Full Screen, 1)] _Mode ("Mode", Float) = 0
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Overlay+1000"
            "RenderType" = "Overlay"
            "IgnoreProjector" = "True"
            "ForceNoShadowCasting" = "True"
            "DisableBatching" = "True"
            "PreviewType" = "Plane"
        }

        Pass
        {
            ZWrite Off
            ZTest Always
            Cull Off

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_instancing

            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _FeedSize;
            float _Mode;

            // VRChat globals.
            float _VRChatMirrorMode;
            float3 _VRChatPhotoCameraPos;

            // The camera now rendering is the one at `position` (within 5 cm).
            static const float SameCamera = 0.05;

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
                UNITY_VERTEX_OUTPUT_STEREO
            };

            bool Shown()
            {
                if (_VRChatMirrorMode != 0) return false;
                if (_Mode < 0.5)
                {
                    float3 local = mul(unity_WorldToObject, float4(_VRChatPhotoCameraPos, 1.0)).xyz;
                    bool inside = all(abs(local) <= 0.5);
                    return inside && distance(_WorldSpaceCameraPos, _VRChatPhotoCameraPos) < SameCamera;
                }
                return true;
            }

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.uv = v.uv;
                if (!Shown())
                {
                    o.pos = float4(0.0, 0.0, 0.0, 0.0);
                    return o;
                }
                float2 clip = v.uv * 2.0 - 1.0;
                o.pos = float4(clip.x, clip.y * _ProjectionParams.x, UNITY_NEAR_CLIP_VALUE, 1.0);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float screenAspect = _ScreenParams.x / _ScreenParams.y;
                float feedAspect = _FeedSize.x / max(_FeedSize.y, 1.0);
                float2 uv = i.uv;
                if (screenAspect > feedAspect) uv.x = (uv.x - 0.5) * screenAspect / feedAspect + 0.5;
                else uv.y = (uv.y - 0.5) * feedAspect / screenAspect + 0.5;
                if (any(uv < 0.0) || any(uv > 1.0)) return fixed4(0.0, 0.0, 0.0, 1.0);
                return fixed4(tex2D(_MainTex, uv).rgb, 1.0);
            }
            ENDCG
        }
    }
}
