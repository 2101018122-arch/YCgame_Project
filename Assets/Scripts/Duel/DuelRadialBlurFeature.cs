using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Duel
{
    /// <summary>
    /// 打击后处理系统：径向模糊。
    ///
    /// ★ 2026-12-09 新增。制作人要求"做径向模糊，和震动一起出现，比例 1:8"
    ///   （已确认：强度比 = 震动强度 ÷ 8）。
    ///
    /// 工作方式：
    ///   · PlayerHeadCamera 每帧把「震动当前强度 ÷ 8」写进全局
    ///     Shader.SetGlobalFloat("_DuelRadialBlur", value)（0~1）
    ///   · 本 Feature 在 AfterRenderingPostProcessing 阶段做一次全屏 Blit，
    ///     用 Hidden/Duel/RadialBlur 把画面沿径向拉糊
    ///   · 强度为 0 时【完全不 EnqueuePass】，不产生任何额外开销
    ///
    /// 注意：本 Feature 需要注册到当前 URP 的 RendererData 上才会生效。
    ///   ASP 的 URP 资产在 gitignore 目录里，所以由 Editor 脚本
    ///   DuelUrpSetup 在编辑器加载时自动补注册（幂等）。
    /// </summary>
    public sealed class DuelRadialBlurFeature : ScriptableRendererFeature
    {
        /// <summary>全局强度参数名（PlayerHeadCamera 写入）。</summary>
        public const string IntensityProperty = "_DuelRadialBlur";

        [System.Serializable]
        public sealed class Settings
        {
            [Tooltip("强度为 1 时，边缘像素沿径向偏移多少 UV（越大越糊）")]
            // ★ 实际强度 = 震动强度 × 1/8（参考强度 10 → 全局最大 0.125）。
            //   所以这里取 0.25：边缘最大偏移 0.125×0.25 ≈ 0.031 UV（900px 宽约 28px），
            //   轻量拖影、能看出来但不糊。
            //   （实测参考：2.0 会糊成一团，0.06 几乎看不出来。）
            public float maxRadius = 0.25f;

            [Tooltip("模糊中心（0.5,0.5 = 屏幕中心）")]
            public Vector2 center = new Vector2(0.5f, 0.5f);

            [Tooltip("低于这个强度就跳过整段后处理，省性能")]
            public float threshold = 0.002f;
        }

        public Settings settings = new Settings();

        [Tooltip("打开后每次执行都打日志，用于排查后处理是否真的生效")]
        public bool debugLog = false;

        Material material;
        RadialBlurPass pass;

        public override void Create()
        {
            var shader = Shader.Find("Hidden/Duel/RadialBlur");
            if (shader == null)
            {
                Debug.LogWarning("[DuelRadialBlur] 找不到 shader Hidden/Duel/RadialBlur");
                return;
            }
            if (material == null || material.shader != shader)
                material = CoreUtils.CreateEngineMaterial(shader);

            pass = new RadialBlurPass(material, settings, debugLog);
            pass.renderPassEvent = RenderPassEvent.AfterRenderingPostProcessing;
        }

        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
        {
            if (pass == null || material == null) return;

            // 只在视图/预览相机之外、且强度足够时才加 pass
            if (renderingData.cameraData.cameraType != CameraType.Game) return;

            float intensity = Shader.GetGlobalFloat(IntensityProperty);
            if (intensity <= settings.threshold) return;

            if (debugLog) Debug.Log("[DuelRadialBlur] Enqueue, intensity=" + intensity.ToString("F3"));
            renderer.EnqueuePass(pass);
        }

        sealed class RadialBlurPass : ScriptableRenderPass
        {
            const string ProfilerTag = "DuelRadialBlur";

            readonly Material material;
            readonly Settings settings;
            readonly bool debugLog;
            RTHandle tempTarget;

            public RadialBlurPass(Material material, Settings settings, bool debugLog)
            {
                this.material = material;
                this.settings = settings;
                this.debugLog = debugLog;
            }

            public override void OnCameraSetup(CommandBuffer cmd, ref RenderingData renderingData)
            {
                var desc = renderingData.cameraData.cameraTargetDescriptor;
                desc.depthBufferBits = 0;
                desc.msaaSamples = 1;
                RenderingUtils.ReAllocateIfNeeded(ref tempTarget, desc, FilterMode.Bilinear, TextureWrapMode.Clamp, name: "_DuelRadialBlurTex");
            }

            public override void Execute(ScriptableRenderContext context, ref RenderingData renderingData)
            {
                if (material == null || tempTarget == null) return;

                float intensity = Mathf.Clamp01(Shader.GetGlobalFloat(IntensityProperty));
                material.SetFloat("_Intensity", intensity * settings.maxRadius);
                material.SetVector("_Center", new Vector4(settings.center.x, settings.center.y, 0f, 0f));

                CommandBuffer cmd = CommandBufferPool.Get(ProfilerTag);
                var source = renderingData.cameraData.renderer.cameraColorTargetHandle;
                if (source == null)
                {
                    if (debugLog) Debug.LogWarning("[DuelRadialBlur] cameraColorTargetHandle 为 null，跳过");
                }
                else
                {
                    if (debugLog) Debug.Log("[DuelRadialBlur] Execute, intensity=" + intensity.ToString("F3") + " src=" + source.name);
                    Blitter.BlitCameraTexture(cmd, source, tempTarget, material, 0);
                    Blitter.BlitCameraTexture(cmd, tempTarget, source, 0f, false);
                }
                context.ExecuteCommandBuffer(cmd);
                CommandBufferPool.Release(cmd);
            }

            public override void OnCameraCleanup(CommandBuffer cmd)
            {
            }

            public void Dispose()
            {
                tempTarget?.Release();
            }
        }

        protected override void Dispose(bool disposing)
        {
            pass?.Dispose();
            CoreUtils.Destroy(material);
            material = null;
            base.Dispose(disposing);
        }
    }
}
