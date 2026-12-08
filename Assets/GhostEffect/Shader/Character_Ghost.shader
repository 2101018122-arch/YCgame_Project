// 残影专用 shader（菲涅尔边缘光 + 预乘透明）
//
// 原版来自 Asset Store 的 GhostEffect 包（Amplify Shader Editor 生成），
// ★ 2026-12-09 重写：原版是纯 Built-in 的 CGPROGRAM 写法，在我们已切到 URP 的
//   工程里虽然 isSupported 报 true，但实际渲染出来是粉红色（URP 下 CGPROGRAM
//   编译失败）。现在改成 URP 原生写法：HLSLPROGRAM + URP/Core.hlsl + 显式
//   RenderPipeline tag。
//
//   Shader 名字保持 "SGame/Character/Character_Ghost" 不变 ——
//   GhostEffect.cs 里是 Shader.Find("SGame/Character/Character_Ghost") 硬编码的，
//   改名会导致它找不到 shader。
//
// 视觉逻辑和原版一致：
//   fresnel = pow(1.002 - saturate(dot(N, V)), _FresnelStrength)
//   color   = _Color * fresnel * _FresnelColorStrength
//   alpha   = saturate(fresnel * _Alpha)
//   混合模式 One OneMinusSrcAlpha（预乘 alpha 叠加）
Shader "SGame/Character/Character_Ghost"
{
	Properties
	{
		_MainTex ("Base Texture", 2D) = "white" {}
		_Color("Color", Color) = (0.5, 0.5, 0.5, 1.0)
		_FresnelStrength ("Fresnel Strength", Range(0.01, 5)) = 0.5
		_FresnelColorStrength ("Fresnel Color Strength", Range(0, 5)) = 1
		_Alpha ("Alpha", Range(0, 5)) = 1

		// GhostEffect.cs 会通过 MaterialPropertyBlock 写这个，虽然没在 Properties
		// 里声明也能工作，但声明出来便于在 Inspector 里手动调。
		_MainTexStrength ("Main Tex Strength", Range(0, 1)) = 0
	}

	SubShader
	{
		Tags
		{
			"RenderType" = "Transparent"
			"Queue" = "Transparent+10"
			"RenderPipeline" = "UniversalPipeline"
			"IgnoreProjector" = "True"
		}

		// ---- 深度预写（防止残影自身互相穿插）----
		Pass
		{
			Name "GhostDepthOnly"
			Tags { "LightMode" = "DepthOnly" }
			ZWrite On
			ColorMask 0
			Cull Back

			HLSLPROGRAM
			#pragma vertex DepthVert
			#pragma fragment DepthFrag
			#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

			struct DepthIn { float4 positionOS : POSITION; };
			struct DepthOut { float4 positionCS : SV_POSITION; };

			DepthOut DepthVert(DepthIn v)
			{
				DepthOut o;
				o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
				return o;
			}

			half4 DepthFrag(DepthOut i) : SV_Target { return 0; }
			ENDHLSL
		}

		// ---- 主 Pass ----
		Pass
		{
			Name "GhostForward"
			Tags { "LightMode" = "UniversalForward" }

			Blend One OneMinusSrcAlpha
			ZWrite Off
			// ★ 必须 Cull Back：原版是 Cull Off，背面法线背离相机导致
			//   dot(N,V) 为负、(1 - saturate(dot)) = 1，fresnel 恒等于 1 ——
			//   整个身体被填成一块实心色，第一人称下直接糊住视野。
			//   只渲染正面才能得到"边缘亮、中心透"的菲涅尔轮廓。
			Cull Back

			HLSLPROGRAM
			#pragma vertex GhostVert
			#pragma fragment GhostFrag

			#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

			TEXTURE2D(_MainTex);
			SAMPLER(sampler_MainTex);
			float4 _MainTex_ST;

			half4 _Color;
			half _FresnelStrength;
			half _FresnelColorStrength;
			half _Alpha;
			half _MainTexStrength;

			struct Attributes
			{
				float4 positionOS : POSITION;
				float3 normalOS   : NORMAL;
				float2 uv         : TEXCOORD0;
			};

			struct Varyings
			{
				float4 positionCS  : SV_POSITION;
				float2 uv          : TEXCOORD0;
				half3  normalWS    : TEXCOORD1;
				float3 positionWS  : TEXCOORD2;
			};

			Varyings GhostVert(Attributes v)
			{
				Varyings o;
				VertexPositionInputs pos = GetVertexPositionInputs(v.positionOS.xyz);
				o.positionCS = pos.positionCS;
				o.positionWS = pos.positionWS;
				o.normalWS   = GetVertexNormalInputs(v.normalOS).normalWS;
				o.uv         = TRANSFORM_TEX(v.uv, _MainTex);
				return o;
			}

			half4 GhostFrag(Varyings i) : SV_Target
			{
				half4 mainColor = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv);

				half3 N = normalize(i.normalWS);
				half3 V = normalize(GetWorldSpaceViewDir(i.positionWS));

				// 菲涅尔：正对镜头处暗、边缘亮
				half fresnel = pow(1.002h - saturate(dot(N, V)), _FresnelStrength);

				half3 finalColor = _Color.rgb * fresnel * _FresnelColorStrength;
				finalColor = lerp(finalColor, mainColor.rgb, _MainTexStrength);

				return half4(finalColor, saturate(fresnel * _Alpha));
			}
			ENDHLSL
		}
	}

	// URP 下如果以上都失效，至少别渲染成粉红块
	FallBack "Universal Render Pipeline/Unlit"
}
