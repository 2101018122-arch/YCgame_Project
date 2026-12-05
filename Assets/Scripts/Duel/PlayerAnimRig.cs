using UnityEngine;

namespace Duel
{
    /// <summary>
    /// 主角动画驱动。
    ///
    /// 目前有的状态：
    ///   Idle  女战士待机（11.25s，无操作时循环播放）
    ///   HitL  女战士左受击（主角左半边被砍中时播放，播完回待机）
    /// 攻击动作等制作人提供，PlayAction 暂时是空方法。
    ///
    /// 重要约束：主角手里绑着长剑，动画**不许驱动手腕和手指**，
    ///   否则剑会跟着手部变形。构建器 IsHandOrFaceMuscle() 在生成片段时
    ///   已经剔除了手指、手腕、眼睛下巴曲线。
    /// </summary>
    public sealed class PlayerAnimRig : MonoBehaviour
    {
        public Animator animator;
        public DuelGame game;

        [Header("状态名")]
        public string idleState = "Idle";
        public string hitStateL = "HitL";
        [Tooltip("右受击（动作还没给，留空就忽略）")]
        public string hitStateR = "";
        [Tooltip("左砍（动作还没给右砍，右边留空就忽略）")]
        public string attackStateL = "SlashL";
        public string attackStateR = "";

        [Header("片段时长表（由构建器写入，片段名都是 mixamo.com 无法按名查）")]
        public string[] stateNames = new string[0];
        public float[] stateLengths = new float[0];

        [Tooltip("模型根节点（朝向修正作用在它身上）")]
        public Transform modelRoot;

        [Tooltip("构建器给模型设的基准朝向（度）")]
        public float baseYaw = 45f;

        [Header("根运动限位")]
        [Tooltip("待机动画会让身体跟着脚横移（根运动）；离家超过这个距离就往回拉")]
        public float maxDrift = 0.25f;
        [Tooltip("拉回速度（米/秒）")]
        public float driftReturnSpeed = 0.4f;
        [Tooltip("待机时把动作累积的转体缓慢拉回基准（度/秒），0 = 不拉回")]
        public float returnYawSpeed = 90f;

        Vector3 homeLocalPosition;
        string currentState;
        float actionEndTime;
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

        /// <summary>回到待机并开始循环。</summary>
        public void PlayIdle(bool force)
        {
            if (animator == null) return;
            if (!force && currentState == idleState) return;

            animator.Play(idleState, 0, 0f);
            currentState = idleState;
            actionEndTime = 0f;
            idleRestartTime = Time.time + Mathf.Max(0.1f, GetClipLength(idleState));
        }

        /// <summary>主角被击中：按受击方向播对应动画，播完自动回待机。</summary>
        public void PlayHit(char dir)
        {
            if (animator == null) return;

            string state = (dir == 'L') ? hitStateL : hitStateR;
            if (string.IsNullOrEmpty(state)) return;

            animator.Play(state, 0, 0f);
            currentState = state;
            actionEndTime = Time.time + Mathf.Max(0.1f, GetClipLength(state));
        }

        /// <summary>出牌动作：按方向播对应挥砍，播完自动回待机。</summary>
        public void PlayAction(CardKind kind, char dir)
        {
            if (animator == null) return;
            if (kind == CardKind.Dodge) return;   // 闪避暂时不做动作

            string state = (dir == 'L') ? attackStateL : attackStateR;
            if (string.IsNullOrEmpty(state)) return;

            animator.Play(state, 0, 0f);
            currentState = state;
            actionEndTime = Time.time + Mathf.Max(0.1f, GetClipLength(state));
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

            // 受击等动作播完 → 回待机
            if (currentState != idleState)
            {
                if (actionEndTime > 0f && Time.time >= actionEndTime) PlayIdle(false);
                return;
            }

            // 待机循环：片段是 ClampForever，播完停在最后一帧，这里手动从头重播。
            //（WrapMode.Loop 在运行期新建的片段上会在第一次循环后姿态卡死）
            if (Time.time >= idleRestartTime)
            {
                animator.Play(idleState, 0, 0f);
                idleRestartTime = Time.time + Mathf.Max(0.1f, GetClipLength(idleState));
            }
        }

        void LateUpdate()
        {
            if (modelRoot == null) return;

            // 朝向修正（根运动只驱动位移，不驱动这里的 yaw）
            modelRoot.localRotation = Quaternion.Euler(0f, baseYaw + DevCheats.PlayerModelYaw, 0f);

            // 离家太远就往回拉：动画的根运动会让人一点点挪走
            Vector3 p = modelRoot.localPosition;
            Vector2 flat = new Vector2(p.x - homeLocalPosition.x, p.z - homeLocalPosition.z);
            if (flat.magnitude > maxDrift)
            {
                Vector2 target = flat.normalized * maxDrift;
                p.x = Mathf.MoveTowards(p.x, homeLocalPosition.x + target.x, driftReturnSpeed * Time.deltaTime);
                p.z = Mathf.MoveTowards(p.z, homeLocalPosition.z + target.y, driftReturnSpeed * Time.deltaTime);
                p.y = homeLocalPosition.y;
                modelRoot.localPosition = p;
            }

            // 待机时把动作累积的转体缓慢拉回基准朝向
            // （出招中不干预，挥砍的转体就是真的转）
            if (returnYawSpeed > 0f && animator != null && currentState == idleState)
            {
                Transform model = animator.transform;
                Vector3 e = model.localEulerAngles;
                float yawOffset = Mathf.DeltaAngle(0f, e.y);
                if (Mathf.Abs(yawOffset) > 0.3f)
                {
                    float step = Mathf.Min(Mathf.Abs(yawOffset), returnYawSpeed * Time.deltaTime);
                    model.localRotation = Quaternion.Euler(e.x, e.y - Mathf.Sign(yawOffset) * step, e.z);
                }
            }
        }
    }
}
