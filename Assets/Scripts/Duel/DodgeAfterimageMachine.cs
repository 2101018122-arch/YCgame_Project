using UnityEngine;

namespace Duel
{
    /// <summary>
    /// 闪避残影状态机。
    ///
    /// ★ 2026-12-09 新增（制作人要求：闪避残影 + 一个状态机负责这部分）。
    ///
    /// 状态流转：
    ///     Idle ──BeginDodge()──▶ Spawning
    ///     Spawning：每隔 spawnInterval 秒调用 GhostEffect 抓一张当前姿势快照，
    ///               抓满 maxSamples 或收到 EndDodge() 后转 Fading
    ///     Fading：不再抓新快照，等 GhostEffect 把已有的淡完，再回 Idle
    ///
    /// 为什么要有状态机而不是直接调 GhostEffect：
    ///   · 闪避过程中要按固定节奏抓多张（不是每帧），必须自己记时间
    ///   · 要防止"闪避被打断/连续闪避"时重复触发、抓爆
    ///   · Fading 阶段要等快照全部淡完才算结束，否则 Idle → Spawning 会打架
    ///
    /// 用法：
    ///   挂在角色根节点（和 Animator 同一层）。PlayerAnimRig / EnemyRig 在播
    ///   DodgeL / DodgeR 时调用 BeginDodge()，动作结束时调用 EndDodge()。
    /// </summary>
    [RequireComponent(typeof(GhostEffect))]
    public sealed class DodgeAfterimageMachine : MonoBehaviour
    {
        public enum State
        {
            Idle,
            Spawning,
            Fading
        }

        [Header("配置")]
        public AfterimageProfile profile;

        [Header("调试")]
        [Tooltip("打印状态切换日志")]
        public bool logState = false;

        [Tooltip("当前状态（只读）")]
        public State Current = State.Idle;

        GhostEffect ghost;
        float sampleTimer;
        int sampleCount;
        float fadeWaitTimer;

        /// <summary>当前是否正在闪避中（Spawning 或 Fading）。</summary>
        public bool IsActive
        {
            get { return Current != State.Idle; }
        }

        void Awake()
        {
            EnsureGhost();
        }

        /// <summary>
        /// 惰性获取 GhostEffect。
        /// ★ 2026-12-09 修：原来只在 Awake 里赋值一次，实测进 Play 后 ghost 是 null
        ///   （组件是构建器在【编辑模式】AddComponent 挂上的，序列化时私有字段不保留，
        ///   而 Awake 的执行时机在场景里并不总是可靠）—— 结果 Capture() 直接 return，
        ///   状态机动了但一张残影都没生成。改成每次用之前确认一遍。
        /// </summary>
        void EnsureGhost()
        {
            if (ghost == null) ghost = GetComponent<GhostEffect>();
        }

        /// <summary>开始闪避：进入 Spawning，开始按节奏抓快照。</summary>
        public void BeginDodge()
        {
            EnsureGhost();
            if (profile == null)
            {
                if (logState) Debug.LogWarning("[Afterimage] 没有配置 AfterimageProfile，跳过");
                return;
            }

            // 连续闪避：不重开，只重置采样计时并把计数清零，
            // 让新一段闪避继续抓（已经在 Fading 的旧快照会自然淡完）
            Current = State.Spawning;
            sampleTimer = 0f;
            sampleCount = 0;
            fadeWaitTimer = 0f;

            // 立刻抓第一张，保证闪避起手就有残影
            Capture();

            if (logState) Debug.Log("[Afterimage] → Spawning");
        }

        /// <summary>闪避动作结束：停止抓新快照，等已有的淡完。</summary>
        public void EndDodge()
        {
            if (Current != State.Spawning) return;
            Current = State.Fading;
            fadeWaitTimer = profile != null ? profile.fadeoutTime : 0.3f;
            if (logState) Debug.Log("[Afterimage] → Fading（已抓 " + sampleCount + " 张）");
        }

        /// <summary>强制回到 Idle（切场景 / 重开时用）。</summary>
        public void ResetToIdle()
        {
            Current = State.Idle;
            sampleCount = 0;
            sampleTimer = 0f;
            fadeWaitTimer = 0f;
        }

        void Update()
        {
            if (profile == null) return;

            switch (Current)
            {
                case State.Spawning:
                    sampleTimer += Time.deltaTime;
                    if (sampleTimer >= profile.spawnInterval)
                    {
                        sampleTimer = 0f;
                        Capture();
                        if (sampleCount >= profile.maxSamples)
                        {
                            // 抓满了就先转 Fading，等动作结束再真正复位
                            Current = State.Fading;
                            fadeWaitTimer = profile.fadeoutTime;
                            if (logState) Debug.Log("[Afterimage] 采样达上限 → Fading");
                        }
                    }
                    break;

                case State.Fading:
                    fadeWaitTimer -= Time.deltaTime;
                    if (fadeWaitTimer <= 0f)
                    {
                        Current = State.Idle;
                        sampleCount = 0;
                        if (logState) Debug.Log("[Afterimage] → Idle");
                    }
                    break;
            }
        }

        void Capture()
        {
            EnsureGhost();
            if (ghost == null || profile == null) return;
            sampleCount++;
            ghost.CreateGhostEffectObject(
                profile.tint,
                profile.fresnelStrength,
                profile.fresnelColorStrength,
                profile.alpha,
                profile.fadeoutTime,
                profile.mainTexStrength);
        }
    }
}
