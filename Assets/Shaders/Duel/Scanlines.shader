// 噪波垂直扫描线（后处理）。由 DuelScanlineFeature 调用，
// 强度来自全局 _DuelScanline（0~1），与 Roll 轴侧倾同源触发。
//
// 三个叠加层：
//   ① 垂直线条  —— x 方向周期条纹，间隙压暗
//   ② 噪波明暗  —— 逐线、按时间跳变的随机亮度
//   ③ 水平抖动  —— 每条线横向错位，做出信号撕裂感
Shader "Hidden/Duel/Scanlines"
{
    Properties
    {
        _Intensity ("Intensity", Range(0, 1)) = 0
        _LineCount ("Line Count", Float) = 120
        _Noise ("Noise", Range(0, 1)) = 1
        _Jitter ("Jitter", Range(0, 0.1)) = 0.012
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        ZWrite Off Cull Off ZTest Always

        Pass
        {
            Name "DuelScanlines"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            float _Intensity;
            float _LineCount;
            float _Noise;
            float _Jitter;

            half4 Frag(Varyings input) : SV_Target
            {
                float2 uv = input.texcoord;
                half3 col = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv).rgb;

                float s = _Intensity;
                if (s <= 0.0001) return half4(col, 1);

                // ① 垂直线条：沿 x 周期，1 = 线心，0 = 间隙
                float phase = frac(uv.x * _LineCount);
                float lineMask = saturate(1.0 - abs(phase - 0.5) * 2.0);
                // 只把"间隙"压暗，线心保持原亮度
                float stripe = lerp(1.0, 0.55 + 0.45 * lineMask, s);

                // ② 噪波：每条线一个随机值，按时间跳变（24 次/秒，不要每帧跳否则太闪）
                float seed = floor(uv.x * _LineCount);
                float tick = floor(_Time.y * 24.0);
                float n = frac(sin(seed * 91.17 + tick * 47.13) * 43758.5453);
                float noiseMul = lerp(1.0, 0.55 + 0.45 * n, s * _Noise);

                // ③ 水平抖动：每条线按自己的随机值横向错位
                float shift = (n - 0.5) * _Jitter * s;
                half3 shifted = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv + float2(shift, 0)).rgb;

                half3 outCol = lerp(col, shifted, s);
                outCol *= stripe * noiseMul;

                return half4(outCol, 1);
            }
            ENDHLSL
        }
    }

    Fallback Off
}
