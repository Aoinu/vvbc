// Keeps this client's frame rate of the last _Seconds in a one-row Custom Render Texture that
// updates every frame (docs/development/fps-page.md). Red = rate / _MaxFps; the newest frame is
// at u = 0 and older frames move towards u = 1. After dimebag29's FpsViewer2 (CC0).
Shader "VVBC/Fps History"
{
    Properties
    {
        _Seconds ("Seconds Shown", Float) = 4
        _MaxFps ("Rate At The Top", Float) = 150
    }

    SubShader
    {
        Cull Off
        ZWrite Off
        ZTest Always

        Pass
        {
            CGPROGRAM
            #include "UnityCustomRenderTexture.cginc"
            #pragma vertex CustomRenderTextureVertexShader
            #pragma fragment frag
            #pragma target 3.0

            float _Seconds;
            float _MaxFps;

            float4 frag(v2f_customrendertexture i) : SV_Target
            {
                // The width of this frame in the texture.
                float width = unity_DeltaTime.x / _Seconds;
                float u = i.globalTexcoord.x;
                float rate = u < width
                    ? saturate(unity_DeltaTime.y / _MaxFps)
                    : tex2D(_SelfTexture2D, float2(u - width, 0.5)).r;
                return float4(rate, 0, 0, 1);
            }
            ENDCG
        }
    }
}
