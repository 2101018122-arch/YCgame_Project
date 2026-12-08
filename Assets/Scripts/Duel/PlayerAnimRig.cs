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
        [Tooltip("左砍 / 右砍")]
        public string attackStateL = "SlashL";
        public string attackStateR = "SlashR";

        [Tooltip("左防御 / 右防御")]
        public string guardStateL = "GuardL";
        public string guardStateR = "GuardR";

        [Tooltip("防御受击（挡下攻击时的反应）")]
        public string guardHitStateL = "GuardHitL";
        public string guardHitStateR = "GuardHitR";

        [Tooltip("闪避动作（左 / 右）")]
        public string dodgeStateL = "DodgeL";
        public string dodgeStateR = "DodgeR";

        [Tooltip("连砍两刀（第一刀判定前再出攻击牌时切这个）")]
        public string comboStateL = "ComboL";
        public string comboStateR = "ComboR";

        [Tooltip("三联砍（第二刀判定前再出攻击牌时切这个）")]
        public string tripleStateL = "TripleL";
        public string tripleStateR = "TripleR";

        [Tooltip("死亡（输掉时播放，播完停住不再切状态）")]
        public string deathState = "Death";

        [Header("片段时长表（由构建器写入，片段名都是 mixamo.com 无法按名查）")]
        public string[] stateNames = new string[0];
        public float[] stateLengths = new float[0];

        /// <summary>
        /// 每个状态"根旋转带来的朝向变化"（度，按片段进度采样，首尾为 0）。
        /// 因为主角关掉了 Animator 的 Apply Root Motion（避免下沉/漂移累积），
        /// 动画原本靠根旋转做的转身就丢了；这里把它单独烘焙成曲线、
        /// 运行时按片段进度施加到身体朝向（只转不位移、绝对角度不累积）。
        /// </summary>
        public AnimationCurve[] stateRootYaw = new AnimationCurve[0];

        /// <summary>
        /// 每个状态"根位移"的三轴曲线（米，相对片段第一帧的偏移，首尾为 0）。
        /// 片段里本来就有 RootT 位移数据（受击约 16cm），但 applyRootMotion 关掉后
        /// Unity 会把它丢弃。用这套曲线把"位移出去再归位"演出来，且不会累积。
        /// 只对受击类状态生效（连砍/三联的前冲仍按原地处理）。
        /// </summary>
        public AnimationCurve[] stateRootMoveX = new AnimationCurve[0];
        public AnimationCurve[] stateRootMoveY = new AnimationCurve[0];
        public AnimationCurve[] stateRootMoveZ = new AnimationCurve[0];

        /// <summary>
        /// 每个片段自己的"基准朝向"（t=0 时的 RootQ 偏航角）。
        /// 动作是各自从不同朝向导出的（实测：SlashR=+37°、SlashL=-37°、HitR=-39°…），
        /// 模型本体又被整体转了 baseYaw(45°)。两者一减就是这个动作需要补的角度差：
        /// 右攻击刚好≈0（所以它一直是对的），左向动作差约 80°。
        /// 转身和位移都要按这个差修正，否则只有"刚好对上"的那个动作表现正常。
        /// </summary>
        public float[] stateBaseYaw = new float[0];

        /// <summary>
        /// 哪些状态要套用"片段基准朝向补正"。
        /// 默认全 false —— 因为已经有一批动作是正确的（右攻击 / 左防御 / 左格挡 / 左右闪避），
        /// 全局套用会把它们改坏。要修哪个动作，就把对应状态勾上。
        /// </summary>
        public bool[] stateApplyBaseYawFix = new bool[0];

        [Tooltip("模型根节点（朝向修正作用在它身上）")]
        public Transform modelRoot;

        [Tooltip("构建器给模型设的基准朝向（度）")]
        public float baseYaw = 45f;

        [Tooltip("身体（Animator 所在节点）的基准偏航（度）。场景里给 PlayerBody 设的 localRotY 填这里，" +
                 "否则 Play 时会被 LateUpdate 的朝向逻辑覆盖成动画值/回正到 0")]
        public float bodyBaseYaw = 0f;

        [Header("根运动限位")]
        [Tooltip("钉死主角的轴：位置和朝向都不让根运动带走。★ 默认关闭：钉住位置会连高度一起钉死，动画想跃起时腿就会折叠")]
        public bool pinBodyInPlace = false;
        [Tooltip("动画根运动会让身体挪开；离原位超过这个距离就开始往回拉（未钉死时生效）")]
        public float maxDrift = 0.25f;
        [Tooltip("轻微超距时的拉回速度（米/秒）")]
        public float driftReturnSpeed = 0.4f;
        [Tooltip("被推远（超过 2 倍 maxDrift）时的快速拉回速度（米/秒）")]
        public float hardReturnSpeed = 3f;
        [Tooltip("待机时把动作累积的转体缓慢拉回基准（度/秒），0 = 不拉回")]
        public float returnYawSpeed = 90f;

        [Header("动作过渡（切段不硬切，避免抽帧感）")]
        [Tooltip("回到待机的淡入时间（秒）")]
        public float blendToIdle = 0.3f;
        [Tooltip("进入攻击/防御动作的淡入时间（秒）")]
        public float blendToAction = 0.2f;
        [Tooltip("进入受击/防御受击的淡入时间（秒），要快")]
        public float blendToHit = 0.1f;
        [Tooltip("死亡的淡入时间（秒）")]
        public float blendToDeath = 0.2f;

        Vector3 homeLocalPosition;
        [Tooltip("模型原点位置（构建器写入；不要靠 Start 抓，那时可能已被动画改过）")]
        public Vector3 bodyHomeLocalPosition;
        bool dead;
        string currentState;
        float actionEndTime;
        float idleRestartTime;

        void Start()
        {
            if (animator == null) animator = GetComponent<Animator>();
            if (animator == null) animator = GetComponentInChildren<Animator>();

            if (modelRoot != null) homeLocalPosition = modelRoot.localPosition;
            // 构建器已写入 exact 原位；没写（全零）时才退回当前值
            if (bodyHomeLocalPosition == Vector3.zero && animator != null)
                bodyHomeLocalPosition = animator.transform.localPosition;

            // 控制器/avatar 是编辑期挂的，不 Rebind 的话 Animator.Play 无效
            if (animator != null)
            {
                animator.Rebind();
                animator.Update(0f);
            }

            PlayIdle(true);
        }

        /// <summary>当前是否在播攻击（攻击动作不允许被受击打断）。</summary>
        public bool IsAttacking()
        {
            if (currentState == idleState || string.IsNullOrEmpty(currentState)) return false;
            // 连砍/三联也算"攻击中"：被打断会让角色停在半截姿势上，而且已经排好的判定还会照常落地
            return currentState == attackStateL || currentState == attackStateR || IsComboState();
        }

        [Tooltip("刀光残影（出牌时通知它，用来计算连打速度）")]
        public SwordTrail swordTrail;

        [Tooltip("网格刀光驱动（同样吃连打节奏）")]
        public 刀光驱动 meshTrail;

        [Tooltip("闪避残影状态机（播 DodgeL/DodgeR 时触发）")]
        public DodgeAfterimageMachine afterimage;

        /// <summary>当前是否在播受击。</summary>
        bool IsHitState()
        {
            if (string.IsNullOrEmpty(currentState)) return false;
            return currentState == hitStateL || currentState == hitStateR;
        }

        /// <summary>回到待机并开始循环。</summary>
        public void PlayIdle(bool force)
        {
            if (animator == null) return;
            if (dead) return;
            if (!force && currentState == idleState) return;

            animator.CrossFadeInFixedTime(idleState, Mathf.Max(0.01f, blendToIdle), 0, 0f);
            currentState = idleState;
            actionEndTime = 0f;
            idleRestartTime = Time.time + Mathf.Max(0.1f, GetClipLength(idleState));
        }

        /// <summary>主角被击中：按受击方向播对应动画，播完自动回待机。
        /// 攻击动作播到一半时**不打断**（旋身斩被打断会让角色停在旋转中途、甚至跑离原位）。</summary>
        public void PlayHit(char dir)
        {
            if (animator == null) return;
            if (dead) return;
            if (IsAttacking()) return;   // 出招中不打断，伤害照常结算

            string state = (dir == 'L') ? hitStateL : hitStateR;
            if (string.IsNullOrEmpty(state)) return;
            animator.CrossFadeInFixedTime(state, Mathf.Max(0.01f, blendToHit), 0, 0f);
            currentState = state;
            actionEndTime = Time.time + Mathf.Max(0.1f, GetClipLength(state));
        }

        /// <summary>是否正处在防御动作里（防御状态是循环播放的，会一直"举着"）。</summary>
        public bool IsGuarding()
        {
            return currentState == guardStateL || currentState == guardStateR;
        }

        /// <summary>
        /// 防御受击：格挡成功（挡下这一刀）时播的"被砸到架势里"的反应。
        /// 破防 / 没防住走 PlayHit（普通受击），这里只负责"防住了"。</summary>
        public void PlayGuardImpact(char dir)
        {
            if (animator == null) return;
            if (dead) return;

            string state = (dir == 'L') ? guardHitStateR : guardHitStateL;   // 防御动画左右对调
            if (string.IsNullOrEmpty(state)) state = (dir == 'L') ? guardStateR : guardStateL;
            if (string.IsNullOrEmpty(state)) return;

            animator.CrossFadeInFixedTime(state, Mathf.Max(0.01f, blendToHit), 0, 0f);
            currentState = state;
            actionEndTime = Time.time + Mathf.Max(0.1f, GetClipLength(state));
        }

        /// <summary>出牌动作：攻击播挥砍、格挡播防御，播完自动回待机。</summary>
        public void PlayAction(CardKind kind, char dir)
        {
            if (animator == null) return;
            if (dead) return;

            string state;
            if (kind == CardKind.Guard) state = (dir == 'L') ? guardStateR : guardStateL;   // 防御动画左右对调（制作人 2026-12-06）
            else if (kind == CardKind.Dodge) state = (dir == 'L') ? dodgeStateL : dodgeStateR;
            else { char d = ResolveDir(dir); state = (d == 'L') ? attackStateL : attackStateR; }

            if (string.IsNullOrEmpty(state)) return;

            // ★ 每次出招都从原点、零朝向重新开始：
            //   上一刀没播完时的根运动残留会被带进新动作，连打几张牌人就"乱串"。
            ResetBodyToHome();

            // ★ 2026-12-08 制作人定：攻击硬切，不要融合期。
            //   融合期内 Animator 仍报旧状态、姿势是两个片段的插值，和 currentState 对不上。
            //   防御 / 闪避保留原来的平滑过渡（blendToAction），避免插剑动作变生硬。
            if (kind == CardKind.Attack)
                animator.Play(state, 0, 0f);
            else
                animator.CrossFadeInFixedTime(state, Mathf.Max(0.01f, blendToAction), 0, 0f);
            currentState = state;
            actionEndTime = Time.time + Mathf.Max(0.1f, GetClipLength(state));

            // 通知残影系统"又出牌了"：连打越快，刀光残留越久
            if (swordTrail == null) swordTrail = GetComponentInChildren<SwordTrail>(true);
            if (swordTrail != null) swordTrail.NotifyCardPlayed();

            // 新的网格刀光系统同样吃"连打节奏"
            if (meshTrail == null) meshTrail = GetComponentInChildren<刀光驱动>(true);
            if (meshTrail != null) meshTrail.NotifyCardPlayed();

            // ★ 2026-12-09 闪避残影：只有 Dodge 才触发状态机
            if (kind == CardKind.Dodge)
            {
                if (afterimage == null) afterimage = GetComponentInChildren<DodgeAfterimageMachine>(true);
                if (afterimage != null) afterimage.BeginDodge();
            }
            else
            {
                // 出别的牌 = 闪避被打断，收掉残影生成
                if (afterimage != null && afterimage.IsActive) afterimage.EndDodge();
            }
        }

        /// <summary>
        /// 连砍两刀：第一刀判定落地前又出了一张攻击牌，就从这里切到「连砍两刀」动画。
        /// 方向由**第一刀**决定（先左斩 → 左连砍），和第二次按的键无关。
        /// startSeconds：从连砍动画的第几秒接上（保留第一刀已播的进度，不回到起手）。
        /// </summary>
        public void PlayCombo(char firstDir, float startSeconds = 0f)
        {
            if (animator == null) return;
            if (dead) return;

            char comboDir = ResolveDir(firstDir);
            string state = (comboDir == 'L') ? comboStateL : comboStateR;
            if (string.IsNullOrEmpty(state)) state = (comboDir == 'L') ? attackStateL : attackStateR;
            if (string.IsNullOrEmpty(state)) return;

            float length = Mathf.Max(0.1f, GetClipLength(state));
            float offset = Mathf.Clamp(startSeconds, 0f, Mathf.Max(0f, length - 0.05f));
            // ★ 这里绝对不能 ResetBodyToHome()：
            //   连砍是从"第一刀挥到一半"接过来的，身体此刻已经转到某个角度，
            //   把朝向清零会让角色瞬间转头（表现就是"人物方向在乱动"）。
            //   改为记下接缝朝向，下一帧把跳变量补回去。
            MarkYawSeam();
            // ★ 2026-12-08 硬切（制作人要求）：第 1 刀判定完成后普通攻击应当立刻被打断，
            //   不能用平滑过渡——融合期间单刀还在播、并和连砍的转身轨迹插值，会出现额外转动。
            //   同一片段内重接（三联→三联）仍用 0.06s 短融合，几乎无感。
            // ★★ Animator.Play 的第 3 参是归一化时间(0~1)，必须除以片段长度（CrossFade 才是秒）
            if (currentState == state)
                animator.CrossFadeInFixedTime(state, 0.06f, 0, offset);
            else
                animator.Play(state, 0, offset / length);
            currentState = state;
            actionEndTime = Time.time + Mathf.Max(0.1f, length - offset);

            if (swordTrail == null) swordTrail = GetComponentInChildren<SwordTrail>(true);
            if (swordTrail != null) swordTrail.NotifyCardPlayed();
        }

        /// <summary>
        /// 三联砍：第二刀判定前又出了一张攻击牌，就从这里切到「三联砍」动画。
        /// 方向仍按**第一刀**决定；startSeconds 用来从对应进度接上（不回到起手）。
        /// </summary>
        public void PlayTriple(char firstDir, float startSeconds = 0f)
        {
            if (animator == null) return;
            if (dead) return;

            char tripleDir = ResolveDir(firstDir);
            string state = (tripleDir == 'L') ? tripleStateL : tripleStateR;
            if (string.IsNullOrEmpty(state)) state = (tripleDir == 'L') ? comboStateL : comboStateR;
            if (string.IsNullOrEmpty(state)) return;

            PlayTripleOn(state, startSeconds);
        }

        /// <summary>
        /// 直接指定播哪一个三联片段（不按方向选）。
        /// 用途：实验「右三联的第三段借用左三联的第三段」这类跨方向拼接。
        /// </summary>
        public void PlayTripleOn(string state, float startSeconds)
        {
            if (animator == null) return;
            if (dead) return;
            if (string.IsNullOrEmpty(state)) return;

            float length = Mathf.Max(0.1f, GetClipLength(state));
            float offset = Mathf.Clamp(startSeconds, 0f, Mathf.Max(0f, length - 0.05f));
            // ★ 不归零朝向，用接缝补偿抵消切换瞬间的转向
            MarkYawSeam();
            // ★ 2026-12-08 硬切（制作人要求）：第 1 刀判定完成后普通攻击应当立刻被打断，
            //   不能用平滑过渡——0.15s 融合期间 SlashR 还在播、并和 TripleR 的转身轨迹插值，
            //   视觉上就是一记"被强行赋予"的额外转动。同片段内重接仍用短融合。
            // ★★ 注意参数语义差异：CrossFadeInFixedTime 的第 4 参是「秒」，
            //    而 Animator.Play 的第 3 参是「归一化时间(0~1)」——必须除以片段长度！
            if (currentState == state)
                animator.CrossFadeInFixedTime(state, 0.06f, 0, offset);
            else
                animator.Play(state, 0, offset / length);
            currentState = state;
            actionEndTime = Time.time + Mathf.Max(0.1f, length - offset);

            if (swordTrail == null) swordTrail = GetComponentInChildren<SwordTrail>(true);
            if (swordTrail != null) swordTrail.NotifyCardPlayed();
        }

        /// <summary>
        /// 把身体高度重新对齐到基准（只动 Y，不动横向和朝向）。
        /// 注意：现在已经关闭 Animator 的 Apply Root Motion，根运动不再改变人物位置，
        /// 所以这个方法只在特殊情况下（临时重新打开根运动调试）才需要用。
        /// </summary>
        void RebaselineVertical()
        {
            if (animator == null) return;
            Vector3 p = animator.transform.localPosition;
            p.y = bodyHomeLocalPosition.y;
            animator.transform.localPosition = p;
        }

        void ResetBodyToHome()
        {
            if (animator == null) return;
            Transform body = animator.transform;
            body.localPosition = bodyHomeLocalPosition;
            body.localRotation = Quaternion.identity;
            // 新一刀从头开始：接缝标记清掉（朝向已经被重置成 0）
            yawSeamPending = false;
            comboYawMaxAbs = 0f;
            groundRefValid = false;
        }

        /// <summary>
        /// 自动贴地：量出最低的那只脚离地多少，把整个身体反向平移。
        /// 用"相减当前误差"而不是"慢慢挪"，因为动画器每帧都会用片段里的根位移
        /// 覆盖身体位置，慢速限位会被直接顶掉（这就是之前限高压不住悬空的原因）。
        /// </summary>
        void ApplyFootGrounding(Transform body)
        {
            if (!autoGroundFeet) return;
            if (footBones == null || footBones.Length == 0) CacheFootBones();

            float lowest = float.MaxValue;
            bool any = false;
            for (int i = 0; i < footBones.Length; i++)
            {
                if (footBones[i] == null) continue;
                float y = footBones[i].position.y;
                if (y < lowest) { lowest = y; any = true; }
            }
            if (!any) return;

            // 基准高度：只在待机时校准一次（避免用挥砍的腾空姿势当基准）
            if (!groundRefValid)
            {
                if (currentState != idleState) return;
                groundRefY = lowest;
                groundRefValid = true;
                return;
            }

            float error = lowest - groundRefY - groundLift;   // >0 脚离地
            if (Mathf.Abs(error) < 0.004f) return;

            // ★ 直接把这个误差整个消掉（而不是"限速慢慢靠近"）：
            //   动画器每帧都会用片段里的根位移把身体位置写成绝对值，
            //   限速修正会被下一帧直接顶掉，永远追不上——这就是之前限高失效的原因。
            Vector3 p = body.localPosition;
            float step = Mathf.Min(Mathf.Abs(error), Mathf.Max(0.5f, groundFollowSpeed) * Time.deltaTime);
            if (step < Mathf.Abs(error) - 0.0001f)
            {
                // 误差很大时允许一帧内全部消掉（腾空 40cm 这种），避免看起来还在飘
                if (Mathf.Abs(error) > 0.06f) step = Mathf.Abs(error);
            }
            p.y -= Mathf.Sign(error) * step;
            body.localPosition = p;
        }

        void CacheFootBones()
        {
            string[] names = new string[] { "mixamorig:LeftToeBase", "mixamorig:RightToeBase",
                                            "mixamorig:LeftFoot", "mixamorig:RightFoot" };
            var list = new System.Collections.Generic.List<Transform>();
            foreach (var n in names)
            {
                foreach (Transform c in GetComponentsInChildren<Transform>(true))
                    if (c.name == n) { list.Add(c); break; }
            }
            footBones = list.ToArray();
        }

        // ---- 连砍/三联接上时的朝向接缝补偿 ----
        // 两段动画的根旋转累积量对不上，直接接上会看到角色瞬间转头（"方向乱动"）。
        // 做法：切换前记下当前朝向，下一帧量出实际跳了多少度，一次性把它反着抵消掉。
        // ★ 只抵消一次就够：抵消后的朝向会被写进 localRotation，
        //   之后根运动是"乘"上去的，偏移自然保留，不能再每帧叠加（否则会越转越快）。
        bool yawSeamPending;
        float yawAtSeam;

        // 调试记录：连砍/三联期间身体 yaw 相对 0° 的最大偏离（验证"方向乱动"是否还在）
        float comboYawMaxAbs;
        public float DebugComboYawMax { get { return comboYawMaxAbs; } }

        /// <summary>开发者菜单勾了"动作左右互换"时，把方向翻一下（只影响动画选择）。</summary>
        char ResolveDir(char dir)
        {
            if (!DevCheats.SwapAttackSides) return dir;
            return dir == 'L' ? 'R' : 'L';
        }

        [Tooltip("连砍/三联期间允许往前压的最大距离（米）。片段自带近 1m 的根位移，全放行会冲出决斗距离")]
        public float comboMaxAdvance = 0.20f;

        [Tooltip("★ 完全自由：关掉一切位移与朝向修正（接缝补偿、朝向回正、待机回正、位移限位），用来复现旧 bug")]
        public bool fullyFree = false;

        [Tooltip("★ 横向位移限制总开关：关掉后角色的根运动位移完全不限制（完全跟着动画走，可能跑出战场）")]
        public bool limitHorizontalDrift = true;

        [Tooltip("跨片段切换（单刀→连砍、连砍→三联）的融合时间（秒）。越长越平滑，但腿部插值越糊")]
        public float crossClipBlend = 0.15f;

        [Tooltip("自动贴地（默认关闭）。制作人确认：限制模型高度会让腿折叠、脚翘起，所以默认不限制，让片段自己决定升降")]
        public bool autoGroundFeet = false;
        [Tooltip("自动贴地的跟随速度（米/秒）。太小会跟不上，太大会抖")]
        public float groundFollowSpeed = 8f;
        [Tooltip("脚底与地面的额外微调（米），正 = 整体抬高")]
        public float groundLift = 0f;

        Transform[] footBones;
        float groundRefY;
        bool groundRefValid;

        [Tooltip("连砍/三联/受击时，把朝向快速拉回正前方（面向敌人）的速度，度/秒。0 = 不拉")]
        public float facingReturnSpeed = 1440f;

        /// <summary>
        /// 这些状态下把朝向拉回正前方。
        /// 只针对**连砍/三联**：它们是从单刀中途接上的，接缝会把那一刻的朝向固定住。
        /// 受击/格挡受击是"从头播到尾"的片段，根旋转会自己回到 0，不能强行扳正
        /// （扳正会盖掉挨打时自然的转身/踉跄，看起来像瞬间转头）。
        /// </summary>
        bool ShouldHomeFacing()
        {
            return IsComboState();
        }

        void HomeFacing()
        {
            if (facingReturnSpeed <= 0f) return;
            if (animator == null) return;

            Transform body = animator.transform;
            Vector3 e = body.localEulerAngles;
            // ★ 基准是 bodyBaseYaw（场景里 PlayerBody 的偏航），不是 0
            float off = Mathf.DeltaAngle(bodyBaseYaw, e.y);
            if (Mathf.Abs(off) <= 0.5f) return;

            float step = Mathf.Min(Mathf.Abs(off), facingReturnSpeed * Time.deltaTime);
            body.localRotation = Quaternion.Euler(e.x, e.y - Mathf.Sign(off) * step, e.z);
        }

        void MarkYawSeam()
        {
            if (animator == null) return;
            yawAtSeam = animator.transform.localEulerAngles.y;
            yawSeamPending = true;
        }

        void ApplyYawSeam()
        {
            if (animator == null || !yawSeamPending) return;
            yawSeamPending = false;

            Transform body = animator.transform;
            float jump = Mathf.DeltaAngle(yawAtSeam, body.localEulerAngles.y);
            if (Mathf.Abs(jump) > 0.01f)
                body.localRotation = body.localRotation * Quaternion.Euler(0f, -jump, 0f);
        }

        /// <summary>顿帧（hit stop）时调用：动画被冻了 N 秒，把"播完回待机"的计时同步顺延，招式不会被吃掉。</summary>
        public void ExtendActionBy(float seconds)
        {
            actionEndTime += seconds;
            idleRestartTime += seconds;
        }

        /// <summary>输掉时：停掉一切动画，播死亡动作，然后保持最后一帧。</summary>
        public void PlayDeath()
        {
            if (animator == null) return;
            if (string.IsNullOrEmpty(deathState)) return;

            dead = true;
            ResetBodyToHome();
            animator.CrossFadeInFixedTime(deathState, Mathf.Max(0.01f, blendToDeath), 0, 0f);
            currentState = deathState;
            actionEndTime = 0f;      // 不自动回待机
            idleRestartTime = 0f;
        }

        /// <summary>重新开始一局：解除死亡锁定并回待机。</summary>
        public void Revive()
        {
            dead = false;
            currentState = null;
            ResetBodyToHome();
            PlayIdle(true);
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

        /// <summary>公开版的片段长度查询（连砍换算进度要用）。</summary>
        public float GetStateLength(string stateName)
        {
            return GetClipLength(stateName);
        }

        /// <summary>当前动作自带的基准朝向差（片段 t=0 朝向 - 模型基准朝向）。</summary>
        float GetStateYawRoll()
        {
            if (stateBaseYaw == null || stateNames == null || string.IsNullOrEmpty(currentState)) return 0f;
            int count = Mathf.Min(stateNames.Length, stateBaseYaw.Length);
            for (int i = 0; i < count; i++)
            {
                if (stateNames[i] != currentState) continue;
                // 只有明确勾选的才补正，默认不动（保护已经正确的动作）
                if (stateApplyBaseYawFix == null || i >= stateApplyBaseYawFix.Length || !stateApplyBaseYawFix[i])
                    return 0f;
                return Mathf.DeltaAngle(baseYaw, stateBaseYaw[i]);
            }
            return 0f;
        }

        /// <summary>
        /// 这些状态要重放根位移。
        /// 制作人 2026-12-07：从"只受击"放开到**全部状态**——
        /// 动画里本来就有身体位移（单刀 19cm、连击 12cm、受击 5cm），
        /// 之前只给受击施加，攻击看起来就"原地不动"。
        /// </summary>
        bool IsHitLikeState()
        {
            return true;
        }

        int IndexOfStateCurve(AnimationCurve[] curves)
        {
            if (curves == null || stateNames == null || string.IsNullOrEmpty(currentState)) return -1;
            int count = Mathf.Min(stateNames.Length, curves.Length);
            for (int i = 0; i < count; i++)
                if (stateNames[i] == currentState) return i;
            return -1;
        }

        static float SampleMoveCurve(AnimationCurve[] curves, int idx, float t)
        {
            if (curves == null || idx < 0 || idx >= curves.Length) return 0f;
            var c = curves[idx];
            if (c == null || c.length == 0) return 0f;
            return c.Evaluate(t);
        }

        /// <summary>
        /// 把受击动画里"位移出去再归位"重放回身体位置。
        /// 曲线首尾为 0，所以打完一定回原位，连续挨打也不会越退越远。
        /// </summary>
        void ApplyRootMove(Transform body)
        {
            if (body == null) return;

            // ★ 不在受击状态时：平滑回原位。
            //   否则受击被打断（或状态提前结束）会把中途的偏移永久留下，人越打越偏。
            if (!IsHitLikeState())
            {
                Vector3 cur = body.localPosition;
                Vector3 target = bodyHomeLocalPosition;
                if ((cur - target).sqrMagnitude > 0.000001f)
                    body.localPosition = Vector3.MoveTowards(cur, target, 3f * Time.deltaTime);
                return;
            }

            int idx = IndexOfStateCurve(stateRootMoveX);
            if (idx < 0) return;

            float t = GetCurrentStateTime();
            Vector3 offset = new Vector3(
                SampleMoveCurve(stateRootMoveX, idx, t),
                SampleMoveCurve(stateRootMoveY, idx, t),
                SampleMoveCurve(stateRootMoveZ, idx, t));

            // ★ 抵消模型朝向修正（baseYaw）带来的旋转。
            //   模型为了"视觉朝向正确"整体转了 baseYaw（本工程 45°），
            //   而片段里的根位移是模型原始空间的——直接写进父空间会让位移方向跟着偏 baseYaw。
            //   这里先转回来，位移才会沿角色"视觉上的正左右"走。
            if (Mathf.Abs(baseYaw) > 0.01f)
                offset = Quaternion.Euler(0f, -baseYaw, 0f) * offset;

            // ★ 再补上这个动作自己的基准朝向差（和转身用的是同一个角度）
            float roll = GetStateYawRoll();
            if (Mathf.Abs(roll) > 0.01f)
                offset = Quaternion.Euler(0f, roll, 0f) * offset;

            // ★ 2026-12-08：这里**不要**再按 body 的 localRotY 去补旋转。
            //   实测确认：Transform.localPosition 是相对父物体的坐标，不受自身旋转影响
            //   （把 localPosition 设成 (1,0,0)，子物体就朝父空间的 +X 走，跟 body 转多少度无关）。
            //   之前误以为会被带动、加了一次反向旋转，反而把位移方向额外拧偏了 ~39°。
            //   现在位移严格等于烘焙曲线，方向由 Blender 里 Armature 的 Z 轴决定
            //   （死亡动画用 Z=0 导出后，位移水平角 7.8°，基本就是正前方）。
            body.localPosition = bodyHomeLocalPosition + offset;
        }

        /// <summary>
        /// 按当前状态的转身曲线重放 body 的 Y 轴朝向（曲线值 + 片段基准差 + bodyBaseYaw）。
        /// 死亡也走这条，所以曲线用 closeLoop=false 烘焙时末帧会停在倒地朝向，不会弹回。
        /// </summary>
        void ApplyStateYaw(Transform body)
        {
            if (body == null) return;
            AnimationCurve rootYaw = GetRootYawCurve(currentState);
            if (rootYaw == null || rootYaw.length == 0) return;

            // currentState 与 Animator 实际状态不一致时（切换刚登记还没生效）按动作起点取值，
            // 曲线首帧是 0，最终就停在 bodyBaseYaw 上，不会歪到莫名其妙的角度。
            AnimatorStateInfo cur = animator.GetCurrentAnimatorStateInfo(0);
            bool stateMatches = cur.shortNameHash == Animator.StringToHash(currentState);
            float t = stateMatches ? GetCurrentStateTime() : 0f;

            float yaw = rootYaw.Evaluate(t) + GetStateYawRoll() + bodyBaseYaw;
            Vector3 e = body.localEulerAngles;
            body.localRotation = Quaternion.Euler(e.x, yaw, e.z);
        }

        /// <summary>取某状态的"根旋转朝向曲线"；没有就返回 null。</summary>
        AnimationCurve GetRootYawCurve(string stateName)
        {
            if (string.IsNullOrEmpty(stateName)) return null;
            if (stateRootYaw == null || stateNames == null) return null;
            int count = Mathf.Min(stateNames.Length, stateRootYaw.Length);
            for (int i = 0; i < count; i++)
                if (stateNames[i] == stateName) return stateRootYaw[i];
            return null;
        }

        /// <summary>
        /// 当前动作已经播了多少秒（跟着动画自己的时间走，顿帧期间会停住）。
        /// 连砍切换时用它算出"该从连砍动画的哪一秒接上"。
        /// </summary>
        public float GetCurrentStateTime()
        {
            if (animator == null || string.IsNullOrEmpty(currentState)) return 0f;

            // ★ 必须校验 Animator 的实际状态和 currentState 是同一个。
            //   原来这里直接拿 GetCurrentAnimatorStateInfo(0).normalizedTime 去乘 currentState 的片段长度，
            //   一旦两者错位（例如 Update 里刚 CrossFade 到 Idle、currentState 已改但 Animator 还报旧状态，
            //   或者反过来），算出来的时间就是两个不相干数值的乘积，
            //   转身曲线会按这个错误时间取值 → 身体歪到一个莫名其妙的角度。
            AnimatorStateInfo info = animator.GetCurrentAnimatorStateInfo(0);
            if (info.shortNameHash != Animator.StringToHash(currentState))
                return 0f;   // 状态还没真正切过去：本帧按"动作起点"处理，不要拿别的片段进度

            float length = Mathf.Max(0.01f, GetClipLength(currentState));
            return Mathf.Clamp01(info.normalizedTime) * length;
        }

        void Update()
        {
            if (animator == null) return;
            if (dead) return;   // 死亡后一切状态切换都停掉

            // 受击等动作播完 → 回待机
            if (currentState != idleState)
            {
                if (actionEndTime > 0f && Time.time >= actionEndTime)
                {
                    // ★ 2026-12-09 闪避动作播完：通知残影状态机停止采样、进入淡出
                    if (afterimage != null && afterimage.IsActive) afterimage.EndDodge();
                    PlayIdle(false);
                }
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

            Transform body = animator != null ? animator.transform : null;
            if (body == null) return;

            // ★ 死亡：仍要重放转身和位移曲线（2026-12-08）
            //   本工程 applyRootMotion = false，动画自己的根位移/根旋转不会作用到 Transform 上；
            //   以前这里直接 return，结果就是尸体永远待在原点、也不会真的转过去。
            //   现在死亡分支只跳过"限位/回正"这些约束，姿态与位移照常按烘焙曲线重放。
            if (dead)
            {
                // ★ 顺序很关键：先定朝向，再算位移。
                //   ApplyRootMove 要用 body 当前帧的 localRotY 去抵消旋转，
                //   如果先算位移再改朝向，读到的是上一帧的角度，补偿永远差一拍。
                ApplyStateYaw(body);
                ApplyRootMove(body);
                return;
            }

            // ★ 钉死主角的轴：位置和朝向都不让根运动带走。
            //   摄像机挂在头骨上，身体一动镜头就跟着晃——钉住之后镜头只跟头部动画，不再被整体位移/转身拖走。
            if (pinBodyInPlace)
            {
                // 位置钉死：根运动不能把身体推走（否则镜头会跟着飘、被打几下就跑出战场）
                body.localPosition = bodyHomeLocalPosition;

                // ★ 朝向交给根运动：旋身斩要真的转起来。
                //   只保留 Y 轴，防止根运动里的 X/Z 歪斜慢慢累积把角色转歪。
                //   叠加 bodyBaseYaw：场景里给 PlayerBody 设的基准偏航（例如 40°）。
                Vector3 e = body.localEulerAngles;
                float yaw = e.y - bodyBaseYaw;
                body.localRotation = Quaternion.Euler(0f, bodyBaseYaw + yaw, 0f);

                // 待机时把动作累积的转体缓慢拉回基准朝向
                if (returnYawSpeed > 0f && currentState == idleState)
                {
                    float yawOffset = Mathf.DeltaAngle(bodyBaseYaw, yaw);
                    if (Mathf.Abs(yawOffset) > 0.3f)
                    {
                        float step = Mathf.Min(Mathf.Abs(yawOffset), returnYawSpeed * Time.deltaTime);
                        body.localRotation = Quaternion.Euler(0f, yaw - Mathf.Sign(yawOffset) * step, 0f);
                    }
                }
                return;
            }

            // ★ 横向位移限制（可用 limitHorizontalDrift 整体关掉，看动画原本的位移）
            bool inCombo = IsComboState();
            if (!fullyFree && limitHorizontalDrift)
            {
                Vector3 p = body.localPosition;
                Vector2 flat = new Vector2(p.x - bodyHomeLocalPosition.x, p.z - bodyHomeLocalPosition.z);
                float dist = flat.magnitude;
                float limit = inCombo ? Mathf.Max(0.01f, comboMaxAdvance) : maxDrift;
                bool changed = false;

                // ★ 受击动画自带"换脚后退一步"，不钉住的话每挨一刀就往后退，越打越远
                if (!inCombo && IsHitState())
                {
                    p.x = bodyHomeLocalPosition.x;
                    p.z = bodyHomeLocalPosition.z;
                    changed = true;
                }
                else if (dist > limit)
                {
                    Vector2 target = flat.normalized * limit;
                    // 超得越多拉得越快：只是待机摇晃就慢慢拉，被推远了就快速拽回来
                    float speed = dist > limit * 2f ? hardReturnSpeed : driftReturnSpeed;
                    p.x = Mathf.MoveTowards(p.x, bodyHomeLocalPosition.x + target.x, speed * Time.deltaTime);
                    p.z = Mathf.MoveTowards(p.z, bodyHomeLocalPosition.z + target.y, speed * Time.deltaTime);
                    changed = true;
                }

                if (changed) body.localPosition = p;
            }

            // ★ 先把朝向定下来，再重放位移。
            //   ApplyRootMove 要读 body 当前帧的 localRotY 来抵消旋转对位移的影响，
            //   顺序反了就会用到上一帧的角度，位移方向跟不上朝向（表现为斜着滑）。
            ApplyStateYaw(body);

            // ★ 受击类状态：把片段里的根位移（被打退/换脚）重放出来
            ApplyRootMove(body);

            // ★ 自动贴地：按"最低的那只脚"把整个人抬到脚踩地。
            //   为什么需要：部分片段（三联第3刀、右二连第2刀等）是跳跃/蜷腿姿势，
            //   脚尖离地 40~50cm，第三人称下看就是"人飘在空中、脚翘起来"。
            //   这里逐帧把身体高度对齐到最低脚骨，保证任何片段都不会悬空。
            ApplyFootGrounding(body);

            // 待机时把动作累积的转体缓慢拉回基准朝向（死亡后保持倒地姿态，不再拉）
            // ★ 待机回正：永远生效（不受 fullyFree 影响）。
            //   原因：单刀旋身斩带根旋转，若在旋转中途被受击/连段打断，
            //   累积的角度永远不会自己回来——连续战斗下来角色会"被一股力缓慢转走"。
            //   这里在待机时把它慢慢拉回正前方，是唯一能清掉残留旋转的地方。
            if (returnYawSpeed > 0f && !dead && currentState == idleState)
            {
                Vector3 e = body.localEulerAngles;
                // ★ 基准是 bodyBaseYaw（场景里给 PlayerBody 设的偏航），不是 0
                float yawOffset = Mathf.DeltaAngle(bodyBaseYaw, e.y);
                if (Mathf.Abs(yawOffset) > 0.3f)
                {
                    float step = Mathf.Min(Mathf.Abs(yawOffset), returnYawSpeed * Time.deltaTime);
                    body.localRotation = Quaternion.Euler(e.x, e.y - Mathf.Sign(yawOffset) * step, e.z);
                }
            }

            // ★ 完全自由：朝向相关的修正可以整体关掉，用来复现"人物方向乱动"的原始表现
            if (!fullyFree)
            {
                // ★ 连砍/三联接上时的朝向接缝补偿（放在最后，覆盖上面所有朝向写入）
                ApplyYawSeam();

                // ★ 连段/受击期间把朝向拉回正前方（面向敌人）。
                //   单刀是旋身斩，接缝会把"接上那一刻的朝向"固定下来（可能已经 147°），
                //   不拉回来的话连段期间就是背对敌人，而且角度随按键时机变化。
                if (ShouldHomeFacing()) HomeFacing();
            }
            else
            {
                yawSeamPending = false;   // 自由模式下不攒接缝补偿，避免关掉时突然补一刀
            }

            // ★ 朝向曲线已在上面 ApplyRootMove 之前应用过（见「先把朝向定下来」那段）。
            //   这里不再重复调用，避免同一帧里朝向被写两次、顺序又反过来。

            // 调试记录：连段期间 yaw 最大偏离
            if (IsComboState())
            {
                float absYaw = Mathf.Abs(Mathf.DeltaAngle(0f, body.localEulerAngles.y));
                if (absYaw > comboYawMaxAbs) comboYawMaxAbs = absYaw;
            }
        }

        bool IsComboState()
        {
            return currentState == comboStateL || currentState == comboStateR
                || currentState == tripleStateL || currentState == tripleStateR;
        }
    }
}
