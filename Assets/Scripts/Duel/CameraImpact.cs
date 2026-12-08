using UnityEngine;

namespace Duel
{
    /// <summary>
    /// 打击镜头冲击（camera impact）——衰减振荡 + Roll 轴倾斜 + 相机下沉。
    ///
    /// ★ 2026-12-09 新增。制作人要求"攻击判定时加入镜头抖动"，
    ///   并给了参考图（一条逐渐收敛的正弦曲线 + Roll 轴倾斜 + 提示"要注意下沉相机，
    ///   否则画幅不对称"）。
    ///
    /// 和原来那套的区别：
    ///   原来 DuelGame/PlayerHeadCamera 里用的是 Random.insideUnitSphere 白噪声 ——
    ///   每帧方向随机、没有节奏、不带 Roll，看起来是"哆嗦"而不是"被打了一下"。
    ///   这里改成有方向的【衰减正弦】：有明确的起拍（第一下最大）、有频率、有收敛，
    ///   再叠加 Roll 倾斜把画面"甩"一下。
    ///
    /// 为什么必须补偿下沉（ySink）：
    ///   相机一旦 Roll 倾斜，画面里的地平线就斜了，视觉重心会上移；
    ///   再叠加向上的第一拍位移，画幅会明显偏上、上下不对称。
    ///   所以在冲击期间给相机一个向下的位移（强度跟着包络走，冲击结束归零）。
    ///
    /// 用法：
    ///   var impact = new CameraImpact();
    ///   impact.Trigger(9f);          // 传入强度（沿用 DuelGame.ShakeAmount 的量纲）
    ///   impact.Tick(Time.deltaTime); // 推进时间
    ///   impact.Evaluate(out pos, out roll);  // 取本帧偏移
    /// </summary>
    [System.Serializable]
    public sealed class CameraImpact
    {
        [Header("位移震动")]
        [Tooltip("参考强度下的垂直位移振幅（米）。实际 = 该值 × 强度/参考强度")]
        public float positionAmplitude = 0.020f;

        [Tooltip("水平位移振幅占垂直的比例（0 = 只上下震，1 = 水平同样大）")]
        [Range(0f, 1f)] public float horizontalRatio = 0.32f;

        [Tooltip("振荡频率（Hz）。越大抖得越快、越碎")]
        public float frequency = 16f;

        [Tooltip("一次冲击持续多久（秒）")]
        public float duration = 0.30f;

        [Tooltip("包络收敛速度：1 = 线性衰减，越大开头越猛、结尾越快收敛")]
        public float decayPower = 1.8f;

        [Header("Roll 轴倾斜")]
        [Tooltip("参考强度下的最大 Roll 角度（度）。冲击期间绕相机前向轴来回摆")]
        public float rollAmplitude = 1.2f;

        [Tooltip("Roll 振荡频率相对位移频率的倍率（0.5 = 慢一半，厚重感更强）")]
        public float rollFrequencyScale = 0.55f;

        [Header("下沉补偿")]
        [Tooltip("冲击期间相机向下压的位移（米）。用来抵消 Roll 造成的画幅偏上")]
        public float ySink = 0.012f;

        [Header("强度基准")]
        [Tooltip("强度归一化基准：Trigger(该值) 时振幅等于上面对应的 Amplitude")]
        public float referenceStrength = 10f;

        /// <summary>是否正在冲击中。</summary>
        public bool Active { get; private set; }

        float time;
        float amplitudeScale;   // 本次冲击的强度倍率
        float phaseOffset;      // 每次触发随机相位，避免连续命中的抖动完全一样
        float dirSign;          // 水平/roll 的起始方向（±1），让左右手命中略有区别

        public CameraImpact()
        {
            time = 0f;
            Active = false;
            amplitudeScale = 1f;
            phaseOffset = 0f;
            dirSign = 1f;
        }

        /// <summary>触发一次冲击。重复调用会重新开始（取更强的那个）。</summary>
        public void Trigger(float strength)
        {
            if (strength <= 0f) return;

            float scale = referenceStrength > 0.01f ? strength / referenceStrength : 1f;
            // 已经在冲击中且新的一下更弱：不打断，避免连击时后面的弱冲击把强冲击顶掉
            if (Active && scale < amplitudeScale) return;

            amplitudeScale = Mathf.Clamp(scale, 0.15f, 2.5f);
            time = 0f;
            phaseOffset = Random.value * Mathf.PI * 2f;
            dirSign = Random.value < 0.5f ? -1f : 1f;
            Active = true;
        }

        /// <summary>中断（重开一局/切场景时用）。</summary>
        public void Reset()
        {
            Active = false;
            time = 0f;
            amplitudeScale = 1f;
        }

        /// <summary>推进时间。</summary>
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
        /// 取本帧的偏移。posOffset 在【相机局部空间】：x = 右、y = 上，z 不用。
        /// rollDeg 是绕相机前向轴的角度（正 = 顺时针）。
        /// </summary>
        public void Evaluate(out float posRight, out float posUp, out float rollDeg)
        {
            posRight = 0f;
            posUp = 0f;
            rollDeg = 0f;
            if (!Active || duration <= 0.0001f) return;

            float t01 = Mathf.Clamp01(time / duration);

            // 包络：从 1 收敛到 0。decayPower 越大，开头越猛
            float envelope = Mathf.Pow(1f - t01, Mathf.Max(0.01f, decayPower));
            // 起拍加成：第一拍给一点额外冲量，听起来/看起来才像"被砸了一下"
            float punch = 1f + 0.6f * Mathf.Exp(-t01 * 12f);
            float amp = amplitudeScale * envelope * punch;

            // 主振荡（垂直为主）
            // ★ 不用随机初相：随机的话第一帧可能往上弹，打击感就"飘"了。
            //   固定 sin(0)=0 起步，配合上面的下沉，第一拍一定是【往下砸】，
            //   之后才是上下摆。左右/roll 才用随机方向做变化。
            float phase = time * frequency * Mathf.PI * 2f;
            float osc = Mathf.Sin(phase);

            posUp = positionAmplitude * amp * osc;
            posRight = positionAmplitude * amp * horizontalRatio * Mathf.Cos(phase) * dirSign;

            // 下沉：跟着包络走（冲击开始时最深，结束时归零），不受振荡正负影响
            posUp -= ySink * amplitudeScale * envelope * Mathf.Max(0.2f, punch * 0.8f);

            // Roll：用更慢的频率、相位差 90°，和位移错开，形成"甩"的感觉
            float rollPhase = time * frequency * rollFrequencyScale * Mathf.PI * 2f + phaseOffset;
            rollDeg = rollAmplitude * amplitudeScale * envelope * Mathf.Sin(rollPhase) * dirSign;
        }
    }
}
