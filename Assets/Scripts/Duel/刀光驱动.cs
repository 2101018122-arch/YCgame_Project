using UnityEngine;
using Trail = 刀光拖尾.刀光拖尾;

namespace Duel
{
    /// <summary>
    /// 双剑刀光驱动：把新的「刀光拖尾」六模块系统接到主角的两把剑上。
    ///
    /// 逻辑和旧 SwordTrail 保持一致的节奏感：
    ///   · 开始挥砍 → Restart()（清掉上一刀残留再开始采样）
    ///   · 出牌越快 → 残影留得越久（最短 minLifetime，最长 maxLifetime）
    ///   · 招式结束再延续 lingerAfterSwing 秒，让尾巴完整淡出
    ///
    /// 换新角色/新武器时：新武器上挂 刀光工厂.创建(...)，然后把它加进 trails 数组即可。
    /// </summary>
    public sealed class 刀光驱动 : MonoBehaviour
    {
        [Tooltip("主角动画驱动（用来判断是否在挥砍）")]
        public PlayerAnimRig rig;

        [Tooltip("所有要驱动的刀光（双剑 = 2 条）")]
        public Trail[] trails;

        [Header("残影时长")]
        [Tooltip("关掉后驱动不再改写刀光的 lifetime，直接用组件上手动设的值")]
        public bool overrideLifetime = false;
        public float minLifetime = 0.12f;
        public float maxLifetime = 0.18f;
        [Tooltip("多久不出牌算「慢」（秒）")]
        public float slowInterval = 1.0f;
        [Tooltip("多快算「极速连打」（秒）")]
        public float fastInterval = 0.15f;
        [Tooltip("招式结束后残影再延续多久（秒）")]
        public float lingerAfterSwing = 0.10f;

        float lastPlayTime = -10f;
        float currentLifetime;
        float lastSwingTime = -10f;
        bool wasSwinging;

        void Awake()
        {
            currentLifetime = minLifetime;
            // 兜底：构建顺序上 rig 可能晚于刀光创建，没赋上就自己找（也方便新角色直接复用）
            if (rig == null) rig = GetComponentInParent<PlayerAnimRig>();
            if (rig == null) rig = FindObjectOfType<PlayerAnimRig>();
            if (trails == null || trails.Length == 0) trails = GetComponentsInChildren<Trail>(true);
            ApplyState(false);
        }

        /// <summary>由 PlayerAnimRig 在出牌时调用，记录节奏。</summary>
        public void NotifyCardPlayed()
        {
            float interval = Time.time - lastPlayTime;
            lastPlayTime = Time.time;
            if (interval > 5f) return;

            float t = Mathf.InverseLerp(slowInterval, fastInterval, interval);
            currentLifetime = Mathf.Lerp(minLifetime, maxLifetime, t);
        }

        void Update()
        {
            if (rig == null) return;

            bool swinging = rig.IsAttacking();
            if (swinging) lastSwingTime = Time.time;

            // 刚起手：清掉上一刀的残留，避免两刀的尾巴连在一起
            if (swinging && !wasSwinging)
            {
                if (trails != null)
                    for (int i = 0; i < trails.Length; i++)
                        if (trails[i] != null) trails[i].Restart();
            }
            wasSwinging = swinging;

            bool emitting = swinging || (Time.time - lastSwingTime) < lingerAfterSwing;
            if (!swinging)
                currentLifetime = Mathf.MoveTowards(currentLifetime, minLifetime, Time.deltaTime * 0.8f);

            if (trails == null) return;
            for (int i = 0; i < trails.Length; i++)
            {
                if (trails[i] == null) continue;
                if (overrideLifetime) trails[i].SetLifetime(currentLifetime);
                if (emitting) trails[i].Play();
                else trails[i].Stop();
            }
        }

        void ApplyState(bool on)
        {
            if (trails == null) return;
            for (int i = 0; i < trails.Length; i++)
                if (trails[i] != null) { if (on) trails[i].Play(); else trails[i].Stop(); }
        }
    }
}
