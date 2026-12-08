using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Duel
{
    /// <summary>
    /// 打击后处理系统：噪波垂直扫描线。
    ///
    /// ★ 2026-12-09 新增。制作人要求"噪波垂直扫描线，和 roll 轴侧倾同源"。
    ///   → 触发点和 Roll 倾斜一致（DuelGame.TiltHit：扣血 / 格挡成功 / 拼刀成功），
    ///     和震动/FOV/径向模糊那条线无关。
    ///
    /// 工作方式：
    ///   · PlayerHeadCamera 每帧把 CameraScanlines 的输出写进全局
    ///     Shader.SetGlobalFloat("_DuelScanline", 0~1)
    ///   · 本 Feature 在 AfterRenderingPostProcessing 做一次全屏 Blit
    ///   · 强度为 0 时不 Enqueue，零开销
    ///
    /// 注册方式与 DuelRadialBlurFeature 相同：由 DuelUrpSetup 自动补注册
    /// （ASP 的 URP 资产在 gitignore 目录里，手工注册会丢）。
    /// </summary>
    public sealed class DuelScanlineFeature : ScriptableRendererFeature
    {
        /// <summary>全局强度参数名（PlayerHeadCamera 写入）。</summary>
        public const string IntensityProperty = "_DuelScanline";

        [System.Serializable]
        public sealed class Settings
        {
            [Tooltip("垂直条纹数量（越大越密）")]
            public float lineCount = 150f;

            [Tooltip("噪波强度：0 = 只有条纹，1 = 明显的随机明暗")]
            [Range(0f, 1f)] public float noise = 1f;

            [Tooltip("水平抖动幅度（UV）。越大撕裂感越强")]
            [Range(0f, 0.1f)] public float jitter = 0.012f;

            [Tooltip("低于这个强度就跳过整段后处理")]
            public float threshold = 0.002f;
        }

        public Settings settings = new Settings();

        [Tooltip("打开后每次执行都打日志，用于排查")]
        public bool debugLog = false;

        Material material;
        ScanlinePass pass;

        public override void Create()
        {
            var shader = Shader.Find("Hidden/Duel/Scanlines");
            if (shader == null)
            {
                Debug.LogWarning("[DuelScanline] 找不到 shader Hidden/Duel/Scanlines");
                return;
            }
            if (material == null || material.shader != shader)
                material = CoreUtils.CreateEngineMaterial(shader);

            pass = new ScanlinePass(material, settings, debugLog);
            pass.renderPassEvent = RenderPassEvent.AfterRenderingPostProcessing;
        }

        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
        {
            if (pass == null || material == null) return;
            if (renderingData.cameraData.cameraType != CameraType.Game) return;

            float intensity = Shader.GetGlobalFloat(IntensityProperty);
            if (intensity <= settings.threshold) return;

            if (debugLog) Debug.Log("[DuelScanline] Enqueue, intensity=" + intensity.ToString("F3"));
            renderer.EnqueuePass(pass);
        }

        sealed class ScanlinePass : ScriptableRenderPass
        {
            const string ProfilerTag = "DuelScanlines";

            readonly Material material;
            readonly Settings settings;
            readonly bool debugLog;
            RTHandle tempTarget;

            public ScanlinePass(Material material, Settings settings, bool debugLog)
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
                RenderingUtils.ReAllocateIfNeeded(ref tempTarget, desc, FilterMode.Bilinear, TextureWrapMode.Clamp, name: "_DuelScanlineTex");
            }

            public override void Execute(ScriptableRenderContext context, ref RenderingData renderingData)
            {
                if (material == null || tempTarget == null) return;

                float intensity = Mathf.Clamp01(Shader.GetGlobalFloat(IntensityProperty));
                material.SetFloat("_Intensity", intensity);
                material.SetFloat("_LineCount", Mathf.Max(1f, settings.lineCount));
                material.SetFloat("_Noise", Mathf.Clamp01(settings.noise));
                material.SetFloat("_Jitter", Mathf.Max(0f, settings.jitter));

                CommandBuffer cmd = CommandBufferPool.Get(ProfilerTag);
                var source = renderingData.cameraData.renderer.cameraColorTargetHandle;
                if (source != null)
                {
                    if (debugLog) Debug.Log("[DuelScanline] Execute, intensity=" + intensity.ToString("F3"));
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
