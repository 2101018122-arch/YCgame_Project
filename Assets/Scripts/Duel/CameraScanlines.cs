using UnityEngine;

namespace Duel
{
    /// <summary>
    /// 噪波垂直扫描线系统（独立系统，后处理）。
    ///
    /// ★ 2026-12-09 新增。制作人要求"噪波垂直扫描线，和 roll 轴侧倾同源"。
    ///   所以它的触发时机和 CameraRollTilt 完全一致：
    ///     DuelGame.TiltHit() —— 主角扣血 / 格挡成功 / 拼刀成功
    ///   而不是震动那条线（那三个是 shake + FOV + 径向模糊）。
    ///
    /// 和 Roll 一样是独立系统：自己的时长、曲线、强度，
    /// 只是"什么时候开始"和 Roll 共用一个入口（PlayerHeadCamera.TriggerTiltAndScanlines）。
    ///
    /// 输出会写进全局 shader 参数 _DuelScanline，由 DuelScanlineFeature 执行。
    /// </summary>
    [System.Serializable]
    public sealed class CameraScanlines
    {
        [Header("开关")]
        [Tooltip("关掉就完全不产生扫描线（Roll 倾斜不受影响）")]
        public bool enabled = true;

        [Header("强度")]
        [Tooltip("强度归一化后乘这个值作为最终输出（0~1，1 = 最强）")]
        [Range(0f, 1f)] public float intensity = 1f;

        [Header("节奏")]
        [Tooltip("一次扫描线从起手到完全消失用多久（秒）")]
        public float duration = 0.24f;

        [Tooltip("峰值出现在整个时长的哪个位置（0.2 = 20% 处开始回落，起手很急）")]
        [Range(0.05f, 0.9f)] public float peakPosition = 0.20f;

        [Tooltip("缓动指数：1 = smoothstep；>1 更柔和，<1 更冲")]
        [Range(0.2f, 3f)] public float easePower = 1f;

        [Header("强度基准")]
        [Tooltip("强度归一化基准：Trigger(该值) 时输出为 intensity")]
        public float referenceStrength = 10f;

        [Tooltip("已经在播放时，新的一下要比当前强多少才允许打断重来")]
        public float retriggerBoost = 1.15f;

        /// <summary>是否正在播放。</summary>
        public bool Active { get; private set; }

        float time;
        float amplitudeScale;

        public CameraScanlines()
        {
            time = 0f;
            Active = false;
            amplitudeScale = 1f;
        }

        /// <summary>触发一次扫描线。</summary>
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

            float shape = x * x * (3f - 2f * x);
            if (!Mathf.Approximately(easePower, 1f))
                shape = Mathf.Pow(shape, Mathf.Max(0.05f, easePower));

            return Mathf.Clamp01(amplitudeScale * intensity * shape);
        }
    }
}
