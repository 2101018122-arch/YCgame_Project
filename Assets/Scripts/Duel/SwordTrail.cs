using UnityEngine;

namespace Duel
{
    /// <summary>
    /// 刀光残影（橙色）驱动。
    ///
    /// 两条 TrailRenderer 挂在剑尖和剑身中段上，只在挥砍时放出来；
    /// **出牌越快，残影留存越久**：
    ///   连续两次出牌的间隔越短 → 残影时长越长（最短 0.15s，最长 0.65s）
    ///   打完后逐渐回落，不会一直拖着长尾巴。
    /// </summary>
    public sealed class SwordTrail : MonoBehaviour
    {
        [Tooltip("玩家的动画驱动（用来判断是否在挥砍）")]
        public PlayerAnimRig rig;

        [Header("残影时长")]
        [Tooltip("平时（出牌间隔很长）的残影时长")]
        public float minTrailTime = 0.15f;
        [Tooltip("连打时（出牌间隔很短）的残影时长")]
        public float maxTrailTime = 0.65f;
        [Tooltip("多久不出牌算「慢」（秒）：间隔 ≥ 这个值时用最短残影")]
        public float slowInterval = 1.0f;
        [Tooltip("多快算「极速连打」（秒）：间隔 ≤ 这个值时用最长残影")]
        public float fastInterval = 0.15f;

        [Tooltip("招式结束后残影再延续多久（秒），让尾巴完整淡出")]
        public float lingerAfterSwing = 0.12f;

        TrailRenderer[] trails;
        float lastPlayTime = -10f;
        float currentTrailTime;
        float lastSwingTime = -10f;

        void Awake()
        {
            trails = GetComponentsInChildren<TrailRenderer>(true);
            currentTrailTime = minTrailTime;
            SetEmitting(false);
            SetTrailTime(currentTrailTime);
        }

        /// <summary>由 PlayerAnimRig 在每次出牌时调用，用来记录节奏。</summary>
        public void NotifyCardPlayed()
        {
            float interval = Time.time - lastPlayTime;
            lastPlayTime = Time.time;
            if (interval > 5f) return;   // 第一次 / 隔了很久，不参与计算

            // 间隔越短 → 系数越接近 1 → 残影越长
            float t = Mathf.InverseLerp(slowInterval, fastInterval, interval);
            currentTrailTime = Mathf.Lerp(minTrailTime, maxTrailTime, t);
        }

        void Update()
        {
            if (rig == null) return;

            bool swinging = rig.IsAttacking();
            if (swinging) lastSwingTime = Time.time;

            // 招式结束后再延续 lingerAfterSwing 秒，让刀光的尾巴完整淡出
            bool emitting = swinging || (Time.time - lastSwingTime) < lingerAfterSwing;
            SetEmitting(emitting);

            // 不挥砍时残影时长慢慢回落
            if (!swinging)
                currentTrailTime = Mathf.MoveTowards(currentTrailTime, minTrailTime, Time.deltaTime * 0.8f);

            SetTrailTime(currentTrailTime);
        }

        void SetEmitting(bool value)
        {
            if (trails == null) return;
            for (int i = 0; i < trails.Length; i++)
                if (trails[i] != null) trails[i].emitting = value;
        }

        void SetTrailTime(float value)
        {
            if (trails == null) return;
            for (int i = 0; i < trails.Length; i++)
                if (trails[i] != null) trails[i].time = value;
        }
    }
}
