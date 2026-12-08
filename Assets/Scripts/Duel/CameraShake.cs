using UnityEngine;

namespace Duel
{
    /// <summary>
    /// 震动系统（位移层）—— 攻击判定时的镜头位移动荡。
    ///
    /// ★ 2026-12-09 从原 CameraImpact 拆出来。制作人要求"抖动和倾斜分开，
    ///   一个震动系统、一个 Roll 轴倾斜系统"。
    ///   拆分后两者拥有各自独立的：振幅、频率、时长、包络、触发强度，
    ///   可以单独开关、单独调参、单独触发。
    ///
    /// 形态：衰减正弦（不是白噪声）。第一拍固定向下（sin 从 0 起步 + 起拍冲量），
    ///       之后上下摆动并逐渐收敛。
    ///
    /// 输出坐标：posRight / posUp 都是【相机局部空间】的偏移（米）。
    /// 由 PlayerHeadCamera 负责加到相机位置上。
    /// </summary>
    [System.Serializable]
    public sealed class CameraShake
    {
        [Header("开关")]
        [Tooltip("关掉就完全不产生位移震动（Roll 倾斜系统不受影响）")]
        public bool enabled = true;

        [Header("振幅")]
        [Tooltip("参考强度下的垂直位移振幅（米）。实际 = 该值 × 强度/参考强度")]
        public float positionAmplitude = 0.020f;

        [Tooltip("水平位移振幅占垂直的比例（0 = 只上下震，1 = 水平同样大）")]
        [Range(0f, 1f)] public float horizontalRatio = 0.32f;

        [Header("节奏")]
        [Tooltip("振荡频率（Hz）。越大抖得越快、越碎")]
        public float frequency = 16f;

        [Tooltip("一次震动持续多久（秒）")]
        public float duration = 0.30f;

        [Tooltip("包络收敛速度：1 = 线性衰减，越大开头越猛、结尾越快收敛")]
        public float decayPower = 1.8f;

        [Tooltip("起拍额外冲量：第一拍振幅额外放大这个比例，打击感更硬")]
        public float punchAmount = 0.6f;

        [Header("强度基准")]
        [Tooltip("强度归一化基准：Trigger(该值) 时振幅等于 positionAmplitude")]
        public float referenceStrength = 10f;

        /// <summary>是否正在震动。</summary>
        public bool Active { get; private set; }

        /// <summary>
        /// 当前震动强度（归一化 0~1，参考强度 = 1，起拍瞬间最高）。
        /// ★ 2026-12-09 新增：供后处理（径向模糊）取用 ——
        ///   制作人要求"径向模糊和震动一起出现，强度比 1:8"，
        ///   所以后处理直接拿这个值 ÷ 8 当模糊强度，两者天然同源、同步起止。
        /// </summary>
        public float NormalizedIntensity
        {
            get
            {
                if (!enabled || !Active || duration <= 0.0001f) return 0f;

                float t01 = Mathf.Clamp01(time / duration);
                float envelope = Mathf.Pow(1f - t01, Mathf.Max(0.01f, decayPower));
                float punch = 1f + punchAmount * Mathf.Exp(-t01 * 12f);
                // 除以"起拍峰值"（1 + punchAmount）让 t=0 时的参考强度正好是 1
                return Mathf.Clamp01(amplitudeScale * envelope * punch / Mathf.Max(0.01f, 1f + punchAmount));
            }
        }

        float time;
        float amplitudeScale;
        float dirSign;

        public CameraShake()
        {
            time = 0f;
            Active = false;
            amplitudeScale = 1f;
            dirSign = 1f;
        }

        /// <summary>触发一次震动。重复调用时取更强的那个，弱的不打断强的。</summary>
        public void Trigger(float strength)
        {
            if (!enabled || strength <= 0f) return;

            float scale = referenceStrength > 0.01f ? strength / referenceStrength : 1f;
            if (Active && scale < amplitudeScale) return;

            amplitudeScale = Mathf.Clamp(scale, 0.15f, 2.5f);
            time = 0f;
            dirSign = Random.value < 0.5f ? -1f : 1f;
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

        /// <summary>取本帧偏移（相机局部空间：right / up，单位米）。</summary>
        public void Evaluate(out float posRight, out float posUp)
        {
            posRight = 0f;
            posUp = 0f;
            if (!enabled || !Active || duration <= 0.0001f) return;

            float t01 = Mathf.Clamp01(time / duration);
            float envelope = Mathf.Pow(1f - t01, Mathf.Max(0.01f, decayPower));
            float punch = 1f + punchAmount * Mathf.Exp(-t01 * 12f);
            float amp = amplitudeScale * envelope * punch;

            // 主振荡。★ 不用随机初相：随机的话第一帧可能往上弹，打击感会"飘"。
            //   固定 sin(0)=0 起步，配合第一拍的包络，视觉上是明确的"往下砸"再回弹。
            float phase = time * frequency * Mathf.PI * 2f;
            float osc = Mathf.Sin(phase);

            posUp = positionAmplitude * amp * osc;
            posRight = positionAmplitude * amp * horizontalRatio * Mathf.Cos(phase) * dirSign;
        }
    }
}
