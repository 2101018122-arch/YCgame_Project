using UnityEngine;

namespace Duel
{
    /// <summary>
    /// 主角动画驱动。
    ///
    /// 现状（2026-12-05 晚）：
    ///   只有待机动画（女战士待机.fbx，11.25s），无操作时反复循环播放。
    ///   攻击动作等制作人提供，PlayAction 暂时是空方法。
    ///
    /// 重要约束：主角手里绑着长剑，动画**不许驱动手腕和手指**，
    ///   否则剑会跟着手部变形。构建器 IsHandOrFaceMuscle() 已经在生成片段时
    ///   剔除了手指、手腕、眼腈下巴曲线，这里不用额外处理。
    /// </summary>
    public sealed class PlayerAnimRig : MonoBehaviour
    {
        public Animator animator;
        public DuelGame game;

        [Tooltip("待机状态名")]
        public string idleState = "Idle";

        [Tooltip("待机片段长度（由构建器写入，片段名都是 mixamo.com 无法按名查）")]
        public float idleLength = 11.25f;

        [Tooltip("模型根节点（朝向修正作用在它身上）")]
        public Transform modelRoot;

        [Tooltip("构建器给模型设的基准朝向（度）")]
        public float baseYaw = 45f;

        [Header("根运动限位")]
        [Tooltip("待机动画会让身体跟着脚横移（根运动）；离家超过这个距离就往回拉，避免长循环越跑越远")]
        public float maxDrift = 0.25f;
        [Tooltip("拉回速度（米/秒）")]
        public float driftReturnSpeed = 0.4f;

        Vector3 homeLocalPosition;
        float idleRestartTime;

        void Start()
        {
            if (animator == null) animator = GetComponent<Animator>();
            if (animator == null) animator = GetComponentInChildren<Animator>();

            if (modelRoot != null) homeLocalPosition = modelRoot.localPosition;

            // 控制器/avatar 是编辑期挂的，不 Rebind 的话 Animator.Play 无效
            if (animator != null)
            {
                animator.Rebind();
                animator.Update(0f);
            }

            PlayIdle(true);
        }

        /// <summary>回到待机（占位：攻击动作还没有，先只播待机）。</summary>
        public void PlayIdle(bool force)
        {
            if (animator == null) return;

            animator.Play(idleState, 0, 0f);
            idleRestartTime = Time.time + Mathf.Max(0.1f, idleLength);
        }

        /// <summary>出牌动作（占位：攻击动画待制作人提供，暂不播放）。</summary>
        public void PlayAction(CardKind kind, char dir)
        {
        }

        void Update()
        {
            if (animator == null) return;

            // 待机循环：片段是 ClampForever，播完会停在最后一帧，这里手动从头重播。
            //（WrapMode.Loop 在运行期新建的片段上会在第一次循环后姿态卡死，normalizedTime 却继续走）
            if (Time.time >= idleRestartTime)
            {
                animator.Play(idleState, 0, 0f);
                idleRestartTime = Time.time + Mathf.Max(0.1f, idleLength);
            }
        }

        void LateUpdate()
        {
            if (modelRoot == null) return;

            // 朝向修正（根运动只驱动位移，不驱动这里的 yaw）
            modelRoot.localRotation = Quaternion.Euler(0f, baseYaw + DevCheats.PlayerModelYaw, 0f);

            // 离家太远就往回拉：待机动画的根运动会让人一点点挪走
            Vector3 p = modelRoot.localPosition;
            Vector2 flat = new Vector2(p.x - homeLocalPosition.x, p.z - homeLocalPosition.z);
            if (flat.magnitude > maxDrift)
            {
                Vector2 target = flat.normalized * maxDrift;
                p.x = Mathf.MoveTowards(p.x, homeLocalPosition.x + target.x, driftReturnSpeed * Time.deltaTime);
                p.z = Mathf.MoveTowards(p.z, homeLocalPosition.z + target.y, driftReturnSpeed * Time.deltaTime);
                p.y = homeLocalPosition.y;   // 贴地高度保持不变
                modelRoot.localPosition = p;
            }
        }
    }
}
