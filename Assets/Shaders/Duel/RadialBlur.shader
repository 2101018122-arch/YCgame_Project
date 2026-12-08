// 径向模糊（后处理）。由 DuelRadialBlurFeature 调用，强度来自全局 _DuelRadialBlur（0~1）。
// 采样数固定 8，沿"像素→屏幕中心"的方向反复采样，形成向中心收缩的拖影。
Shader "Hidden/Duel/RadialBlur"
{
    Properties
    {
        _Intensity ("Intensity", Range(0, 1)) = 0
        _Center ("Center", Vector) = (0.5, 0.5, 0, 0)
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        ZWrite Off Cull Off ZTest Always

        Pass
        {
            Name "DuelRadialBlur"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            // Blit.hlsl 提供 _BlitTexture / sampler_LinearClamp / Vert / Varyings
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            float _Intensity;
            float4 _Center;

            #define SAMPLES 8

            half4 Frag(Varyings input) : SV_Target
            {
                float2 uv = input.texcoord;
                float2 dir = uv - _Center.xy;

                half3 acc = 0;
                float weightSum = 0;

                [unroll]
                for (int i = 0; i < SAMPLES; i++)
                {
                    float t = (float)i / (SAMPLES - 1);
                    // 越靠外采样偏移越大（径向），中心几乎不模糊
                    float2 sampleUv = uv - dir * (_Intensity * t);
                    // 中心权重更高，避免整个画面发糊
                    float w = 1.0 - 0.5 * t;
                    acc += SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, sampleUv).rgb * w;
                    weightSum += w;
                }

                half3 color = acc / max(weightSum, 1e-4);
                return half4(color, 1);
            }
            ENDHLSL
        }
    }

    Fallback Off
}
