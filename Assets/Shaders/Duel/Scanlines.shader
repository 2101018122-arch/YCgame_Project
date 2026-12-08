// 噪波垂直扫描线（后处理）。由 DuelScanlineFeature 调用，
// 强度来自全局 _DuelScanline（0~1），与 Roll 轴侧倾同源触发。
//
// ★ 2026-12-09 第二版：全屏生效。
//   第一版是"均匀竖纹压暗 + 横向抖动"，方向不对（要垂直方向）。
//   中间试过"只沿边缘出现"的对比度驱动版，但制作人明确要求【全屏】，所以改成：
//
//     ① 屏幕按列量化（_Columns），每列一个随时间跳变的随机值
//     ② 该列整体沿【垂直方向】错位 dy —— 形成竖直的撕裂/拖影
//     ③ 每列亮度按随机值起伏 —— 噪波感
//     ④ 列与列之间画一条细暗线 —— 扫描线本体
//
//   三者都在全屏范围内均匀生效，不依赖画面内容。
Shader "Hidden/Duel/Scanlines"
{
    Properties
    {
        _Intensity ("Intensity", Range(0, 1)) = 0
        _Columns ("Columns", Float) = 480
        _Streak ("Vertical Streak (UV)", Range(0, 0.2)) = 0.05
        _Noise ("Column Brightness Noise", Range(0, 1)) = 1
        _LineStrength ("Line Strength", Range(0, 1)) = 0.35
        _NoiseTick ("Noise Tick (per second)", Float) = 24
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
            float _Columns;
            float _Streak;
            float _Noise;
            float _LineStrength;
            float _NoiseTick;

            float Hash11(float x)
            {
                return frac(sin(x * 127.1) * 43758.5453);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float2 uv = input.texcoord;
                float s = _Intensity;

                // 强度为 0 时直通
                if (s <= 0.0001) return half4(SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv).rgb, 1);

                float cols = max(1.0, _Columns);
                float col = floor(uv.x * cols);
                float tick = floor(_Time.y * max(1.0, _NoiseTick));

                // 每列一个随机值（列号 + 时间片），相邻列互不相同
                float n = Hash11(col * 1.13 + tick * 37.0);

                // ② 垂直错位：整列沿 y 方向平移，幅度按噪声
                float dy = (n - 0.5) * 2.0 * _Streak * s;
                half3 col1 = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv + float2(0.0, dy)).rgb;

                // ③ 列亮度噪波
                float brightMul = lerp(1.0, 0.55 + 0.45 * n, s * _Noise);

                // ④ 列与列之间的细暗线（扫描线本体）
                float phase = frac(uv.x * cols);
                float lineMask = saturate(1.0 - abs(phase - 0.5) * 2.0);   // 1 = 线心
                float lineMul = lerp(1.0, 0.45 + 0.55 * lineMask, s * _LineStrength);

                half3 outCol = col1 * brightMul * lineMul;
                return half4(outCol, 1);
            }
            ENDHLSL
        }
    }

    Fallback Off
}
