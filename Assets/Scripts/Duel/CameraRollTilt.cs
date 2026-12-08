using UnityEngine;

namespace Duel
{
    /// <summary>
    /// Roll 轴倾斜系统 —— 攻击判定时把画面朝一侧压一下，然后平滑回正。
    ///
    /// ★ 2026-12-09 按制作人要求重做形态：
    ///   "倾斜一轮只向一边倾斜一次" —— 原来是 sin 整周期，会左右来回摆；
    ///   现在改成【单次半波】：0 → 峰值 → 0，只朝一个方向倒一次就回正。
    ///
    ///   曲线用的是 smoothstep 的上升段 + 下降段：
    ///     t01 ≤ peak   上升：x = t01/peak
    ///     t01 >  peak  回落：x = 1 - (t01-peak)/(1-peak)
    ///     shape = smoothstep(x) = x²(3-2x)
    ///   这样两端速度都是 0，起手不突兀、回收不顿挫。
    ///
    ///   触发时机由 DuelGame 控制（只在扣血 / 格挡成功 / 拼刀成功 时调），
    ///   方向用 FollowHit：左边受击 → 向左边倒。
    ///
    /// 符号约定（实测过）：
    ///   roll 正值 = 画面右低左高（顺时针倒）
    ///   roll 负值 = 画面左低右高（逆时针倒，即"向左倾斜"）
    ///   所以 dirSign = -1 时是向左倒。
    /// </summary>
    [System.Serializable]
    public sealed class CameraRollTilt
    {
        /// <summary>倾斜方向策略。</summary>
        public enum DirectionMode
        {
            FollowHit,       // 跟着受击方向（默认：左受击 → 向左倒）
            Random,          // 每次随机
            Clockwise,       // 固定顺时针（画面右低）
            CounterClockwise // 固定逆时针（画面左低）
        }

        [Header("开关")]
        [Tooltip("关掉就完全不倾斜（震动系统不受影响）")]
        public bool enabled = true;

        [Header("角度")]
        [Tooltip("参考强度下的最大 Roll 角度（度）")]
        public float angleAmplitude = 4.0f;

        [Header("节奏")]
        [Tooltip("一次倾斜从起手到完全回正用多久（秒）")]
        public float duration = 0.32f;

        [Tooltip("峰值出现在整个时长的哪个位置（0.3 = 30% 处开始回落）。越小越急")]
        [Range(0.05f, 0.9f)] public float peakPosition = 0.28f;

        [Header("方向")]
        [Tooltip("往哪边倒。FollowHit = 跟着受击方向（左受击向左倒）")]
        public DirectionMode direction = DirectionMode.FollowHit;

        [Tooltip("反方向（勾上后：左受击向右倒）。用来快速 A/B 对比两种手感")]
        public bool reverse = false;

        [Header("下沉补偿")]
        [Tooltip("倾斜期间相机向下压的位移（米）。抵消 Roll 造成的画幅偏上，回正时归零")]
        public float ySink = 0.030f;

        [Header("强度基准")]
        [Tooltip("强度归一化基准：Trigger(该值) 时角度等于 angleAmplitude")]
        public float referenceStrength = 10f;

        [Tooltip("已经在倾斜中时，新的一下要比当前强多少才允许打断重来（1.15 = 强 15%）")]
        public float retriggerBoost = 1.15f;

        /// <summary>是否正在倾斜。</summary>
        public bool Active { get; private set; }

        float time;
        float amplitudeScale;
        float dirSign;

        public CameraRollTilt()
        {
            time = 0f;
            Active = false;
            amplitudeScale = 1f;
            dirSign = 1f;
        }

        /// <summary>
        /// 触发一次倾斜。
        /// hitSide：受击方向。负数 = 左侧，正数 = 右侧（仅 FollowHit 时使用）。
        /// </summary>
        public void Trigger(float strength, float hitSide = 0f)
        {
            if (!enabled || strength <= 0f) return;

            float scale = referenceStrength > 0.01f ? strength / referenceStrength : 1f;

            // ★ 一轮只倾斜一次：正在倾斜中时，除非新的一下明显更强，否则不打断。
            //   否则连续触发（比如"拼刀失败"既走了拼刀逻辑又走了扣血逻辑）
            //   会把刚起手的倾斜顶掉重来，看起来像抖了一下。
            if (Active && scale < amplitudeScale * Mathf.Max(1f, retriggerBoost)) return;

            amplitudeScale = Mathf.Clamp(scale, 0.15f, 2.5f);
            time = 0f;

            switch (direction)
            {
                case DirectionMode.Random:
                    dirSign = Random.value < 0.5f ? -1f : 1f;
                    break;
                case DirectionMode.Clockwise:
                    dirSign = 1f;
                    break;
                case DirectionMode.CounterClockwise:
                    dirSign = -1f;
                    break;
                default: // FollowHit
                    // hitSide < 0（左侧受击）→ dirSign = -1 → 画面左低 = 向左倒
                    dirSign = hitSide < 0f ? -1f : 1f;
                    break;
            }

            // 反方向开关：勾上就整体翻符号
            if (reverse) dirSign = -dirSign;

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
        /// sinkUp：下沉补偿的竖向偏移（负值 = 往下），相机局部空间。
        /// </summary>
        public void Evaluate(out float rollDeg, out float sinkUp)
        {
            rollDeg = 0f;
            sinkUp = 0f;
            if (!enabled || !Active || duration <= 0.0001f) return;

            float t01 = Mathf.Clamp01(time / duration);
            float peak = Mathf.Clamp(peakPosition, 0.05f, 0.9f);

            // 单次半波：上升到峰值再回落到 0
            float x = t01 <= peak
                ? t01 / peak
                : 1f - (t01 - peak) / (1f - peak);
            x = Mathf.Clamp01(x);
            float shape = x * x * (3f - 2f * x);   // smoothstep：两端速度为 0

            rollDeg = angleAmplitude * amplitudeScale * shape * dirSign;
            sinkUp = -ySink * amplitudeScale * shape;
        }
    }
}
