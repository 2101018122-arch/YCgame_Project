using UnityEngine;

namespace Duel
{
    /// <summary>
    /// 敌人（王城守卫）的表现层。
    /// 动作全部由 Animator 播放动画驱动；程序化的抬手/挥砍/受击姿势已删除。
    /// 保留的字段：占位几何体的骨骼引用（仅用于武器特效定位）与受击变灰的渲染器列表。
    /// </summary>
    public sealed class EnemyRig : MonoBehaviour
    {
        public DuelGame game;

        [Header("骨架")]
        public Transform torso;
        public Transform head;
        public Transform shoulderScreenLeft;   // 本地 +x，画面上出现在左侧
        public Transform shoulderScreenRight;  // 本地 -x
        public Transform weaponLeft;
        public Transform weaponRight;
        public Transform tipLeft;
        public Transform tipRight;

        [Header("渲染")]
        public Renderer[] bodyRenderers;
        public Renderer[] weaponRenderers;
        public Color weaponIdleColor = new Color(0.36f, 0.5f, 0.72f);
        public Color weaponHotColor = new Color(1f, 0.85f, 0.55f);

        [Header("正式敌人（带 Animator 的角色）")]
        public Animator modelAnimator;
        public string idleState = "Idle";
        public string attackStateL = "BoxingL";
        public string attackStateR = "BoxingR";
        public string deathState = "Death";
        public string hitStateLeft = "";
        public string hitStateRight = "";

        [Tooltip("受击用哪一层（0 = 基础层，全身 + Root Motion，脚跟着动）")]
        public int hitLayer = 0;
        [Tooltip("劈砍用哪一层（0 = 基础层，配合 Root Motion 让角色真的转身）")]
        public int attackLayer = 0;
        [Tooltip("旋身攻击时锁住水平位置：只让动画转，不让它把人推走")]
        public bool lockPositionWhileAttacking = true;

        [Tooltip("攻击时锁住整体旋转：动画照常播，但角色不会转走")]
        public bool lockRotationWhileAttacking = true;

        [Tooltip("上半身遮罩层（已停用，置 0）")]
        public int maskedLayer = 0;

        [Tooltip("剑身上的发光特效（左右劈砍期间打开）")]
        public SwordGlow swordGlow;

        [Tooltip("闪避残影状态机（播 DodgeL/DodgeR 时触发）")]
        public DodgeAfterimageMachine afterimage;

        [Tooltip("动作结束后回到待机时的淡入时间")]
        public float actionBlendTime = 0.12f;

        [Header("过渡平滑")]
        [Tooltip("被打断后归位（位置/旋转/容器角度）的插值时间")]
        public float homeBlendTime = 0.12f;
        [Tooltip("切到受击的淡入时间（要快）")]
        public float blendToHit = 0.06f;
        [Tooltip("回到待机的淡入时间（要缓）")]
        public float blendToIdle = 0.2f;
        [Tooltip("从待机开始攻击的淡入时间")]
        public float blendToAttack = 0.12f;
        [Tooltip("容器角度追随目标的速度（度/秒）")]
        public float yawFollowSpeed = 900f;

        [Header("敌人闪避（待机窗口被打时触发，动画留空则只判定不播放）")]
        [Tooltip("敌人向左侧闪避时播放的动画状态名")]
        public string dodgeStateLeft = "";
        [Tooltip("敌人向右侧闪避时播放的动画状态名")]
        public string dodgeStateRight = "";

        [Header("拼刀扭身（被磕开）")]
        [Tooltip("扭身用的骨骼（构建器写入 Spine2；空则不起作用）")]
        public Transform torsoTwistBone;
        [Tooltip("左攻击拼刀时的扭转角度（度）")]
        public float torsoTwistAngleLeft = 30f;
        [Tooltip("右攻击拼刀时的扭转角度（度）")]
        public float torsoTwistAngleRight = 60f;
        [Tooltip("扭向左边时的符号：1 或 -1，拨错了就能反方向")]
        public float torsoTwistSignForLeft = 1f;
        [Tooltip("弹入时长（秒）：被磕开的那一下要快")]
        public float torsoTwistInTime = 0.08f;
        [Tooltip("默认保持时长（秒）；实际由拼刀时的冻帧时长覆盖")]
        public float torsoTwistHoldTime = 0.12f;
        [Tooltip("回正时长（秒）：僵直期间慢慢回正")]
        public float torsoTwistOutTime = 1.2f;

        [Header("状态时长（构建器写入：状态名 → 片段秒数）")]
        public string[] stateNames = new string[0];
        public float[] stateLengths = new float[0];

        /// <summary>
        /// 每个状态"根旋转带来的朝向变化"（度，按片段进度采样，首尾为 0）。
        /// 关掉 Apply Root Motion 后，动画原本靠根旋转做的转身用这条曲线重放回来。
        /// </summary>
        public AnimationCurve[] stateRootYaw = new AnimationCurve[0];

        /// <summary>
        /// 每个状态"根位移"的三轴曲线（米，相对片段第一帧的偏移，首尾为 0）。
        /// 包含纵向和横向位移：劈砍的踏步、受击的退步、死亡的倒地滑移都能还原。
        /// </summary>
        public AnimationCurve[] stateRootMoveX = new AnimationCurve[0];
        public AnimationCurve[] stateRootMoveY = new AnimationCurve[0];
        public AnimationCurve[] stateRootMoveZ = new AnimationCurve[0];

        [Header("判定时机（毫秒，从攻击动画开头算）")]
        [Tooltip("左攻击真正砍到玩家的时刻（敌人只有一刀）。>0 时直接生效，不再走下面的 fraction 推算")]
        public float contactLMs = 475f;
        [Tooltip("右攻击真正砍到玩家的时刻（敌人只有一刀）。>0 时直接生效，不再走下面的 fraction 推算")]
        public float contactRMs = 430f;

        [Header("命中时刻（占动画长度的比例，实测剑尖最近玩家的那一刻）")]
        [Range(0f, 1f)] public float attackContactFractionL = 0.400f;
        [Range(0f, 1f)] public float attackContactFractionR = 0.316f;

        [Header("命中时刻提前量（毫秒，正数 = 判定更早）")]
        [Tooltip("左攻击提前多少毫秒结算：剑还没扫到身体就判定，避免\"剑已经过去了才响\")")]
        public float attackContactAdvanceMsL = 50f;
        [Tooltip("右攻击提前多少毫秒结算：负数 = 更晚（剑已经扫过一点才响）")]
        public float attackContactAdvanceMsR = -50f;

        [Header("朝向修正（可在 Play 模式里实时拖）")]
        [Tooltip("模型外层容器（EnemyHolder），朝向写在它上面")]
        public Transform modelHolder;
        [Tooltip("待机时的基础朝向")]
        public float baseYaw = 0f;
        [Tooltip("播放左劈砍时额外加的角度")]
        [Range(-180f, 180f)] public float attackYawOffsetL = 0f;
        [Tooltip("播放右劈砍时额外加的角度")]
        [Range(-180f, 180f)] public float attackYawOffsetR = 0f;

        [Tooltip("攻击动画里「抬手段」占整段的比例：这一段被拉长到整个判定窗口")]
        [Range(0.1f, 0.9f)] public float windupClipFraction = 0.35f;

        [Tooltip("命中瞬间挥砍段的播放倍速")]
        public float strikeSpeed = 1.6f;

        [Tooltip("抬手窗口内进攻动画的播放倍速（1 = 原速播完）")]
        public float windupAttackSpeed = 1f;

        string currentModelState;
        string pendingAttackState;
        float actionEndTime;
        float hitAnimEndTime;   // 受击动画的结束时刻（结束前不许开新攻击）
        bool nextWindupAfterHit;    // 受击期间收到的开新攻击请求，等受击播完再执行
        char nextWindupDir;

        // 拼刀扭身状态
        float torsoTwistT;
        float torsoTwistSign = 1f;
        float torsoTwistHold = 0.12f;      // 本次保持时长（= 拼刀冻结时长）
        float torsoTwistAngleNow = 30f;    // 本次角度（已带方向符号）
        bool torsoTwistActive;

        [Tooltip("顿帧（hit stop）期间为 true：EnemyRig 自己不许再把 animator.speed 写回 1，否则冻结会被顶掉")]
        public bool animationFrozen;

        /// <summary>顿帧（hit stop）时调用：动画被冻了 N 秒，把动作结束计时同步顺延。</summary>
        public void ExtendActionBy(float seconds)
        {
            actionEndTime += seconds;
        }

        /// <summary>统一设置动画速度：冻结期间强制为 0。</summary>
        void SetAnimatorSpeed(float speed)
        {
            if (modelAnimator == null) return;
            modelAnimator.speed = animationFrozen ? 0f : speed;
        }
        float activeYawOffset;
        float displayYawOffset;
        bool lockPositionNow;
        bool lockRotationNow;
        bool zeroModelYawOnNextFrame;

        // 归位插值
        bool homeBlending;
        float homeBlendT;
        Vector3 homeStartPos;
        Quaternion homeStartRot;

        // 容器原位（闪避/归位后回到这里）
        Vector3 holderHomePos;
        bool deathPlayed;
        Vector3 modelHomeLocalPos;
        Quaternion modelHomeLocalRot;
        bool modelHomeSaved;

        float staggerPose, weaponHeat;
        MaterialPropertyBlock mpb;
        Color[] baseColors;

        /// <summary>
        /// 受击闪白强度（0~1，1 = 最白）。OnHit 时置 1，之后按 hitFlashFadeTime 线性淡出到 0。
        /// ★ 2026-12-08 制作人反馈："2 帧硬切恢复太快，之前 15 帧带淡出的很好"。
        ///   所以从"帧计数硬切"改回"时间驱动渐变"。
        ///
        ///   但【没有】照抄最早那版写法。最早的实现是
        ///       Color.Lerp(grayed, Color.white, hitFlash * 0.85f)
        ///   它在卡通材质下完全失效 —— baseColor 本来就是 (1,1,1)，
        ///   Lerp 到白色恒等于白色，_BaseColor 从头到尾没变（只有灰化还能看出点东西）。
        ///   现在改成【倍率渐变】：boost 在 1 ~ hitFlashBoost 之间插值，
        ///   真正作用到"贴图 × 倍率"上，越白越接近峰值，淡出时平滑回落。
        /// </summary>
        float hitFlash;

        [Tooltip("闪白淡出时长（秒）。0.25s ≈ 60fps 下 15 帧")]
        public float hitFlashFadeTime = 0.25f;

        [Tooltip("闪白峰值时 _BaseColor 的倍率：最终颜色 = 贴图 × 该值，靠过曝冲成纯白")]
        // 2026-12-08 制作人定 3。取 8 会过曝到细节全失、糊成一片白块；
        // 3 倍足够"瞬间全白"，还能留住轮廓和金色描边。
        public float hitFlashBoost = 3f;

        // ================== 受击形变（squash & stretch）==================
        // ★ 2026-12-08 新增。挨打时把整条脊柱的缩放横向压扁、纵向拉长，再平滑回弹。
        //   只动 localScale，不动旋转/位置 —— 所以和 torsoTwist（改 Spine2 的旋转）
        //   完全互不干扰，可以同时生效。
        [Header("受击形变（squash & stretch）")]
        [Tooltip("参与形变的骨骼（按顺序从下到上）。留空则自动取 Hips/Spine/Spine1/Spine2")]
        public Transform[] squashBones;

        [Tooltip("横向压扁到的比例（越小压得越扁）")]
        // 2026-12-08 制作人定：横向压 1.5%（0.985）。之前 0.85 / 0.94 都被判定为太明显
        public float squashScaleX = 0.985f;

        [Tooltip("纵向拉长到的比例（越大拉得越长）")]
        // 2026-12-08 制作人定：纵向只拉 0.7%（1.007）。纵向稍大就会觉得人被扯长了
        public float squashScaleY = 1.007f;

        [Tooltip("压到最扁用多久（秒）")]
        public float squashInTime = 0.06f;

        [Tooltip("保持最扁形态多久（秒）")]
        public float squashHoldTime = 0.04f;

        [Tooltip("回弹到正常用多久（秒）")]
        public float squashOutTime = 0.25f;

        /// <summary>形变进行到第几秒；小于 0 表示当前没在形变。</summary>
        float squashT = -1f;


        void Awake()
        {
            mpb = new MaterialPropertyBlock();

            // 运行时记录模型的初始变换（编辑器里存的值不会带进 Play 模式）
            modelHomeSaved = false;
            SaveModelHome();

            if (modelHolder != null) holderHomePos = modelHolder.localPosition;

            int count = bodyRenderers != null ? bodyRenderers.Length : 0;
            baseColors = new Color[count];
            for (int i = 0; i < count; i++)
            {
                if (bodyRenderers[i] != null && bodyRenderers[i].sharedMaterial != null)
                {
                    // ★ 2026-12-08：不能直接取 sharedMaterial.color —— Material.color 走的是
                    //   "_Color" 属性，Standard / URP-Lit 有，但卡通材质（ASP/Character）用的是
                    //   "_BaseColor"，直接取会刷 "doesn't have a color property '_Color'" 的报错，
                    //   而且拿不到真实颜色。这里两个属性名都试一遍。
                    Material m = bodyRenderers[i].sharedMaterial;
                    if (m.HasProperty("_BaseColor")) baseColors[i] = m.GetColor("_BaseColor");
                    else if (m.HasProperty("_Color")) baseColors[i] = m.GetColor("_Color");
                    else baseColors[i] = Color.white;
                }
            }
        }

        public void OnWindupStart(char dir)
        {
            pendingAttackState = dir == 'L' ? attackStateL : attackStateR;
            weaponHeat = 1f;

            // 箭头一出现就开始播进攻动画（不再等命中瞬间）
            if (modelAnimator == null || string.IsNullOrEmpty(pendingAttackState)) return;

            // ★ 受击动画还没播完：不许开新攻击，也不许把受击层权重清零，
            //   否则玩家打中之后敌人会立刻抬刀，视觉上"受击被打断"。
            //   等受击播完由 UpdateModelAnimator 补播这一刀。
            if (IsHitAnimPlaying)
            {
                nextWindupAfterHit = true;
                nextWindupDir = dir;
                return;
            }

            PlayWindupNow(dir);
        }

        /// <summary>真正开始播进攻动画（调用方已确认受击动画播完了）。</summary>
        void PlayWindupNow(char dir)
        {
            if (modelAnimator == null || string.IsNullOrEmpty(pendingAttackState)) return;

            float length = GetClipLength(pendingAttackState);
            float speed = Mathf.Max(0.1f, windupAttackSpeed);
            if (length <= 0.01f) return;

            // 开新动作前先把模型摆正，并暂时关掉 Root Motion（避免上一段残留）
            activeYawOffset = dir == 'L' ? attackYawOffsetL : attackYawOffsetR;
            lockRotationNow = lockRotationWhileAttacking;
            lockPositionNow = lockPositionWhileAttacking;
            RestoreModelHome();
            SetAnimatorSpeed(speed);
            modelAnimator.applyRootMotion = false;
            // ★ 只在真正的叠加层（index > 0）上操作权重：hitLayer 实测是 0（主层），
            //   对第 0 层设权重 0 会把整个角色变成静止 T-pose，是错的。
            if (hitLayer > 0) modelAnimator.SetLayerWeight(hitLayer, 0f);
            if (maskedLayer > 0 && maskedLayer < modelAnimator.layerCount) modelAnimator.SetLayerWeight(maskedLayer, 0f);
            zeroModelYawOnNextFrame = false;
            // 开始新动作：清掉归位插值，避免和锁定逻辑打架
            homeBlending = false;
            // ★ 2026-12-08 制作人定：待机被打断直接硬切，不要平滑过渡。
            //   原来的 CrossFadeInFixedTime 有 0.12s 融合期，那段时间里 Animator
            //   还在报旧状态（Idle）、姿势是两个动画的插值，看起来"游戏已经开始抬手、
            //   动画还停在待机"。改成 Play 立即生效，动画状态和游戏状态同帧对齐。
            modelAnimator.Play(pendingAttackState, attackLayer, 0f);

            currentModelState = pendingAttackState;
            actionEndTime = Time.time + length / speed;

            // 劈砍开始：剑身亮起来
            if (swordGlow != null) swordGlow.SetGlowing(true);

            // 立刻刷新容器朝向，避免晚一帧造成的"起手角度跳变"
            ApplyFacing();
        }

        public void OnSlash(char dir)
        {
            // 进攻动画在抬手开始时就播了，命中瞬间不再重启，否则会跳回第一帧。
            // 程序化的挥砍姿势已删除，这里留空。
        }

        /// <summary>敌人成功闪避：只负责播对应的闪避动画，位移/演出全交给动画本身。</summary>
        public void OnEnemyDodge(char dir)
        {
            string state = dir == 'L' ? dodgeStateLeft : dodgeStateRight;
            if (modelAnimator != null && !string.IsNullOrEmpty(state))
            {
                float length = GetClipLength(state);
                if (length > 0.01f)
                {
                    // 闪避：不开 Root Motion，位置由 lockPositionNow 钉住
                    modelAnimator.applyRootMotion = false;
                    lockPositionNow = true;
                    lockRotationNow = false;
                    modelAnimator.CrossFadeInFixedTime(state, blendToHit, attackLayer, 0f);
                    currentModelState = state;
                    actionEndTime = Time.time + length;

                    // ★ 2026-12-09 闪避残影：开始按节奏抓快照
                    if (afterimage == null) afterimage = GetComponentInChildren<DodgeAfterimageMachine>(true);
                    if (afterimage != null) afterimage.BeginDodge();
                }
            }
        }

        public void OnParried(int staggerMs)
        {
            staggerPose = staggerMs > 0 ? 1f : 0.55f;
            weaponHeat = 0f;

            if (modelAnimator != null && staggerMs > 0)
            {
                // 被接住：立刻归位并回待机，不留 Root Motion 残留
                ResetToHome();
            }
        }

        /// <summary>
        /// 拼刀（clash）时调用：上半身被磕开扭一下。
        /// 纯视觉，不参与判定；每次调用都从头开始（连续拼刀会重置角度，不叠加）。
        /// </summary>
        /// <param name="dir">敌人这一刀的方向：左攻击扭 30°，右攻击扭 60°</param>
        /// <param name="holdSeconds">保持时长，传拼刀的冻帧时长（保持与冻帧一样长）</param>
        public void OnClashDeflected(char dir, float holdSeconds)
        {
            if (torsoTwistBone == null) return;

            torsoTwistSign = dir == 'L' ? torsoTwistSignForLeft : -torsoTwistSignForLeft;
            float angle = dir == 'L' ? torsoTwistAngleLeft : torsoTwistAngleRight;
            torsoTwistAngleNow = angle * torsoTwistSign;
            torsoTwistHold = holdSeconds > 0.001f ? holdSeconds : torsoTwistHoldTime;
            torsoTwistT = 0f;
            torsoTwistActive = true;
        }

        /// <summary>按"弹入 → 保持 → 回正"算当前该扭的角度。</summary>
        float EvaluateTorsoTwist(float t)
        {
            float total = Mathf.Max(0.01f, torsoTwistInTime + torsoTwistHold + torsoTwistOutTime);
            if (t >= total) return 0f;

            // ① 弹入
            if (t < torsoTwistInTime)
            {
                float k = Mathf.Clamp01(t / Mathf.Max(0.001f, torsoTwistInTime));
                return torsoTwistAngleNow * Mathf.Sin(k * Mathf.PI * 0.5f);   // ease-out
            }

            // ② 保持（与冻帧同步）
            float holdEnd = torsoTwistInTime + torsoTwistHold;
            if (t < holdEnd) return torsoTwistAngleNow;

            // ③ 回正
            float k2 = Mathf.Clamp01((t - holdEnd) / Mathf.Max(0.001f, torsoTwistOutTime));
            return torsoTwistAngleNow * (1f - Mathf.SmoothStep(0f, 1f, k2));
        }

        /// <summary>叠加上半身扭身（在 LateUpdate、动画求值之后调用，所以是叠加不是累积）。</summary>
        void ApplyTorsoTwist()
        {
            if (torsoTwistBone == null || !torsoTwistActive) return;

            torsoTwistT += Time.deltaTime;
            float angle = EvaluateTorsoTwist(torsoTwistT);

            if (Mathf.Abs(angle) > 0.001f)
                torsoTwistBone.localRotation = torsoTwistBone.localRotation * Quaternion.Euler(0f, angle, 0f);

            float total = torsoTwistInTime + torsoTwistHold + torsoTwistOutTime;
            if (torsoTwistT >= total) torsoTwistActive = false;
        }

        // ---------------- 受击形变 ----------------

        /// <summary>没在 Inspector 里指定时，自动按名字找整条脊柱。</summary>
        void EnsureSquashBones()
        {
            if (squashBones != null && squashBones.Length > 0) return;
            if (modelAnimator == null) return;

            var found = new System.Collections.Generic.List<Transform>();
            string[] names = { "hips", "spine", "spine1", "spine2" };
            foreach (var t in modelAnimator.GetComponentsInChildren<Transform>(true))
            {
                string n = t.name.ToLowerInvariant();
                // 骨骼名可能带 mixamorig: 前缀，所以用 EndsWith 匹配
                for (int i = 0; i < names.Length; i++)
                {
                    if (n == names[i] || n.EndsWith(":" + names[i]))
                    {
                        if (!found.Contains(t)) found.Add(t);
                        break;
                    }
                }
            }
            // 按层级从下到上排序，方便排查
            found.Sort((a, b) => TransformDepth(a).CompareTo(TransformDepth(b)));
            squashBones = found.ToArray();
            Debug.Log("[EnemyRig] 受击形变骨骼自动绑定：" +
                      (squashBones.Length > 0 ? string.Join(", ", System.Array.ConvertAll(squashBones, x => x.name)) : "无"));
        }

        static int TransformDepth(Transform t)
        {
            int d = 0;
            while (t.parent != null) { d++; t = t.parent; }
            return d;
        }

        /// <summary>开始一次受击形变（从 0 计时）。</summary>
        void TriggerSquash()
        {
            EnsureSquashBones();
            if (squashBones == null || squashBones.Length == 0) return;
            squashT = 0f;
        }

        /// <summary>
        /// 形变曲线：0 → 压到最扁（squashInTime）→ 保持（squashHoldTime）→ 平滑回弹（squashOutTime）。
        /// 返回 0~1 的形变量（1 = 完全形变）。
        /// </summary>
        float EvaluateSquash(float t)
        {
            if (t < squashInTime)
            {
                float k = Mathf.Clamp01(t / Mathf.Max(0.001f, squashInTime));
                return Mathf.Sin(k * Mathf.PI * 0.5f);           // ease-out 压下去
            }
            float holdEnd = squashInTime + squashHoldTime;
            if (t < holdEnd) return 1f;                          // 保持最扁
            float k2 = Mathf.Clamp01((t - holdEnd) / Mathf.Max(0.001f, squashOutTime));
            return 1f - Mathf.SmoothStep(0f, 1f, k2);            // 平滑回弹
        }

        /// <summary>
        /// 叠加受击形变（在动画求值之后调用，只改 localScale）。
        /// X/Z 压扁、Y 拉长 —— 肌肉受冲击时横向塌陷、纵向被挤长。
        /// 只动缩放，所以不影响 torsoTwist（改旋转）和位移重放。
        /// </summary>
        void ApplySquash()
        {
            if (squashBones == null || squashBones.Length == 0) return;

            float amount = squashT < 0f ? 0f : EvaluateSquash(squashT);
            float sx = Mathf.Lerp(1f, squashScaleX, amount);
            float sy = Mathf.Lerp(1f, squashScaleY, amount);

            for (int i = 0; i < squashBones.Length; i++)
            {
                Transform b = squashBones[i];
                if (b == null) continue;
                b.localScale = new Vector3(sx, sy, sx);
            }

            if (squashT >= 0f)
            {
                squashT += Time.deltaTime;
                float total = squashInTime + squashHoldTime + squashOutTime;
                if (squashT >= total) squashT = -1f;
            }
        }

        public void OnHit(bool crit, char dir)
        {
            // 受击闪白：置满，之后按 hitFlashFadeTime 线性淡出
            hitFlash = 1f;
            // 受击形变：整条脊柱压扁再回弹
            TriggerSquash();

            if (modelAnimator == null) return;

            // 直接对应：玩家按左 → 播左受击（制作人确认要这个映射）
            string state = dir == 'L' ? hitStateLeft : hitStateRight;
            if (string.IsNullOrEmpty(state)) return;

            float length = GetClipLength(state);
            if (length <= 0.01f) return;

            // 打断上一段动作：立刻归位，再播受击
            ResetToHome();

            SetAnimatorSpeed(1f);
            // 受击也不开 Root Motion：否则每挨一刀就被推远一点，最后死在远处
            modelAnimator.applyRootMotion = false;
            if (hitLayer > 0) modelAnimator.SetLayerWeight(hitLayer, 1f);
            modelAnimator.CrossFadeInFixedTime(state, blendToHit, hitLayer, 0f);
            currentModelState = state;
            actionEndTime = Time.time + Mathf.Max(0.15f, length) + 0.02f;
            // ★ 记下受击动画的结束时刻：结束前不许开新攻击，否则会把受击顶掉
            hitAnimEndTime = actionEndTime;
        }

        /// <summary>受击动画是否还在播（播完之前敌人不该开新的攻击）。</summary>
        public bool IsHitAnimPlaying
        {
            get { return Time.time < hitAnimEndTime; }
        }

        public void ResetPose()
        {
            staggerPose = weaponHeat = 0f;
            hitFlash = 0f;
            deathPlayed = false;
            // 清掉受击挂起状态，避免跨局残留
            hitAnimEndTime = 0f;
            nextWindupAfterHit = false;
            // 清掉拼刀扭身，避免跨局残留
            torsoTwistActive = false;
            torsoTwistT = 0f;
            // 清掉受击形变，并把骨骼缩放归位（否则新一局会带着上一局的压扁）
            if (squashBones != null)
            {
                for (int i = 0; i < squashBones.Length; i++)
                    if (squashBones[i] != null) squashBones[i].localScale = Vector3.one;
            }
            squashT = -1f;

            if (modelAnimator != null)
            {
                SetAnimatorSpeed(1f);
                PlayModelState(idleState, false);
            }
        }

        public Vector3 WeaponTipWorld(char dir)
        {
            Transform tip = dir == 'L' ? tipLeft : tipRight;
            if (tip != null) return tip.position;

            Transform shoulder = dir == 'L' ? shoulderScreenLeft : shoulderScreenRight;
            return shoulder != null ? shoulder.position : transform.position + Vector3.up * 1.4f;
        }

        void Update()
        {
            float dt = Time.deltaTime;
            if (game == null) return;

            // 程序化的抬手/挥砍姿势已删除，动作全部由动画驱动
            staggerPose = Mathf.MoveTowards(staggerPose, 0f, dt * 1.1f);
            // 受击闪白：按 hitFlashFadeTime 线性淡出（默认 0.25s ≈ 15 帧 @60fps）
            if (hitFlash > 0f)
                hitFlash = Mathf.MoveTowards(hitFlash, 0f, dt / Mathf.Max(0.01f, hitFlashFadeTime));
            weaponHeat = Mathf.MoveTowards(weaponHeat, 0f, dt * 1.2f);

            UpdateModelAnimator();
            ApplyFacing();
            ApplyTint();
        }

        /// <summary>切动作层权重：受击走遮罩层，劈砍走全身层，另一个必须关掉否则会互相覆盖。</summary>
        void SetActionLayerWeights(int layerA, bool activeA, int layerB, bool activeB)
        {
            if (modelAnimator == null) return;
            if (layerA >= 0 && layerA < modelAnimator.layerCount) modelAnimator.SetLayerWeight(layerA, activeA ? 1f : 0f);
            if (layerB >= 0 && layerB < modelAnimator.layerCount) modelAnimator.SetLayerWeight(layerB, activeB ? 1f : 0f);
        }

        /// <summary>
        /// 任何动作被打断时调用：关掉 Root Motion，把模型平滑地摆回原位，再切回待机姿势。
        /// 归位不再是瞬切，而是 homeBlendTime 秒的插值，避免"咔"的一下跳变。
        /// </summary>
        public void ResetToHome()
        {
            if (modelAnimator == null) return;

            modelAnimator.applyRootMotion = false;

            // 记录当前状态，交给 LateUpdate 做插值归位
            homeStartPos = modelAnimator.transform.localPosition;
            homeStartRot = modelAnimator.transform.localRotation;
            homeBlending = modelHomeSaved;
            homeBlendT = 0f;

            activeYawOffset = 0f;
            lockPositionNow = false;
            lockRotationNow = false;
            zeroModelYawOnNextFrame = false;
            if (swordGlow != null) swordGlow.SetGlowing(false);
            if (maskedLayer > 0 && maskedLayer < modelAnimator.layerCount) modelAnimator.SetLayerWeight(maskedLayer, 0f);

            if (!string.IsNullOrEmpty(idleState))
            {
                // 用淡入而不是硬切，从受击/挥砍回到待机更顺
                modelAnimator.CrossFadeInFixedTime(idleState, blendToIdle, 0, 0f);
                currentModelState = idleState;
            }
        }

        /// <summary>Root Motion 会推动模型自身，这里记住初始位置/朝向，动作结束回位。</summary>
        public void SaveModelHome()
        {
            if (modelAnimator == null || modelHomeSaved) return;

            // ★ 朝向归一化到 0（制作人 2026-12-07）
            //   T-pose 等 FBX 自带一个初始偏航（本模型 -18.4°），
            //   如果原样记成"原位"，转身曲线就是相对这个歪角度施加的，结果永远偏 18°。
            //   这里把初始偏航清零，朝向完全由 holder 的 baseYaw 和曲线决定。
            Vector3 e = modelAnimator.transform.localRotation.eulerAngles;
            modelAnimator.transform.localRotation = Quaternion.Euler(0f, 0f, 0f);

            modelHomeLocalPos = modelAnimator.transform.localPosition;
            modelHomeLocalRot = Quaternion.identity;
            modelHomeSaved = true;
        }

        void RestoreModelHome()
        {
            if (modelAnimator == null || !modelHomeSaved) return;
            modelAnimator.transform.localPosition = modelHomeLocalPos;
            modelAnimator.transform.localRotation = modelHomeLocalRot;
        }

        /// <summary>当前动作的朝向补偿角（跟着动作生命周期走，动作结束就归零）。</summary>
        void ApplyFacing()
        {
            if (modelHolder == null) return;

            modelHolder.localPosition = holderHomePos;

            // 角度也做追随，避免归位/起手时容器瞬间转向
            displayYawOffset = Mathf.MoveTowards(displayYawOffset, activeYawOffset, yawFollowSpeed * Time.deltaTime);
            modelHolder.localRotation = Quaternion.Euler(0f, baseYaw + displayYawOffset, 0f);
        }

        void UpdateModelAnimator()
        {
            if (modelAnimator == null || game == null) return;

            if (game.Phase == RunPhase.Win)
            {
                if (!deathPlayed)
                {
                    deathPlayed = true;
                    // ★ 死之前先立即归位：敌人可能正在挥砍（有 Root Motion 的位移/旋转），
                    //   不归位的话会从"半空中/悬空姿势"直接倒地。
                    ResetToHome();
                    homeBlending = false;   // 死亡要立刻钉回原位，不要平滑插值
                    if (modelHomeSaved)
                    {
                        modelAnimator.transform.localPosition = modelHomeLocalPos;
                        modelAnimator.transform.localRotation = modelHomeLocalRot;
                    }
                    currentModelState = deathState;
                    // ★ 死亡也不开 Root Motion（制作人 2026-12-07 定）：
                    //   开了之后死亡动画会把敌人推离原位，一局结束时"敌人死在远处"，
                    //   按 R 重开也不会自己回来。关掉根运动 = 原地倒地。
                    modelAnimator.applyRootMotion = false;
                    PlayModelState(deathState, false);
                }
                return;
            }

            // 重新开局后要把死亡状态清掉
            if (deathPlayed)
            {
                deathPlayed = false;
                modelAnimator.applyRootMotion = false;
                RestoreModelHome();
                PlayModelState(idleState, false);
                currentModelState = idleState;
                return;
            }

            // 动作播完就一定要回到待机，不能等游戏状态变 Idle：
            // 否则动画会继续循环，Root Motion 每循环一次就再叠一份旋转/位移（会越转越偏）。
            if (currentModelState != idleState && !string.IsNullOrEmpty(currentModelState))
            {
                if (Time.time >= actionEndTime)
                {
                    // ★ 受击动画播完、且受击期间有挂起的攻击请求：现在才真正开打
                    if (nextWindupAfterHit && !IsHitAnimPlaying)
                    {
                        nextWindupAfterHit = false;
                        // 直接走内部实现：这里已确认受击播完，无需再过一次 IsHitAnimPlaying 检查
                        PlayWindupNow(nextWindupDir);
                        if (!string.IsNullOrEmpty(currentModelState) && currentModelState != idleState) return;
                    }

                    // 动作自然播完：同样要完整归位（含朝向补偿角），否则待机还是歪的
                    // ★ 2026-12-09 闪避动作播完 → 通知残影状态机停止采样、进入淡出
                    if (afterimage != null && afterimage.IsActive) afterimage.EndDodge();
                    ResetToHome();
                    currentModelState = idleState;
                }
            }
        }

        void PlayModelState(string stateName, bool syncToWindup)
        {
            if (modelAnimator == null || string.IsNullOrEmpty(stateName)) return;

            float length = GetClipLength(stateName);
            if (syncToWindup && game != null && length > 0.01f)
            {
                float window = Mathf.Max(0.05f, game.WindupMs / 1000f);
                SetAnimatorSpeed(Mathf.Clamp(length / window, 0.2f, 3f));
            }
            else
            {
                SetAnimatorSpeed(1f);
            }

            modelAnimator.Play(stateName, 0, 0f);
            currentModelState = stateName;
        }

        /// <summary>该方向的进攻动画有多长（秒）；没有对应片段时返回 0。</summary>
        public float GetAttackClipLength(char dir)
        {
            string state = dir == 'L' ? attackStateL : attackStateR;
            if (string.IsNullOrEmpty(state)) return 0f;

            return GetClipLength(state);
        }

        /// <summary>
        /// 这一刀"真正砍到"的时刻（秒，从动画开始算）。
        ///
        /// 数值是这样测出来的：把进攻片段逐帧采样，算剑尖（用前臂延长线近似）
        /// 到玩家胸骨的距离，取最近的那一帧。
        ///   SlashL 2.40s → 0.95s（占 39.6%）
        ///   SlashR 3.17s → 1.00s（占 31.6%）
        /// 伤害应该在这一刻结算，而不是等整段动画播完（那样会晚 1 秒多）。
        /// </summary>
        /// <summary>给开发者菜单用：这一方向攻击动画的总时长（秒）。</summary>
        public float GetAttackClipLengthPublic(char dir)
        {
            return GetAttackClipLength(dir);
        }

        public float GetAttackContactTime(char dir)
        {
            // ★ 优先用直接配置的毫秒值（可在开发者菜单里实时调）。
            //   敌人每次攻击只有一刀，所以每个方向只有一个判定点。
            float ms = dir == 'L' ? contactLMs : contactRMs;
            if (ms > 0.01f) return ms / 1000f;

            float length = GetAttackClipLength(dir);
            if (length <= 0.01f) return 0f;

            float fraction = dir == 'L' ? attackContactFractionL : attackContactFractionR;
            if (fraction <= 0.001f) return length;   // 没配就退回整段

            float time = length * Mathf.Clamp01(fraction);

            // 提前量：正数让判定更早（剑还没扫到身体就响）
            float advanceMs = dir == 'L' ? attackContactAdvanceMsL : attackContactAdvanceMsR;
            time -= advanceMs / 1000f;

            return Mathf.Max(0.05f, time);
        }

        float GetClipLength(string stateName)
        {
            // 状态名和片段名不一定一样（我们用的是 Idle/SlashL/HitR 这种短名），
            // 所以优先查构建器写进来的映射表。
            if (stateNames != null && stateLengths != null)
            {
                int count = Mathf.Min(stateNames.Length, stateLengths.Length);
                for (int i = 0; i < count; i++)
                {
                    if (stateNames[i] == stateName) return stateLengths[i];
                }
            }

            if (modelAnimator == null || modelAnimator.runtimeAnimatorController == null) return 0f;

            AnimationClip[] clips = modelAnimator.runtimeAnimatorController.animationClips;
            for (int i = 0; i < clips.Length; i++)
            {
                if (clips[i] != null && clips[i].name == stateName) return clips[i].length;
            }

            return 0f;
        }

        /// <summary>
        /// 取某状态的朝向曲线；没有返回 null。
        /// ★ 2026-12-08 起敌人不再重放转身曲线（见 ApplyRootYaw），此方法暂时保留备用：
        ///   万一以后给敌人换回"幅度温和"的专属动作，可以重新接上。
        /// </summary>
        AnimationCurve GetRootYawCurve(string stateName)
        {
            if (string.IsNullOrEmpty(stateName) || stateNames == null || stateRootYaw == null) return null;
            int count = Mathf.Min(stateNames.Length, stateRootYaw.Length);
            for (int i = 0; i < count; i++)
                if (stateNames[i] == stateName) return stateRootYaw[i];
            return null;
        }

        int IndexOfStateCurve(AnimationCurve[] curves)
        {
            if (curves == null || stateNames == null || string.IsNullOrEmpty(currentModelState)) return -1;
            int count = Mathf.Min(stateNames.Length, curves.Length);
            for (int i = 0; i < count; i++)
                if (stateNames[i] == currentModelState) return i;
            return -1;
        }

        static float SampleCurve(AnimationCurve[] curves, int idx, float t)
        {
            if (curves == null || idx < 0 || idx >= curves.Length) return 0f;
            var c = curves[idx];
            if (c == null || c.length == 0) return 0f;
            return c.Evaluate(t);
        }

        /// <summary>当前动作播到第几秒（跟着动画时间走）。</summary>
        float GetCurrentStateTime()
        {
            if (modelAnimator == null || string.IsNullOrEmpty(currentModelState)) return 0f;
            var info = modelAnimator.GetCurrentAnimatorStateInfo(attackLayer);
            float length = Mathf.Max(0.01f, GetClipLength(currentModelState));

            // ★ 夹到 [0,1]：死亡是 ClampForever，播完后 normalizedTime 会 >1；
            //   若取小数部分会"绕回开头"，让已经倒地的敌人瞬移回原点。
            float t = Mathf.Clamp01(info.normalizedTime);
            return t * length;
        }

        /// <summary>把动画原本的转身重放回模型（只改 Y 轴、绝对角度、不累积）。</summary>
        void ApplyRootYaw()
        {
            if (modelAnimator == null || !modelHomeSaved) return;

            // ★ 2026-12-08：敌人和主角用同一套动作、同一套公式
            //   yaw = 曲线值 + baseYaw
            //   主角把这两个量合在一起写进 body 的 Y 轴（覆盖式，见 ApplyStateYaw），
            //   敌人这边基准 baseYaw 已经由 modelHolder 提供，所以这里只写曲线值。
            var curve = GetRootYawCurve(currentModelState);

            if (curve == null || curve.length == 0)
            {
                // 没有曲线的过渡状态（Recover / Stagger 等）：平滑回到基准朝向
                modelAnimator.transform.localRotation = Quaternion.RotateTowards(
                    modelAnimator.transform.localRotation, modelHomeLocalRot, 360f * Time.deltaTime);
                return;
            }

            // 状态与 Animator 不一致时（切换刚登记还没生效）按动作起点取值，曲线首帧为 0
            AnimatorStateInfo cur = modelAnimator.GetCurrentAnimatorStateInfo(0);
            bool stateMatches = cur.shortNameHash == Animator.StringToHash(currentModelState);
            float t = stateMatches ? GetCurrentStateTime() : 0f;

            float yaw = curve.Evaluate(t);
            Vector3 baseEuler = modelHomeLocalRot.eulerAngles;
            modelAnimator.transform.localRotation = Quaternion.Euler(baseEuler.x, baseEuler.y + yaw, baseEuler.z);
        }

        /// <summary>把动画原本的位移重放回模型（相对原位、首尾归零、不累积）。</summary>
        void ApplyRootMove()
        {
            if (modelAnimator == null || !modelHomeSaved) return;
            int idx = IndexOfStateCurve(stateRootMoveX);

            if (idx < 0)
            {
                // ★ 没有曲线：平滑回原位，避免停在动作中途的位移上（会越打越远）
                modelAnimator.transform.localPosition = Vector3.MoveTowards(
                    modelAnimator.transform.localPosition, modelHomeLocalPos, 3f * Time.deltaTime);
                return;
            }

            float t = GetCurrentStateTime();
            Vector3 offset = new Vector3(
                SampleCurve(stateRootMoveX, idx, t),
                SampleCurve(stateRootMoveY, idx, t),
                SampleCurve(stateRootMoveZ, idx, t));

            modelAnimator.transform.localPosition = modelHomeLocalPos + offset;
        }

        void LateUpdate()
        {
            // 拼刀扭身：必须放在动画求值之后，叠加到刚写好的姿势上
            ApplyTorsoTwist();

            // 受击形变：同样在动画求值之后，只改 localScale，和上面的扭身互不干扰
            ApplySquash();

            // ★ 烘焙重放（制作人 2026-12-07）：敌人已关根运动，
            //   动画原本靠根旋转/根位移做出的"转身 + 踏步"用曲线重放回来。
            //   只转不累积、位移首尾归零，所以不会像根运动那样把敌人推远。
            ApplyRootYaw();
            ApplyRootMove();

            // 攻击首帧：Root Motion 会把片段自带的初始根旋转一次性叠到模型上，
            // 表现为"一开播 Y 轴突然离开 0"。这里把它抹平，后续旋转照常累积。
            if (zeroModelYawOnNextFrame && modelAnimator != null)
            {
                float y = modelAnimator.transform.localEulerAngles.y;
                if (y > 180f) y -= 360f;
                if (Mathf.Abs(y) > 0.01f)
                {
                    modelAnimator.transform.localRotation = Quaternion.identity;
                    zeroModelYawOnNextFrame = false;
                }
            }

            // 打断后的平滑归位：位置和旋转在 homeBlendTime 内插值回初始值，
            // 比原来瞬切少了一次"咔"的跳变。
            if (homeBlending && modelAnimator != null && modelHomeSaved)
            {
                homeBlendT += Time.deltaTime / Mathf.Max(0.01f, homeBlendTime);
                float t = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(homeBlendT));
                modelAnimator.transform.localPosition = Vector3.Lerp(homeStartPos, modelHomeLocalPos, t);
                modelAnimator.transform.localRotation = Quaternion.Slerp(homeStartRot, modelHomeLocalRot, t);
                if (homeBlendT >= 1f) homeBlending = false;
            }
            else
            {
                // 旋身攻击：动作照常播（根旋转负责整体转身），但把整体旋转和位移都锁住，
                // 表现就是"人在原地做完整的挥砍动作，不会转走"。
                if (lockRotationNow && modelAnimator != null && modelHomeSaved)
                {
                    modelAnimator.transform.localRotation = modelHomeLocalRot;
                }
                if (lockPositionNow && modelAnimator != null && modelHomeSaved)
                {
                    modelAnimator.transform.localPosition = modelHomeLocalPos;
                }
            }
        }

        void ApplyTint()
        {
            if (bodyRenderers == null) return;

            // 防御式：万一 Awake 的执行顺序被打断，这里补齐
            if (mpb == null) mpb = new MaterialPropertyBlock();

            float gray = staggerPose * 0.75f;
            // ★ 倍率渐变：hitFlash 1→0 时 boost 从 hitFlashBoost 平滑回落到 1。
            //   _BaseColor 是【乘算因子】，最终颜色 = 贴图 × _BaseColor；
            //   材质本身的 _BaseColor 就是 (1,1,1)，设成 Color.white 等于没变 ——
            //   所以必须用倍率把它乘到大于 1，靠过曝冲成白，这才是卡通材质下唯一有效的做法。
            float boost = Mathf.Lerp(1f, hitFlashBoost, Mathf.Clamp01(hitFlash));
            for (int i = 0; i < bodyRenderers.Length; i++)
            {
                Renderer r = bodyRenderers[i];
                if (r == null) continue;

                Color baseColor = (baseColors != null && i < baseColors.Length) ? baseColors[i] : Color.white;
                // 先按 staggerPose 灰化，再统一乘上闪白倍率
                Color final = Color.Lerp(baseColor, new Color(0.36f, 0.38f, 0.42f), gray);
                final = new Color(final.r * boost, final.g * boost, final.b * boost, 1f);

                r.GetPropertyBlock(mpb);
                // ★ 2026-12-08：颜色属性名两个管线的 shader 不一样 ——
                //   Standard / URP-Lit 用 "_Color"，ASP/Character 等卡通材质用 "_BaseColor"。
                //   两个都写；shader 里没有的那个属性，MaterialPropertyBlock 会安静忽略，
                //   不像 material.SetColor 那样报错。
                mpb.SetColor("_Color", final);
                mpb.SetColor("_BaseColor", final);
                r.SetPropertyBlock(mpb);
            }

            if (weaponRenderers != null)
            {
                Color weaponColor = Color.Lerp(weaponIdleColor, weaponHotColor, weaponHeat);
                for (int i = 0; i < weaponRenderers.Length; i++)
                {
                    Renderer r = weaponRenderers[i];
                    if (r == null) continue;
                    r.GetPropertyBlock(mpb);
                    mpb.SetColor("_Color", weaponColor);
                    mpb.SetColor("_BaseColor", weaponColor);
                    mpb.SetColor("_EmissionColor", weaponColor * (0.6f + weaponHeat * 2.4f));
                    r.SetPropertyBlock(mpb);
                }
            }
        }
    }
}
