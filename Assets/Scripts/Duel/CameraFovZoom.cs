using UnityEngine;

namespace Duel
{
    /// <summary>
    /// FOV 缩放系统 —— 判定命中时把视野"拉"一下再缓动回正。
    ///
    /// ★ 2026-12-09 新增。制作人给的参考图：
    ///     FOV缩放
    ///       ├ FOV拉高，视野变广，边缘畸变
    ///       └ Zoom，减少信息量，增加压迫感
    ///     Offset → 缓动跟随，提高感官
    ///
    /// 实现要点：
    ///   · 和震动的触发【同源】—— DuelGame.Shake() 里同时触发震动和 FOV，
    ///     保证"打中敌人 / 格挡 / 拼刀 / 扣血"四种判定的镜头语言一致。
    ///   · 独立系统：自己的开关、幅度、时长、峰值位置，可以单独关掉不影像震动和倾斜。
    ///   · 形态是单次缓动（0 → 峰值 → 0，smoothstep），不是来回振荡 ——
    ///     参考图里的"缓动跟随"就是这个意思：变化不是瞬间跳，而是有加速/减速。
    ///   · fovDelta 带符号：
    ///       负值 = 视野变窄（Zoom，信息量减少，压迫感强）→ 推荐
    ///       正值 = 视野变广（边缘畸变，冲击感/眩晕感强）
    ///
    /// 作用方式是【叠加】在相机原本的 FOV 上，回正时严格回到基准值，
    /// 不会让相机 FOV 越跑越偏。
    /// </summary>
    [System.Serializable]
    public sealed class CameraFovZoom
    {
        [Header("开关")]
        [Tooltip("关掉就完全不动 FOV（震动/Roll 倾斜不受影响）")]
        public bool enabled = true;

        [Header("幅度")]
        [Tooltip("参考强度下的 FOV 变化量（度）。负 = 拉近（压迫感），正 = 拉远（视野变广）")]
        public float fovDelta = -6f;

        [Header("节奏")]
        [Tooltip("一次缩放从起手到完全回正用多久（秒）")]
        public float duration = 0.26f;

        [Tooltip("峰值出现在整个时长的哪个位置（0.25 = 25% 处开始回落）")]
        [Range(0.05f, 0.9f)] public float peakPosition = 0.25f;

        [Tooltip("缓动指数：1 = smoothstep（默认，两端平滑）；>1 更柔和，<1 更冲")]
        [Range(0.2f, 3f)] public float easePower = 1f;

        [Header("强度基准")]
        [Tooltip("强度归一化基准：Trigger(该值) 时变化量等于 fovDelta")]
        public float referenceStrength = 10f;

        [Tooltip("已经在缩放中时，新的一下要比当前强多少才允许打断重来")]
        public float retriggerBoost = 1.15f;

        /// <summary>是否正在缩放。</summary>
        public bool Active { get; private set; }

        float time;
        float amplitudeScale;

        public CameraFovZoom()
        {
            time = 0f;
            Active = false;
            amplitudeScale = 1f;
        }

        /// <summary>触发一次 FOV 缩放。</summary>
        public void Trigger(float strength)
        {
            if (!enabled || strength <= 0f) return;

            float scale = referenceStrength > 0.01f ? strength / referenceStrength : 1f;

            // 和 Roll 倾斜同样的策略：正在缩放中时，弱的不打断强的，
            // 连续判定（比如拼刀失败既走拼刀又走扣血）不会把刚起手的效果顶掉。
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

        /// <summary>取本帧的 FOV 偏移量（度）。未激活时返回 0。</summary>
        public float Evaluate()
        {
            if (!enabled || !Active || duration <= 0.0001f) return 0f;

            float t01 = Mathf.Clamp01(time / duration);
            float peak = Mathf.Clamp(peakPosition, 0.05f, 0.9f);

            // 单次缓动：0 → 峰值 → 0
            float x = t01 <= peak
                ? t01 / peak
                : 1f - (t01 - peak) / (1f - peak);
            x = Mathf.Clamp01(x);

            // smoothstep 作为基础缓动，再按 easePower 调整软硬
            float shape = x * x * (3f - 2f * x);
            if (!Mathf.Approximately(easePower, 1f))
                shape = Mathf.Pow(shape, Mathf.Max(0.05f, easePower));

            return fovDelta * amplitudeScale * shape;
        }
    }
}
