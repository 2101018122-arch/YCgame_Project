using UnityEngine;

namespace Duel
{
    /// <summary>
    /// 主角全身模型的动画驱动。
    /// 模型是 Humanoid，播放的是敌人那套 Mixamo 动画（靠 Humanoid 重定向到主角骨架上）：
    ///   Idle   ← IdleAction
    ///   SlashL ← SlashLeftB
    ///   SlashR ← SlashRightTrim
    /// 出牌时按 A/D 播对应的挥砍，播完自动回待机。
    /// </summary>
    public sealed class PlayerAnimRig : MonoBehaviour
    {
        public Animator animator;
        public DuelGame game;

        [Header("状态名")]
        public string idleState = "Idle";
        public string attackStateL = "SlashL";
        public string attackStateR = "SlashR";

        [Tooltip("模型根节点（朝向修正作用在它身上）")]
        public Transform modelRoot;

        [Header("根运动")]
        [Tooltip("保留动画的转体（根旋转），但把根位移钉在原地，避免模型缩放把位移放大几千倍")]
        public bool pinRootPosition = true;
        Vector3 homeLocalPosition;
        float modelBaseYaw;

        [Header("过渡")]
        public float blendToAttack = 0.08f;
        public float blendToIdle = 0.15f;

        [Tooltip("攻击动作剩余时间小于这个值时切回待机（秒）")]
        public float recoverTime = 0.12f;

        [Header("片段时长表（由构建器写入，片段名都是 mixamo.com 无法按名查找）")]
        public string[] stateNames = new string[0];
        public float[] stateLengths = new float[0];

        string currentState;
        float actionEndTime;
        float idleRestartTime;
        char lastDir = 'R';

        void Awake()
        {
            if (animator == null) animator = GetComponent<Animator>();
            if (animator == null) animator = GetComponentInChildren<Animator>();
        }

        void Start()
        {
            homeLocalPosition = transform.localPosition;
            // 构建器给模型设的朝向就是"动画正确朝向"，滑条只在这个基础上做微调
            modelBaseYaw = modelRoot != null ? modelRoot.localEulerAngles.y : 0f;

            // 控制器和 avatar 都是编辑期挂上去的，不 Rebind 的话 Animator.Play 无效
            if (animator != null)
            {
                animator.Rebind();
                animator.Update(0f);
            }
            PlayIdle(true);
        }

        public void PlayIdle(bool force)
        {
            if (animator == null) return;
            if (!force && currentState == idleState) return;

            // 注：CrossFadeInFixedTime 在这个 Animator 上不生效（实测状态不变），用 Play 更可靠
            animator.Play(idleState, 0, 0f);
            currentState = idleState;
            actionEndTime = 0f;
            idleRestartTime = Time.time + Mathf.Max(0.1f, GetClipLength(idleState));
        }

        /// <summary>出牌动作入口（由 DuelGame 调用）。</summary>
        public void PlayAction(CardKind kind, char dir)
        {
            if (animator == null) return;

            // 只有攻击/格挡才有挥砍动作，闪避暂时不做
            if (kind == CardKind.Dodge) return;

            lastDir = dir;
            string state = (dir == 'L') ? attackStateL : attackStateR;
            if (string.IsNullOrEmpty(state)) return;

            animator.Play(state, 0, 0f);
            currentState = state;

            float length = GetClipLength(state);
            actionEndTime = Time.time + Mathf.Max(0.15f, length) - recoverTime;
        }

        float GetClipLength(string stateName)
        {
            if (stateNames != null && stateLengths != null)
            {
                for (int i = 0; i < stateNames.Length && i < stateLengths.Length; i++)
                    if (stateNames[i] == stateName) return stateLengths[i];
            }
            return 0.5f;
        }

        void Update()
        {
            if (animator == null) return;

            // 攻击播完自动回待机
            if (currentState != idleState && actionEndTime > 0f && Time.time >= actionEndTime)
            {
                PlayIdle(false);
                return;
            }

            // 待机循环：手动从头重播（片段是 ClampForever，播完会停在最后一帧）
            if (currentState == idleState)
            {
                if (idleRestartTime <= 0f)
                {
                    idleRestartTime = Time.time + Mathf.Max(0.1f, GetClipLength(idleState));
                }
                else if (Time.time >= idleRestartTime)
                {
                    animator.Play(idleState, 0, 0f);
                    idleRestartTime = Time.time + Mathf.Max(0.1f, GetClipLength(idleState));
                }
            }
        }

        void LateUpdate()
        {
            if (modelRoot == null) return;

            // ★ 根运动作用在 Player 根节点上（Animator 挂在根上），这里只给模型一个常量朝向偏移。
            //   千万不要写 transform.rotation，否则会把根运动的转体覆盖掉。
            //   baseYaw 来自构建器设的 45°（动画正确朝向），滑条只做微调。
            modelRoot.localRotation = Quaternion.Euler(0f, modelBaseYaw + DevCheats.PlayerModelYaw, 0f);

            // 只保留根运动的"转体"，把平移钉回原位。
            // 主角模型缩放是 0.000134，根位移会被换算成几千倍，不钉住角色会直接飞出场景。
            if (pinRootPosition)
            {
                Vector3 p = transform.localPosition;
                p.x = homeLocalPosition.x;
                p.z = homeLocalPosition.z;
                p.y = homeLocalPosition.y;
                transform.localPosition = p;
            }
        }
    }
}
