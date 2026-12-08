using UnityEngine;

namespace Duel
{
    /// <summary>
    /// 径向模糊系统（独立系统，后处理）。
    ///
    /// ★ 2026-12-09 新增。制作人要求"做径向模糊，和震动（同源）出现，比例 1:8"。
    ///   注意区分两件事：
    ///     · 触发同源 —— 和震动在同一个判定点触发（DuelGame.Shake 里一起调）
    ///     · 独立计时 —— 自己的时长/曲线/强度，不读震动实例的内部状态
    ///   所以它和 CameraShake / CameraRollTilt / CameraFovZoom 一样是平行系统，
    ///   只是"什么时候开始"由同一个入口决定。
    ///
    /// 强度换算：1:8 = 震动强度 ÷ 8。
    ///   strength 10 → 归一化 1.0 → 输出 0.125
    /// 输出值会写进全局 shader 参数 _DuelRadialBlur，
    /// 由 DuelRadialBlurFeature 在渲染管线里执行全屏 Blit。
    ///
    /// 形态：单次缓动（0 → 峰值 → 0，smoothstep），不做来回振荡。
    /// </summary>
    [System.Serializable]
    public sealed class CameraRadialBlur
    {
        [Header("开关")]
        [Tooltip("关掉就完全不产生径向模糊（震动/倾斜/FOV 不受影响）")]
        public bool enabled = true;

        [Header("强度")]
        [Tooltip("强度换算比例：震动强度 × 该值 = 输出（1:8 → 0.125；2:8 → 0.25）")]
        // 2026-12-09 制作人试了 1:8 和 2:8，最终选回 1:8（更含蓄）
        [Range(0f, 1f)] public float intensityRatio = 0.125f;

        [Header("节奏")]
        [Tooltip("一次模糊从起手到完全消失用多久（秒）")]
        public float duration = 0.22f;

        [Tooltip("峰值出现在整个时长的哪个位置（0.22 = 22% 处开始回落，起手很急）")]
        [Range(0.05f, 0.9f)] public float peakPosition = 0.22f;

        [Tooltip("缓动指数：1 = smoothstep；>1 更柔和，<1 更冲")]
        [Range(0.2f, 3f)] public float easePower = 1f;

        [Header("强度基准")]
        [Tooltip("强度归一化基准：Trigger(该值) 时输出为 intensityRatio")]
        public float referenceStrength = 10f;

        [Tooltip("已经在模糊中时，新的一下要比当前强多少才允许打断重来")]
        public float retriggerBoost = 1.15f;

        /// <summary>是否正在模糊。</summary>
        public bool Active { get; private set; }

        float time;
        float amplitudeScale;

        public CameraRadialBlur()
        {
            time = 0f;
            Active = false;
            amplitudeScale = 1f;
        }

        /// <summary>触发一次径向模糊。</summary>
        public void Trigger(float strength)
        {
            if (!enabled || strength <= 0f) return;

            float scale = referenceStrength > 0.01f ? strength / referenceStrength : 1f;

            // 弱的不打断强的：连续判定时不会把刚起手的效果顶掉重来
            if (Active && scale < amplitudeScale * Mathf.Max(1f, retriggerBoost)) return;

            amplitudeScale = Mathf.Clamp(scale, 0.15f, 2.5f);
            time = 0f;
            Active = true;
        }

        public void Reset()
        {
            Active = false;
            time = 0f;
            amplitudeScale = 1f;
        }

        public void Tick(float dt)
        {
            if (!Active) return;
            time += dt;
            if (duration <= 0.0001f || time >= duration)
            {
                Active = false;
                time = 0f;
            }
        }

        /// <summary>取本帧要写进 shader 全局的强度（0~1）。</summary>
        public float Evaluate()
        {
            if (!enabled || !Active || duration <= 0.0001f) return 0f;

            float t01 = Mathf.Clamp01(time / duration);
            float peak = Mathf.Clamp(peakPosition, 0.05f, 0.9f);

            float x = t01 <= peak
                ? t01 / peak
                : 1f - (t01 - peak) / (1f - peak);
            x = Mathf.Clamp01(x);

            float shape = x * x * (3f - 2f * x);   // smoothstep
            if (!Mathf.Approximately(easePower, 1f))
                shape = Mathf.Pow(shape, Mathf.Max(0.05f, easePower));

            return Mathf.Clamp01(amplitudeScale * intensityRatio * shape);
        }
    }
}
