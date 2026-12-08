using UnityEngine;

namespace Duel
{
    /// <summary>
    /// Roll 轴倾斜系统 —— 攻击判定时绕相机前向轴把画面"甩"一下。
    ///
    /// ★ 2026-12-09 从原 CameraImpact 拆出来。制作人要求"抖动和倾斜分开，
    ///   一个震动系统、一个 Roll 轴倾斜系统"。
    ///   拆分后拥有完全独立的：角度、频率、时长、包络、方向策略，
    ///   和 CameraShake 互不影响 —— 可以只留倾斜不要震动，反之亦然。
    ///
    /// 两个只有倾斜才需要的参数：
    ///   · ySink   —— 参考图里明确提示"要注意下沉相机（把 pos 的 y 轴下拉），
    ///                否则画幅不对称"。相机一旦 Roll，地平线就斜了、视觉重心上移，
    ///                所以倾斜期间同步把相机往下压一点，结束时归零。
    ///   · direction —— 往哪边倒。原来随机；现在可固定顺时针/逆时针，
    ///                  也可以固定符号让制作人先在编辑器里确认效果。
    /// </summary>
    [System.Serializable]
    public sealed class CameraRollTilt
    {
        /// <summary>倾斜方向策略。</summary>
        public enum DirectionMode
        {
            Random,          // 每次随机（左右各 50%）
            Clockwise,       // 固定顺时针（画面右低）
            CounterClockwise,// 固定逆时针（画面右高）
            FollowHit        // 跟着命中方向走（由 Trigger 传入 +1/-1）
        }

        [Header("开关")]
        [Tooltip("关掉就完全不倾斜（震动系统不受影响）")]
        public bool enabled = true;

        [Header("角度")]
        [Tooltip("参考强度下的最大 Roll 角度（度）。正值 = 画面右低（顺时针）")]
        // 2026-12-09 制作人反馈"倾斜不够明显"：1.2° → 2.6° → 4.0°（峰值约 3.9°）
        public float angleAmplitude = 4.0f;

        [Header("节奏")]
        [Tooltip("Roll 摆动频率（Hz）。独立于震动频率 —— 建议比震动慢，更有厚重感")]
        // 2026-12-09：8.8 → 7.0。慢一点更"看得见是倾斜"，
        // 太快会读成抖动而不是倾斜。
        public float frequency = 7.0f;

        [Tooltip("一次倾斜持续多久（秒）。可以和震动时长不同")]
        // 2026-12-09：0.30 → 0.34，稍微留长一点让倾斜能被看清
        public float duration = 0.34f;

        [Tooltip("包络收敛速度：1 = 线性衰减，越大开头越猛")]
        public float decayPower = 1.8f;

        [Tooltip("起拍额外冲量")]
        public float punchAmount = 0.6f;

        [Tooltip("起始相位随机化（0 = 每次都从 0 相位起摆，>0 = 在该范围内随机）")]
        [Range(0f, 6.283f)] public float randomPhaseRange = 6.283f;

        [Header("方向")]
        [Tooltip("往哪边倒：随机 / 固定顺时针 / 固定逆时针 / 跟命中方向")]
        public DirectionMode direction = DirectionMode.Random;

        [Header("下沉补偿")]
        [Tooltip("倾斜期间相机向下压的位移（米）。抵消 Roll 造成的画幅偏上，结束时归零")]
        // 2026-12-09：倾斜角度加大后画幅偏上更明显，下沉同步 0.012 → 0.020 → 0.030
        public float ySink = 0.030f;

        [Header("强度基准")]
        [Tooltip("强度归一化基准：Trigger(该值) 时角度等于 angleAmplitude")]
        public float referenceStrength = 10f;

        /// <summary>是否正在倾斜。</summary>
        public bool Active { get; private set; }

        float time;
        float amplitudeScale;
        float dirSign;
        float phaseOffset;

        public CameraRollTilt()
        {
            time = 0f;
            Active = false;
            amplitudeScale = 1f;
            dirSign = 1f;
            phaseOffset = 0f;
        }

        /// <summary>
        /// 触发一次倾斜。
        /// hitSide：命中方向（+1 / -1），仅在 direction = FollowHit 时使用。
        /// </summary>
        public void Trigger(float strength, float hitSide = 0f)
        {
            if (!enabled || strength <= 0f) return;

            float scale = referenceStrength > 0.01f ? strength / referenceStrength : 1f;
            if (Active && scale < amplitudeScale) return;

            amplitudeScale = Mathf.Clamp(scale, 0.15f, 2.5f);
            time = 0f;

            switch (direction)
            {
                case DirectionMode.Clockwise:
                    dirSign = 1f;
                    break;
                case DirectionMode.CounterClockwise:
                    dirSign = -1f;
                    break;
                case DirectionMode.FollowHit:
                    dirSign = hitSide >= 0f ? 1f : -1f;
                    break;
                default:
                    dirSign = Random.value < 0.5f ? -1f : 1f;
                    break;
            }

            // ★ 固定方向时必须把起始相位钉成 0。
            //   否则 sin(随机相位) 可能一开始就是负的，把 dirSign 的符号翻掉 ——
            //   实测选了 Clockwise 却出现 -3.72° 的峰值，第一眼倒的方向是反的。
            //   只有 Random 模式才随机相位（那种模式下左右本来就要变化）。
            if (direction == DirectionMode.Random)
                phaseOffset = randomPhaseRange > 0.0001f ? Random.value * randomPhaseRange : 0f;
            else
                phaseOffset = 0f;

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

        /// <summary>
        /// 取本帧的倾斜。
        /// rollDeg：绕相机前向轴的角度（正 = 画面右低）。
        /// sinkUp：下沉补偿带来的竖向偏移（负值 = 往下），相机局部空间。
        /// </summary>
        public void Evaluate(out float rollDeg, out float sinkUp)
        {
            rollDeg = 0f;
            sinkUp = 0f;
            if (!enabled || !Active || duration <= 0.0001f) return;

            float t01 = Mathf.Clamp01(time / duration);
            float envelope = Mathf.Pow(1f - t01, Mathf.Max(0.01f, decayPower));
            float punch = 1f + punchAmount * Mathf.Exp(-t01 * 12f);
            float amp = amplitudeScale * envelope * punch;

            float phase = time * frequency * Mathf.PI * 2f + phaseOffset;
            rollDeg = angleAmplitude * amp * Mathf.Sin(phase) * dirSign;

            // 下沉：跟着包络走，和倾斜正负无关（只要在倾斜就一直压着）
            sinkUp = -ySink * amplitudeScale * envelope * Mathf.Max(0.2f, punch * 0.8f);
        }
    }
}
