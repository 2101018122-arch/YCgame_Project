using System.Collections.Generic;
using UnityEngine;

namespace Duel
{
    /// <summary>
    /// 《少女千机变》3D 竖切版战斗核心：1 名敌人（王城守卫）× 3 张基础牌。
    /// 规则与数值逐条对应 m0/game.js 的 press() / parry() / update()。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class DuelGame : MonoBehaviour
    {
        [Header("视图引用（由场景构建器赋值）")]
        public EnemyRig enemyRig;
        public PlayerAnimRig armsRig;   // 全身模型的动画驱动（Humanoid 重定向敌人动画）
        public PlayerHeadCamera headCamera;   // 受击时镜头甩动
        public CardHandView cardHand;
        public DuelHud hud;
        public DuelFx fx;
        public DuelAudio audio;
        public Transform viewCamera;

        [Tooltip("相机位置由 PlayerHeadCamera 接管时勾上，避免两边同时写位置")]
        public bool externalCameraControl;

        [Header("顿帧（hit stop）")]
        [Tooltip("轻档：伤害 ≤ lowDamageCap 用这个（毫秒）")]
        public float hitStopLightMs = 125f;
        [Tooltip("中档：伤害在中间段用这个（毫秒）")]
        public float hitStopMediumMs = 150f;
        [Tooltip("重档：伤害 ≥ highDamageMin 用这个（毫秒）")]
        public float hitStopHeavyMs = 175f;
        [Tooltip("伤害小于等于多少算轻（含 0 伤害的完美格挡/普通格挡/对拼平手）")]
        public float lowDamageCap = 8f;
        [Tooltip("伤害大于等于多少算重")]
        public float highDamageMin = 20f;

        [Header("敌人受击反应")]
        [Tooltip("敌人被打中时，先让它把攻击动画多播多久（毫秒）再冻帧；0 = 按下立刻冻住当前动作")]
        public float maxEnemyReactionDelayMs = 0f;

        [Header("主角攻击判定时机")]
        [Tooltip("左斩：从出招到剑尖接近敌人（结算伤害）的延迟秒数。2026-12-09 定为 430ms")]
        public float playerContactTimeL = 0.430f;
        [Tooltip("右斩：从出招到剑尖接近敌人（结算伤害）的延迟秒数。制作人 2026-12-06 定为 470ms")]
        public float playerContactTimeR = 0.465f;
        [Tooltip("主角攻击命中时，主角自己的挥砍动画是否也顿帧（命中瞬间双方一起定住）")]
        public bool playerAttackFreezesSelf = true;

        [Header("连砍 / 三联砍")]
        [Tooltip("连砍两刀：两个判定时刻（秒，从连砍动画开始算）。实测剑尖速度峰值")]
        public float comboContact1L = 0.42f;
        public float comboContact2L = 0.875f;
        public float comboContact1R = 0.50f;
        public float comboContact2R = 0.820f;
        [Tooltip("右三联的第三段是否借用「左三联的第三段」动画收尾。默认关闭：左右三连都是同版本的 z-40 动作，" +
                 "各自播自己的片段；开启会让右三联第三刀串成左三联的动画")]
        public bool useLeftTailForRightTriple = false;

        [Tooltip("连砍第二刀的伤害倍率")]
        public float comboSecondHitMultiplier = 1.2f;

        [Tooltip("三联砍：三个判定时刻（秒，从三联砍动画开始算）。实测剑尖速度峰值")]
        public float tripleContact1L = 0.44f;
        public float tripleContact2L = 0.900f;
        public float tripleContact3L = 1.370f;
        public float tripleContact1R = 0.52f;
        public float tripleContact2R = 0.820f;
        public float tripleContact3R = 1.310f;
        [Tooltip("三联砍第三刀的伤害倍率")]
        public float comboThirdHitMultiplier = 1.5f;

        /// <summary>
        /// 【开发者】一键连击：直接按指定刀数打一套，不消耗手牌、不走敌人闪避判定。
        /// hits=2 → 连砍两刀；hits=3 → 三联砍。伤害一律按"斩击牌 + 未破防"折算。
        /// </summary>
        public void DevForceCombo(char dir, int hits)
        {
            if (Phase != RunPhase.Fight) return;

            hits = Mathf.Clamp(hits, 1, 3);

            // 清掉上一套还没结算的刀，避免叠加
            pendingPlayerHits.Clear();
            swingTargetHits = hits;
            swingDeliveredHits = 0;
            firstSwingDir = dir;

            bool exposed = State == EnemyState.Stagger || State == EnemyState.Recover;
            int baseDmg = exposed ? DuelData.Slash.Damage : DuelData.JsRound(DuelData.Slash.Damage * 0.5f);

            swingHitDamage[1] = baseDmg;
            swingHitCrit[1] = exposed;
            swingHitDir[1] = dir;
            swingHitDamage[2] = Mathf.Max(1, DuelData.JsRound(baseDmg * comboSecondHitMultiplier));
            swingHitCrit[2] = exposed;
            swingHitDir[2] = dir;
            swingHitDamage[3] = Mathf.Max(1, DuelData.JsRound(baseDmg * comboThirdHitMultiplier));
            swingHitCrit[3] = exposed;
            swingHitDir[3] = dir;

            // 第 1 刀照常延迟到剑尖接近敌人
            SchedulePlayerHit(baseDmg, exposed, dir);
            if (armsRig != null) armsRig.PlayAction(CardKind.Attack, dir);

            Banner("调试：" + (hits == 3 ? "三联砍" : "连砍") + (dir == 'L' ? "（左）" : "（右）"));
        }

        /// <summary>某个方向实际生效的判定延迟（秒）：开发者菜单开了覆盖就用覆盖值。</summary>
        public float GetPlayerContactTime(char dir)
        {
            float overrideValue = dir == 'L' ? DevCheats.PlayerContactOverrideL : DevCheats.PlayerContactOverrideR;
            if (overrideValue >= 0f) return overrideValue;
            return dir == 'L' ? playerContactTimeL : playerContactTimeR;
        }

        // ---------------- 只读状态（视图每帧读取） ----------------
        public RunPhase Phase { get; private set; }
        public EnemyState State { get; private set; }
        public float StateT { get; private set; }
        public float WindupMs { get; private set; }
        public char AttackDir { get; private set; }
        public bool Answered { get; private set; }

        // ---- 防御架势（按下防御后持续有效的防御判定）----
        bool guardStanceActive;
        float guardStanceUntilGameMs;
        float guardStanceHardUntilGameMs;   // 保险上限，防止状态卡死导致永久免疫
        char guardStanceDir;
        CardDef guardStanceCard;
        /// <summary>当前是否处于防御架势（面板/调试用）。</summary>
        public bool GuardStanceActive { get { return guardStanceActive; } }

        public int PlayerHp { get; private set; }
        public int PlayerHpMax { get { return DuelData.PlayerHpMax; } }
        public int EnemyHp { get; private set; }
        public int EnemyHpMax { get { return DuelData.EnemyHp; } }

        public float StaminaValue { get; private set; }
        public int StaminaMax { get { return DuelData.StaminaMax; } }

        public CardDef CurrentCard { get; private set; }
        public CardDef NextCard { get; private set; }
        public CardDef ThirdCard { get; private set; }

        public float GameTime { get; private set; }
        public float GameScale { get; private set; }
        public string BannerText { get; private set; }
        public float BannerAlpha { get; private set; }
        public float WhiteFlash { get; private set; }
        public float ShakeAmount { get; private set; }

        /// <summary>
        /// 触发一次镜头反馈。
        /// ★ 2026-12-09：ShakeAmount 保留（其它系统可能读它），
        ///   实际镜头表现由 PlayerHeadCamera 里两个【独立】系统负责：
        ///     CameraShake（位移震动）+ CameraRollTilt（Roll 轴倾斜）。
        ///   两者各有开关，可以只留其中一个。
        /// </summary>
        /// <summary>
        /// 触发震动（只震 + FOV 同源缩放，不倾斜）。
        /// ★ 2026-12-09：倾斜有独立的触发时机（只有扣血/格挡成功/拼刀成功），
        ///   所以这里不能调 TriggerImpact（那会把倾斜一起带上 = 打中敌人也倾斜）。
        ///   FOV 缩放按制作人要求与震动同源 —— 震动在哪触发，FOV 就在哪触发。
        /// </summary>
        void Shake(float strength)
        {
            if (strength > ShakeAmount) ShakeAmount = strength;
            if (headCamera != null) headCamera.TriggerShakeAndFov(strength);
        }

        /// <summary>
        /// 只触发 Roll 倾斜（不叠加震动）。
        /// ★ 2026-12-09 制作人定的触发时机，只有三种：
        ///     · 主角扣血
        ///     · 格挡成功（含完美格挡/普通格挡，破防不算）
        ///     · 拼刀成功（同方向对拼且没被压制）
        ///   打中敌人【不】触发。
        /// dir 是受击方向：'L' → 向左倒，'R' → 向右倒。
        /// </summary>
        void TiltHit(float strength, char dir)
        {
            if (headCamera == null) return;
            headCamera.TriggerRollTilt(strength, dir == 'L' ? -1f : 1f);
        }

        public int StatsPerfect { get; private set; }
        public int StatsWrong { get; private set; }
        public int StatsWhiff { get; private set; }
        public int StatsMissed { get; private set; }
        public int StatsTaken { get; private set; }
        public int StatsDealt { get; private set; }
        public int StatsBestStagger { get; private set; }
        public int StatsCombo { get; private set; }   // 连砍两刀触发次数
        public int StatsTriple { get; private set; }  // 三联砍触发次数

        // ---------------- 内部 ----------------
        readonly List<string> drawPile = new List<string>();
        readonly List<string> discardPile = new List<string>();
        System.Random rng = new System.Random(20261205);

        float staminaFloat;
        float hitAtGameMs;
        float stunUntilGameMs;
        bool dodgedThisWindup;
        bool tradedThisWindup;     // 相杀：这一刀双方已互吃伤害，敌人继续播完、不再重复结算

        // 相杀第二段：敌人的刀砍到主角的时刻（到点才让玩家吃伤害 + 再冻一次帧）
        bool pendingTradeHitActive;
        float pendingTradeHitAtUnscaled;
        float staggerMs;
        float hitstopEndUnscaled;
        bool hitStopActive;
        bool hitStopFreezePlayer = true;   // 本次顿帧（hit stop）是否也冻主角
        float playerSpeedBefore = 1f;
        float enemySpeedBefore = 1f;

        // ---- 主角攻击判定延迟 ----
        // 主角出招后不立刻结算，等剑尖接近敌人（playerContactTimeL/R 秒后）才 DamageEnemy + 顿帧。
        // ★ 用队列而不是单例：连砍两刀会在同一次挥砍里排进两个判定点。
        struct PendingPlayerHit
        {
            public float AtUnscaled;
            public int Damage;
            public bool Crit;
            public char Dir;
            public bool FreezeBoth;
            public bool PlayHitAnim;
            public int Stage;          // 1=第一刀 2=连砍第二刀 3=三联第三刀
            public DamageKind Kind;    // 伤害飘字类型（决定颜色）
        }
        readonly List<PendingPlayerHit> pendingPlayerHits = new List<PendingPlayerHit>();
        char firstSwingDir;            // 本次挥砍第一刀的方向（连砍/三联动画按它选左右）
        int swingTargetHits;           // ★ 本次挥砍"想要打几刀"（1~3）：按键一次加一
        int swingDeliveredHits;        // 本次挥砍已经落地几刀
        readonly int[] swingHitDamage = new int[4];   // 下标 1~3：每刀的伤害
        readonly bool[] swingHitCrit = new bool[4];
        readonly char[] swingHitDir = new char[4];

        /// <summary>这一刀还没打完（还有判定没落地，或正准备换下一段动画）。</summary>
        bool SwingInProgress
        {
            get { return pendingPlayerHits.Count > 0 || swingTargetHits > swingDeliveredHits; }
        }

        // ---- 敌人受击反应延迟 ----
        // 敌人被打中时不立刻播受击，而是让它把攻击动画再播一小段（最多 maxEnemyReactionDelayMs），
        // 到"刀锋接触"的时刻冻帧（冻在攻击姿势上），冻帧结束才播受击动画。
        bool enemyReactionPending;
        float enemyReactionAtUnscaled;
        int pendingEnemyDamage;
        bool pendingEnemyCrit;
        char pendingEnemyDir;
        int pendingEnemyStagger;
        float pendingStopSeconds;
        DamageKind pendingEnemyKind = DamageKind.Normal;   // 飘字类型（拼刀走 Clash）

        [Header("伤害飘字")]
        [Tooltip("飘字生成高度（敌人脚底往上多少米）")]
        public float damageNumberHeight = 1.25f;

        [Tooltip("伤害飘字系统（独立系统，自己的 Canvas）")]
        public DamageNumbers damageNumbers;

        [Header("血液特效（命中敌人时触发）")]
        [Tooltip("血液系统（独立物体，挂在场景里）")]
        public BloodFx bloodFx;

        [Tooltip("判定帧之后延迟多久才播血液（秒）。用于避开顿帧，默认 0.15 = 顿帧时长")]
        public float bloodSpawnDelay = 0.15f;

        // 冻帧结束后才播的受击动画
        bool pendingEnemyHitAnim;
        float pendingEnemyHitAnimAtUnscaled;
        bool pendingHitAnimCrit;
        char pendingHitAnimDir;
        float bannerUntilUnscaled;
        bool flashShown;
        int sequence;
        Vector3 cameraBaseLocalPosition;

        void Start()
        {
            if (viewCamera != null)
            {
                cameraBaseLocalPosition = viewCamera.localPosition;
            }

            ResetRun();
        }

        void Update()
        {
            float dtReal = Time.deltaTime;
            bool frozen = Time.unscaledTime < hitstopEndUnscaled;

            // ★ 2026-12-09 血液延迟播放：顿帧期间也照常按真实时间推进
            TickPendingBlood();

            // ---- 相杀第二段：敌人的刀砍到主角的时刻，才让玩家吃伤害 + 再冻一次帧 ----
            if (pendingTradeHitActive && Time.unscaledTime >= pendingTradeHitAtUnscaled)
            {
                pendingTradeHitActive = false;
                if (Phase == RunPhase.Fight)
                {
                    HurtPlayer(DuelData.EnemyPower, AttackDir);
                    HitStop(HitStopSecondsForDamage(DuelData.EnemyPower));
                    frozen = Time.unscaledTime < hitstopEndUnscaled;
                }
            }

            // ---- 主角攻击判定延迟：剑尖接近敌人时才结算伤害 + 顿帧 ----
            if (pendingPlayerHits.Count > 0)
            {
                for (int i = pendingPlayerHits.Count - 1; i >= 0; i--)
                {
                    if (Time.unscaledTime < pendingPlayerHits[i].AtUnscaled) continue;

                    PendingPlayerHit hit = pendingPlayerHits[i];
                    pendingPlayerHits.RemoveAt(i);
                    if (Phase != RunPhase.Fight) continue;

                    // ★ 敌人受击方向按刀序交替：
                    //   第一刀按玩家出牌方向（按左 → 左受击），第二刀反向（左二连第二刀 → 右受击），
                    //   第三刀再转回来。连砍是回撩/反手，从另一侧砍进去，受击动作跟着反才自然。
                    char enemyHitDir = (hit.Stage % 2 == 0)
                        ? (hit.Dir == 'L' ? 'R' : 'L')
                        : hit.Dir;

                    DamageEnemy(hit.Damage, hit.Crit, enemyHitDir, hit.PlayHitAnim, hit.Kind);
                    // ★ 命中顿帧：默认双方一起冻（playerAttackFreezesSelf），
                    //   只冻敌人时主角的挥砍会继续播完，第一人称下看不出"停"。
                    if (hit.FreezeBoth || playerAttackFreezesSelf)
                        HitStop(HitStopSecondsForDamage(hit.Damage));
                    else
                        HitStopEnemy(HitStopSecondsForDamage(hit.Damage));
                    frozen = Time.unscaledTime < hitstopEndUnscaled;

                    // 记下这一刀已经落地（用来决定顿帧结束后要不要换下一段动画）
                    if (hit.Stage > swingDeliveredHits) swingDeliveredHits = hit.Stage;
                }
            }

            // ---- 刀全部落地、也没有后续：本次挥砍结束，清空连击状态 ----
            if (pendingPlayerHits.Count == 0 && swingTargetHits <= swingDeliveredHits)
            {
                swingTargetHits = 0;
                swingDeliveredHits = 0;
            }

            // ---- 敌人受击反应：到点就冻帧，冻帧结束才播受击 ----
            if (enemyReactionPending && Time.unscaledTime >= enemyReactionAtUnscaled)
            {
                enemyReactionPending = false;
                ResolveEnemyReaction();
                frozen = Time.unscaledTime < hitstopEndUnscaled;
            }

            // ---- 冻帧结束：这才播敌人受击 ----
            if (pendingEnemyHitAnim && Time.unscaledTime >= pendingEnemyHitAnimAtUnscaled)
            {
                pendingEnemyHitAnim = false;
                // OnParried 会切回待机姿势，必须等冻帧结束、真正要播受击时才调用，
                // 否则会把"冻在挥砍姿势上"这件事破坏掉
                if (enemyRig != null) enemyRig.OnParried(pendingEnemyStagger);
                if (enemyRig != null) enemyRig.OnHit(pendingHitAnimCrit, pendingHitAnimDir);
                if (fx != null) fx.EnemyHit(pendingHitAnimCrit);
                if (audio != null) audio.PlayEnemyHit(pendingHitAnimCrit);
            }

            if (frozen)
            {
                // 每帧重申冻结：EnemyRig 在别处会自己改 animator.speed，
                // 不重新压 0 的话敌人动画会被它的状态机顶掉
                if (hitStopFreezePlayer && armsRig != null && armsRig.animator != null) armsRig.animator.speed = 0f;
                if (enemyRig != null)
                {
                    enemyRig.animationFrozen = true;
                    if (enemyRig.modelAnimator != null) enemyRig.modelAnimator.speed = 0f;
                }
            }
            else if (hitStopActive)
            {
                hitStopActive = false;
                hitStopFreezePlayer = true;
                if (armsRig != null && armsRig.animator != null) armsRig.animator.speed = playerSpeedBefore;
                if (enemyRig != null)
                {
                    enemyRig.animationFrozen = false;
                    if (enemyRig.modelAnimator != null) enemyRig.modelAnimator.speed = enemySpeedBefore;
                }

                // ★ 连砍 / 三联就在这里切动作：顿帧刚结束的瞬间，观众刚看完"定格"，
                //   这时从对应片段的对应进度接上，几乎察觉不到换了动作。
                // ★ 必须要求"当前没有排队的刀"：否则只要中间夹进第二个顿帧
                //   （被打中、相杀、卡顿导致连续两段冻结），
                //   swingDeliveredHits 还没涨，就会把同一刀重复排进队列 →
                //   一刀打出两三次伤害，俗称"三联砍打出四五下"。
                if (pendingPlayerHits.Count == 0 && swingTargetHits > swingDeliveredHits)
                {
                    // 临时诊断：确认切入时机与"实际传进去的" startSeconds
                    if (Duel.DevCheats.LogComboTiming)
                    {
                        bool lft = firstSwingDir == 'L';
                        float p1 = GetPlayerContactTime(firstSwingDir);
                        float start;
                        string kind;
                        if (swingTargetHits == 2)
                        {
                            kind = "单刀→二连";
                            start = p1;
                        }
                        else if (swingDeliveredHits == 1)
                        {
                            kind = "单刀→二连(三连第1段)";
                            start = p1;
                        }
                        else
                        {
                            kind = "二连→三连";
                            start = lft ? comboContact2L : comboContact2R;
                        }
                        Debug.Log("[连段时序] 顿帧结束 → 切入 " + kind + " dir=" + firstSwingDir +
                                  " startSeconds=" + (start * 1000f).ToString("F0") + "ms" +
                                  " delivered=" + swingDeliveredHits + "/" + swingTargetHits +
                                  " t=" + Time.unscaledTime.ToString("F3"));
                    }
                    AdvanceSwingToNextSection();
                }
            }

            // ★ 顿帧（hit stop）只冻动画，游戏逻辑不再跳过：
            //   敌人状态机、输入、体力回复、飞出的牌全部照常运行
            if (Phase == RunPhase.Fight)
            {
                float scale = TargetScale();
                GameScale = scale;
                float dtGame = dtReal * 1000f * scale;
                GameTime += dtGame;

                // 原作：体力按真实时间回复
                if (DevCheats.InfiniteStamina) staminaFloat = DuelData.StaminaMax;
                else staminaFloat = Mathf.Min(DuelData.StaminaMax, staminaFloat + DuelData.StaminaRegenPerSec * dtReal);
                StaminaValue = staminaFloat;

                StateT += dtGame;
                TickEnemy();
            }
            else
            {
                GameScale = 1f;
            }

            HandleInput();

            float bannerLife = bannerUntilUnscaled - Time.unscaledTime;
            BannerAlpha = Mathf.Clamp01(bannerLife / 0.35f);
        }

        void LateUpdate()
        {
            float t = Time.deltaTime;
            ShakeAmount *= Mathf.Pow(0.86f, t * 60f);
            WhiteFlash = Mathf.Max(0f, WhiteFlash - t / 0.32f);

            // ★ 2026-12-09：镜头抖动统一由 PlayerHeadCamera 的两套系统负责
            //   （CameraShake 位移震动 + CameraRollTilt 倾斜）。这里不再写 viewCamera.localPosition ——
            //   原来这里和 PlayerHeadCamera 各抖一次，等于叠了两层随机噪声。
            if (viewCamera != null && !externalCameraControl && headCamera == null)
            {
                // 兜底：没有 PlayerHeadCamera 的场景（比如旧测试场景）才退回随机抖动
                Vector3 jitter = Random.insideUnitSphere * (ShakeAmount * 0.0016f);
                viewCamera.localPosition = cameraBaseLocalPosition + jitter;
            }
        }

        // ---------------- 敌人状态机 ----------------
        /// <summary>
        /// 顿帧（hit stop）：判定命中的瞬间只把"角色动画"停一下（animator.speed = 0），砸出打击感。
        /// 游戏逻辑、物理（飞出的牌）、输入、体力回复全部照常运行。
        /// 用 unscaledTime 计时；连续触发取"更晚的结束时间"。
        /// </summary>
        void HitStop(float seconds)
        {
            HitStopInternal(seconds, true);
        }

        /// <summary>
        /// 只冻敌人的顿帧（hit stop）：主角攻击命中时用。
        /// 打击感体现在"敌人被打住"上，主角自己的挥砍继续播完，不卡。
        /// </summary>
        void HitStopEnemy(float seconds)
        {
            HitStopInternal(seconds, false);
        }

        void HitStopInternal(float seconds, bool freezePlayer)
        {
            if (seconds <= 0f) return;

            // 只有"真的还在冻结中"才算延长；上一次已过期（哪怕 Update 还没清理）就当作全新一次，
            // 否则会沿用上一次的 hitStopFreezePlayer，出现"只想冻敌人却把主角也冻了"。
            bool extending = hitStopActive && Time.unscaledTime < hitstopEndUnscaled;

            if (!extending)
            {
                hitStopActive = true;
                hitStopFreezePlayer = freezePlayer;   // 本次是否连主角一起冻

                // 记住当前速度用于恢复；读到 0 说明是上一次冻结的残留，退回 1
                playerSpeedBefore = (armsRig != null && armsRig.animator != null && armsRig.animator.speed > 0.01f)
                    ? armsRig.animator.speed : 1f;
                enemySpeedBefore = (enemyRig != null && enemyRig.modelAnimator != null && enemyRig.modelAnimator.speed > 0.01f)
                    ? enemyRig.modelAnimator.speed : 1f;

                // 动作计时顺延，别让招式被"吃掉"这零点几秒
                if (armsRig != null && freezePlayer) armsRig.ExtendActionBy(seconds);
                if (enemyRig != null) enemyRig.ExtendActionBy(seconds);
            }
            else if (freezePlayer)
            {
                // 已在冻结中：只能从"只冻敌人"升级为"双方都冻"，不能降级
                hitStopFreezePlayer = true;
            }

            // 顿帧时长按"游戏时间"算：慢放时动画慢了 N 倍，冻结的真实时长也要跟着放大 N 倍，
            // 这样看到的时间比例和正常速度下完全一致（否则慢放时顿帧会显得过长）
            float realSeconds = ToRealSeconds(seconds);
            float before = Mathf.Max(hitstopEndUnscaled, Time.unscaledTime);
            float after = Mathf.Max(before, Time.unscaledTime + realSeconds);
            hitstopEndUnscaled = after;

            // ★ 冻结期间动画停住（animator.speed = 0），但 unscaledTime 照走。
            //   所有排队的判定/反应时刻必须一起往后推，否则会出现
            //   "动作还没到位、判定就响了"——连砍第二刀提前触发就是这么来的。
            ShiftPendingDeadlines(after - before);
        }

        /// <summary>
        /// 把排队中的一切"真实时间"截止点往后推 delta 秒。
        /// 顿帧冻结了动画，但这些计时器走的是 unscaledTime，不推就会在冻结期间继续倒数。
        /// </summary>
        void ShiftPendingDeadlines(float delta)
        {
            if (delta <= 0.0001f) return;

            for (int i = 0; i < pendingPlayerHits.Count; i++)
            {
                PendingPlayerHit h = pendingPlayerHits[i];
                h.AtUnscaled += delta;
                pendingPlayerHits[i] = h;
            }

            if (enemyReactionPending) enemyReactionAtUnscaled += delta;
            if (pendingEnemyHitAnim) pendingEnemyHitAnimAtUnscaled += delta;
            if (pendingTradeHitActive) pendingTradeHitAtUnscaled += delta;
        }

        /// <summary>
        /// 延迟敌人的受击反应：先让它把攻击动画继续播 delaySeconds，
        /// 到点后冻帧（冻在攻击姿势上），冻帧结束才播受击动画。
        /// </summary>
        void ScheduleEnemyReaction(int damage, bool crit, char dir, int stagger, float delaySeconds, float stopSeconds,
            DamageKind kind = DamageKind.Normal)
        {
            pendingEnemyDamage = damage;
            pendingEnemyCrit = crit;
            pendingEnemyKind = kind;
            pendingEnemyDir = dir;
            pendingEnemyStagger = stagger;
            pendingStopSeconds = stopSeconds;

            if (delaySeconds <= 0f)
            {
                // 不延迟：按下就冻住当前动作
                ResolveEnemyReaction();
                return;
            }

            enemyReactionPending = true;
            enemyReactionAtUnscaled = Time.unscaledTime + ToRealSeconds(delaySeconds);
        }

        /// <summary>
        /// 延迟主角攻击的结算：出招后先让挥砍动画播到"剑尖接近敌人"，
        /// 到点才 DamageEnemy + 顿帧。timeOffset 用来把连砍的第二刀排到更晚。
        /// </summary>
        /// <summary>
        /// <summary>
        /// 本次挥砍再多要一刀（第一刀判定落地前，出攻击牌左右都算）。
        /// 只记账，不打断当前挥砍；等这一刀落地、顿帧结束再偷偷换动作。
        /// 第一刀前连按两下 → 目标 3 刀（直接三联）；按一下 → 目标 2 刀（连砍）。
        /// </summary>
        void AddSwingHit(CardDef card, char dir)
        {
            int stage = Mathf.Clamp(swingTargetHits + 1, 1, 3);
            swingTargetHits = stage;

            bool exposed = State == EnemyState.Stagger || State == EnemyState.Recover;
            int baseDmg = exposed ? card.Damage : DuelData.JsRound(card.Damage * 0.5f);
            float mul = stage == 2 ? comboSecondHitMultiplier : comboThirdHitMultiplier;
            swingHitDamage[stage] = Mathf.Max(1, DuelData.JsRound(baseDmg * mul));
            swingHitCrit[stage] = exposed;
            swingHitDir[stage] = dir;
        }

        /// <summary>
        /// 某一刀的顿帧刚结束：如果本次挥砍还想要更多刀，就在这里无缝换下一段动画。
        ///  已打 1 刀、想要 2 刀 → 接连砍动画（从第 1 个判定点）
        ///  已打 1 刀、想要 3 刀 → 接三联动画（从第 1 个判定点）
        ///  已打 2 刀、想要 3 刀 → 接三联动画（从第 2 个判定点）
        /// </summary>
        void AdvanceSwingToNextSection()
        {
            // ★ 双保险：已经有刀在排队就不要再排一次。
            //   这个函数只在顿帧结束时被调用，而顿帧可能由别的事情触发
            //   （被敌人打中、相杀、掉帧卡顿），不拦的话同一刀会被排进队列 2~3 次。
            if (pendingPlayerHits.Count > 0) return;

            bool left = firstSwingDir == 'L';
            int delivered = swingDeliveredHits;
            int target = swingTargetHits;

            if (target == 2 && delivered == 1)
            {
                // ★ 播放起点用「第 1 刀的实际判定时刻」，不是二连配置里的 comboContact1。
                //   第 1 刀播的是普通攻击（SlashL/SlashR），它的判定落在 playerContactTimeX；
                //   顿帧结束后从这一刻切入二连动画，两条曲线的时间轴才对得上。
                float p1 = GetPlayerContactTime(firstSwingDir);
                float c2 = left ? comboContact2L : comboContact2R;
                if (armsRig != null) armsRig.PlayCombo(firstSwingDir, p1);
                EnqueuePlayerHitAt(swingHitDamage[2], swingHitCrit[2], swingHitDir[2], Mathf.Max(0.05f, c2 - p1), 2);
                Banner("连砍");
                StatsCombo++;
                return;
            }

            if (target >= 3)
            {
                // ★ 2026-12-08 三段拼接（制作人定）：三连击 = 单刀 + 二连 + 三连 三段串起来
                //   第1刀 Slash → 第2刀 Combo → 第3刀 Triple
                //   切入点一律用「上一刀的实际判定时刻」，让两段时间轴严格接上：
                //     Slash 播到 p1 (470ms, playerContactTimeR) 判定 → Combo 从 470ms 起播
                //     Combo 播到 cc2(820ms, comboContact2R)     判定 → Triple 从 820ms 起播
                //     Triple 播到 tc3(1310ms, tripleContact3R)  判定 → 收尾
                float p1 = GetPlayerContactTime(firstSwingDir);
                float cc2 = left ? comboContact2L : comboContact2R;   // 二连的第2刀 = 三连的接入时刻
                float tc3 = left ? tripleContact3L : tripleContact3R; // 三连的第3刀

                if (delivered == 1)
                {
                    // 第1刀打完 → 接「二连」片段，从第1刀判定时刻开始
                    if (armsRig != null) armsRig.PlayCombo(firstSwingDir, p1);
                    EnqueuePlayerHitAt(swingHitDamage[2], swingHitCrit[2], swingHitDir[2], Mathf.Max(0.05f, cc2 - p1), 2);
                    Banner("三联砍");
                }
                else if (delivered == 2)
                {
                    // 第2刀打完 → 接「三连」片段，从第2刀的实际判定时刻 cc2 开始（不是 tc2）
                    if (armsRig != null) armsRig.PlayTriple(firstSwingDir, cc2);
                    EnqueuePlayerHitAt(swingHitDamage[3], swingHitCrit[3], swingHitDir[3],
                        Mathf.Max(0.05f, tc3 - cc2), 3);
                    Banner("三联砍");
                    StatsTriple++;
                }
            }
        }

        void EnqueuePlayerHitAt(int damage, bool crit, char dir, float atSeconds, int stage = 1)
        {
            pendingPlayerHits.Add(new PendingPlayerHit
            {
                AtUnscaled = Time.unscaledTime + ToRealSeconds(
                    Mathf.Max(0f, atSeconds)),
                Damage = damage,
                Crit = crit,
                Dir = dir,
                FreezeBoth = false,
                PlayHitAnim = true,
                Stage = stage,
                // ★ crit 在这套判定里等于"敌人处于破防/僵直状态" → 黄色；否则白色
                Kind = crit ? DamageKind.Exposed : DamageKind.Normal
            });
        }

        void SchedulePlayerHit(int damage, bool crit, char dir, bool freezeBoth = false, bool playHitAnim = true,
            float extraDelay = 0f)
        {
            float delay = GetPlayerContactTime(dir) + Mathf.Max(0f, extraDelay);

            if (delay <= 0f)
            {
                DamageEnemy(damage, crit, dir, playHitAnim);
                if (freezeBoth) HitStop(HitStopSecondsForDamage(damage));
                else HitStopEnemy(HitStopSecondsForDamage(damage));
                return;
            }

            pendingPlayerHits.Add(new PendingPlayerHit
            {
                AtUnscaled = Time.unscaledTime + ToRealSeconds(delay),
                Damage = damage,
                Crit = crit,
                Dir = dir,
                FreezeBoth = freezeBoth,
                PlayHitAnim = playHitAnim,
                Stage = 1,         // ★ 这是本次挥砍的第 1 刀（连砍/三联靠它统计已落地刀数）
                Kind = crit ? DamageKind.Exposed : DamageKind.Normal
            });
        }

        /// <summary>
        /// 执行敌人受击反应：① 立刻冻帧（冻在敌人当前姿势上）② 结算伤害/状态
        /// ③ 把受击动画排到冻帧结束后再播。
        /// </summary>
        void ResolveEnemyReaction()
        {
            if (Phase != RunPhase.Fight) return;

            // ① 先冻帧：此刻敌人还停在挥砍姿势上，冻的就是那一刀
            HitStop(pendingStopSeconds);

            // ② 伤害、特效、震屏结算（受击动画要等冻帧结束）
            DamageEnemy(pendingEnemyDamage, pendingEnemyCrit, pendingEnemyDir, false, pendingEnemyKind);

            // ③ 敌人收招进位（僵直 / 恢复）
            //    注意：这里不调 OnParried —— 它会立刻切回待机姿势，
            //    把"冻在挥砍姿势上"破坏掉。等冻帧结束、要播受击时再调。
            State = pendingEnemyStagger > 0 ? EnemyState.Stagger : EnemyState.Recover;
            staggerMs = pendingEnemyStagger;
            StateT = 0f;
            Answered = false;

            // ④ 冻帧结束后再播受击动画
            pendingEnemyHitAnim = true;
            pendingEnemyHitAnimAtUnscaled = hitstopEndUnscaled;
            pendingHitAnimCrit = pendingEnemyCrit;
            pendingHitAnimDir = pendingEnemyDir;
        }

        /// <summary>
        /// 按实际伤害选档（制作人 2026-12-06 定）：
        ///   伤害 ≤ 8   → 150ms（含 0 伤害的普通格挡/对拼平手）
        ///   9 ~ 19      → 175ms
        ///   ≥ 20        → 200ms
        /// </summary>
        float HitStopSecondsForDamage(float damage)
        {
            if (damage <= lowDamageCap) return hitStopLightMs / 1000f;
            if (damage >= highDamageMin) return hitStopHeavyMs / 1000f;
            return hitStopMediumMs / 1000f;
        }

        /// <summary>
        /// 把"游戏时间"秒数换算成"真实时间"秒数。
        /// 为什么需要：判定/顿帧/受击反应都用 unscaledTime（真实时间）排队，
        /// 而慢放只改 Time.timeScale（动画和游戏逻辑变慢，真实时间照走）。
        /// 不换算的话，慢放 4 倍时动画走了 1/4，判定却已在原时刻触发——时机就错位了。
        /// </summary>
        float ToRealSeconds(float gameSeconds)
        {
            return gameSeconds / Mathf.Max(0.01f, DevCheats.TimeScaleNow);
        }

        /// <summary>固定档位（不看伤害）。用于完美格挡这类"指定时长"的判定。</summary>
        float HitStopSecondsFixed(float milliseconds)
        {
            return milliseconds / 1000f;
        }

        float TargetScale()
        {
            if (Phase != RunPhase.Fight) return 1f;
            if (State == EnemyState.Windup && !Answered && StateT < DuelData.SlowMs) return DuelData.SlowScale;
            return 1f;
        }

        void TickEnemy()
        {
            switch (State)
            {
                case EnemyState.Idle:
                    // ★ 受击动画还没播完：不许开新的攻击（否则抬刀会把受击顶掉）
                    if (enemyRig != null && enemyRig.IsHitAnimPlaying) break;
                    if (StateT >= DuelData.EnemyIdleMs) StartWindup();
                    break;

                case EnemyState.Windup:
                    if (!flashShown)
                    {
                        flashShown = true;
                        WhiteFlash = Mathf.Max(WhiteFlash, 0.18f);
                    }

                    if (StateT >= WindupMs)
                    {
                        // 敌人的受击反应还在延迟中：先让它把这一刀播完，别提前结算
                        if (enemyReactionPending) break;

                        if (dodgedThisWindup)
                        {
                            // 玩家闪避成功：不结算伤害，让敌人把攻击动作播完再收招
                            dodgedThisWindup = false;
                            State = EnemyState.Recover;
                            StateT = 0f;
                            Answered = false;
                            Banner("闪避成功");
                        }
                        else if (tradedThisWindup)
                        {
                            // 相杀：伤害已经在出牌时互吃过，这里只让敌人把这刀播完再收招
                            tradedThisWindup = false;
                            State = EnemyState.Recover;
                            StateT = 0f;
                            Answered = false;
                        }
                        else
                        {
                            ResolveHit();
                        }
                    }
                    break;

                case EnemyState.Stagger:
                    if (StateT >= staggerMs)
                    {
                        State = EnemyState.Recover;
                        StateT = 0f;
                    }
                    break;

                case EnemyState.Recover:
                    if (StateT >= DuelData.EnemyRecoverMs)
                    {
                        State = EnemyState.Idle;
                        StateT = 0f;
                    }
                    break;
            }
        }

        void StartWindup()
        {
            AttackDir = DuelData.EnemyStep(sequence);
            sequence++;

            // 判定时刻 = 这一刀"真正砍到"的时间点（实测剑尖最接近玩家躯干的那一帧），
            // 而不是整段动画播完——那样伤害和特效会晚 1 秒多。
            // 敌人每次攻击只有一刀（制作人 2026-12-06 确认）。
            float contactSeconds = enemyRig != null ? enemyRig.GetAttackContactTime(AttackDir) : 0f;
            WindupMs = contactSeconds > 0.05f ? contactSeconds * 1000f : DuelData.EnemyWindupMs;

            State = EnemyState.Windup;
            StateT = 0f;
            Answered = false;
            dodgedThisWindup = false;
            tradedThisWindup = false;
            pendingTradeHitActive = false;
            flashShown = false;
            hitAtGameMs = GameTime + WindupMs;

            if (enemyRig != null) enemyRig.OnWindupStart(AttackDir);
        }

        void ResolveHit()
        {
            // ★ 先看防御架势能不能挡住这一刀（按下防御后整段动作期间都有效）
            if (TryGuardStanceBlock()) return;

            HurtPlayer(DuelData.EnemyPower, AttackDir);   // 被砍中：扣血 + 硬直 + 受击动画
            HitStop(HitStopSecondsForDamage(DuelData.EnemyPower));   // 挨打顿帧（hit stop），按敌人攻击力 17 → 175ms
            // 敌人每刀只有一次判定：结算完直接收招
            State = EnemyState.Recover;
            StateT = 0f;
            Answered = false;
            if (enemyRig != null) enemyRig.OnSlash(AttackDir);
        }

        /// <summary>
        /// 起防御架势：持续时间 = 对应防御动作的长度（略缩短一点，避免"动作播完了还在挡"）。
        /// 期间敌方来刀若方向一致，由 TryGuardStanceBlock 处理。
        /// </summary>
        void StartGuardStance(CardDef card, char dir)
        {
            guardStanceActive = true;
            guardStanceDir = dir;
            guardStanceCard = card;

            float duration = 1.2f;
            if (armsRig != null)
            {
                // 和 PlayAction 的左右对调保持一致，取真正会播的那段动作长度
                string state = (dir == 'L') ? armsRig.guardStateR : armsRig.guardStateL;
                float len = armsRig.GetStateLength(state);
                if (len > 0.1f) duration = len;
            }
            // ★ 注意 GameTime 的单位是毫秒，这里要 ×1000（之前按秒算，兜底窗口只有 1.8 毫秒）
            guardStanceUntilGameMs = GameTime + duration * 1000f;
            guardStanceHardUntilGameMs = GameTime + 8000f;   // 保险：防御动作最长认 8 秒

            Banner("防御架势");
            if (armsRig != null) armsRig.PlayAction(card.Kind, dir);
            if (cardHand != null) cardHand.PlayCard(dir);
            AdvanceCard();
        }

        /// <summary>
        /// 防御架势挡刀（制作人 2026-12-07 定）：
        /// 从按下防御牌那一刻起，到防御动作自然结束为止，整段时间都拥有防御判定。
        /// 方向必须和来刀一致（同方向才算防御）。挡住后架势用掉，避免一张牌挡两刀。
        /// 返回 true 表示这一刀已经被架势处理掉，调用方不要再走普通受击。
        /// </summary>
        bool TryGuardStanceBlock()
        {
            if (!guardStanceActive) return false;

            // ★ 防御判定严格跟着"当前是否真的在防御动作里"走（制作人 2026-12-07 修正）：
            //   防御动作播完会自动退出回待机，但之前给的判定窗口是 0.92×片段长度，
            //   比动画提前结束 —— 出现"动画还在举着格挡、判定却已经没了"→ 挡不住伤害。
            //   现在以角色实际状态为准：还在防御动作里就一直有效；退出后还有一小段兜底。
            bool stillGuarding = armsRig != null && armsRig.IsGuarding();
            bool withinFallback = GameTime <= guardStanceUntilGameMs;   // 没有 armsRig 时的兜底
            bool hardExpired = GameTime > guardStanceHardUntilGameMs;   // 保险上限

            if (hardExpired || (!stillGuarding && !withinFallback))
            {
                guardStanceActive = false;
                return false;
            }

            // 方向不对：挡不住（这一刀照常吃，架势留到过期）
            if (guardStanceDir != AttackDir) return false;

            int defense = guardStanceCard != null ? guardStanceCard.Damage : 0;
            int guardBlocked = defense * 2 - DuelData.EnemyPower;   // ≥0 表示没被破防

            guardStanceActive = false;   // 架势用掉

            Vector3 tip = enemyRig != null ? enemyRig.WeaponTipWorld(AttackDir) : Vector3.zero;
            float stopSeconds;
            if (DuelData.EnemyPower <= defense) { Banner("完美格挡"); stopSeconds = HitStopSecondsFixed(hitStopMediumMs); }
            else if (guardBlocked >= 0) { Banner("普通格挡"); stopSeconds = HitStopSecondsForDamage(0f); }
            else { Banner("破防 " + (-guardBlocked)); stopSeconds = HitStopSecondsForDamage(-guardBlocked); }

            WhiteFlash = Mathf.Max(WhiteFlash, 0.16f);
            Shake(9f);

            if (guardBlocked < 0)
            {
                // 破防：吃超出部分，敌人照常收招
                HurtPlayer(-guardBlocked, AttackDir);
                HitStop(stopSeconds);
            }
            else
            {
                // ★ 2026-12-09 格挡成功 → Roll 倾斜（方向跟敌人攻击侧）。
                //   破防分支走 HurtPlayer，那里已经触发过一次，不重复。
                TiltHit(9f, AttackDir);

                // 挡住：玩家播防御受击，敌人被弹开（伤害 0）
                if (armsRig != null) armsRig.PlayGuardImpact(AttackDir);
                if (fx != null) fx.Parry(tip, AttackDir);
                if (audio != null) audio.PlayDeflect();

                int remaining = Mathf.Max(0, DuelData.JsRound(hitAtGameMs - GameTime));
                float mul = guardStanceCard != null ? guardStanceCard.StaggerMul : 1f;
                int stagger = DuelData.JsRound(remaining * mul);
                ScheduleEnemyReaction(0, true, AttackDir, stagger, 0f, stopSeconds);
            }

            State = EnemyState.Recover;
            StateT = 0f;
            Answered = false;
            return true;
        }

        // ---------------- 输入 ----------------
        void HandleInput()
        {
            if (Input.GetKeyDown(KeyCode.R))
            {
                ResetRun();
                return;
            }

            if (Phase != RunPhase.Fight) return;

            if (Input.GetKeyDown(KeyCode.A)) TryPlay('L');
            else if (Input.GetKeyDown(KeyCode.D)) TryPlay('R');
        }

        void TryPlay(char dir)
        {
            if (GameTime < stunUntilGameMs)
            {
                Banner("硬直");
                return;
            }

            // 敌人的受击反应还在延迟中（这一刀还没落地），先不吃新牌
            if (enemyReactionPending) return;

            CardDef card = CurrentCard;
            if (card == null) return;

            // 先判断这一下按键有没有意义：已经接过招的抬手不再吃牌，
            // 不能在没出牌的情况下白扣体力。
            bool inWindup = State == EnemyState.Windup;
            if (inWindup && Answered) return;

            if (staminaFloat < card.Cost)
            {
                Banner("体力不足");
                return;
            }

            if (!DevCheats.InfiniteStamina)
            {
                staminaFloat -= card.Cost;
                StaminaValue = staminaFloat;
            }

            // 方案 A：本次抬手已经闪避成功，之后出的防御牌只当「过牌」，
            // 不再拿去做方向判定，避免明明躲开了还要吃「方向错」的硬直。
            if (inWindup && dodgedThisWindup && card.Kind != CardKind.Attack)
            {
                Banner("过牌");
                if (armsRig != null) armsRig.PlayAction(card.Kind, dir);
                if (cardHand != null) cardHand.PlayCard(dir);
                AdvanceCard();
                return;
            }

            if (!inWindup)
            {
                if (card.Kind == CardKind.Attack)
                {
                    // ★ 连砍 / 三联砍：这一刀还没打完（判定没落地）时又出一张攻击牌（左右都算）
                    //   → 给本次挥砍"多加一刀"，先只记账，等当前这刀落地、顿帧结束再偷偷换动作。
                    //   第一刀落地前连按两下 = 目标 3 刀，直接三联。
                    if (SwingInProgress && swingTargetHits < 3)
                    {
                        AddSwingHit(card, dir);
                        if (cardHand != null) cardHand.PlayCard(dir);
                        AdvanceCard();
                        return;
                    }

                    // 敌人正在「发呆」（Idle 待机窗口）时，有几率闪掉这一击
                    if (State == EnemyState.Idle &&
                        (DevCheats.EnemyAlwaysDodge || Random.value < DuelData.EnemyDodgeChance))
                    {
                        StatsMissed++;
                        Banner("敌人闪避");
                        if (enemyRig != null) enemyRig.OnEnemyDodge(dir);
                        if (armsRig != null) armsRig.PlayAction(card.Kind, dir);
                        if (cardHand != null) cardHand.PlayCard(dir);
                        AdvanceCard();
                        return;
                    }

                    bool exposed = State == EnemyState.Stagger || State == EnemyState.Recover;
                    int dmg = exposed ? card.Damage : DuelData.JsRound(card.Damage * 0.5f);
                    // ★ 延迟到剑尖接近敌人时再结算
                    firstSwingDir = dir;
                    swingTargetHits = 1;
                    swingDeliveredHits = 0;
                    swingHitDamage[1] = dmg;
                    swingHitCrit[1] = exposed;
                    swingHitDir[1] = dir;
                    SchedulePlayerHit(dmg, exposed, dir);
                    if (armsRig != null) armsRig.PlayAction(card.Kind, dir);
                    if (cardHand != null) cardHand.PlayCard(dir);
                }
                else if (card.Kind == CardKind.Guard)
                {
                    // ★ 防御架势（制作人 2026-12-07 定）：
                    //   敌人还没抬手时也能先把防御摆出来，从按下到动作自然结束都算防御，
                    //   期间敌方来刀（方向一致）就会被挡下。不再算"空挥"。
                    StartGuardStance(card, dir);
                }
                else
                {
                    Banner("空挥");
                    StatsWhiff++;
                    stunUntilGameMs = GameTime + DuelData.WhiffStunMs;
                    if (armsRig != null) armsRig.PlayAction(card.Kind, dir);
                    if (cardHand != null) cardHand.PlayCard(dir);
                }

                AdvanceCard();
                return;
            }

            // 抬手窗口内
            bool sameDir = dir == AttackDir;
            string kind;
            if (card.Kind == CardKind.Guard) kind = sameDir ? "guard" : "wrong";
            else if (card.Kind == CardKind.Dodge) kind = sameDir ? "wrong" : "dodge";
            else kind = sameDir ? "clash" : "trade";

            if (armsRig != null) armsRig.PlayAction(card.Kind, dir);
            if (cardHand != null) cardHand.PlayCard(dir);

            if (kind == "wrong")
            {
                // ★ 不设 Answered（制作人 2026-12-07 要求）：
                //   反向防御只是白费一张牌（扣体力），但**不算"已经接过招"**——
                //   敌人这一刀真正落地之前，玩家还能继续出牌补救。
                //   之前这里设了 Answered，导致第一张牌方向错之后就再也吃不了牌，
                //   第二张正确的防御牌打不出来。
                StatsWrong++;
                Banner("方向错");
                AdvanceCard();
                return;
            }

            StatsPerfect++;
            ApplyParry(kind, card, dir);
            AdvanceCard();
        }

        void ApplyParry(string kind, CardDef card, char dir)
        {
            int remaining = Mathf.Max(0, DuelData.JsRound(hitAtGameMs - GameTime));
            int stagger = DuelData.JsRound(remaining * card.StaggerMul);
            Vector3 tip = enemyRig != null ? enemyRig.WeaponTipWorld(AttackDir) : Vector3.zero;

            // 同方向对拼：按「差值」结算
            //   双方伤害相同      → 敌人播受击，但谁都不掉血
            //   玩家伤害更高      → 敌人播受击，并吃 (玩家伤害 - 敌人伤害) 的差额
            //   玩家伤害更低      → 玩家吃差额，敌人不受击（它赢了对拼）
            int clashDiff = 0;
            if (kind == "clash") clashDiff = card.Damage - DuelData.EnemyPower;

            // 格挡：防御值 = 卡牌 Damage，能无伤挡下「2 倍防御值」
            //   敌方攻击 ≤ 防御      → 完美格挡：敌人受击，玩家不掉血
            //   敌方攻击 ≤ 2×防御    → 普通格挡：玩家不掉血，敌人也受击（伤害 0），不再砍完
            //   敌方攻击 >  2×防御   → 破防：玩家吃超出部分
            int guardBlocked = -1;
            if (kind == "guard")
            {
                int defense = card.Damage;
                guardBlocked = defense * 2 - DuelData.EnemyPower;   // ≥0 表示没被破防
                if (DuelData.EnemyPower <= defense) Banner("完美格挡");
                else if (guardBlocked >= 0) Banner("普通格挡");
                else Banner("破防 " + (-guardBlocked));
            }

            if (kind == "clash")
            {
                if (clashDiff > 0) Banner("破招 +" + clashDiff);
                else if (clashDiff == 0) Banner("势均力敌");
                else Banner("被压制 −" + (-clashDiff));

                if (fx != null) fx.Clash(tip, dir);
                if (audio != null) audio.PlayClash(1f);
            }
            else if (kind == "trade")
            {
                // 方向不同 = 双方互换伤害
                stagger = 0;
                if (fx != null) fx.Clash(tip, dir);
                if (audio != null) audio.PlayClash(0.9f);
            }
            else if (kind == "guard")
            {
                if (guardBlocked < 0) stagger = 0;
                if (fx != null) fx.Parry(tip, dir);
                if (audio != null) audio.PlayDeflect();
            }
            else if (kind == "dodge")
            {
                // 闪避成功：不结算伤害、不打断敌人动作，让它把攻击动画播完。
                // 不设置 Answered，闪避完可以立刻接着出牌反击。
                dodgedThisWindup = true;
                if (fx != null) fx.Parry(tip, dir);
                if (audio != null) audio.PlayDeflect();
                Banner("闪避");
                return;
            }
            else
            {
                if (fx != null) fx.Parry(tip, dir);
                if (audio != null) audio.PlayDeflect();
            }

            // ---- 顿帧（hit stop）时长（制作人 2026-12-06 定）----
            //   完美格挡：固定 175ms / 普通格挡：150ms / 破防：按掉血分档
            //   对拼：|clashDiff| / 换伤：敌人攻击力
            float stopSeconds;
            if (kind == "guard")
            {
                if (DuelData.EnemyPower <= card.Damage) stopSeconds = HitStopSecondsFixed(hitStopMediumMs);   // 完美格挡 175ms
                else if (guardBlocked < 0) stopSeconds = HitStopSecondsForDamage(-guardBlocked);              // 破防
                else stopSeconds = HitStopSecondsForDamage(0f);                                              // 普通格挡 150ms
            }
            else if (kind == "clash") stopSeconds = HitStopSecondsForDamage(Mathf.Abs(clashDiff));
            else if (kind == "trade") stopSeconds = HitStopSecondsForDamage(DuelData.EnemyPower);
            else stopSeconds = HitStopSecondsForDamage(0f);

            WhiteFlash = Mathf.Max(WhiteFlash, 0.16f);
            Shake(9f);

            // ★ 2026-12-09 Roll 倾斜只在三种时机触发（制作人定）：
            //     格挡成功（没被破防） / 拼刀成功（同方向对拼且没被压制）
            //   "破防"和"拼刀失败"会走 HurtPlayer 扣血，那里已经触发过一次倾斜，
            //   这里再触发就会互相打断 —— 所以只在没掉血的分支里加。
            //   打中敌人不倾斜。
            if (kind == "guard" && guardBlocked >= 0) TiltHit(9f, dir);
            else if (kind == "clash" && clashDiff >= 0) TiltHit(9f, dir);

            // 拼刀：敌人上半身被磕开扭一下（纯视觉，每次重置不叠加）
            // 保持时长与这次拼刀的冻帧一样长
            if (kind == "clash" && enemyRig != null) enemyRig.OnClashDeflected(dir, stopSeconds);

            // ---- 这一刀会不会打到敌人（决定走"延迟反应"还是立即反应）----
            bool enemyWillBeHit = (kind == "guard" && guardBlocked >= 0)
                               || (kind == "clash" && clashDiff >= 0);

            if (kind == "trade")
            {
                // ★ 相杀（制作人 2026-12-06 定）：两把刀**分别**落下，不是同时结算。
                //   ① 主角的刀：延迟到剑尖接触敌人时结算（不播受击、不中断）+ 双方冻帧
                //   ② 过 remaining 毫秒 = 敌人的刀砍到主角：玩家才吃伤害 + 再一次冻帧
                tradedThisWindup = true;      // 让 Windup 结束时不再重复结算这一刀
                Answered = true;              // 这一刀已经接过招，别再吃牌

                // ① 主角这一刀：延迟到剑尖接触
                SchedulePlayerHit(card.Damage, true, dir, freezeBoth: true, playHitAnim: false);

                // ② 敌人这一刀，排到接触时刻
                pendingTradeHitActive = true;
                pendingTradeHitAtUnscaled = Time.unscaledTime + ToRealSeconds(Mathf.Max(0f, remaining) / 1000f);
                // 不改 State / 不调 OnParried（敌人继续把这一刀砍完）
            }
            else if (enemyWillBeHit)
            {
                // ★ 延迟敌人反应（制作人 2026-12-06 定）：
                //   敌人先继续把攻击动画播一段，到"刀锋接触"的时刻才冻帧 —— 冻在攻击姿势上，冻帧结束才播受击动画。
                int enemyDmg = 0;
                if (kind == "clash") enemyDmg = clashDiff;

                // 对拼：延迟到剑尖接触敌人（和直接攻击一致）；格挡：仍然立即（举盾即挡）
                float delay;
                if (kind == "clash") delay = GetPlayerContactTime(dir);
                else delay = Mathf.Min(remaining / 1000f, Mathf.Max(0f, maxEnemyReactionDelayMs) / 1000f);

                // 玩家侧反应立刻播（防御受击）
                if (kind == "guard" && armsRig != null) armsRig.PlayGuardImpact(dir);

                // ★ 拼刀造成的差额伤害 → 飘字用灰色（普通攻击命中用白色/黄色）
                ScheduleEnemyReaction(enemyDmg, true, dir, stagger, delay, stopSeconds,
                    kind == "clash" ? DamageKind.Clash : DamageKind.Normal);
            }
            else
            {
                // 立即路径：破防 / 对拼被压制 —— 敌人不受击，当场收招
                if (kind == "clash" && clashDiff < 0) HurtPlayer(-clashDiff, dir);
                else if (kind == "guard" && guardBlocked < 0) HurtPlayer(-guardBlocked, dir);

                State = stagger > 0 ? EnemyState.Stagger : EnemyState.Recover;
                staggerMs = stagger;
                StateT = 0f;
                Answered = false;
                if (enemyRig != null) enemyRig.OnParried(stagger);

                // 双方都冻：主角自己的动作也要停，否则第一人称下看不出"停"（对拼最常见）
                HitStop(stopSeconds);
            }

            if (stagger > StatsBestStagger) StatsBestStagger = stagger;
            if (stagger > 0) Banner("僵直 " + stagger + "ms");
        }

        // ---------------- 伤害 ----------------
        /// <summary>玩家挨打：扣血 + 进入硬直（硬直期间不能出牌）+ 播受击动画 + 镜头甩一下。</summary>
        void HurtPlayer(int dmg, char dir)
        {
            if (dmg <= 0) return;
            DamagePlayer(dmg);
            // ★ 扣血 → Roll 倾斜（方向跟着受击侧：左受击向左倒）
            TiltHit(10f, dir);
            stunUntilGameMs = GameTime + DuelData.PlayerHitStunMs;
            // 被砍中的那一边播对应受击动作
            if (armsRig != null) armsRig.PlayHit(dir);
            // 镜头跟着甩一下再回正
            if (headCamera != null) headCamera.OnPlayerHit(dir);
        }

        void DamagePlayer(int dmg)
        {
            if (Phase != RunPhase.Fight) return;
            if (DevCheats.InfiniteHp) return;   // 开发者作弊：玩家不掉血

            PlayerHp = Mathf.Max(0, PlayerHp - dmg);
            StatsTaken += dmg;
            if (hud != null) hud.FlashPlayerHurt();
            Shake(10f);
            if (fx != null) fx.PlayerHurt();

            if (PlayerHp <= 0)
            {
                Phase = RunPhase.Lose;
                Banner("倒下");
                // 输掉：停掉一切动画，播死亡动作
                if (armsRig != null) armsRig.PlayDeath();
                // 一局结束：清掉地上的牌
                if (cardHand != null) cardHand.ClearLanded();
            }
        }

        // ── 血液延迟播放队列 ─────────────────────────────────────────
        struct PendingBlood
        {
            public float AtUnscaled;
            public Vector3 Pos;
            public Vector3 Forward;
            public char Dir;
        }

        readonly List<PendingBlood> pendingBlood = new List<PendingBlood>();

        /// <summary>
        /// 排一次血液播放。delay &lt;= 0 就立刻播。
        /// ★ 2026-12-09 制作人要求：等顿帧结束再播，所以判定帧只排期，不立刻生成。
        ///   用 unscaledTime 计时 —— 顿帧期间 timeScale 可能被压，但真实时间照走。
        /// </summary>
        void ScheduleBlood(Vector3 pos, Vector3 fwd, char dir, float delay)
        {
            if (bloodFx == null) return;

            if (delay <= 0.0001f)
            {
                bloodFx.Spawn(pos, fwd, dir);
                return;
            }

            pendingBlood.Add(new PendingBlood
            {
                AtUnscaled = Time.unscaledTime + delay,
                Pos = pos,
                Forward = fwd,
                Dir = dir,
            });
        }

        void TickPendingBlood()
        {
            if (pendingBlood.Count == 0) return;

            float now = Time.unscaledTime;
            for (int i = pendingBlood.Count - 1; i >= 0; i--)
            {
                var b = pendingBlood[i];
                if (now < b.AtUnscaled) continue;
                pendingBlood.RemoveAt(i);
                if (bloodFx != null) bloodFx.Spawn(b.Pos, b.Forward, b.Dir);
            }
        }

        // ── 血液：主角模型离敌人最近点 ────────────────────────────────
        Renderer[] playerRenderersCache;
        Vector3 lastBloodPoint;

        /// <summary>
        /// 求「主角模型上离敌人最近的那一点」（世界坐标）。
        ///
        /// 做法：拿主角身上所有 Renderer 的世界包围盒，用 Bounds.ClosestPoint(敌人中心)
        /// 得到各自最近的表面点，取距离最小的那个。
        ///   · 蒙皮网格的 Bounds 是形变后的世界包围盒，会跟着挥砍动作变化
        ///   · 剑、手臂、身体都参与比较，谁离敌人最近就用谁
        /// 这样判定帧那一瞬间，血就喷在剑尖/手臂贴住敌人的位置。
        /// </summary>
        Vector3 GetPlayerClosestPointToEnemy()
        {
            Vector3 enemyCenter = enemyRig != null
                ? enemyRig.transform.position + Vector3.up * 1.0f
                : lastBloodPoint;

            // 优先用敌人身体的包围盒中心，比固定高度准
            if (enemyRig != null)
            {
                var er = enemyRig.GetComponentInChildren<Renderer>();
                if (er != null) enemyCenter = er.bounds.center;
            }

            if (playerRenderersCache == null || playerRenderersCache.Length == 0)
                playerRenderersCache = CollectPlayerRenderers();

            Vector3 best = enemyCenter;
            float bestSqr = float.MaxValue;
            bool found = false;

            if (playerRenderersCache != null)
            {
                for (int i = 0; i < playerRenderersCache.Length; i++)
                {
                    var r = playerRenderersCache[i];
                    if (r == null || !r.enabled) continue;

                    Vector3 cp = r.bounds.ClosestPoint(enemyCenter);
                    float d = (cp - enemyCenter).sqrMagnitude;
                    if (d < bestSqr) { bestSqr = d; best = cp; found = true; }
                }
            }

            lastBloodPoint = found ? best : enemyCenter;
            return lastBloodPoint;
        }

        Renderer[] CollectPlayerRenderers()
        {
            var list = new List<Renderer>();
            var player = GameObject.Find("Player");
            if (player != null)
            {
                foreach (var r in player.GetComponentsInChildren<Renderer>(true))
                {
                    // 排除纯特效类（刀光/残影等），只要模型本体和武器
                    if (r is MeshRenderer || r is SkinnedMeshRenderer) list.Add(r);
                }
            }
            return list.ToArray();
        }

        void DamageEnemy(int dmg, bool crit, char dir, bool playHitAnim = true,
            DamageKind kind = DamageKind.Normal)
        {
            if (Phase != RunPhase.Fight) return;

            // ★ 2026-12-09 伤害飘字（只给敌人）。
            //   crit 在这套系统里就等于"敌人处于破防/僵直状态挨打"（见 AddSwingHit：
            //   swingHitCrit[stage] = exposed），所以没显式指定类型时按 crit 推断成黄色。
            //   拼刀差额由调用方显式传 Clash → 灰色。
            if (kind == DamageKind.Normal && crit) kind = DamageKind.Exposed;

            EnemyHp = Mathf.Max(0, EnemyHp - dmg);
            StatsDealt += dmg;
            Shake(crit ? 11f : 7f);

            // 判定那一刻弹出伤害数字（位置取敌人胸口偏上）
            if (dmg > 0 && damageNumbers != null && enemyRig != null)
            {
                Vector3 numberPos = enemyRig.transform.position
                    + Vector3.up * damageNumberHeight
                    + Vector3.right * (dir == 'L' ? -0.12f : 0.12f);
                damageNumbers.Spawn(numberPos, dmg, kind);
            }

            // ★ 2026-12-09 血液特效：判定帧 + 敌人真扣血 → 在「主角模型离敌人最近的那一点」喷血
            //   ★ 制作人要求：不要在判定帧立刻播，等顿帧结束后再延迟一点播。
            //     推迟量 = bloodSpawnDelay（默认 0.15s，正好是顿帧时长）
            if (dmg > 0 && bloodFx != null)
            {
                Vector3 hitPoint = GetPlayerClosestPointToEnemy();
                Vector3 spray = enemyRig != null
                    ? enemyRig.transform.right * (dir == 'L' ? -1f : 1f)
                    : Vector3.right;
                ScheduleBlood(hitPoint, spray, dir, bloodSpawnDelay);
            }

            // 受击动画可以延后播（延迟敌人反应时，等冻帧结束再播）
            if (playHitAnim && enemyRig != null) enemyRig.OnHit(crit, dir);
            if (playHitAnim && fx != null) fx.EnemyHit(crit);
            if (playHitAnim && audio != null) audio.PlayEnemyHit(crit);

            if (EnemyHp <= 0)
            {
                Phase = RunPhase.Win;
                Banner("击破");
                // 一局结束：清掉地上的牌
                if (cardHand != null) cardHand.ClearLanded();
            }
        }

        // ---------------- 牌库 ----------------
        public void ResetRun()
        {
            drawPile.Clear();
            discardPile.Clear();
            drawPile.AddRange(DuelData.StartDeck);
            Shuffle(drawPile);

            PlayerHp = DuelData.PlayerHpMax;
            EnemyHp = DuelData.EnemyHp;
            staminaFloat = DuelData.StaminaStart;
            StaminaValue = staminaFloat;

            State = EnemyState.Idle;
            StateT = 0f;
            WindupMs = DuelData.EnemyWindupMs;
            AttackDir = 'L';
            Answered = false;
            staggerMs = 0f;
            sequence = 0;
            GameTime = 0f;
            stunUntilGameMs = -1f;
            hitstopEndUnscaled = -1f;
            hitStopActive = false;
            // ★ 重开时必须把动画器速度恢复：
            //   如果在顿帧（animator.speed=0）当中重开一局，清掉 hitStopActive 之后
            //   就再也没有代码去恢复速度了 —— 主角/敌人会永久卡在静止姿势，
            //   连带根运动也不再驱动朝向（表现：人物不转/不动）。
            if (armsRig != null && armsRig.animator != null) armsRig.animator.speed = 1f;
            if (enemyRig != null && enemyRig.modelAnimator != null) enemyRig.modelAnimator.speed = 1f;
            playerSpeedBefore = 1f;
            enemySpeedBefore = 1f;
            // 清掉延迟中的敌人反应，避免跨局残留
            enemyReactionPending = false;
            pendingEnemyHitAnim = false;
            dodgedThisWindup = false;
            tradedThisWindup = false;
            pendingTradeHitActive = false;
            // 重开时恢复时间：顿帧不会卡住 timeScale，但开发者菜单的"慢放"要保留
            Time.timeScale = DevCheats.TimeScaleNow;
            hitAtGameMs = 0f;
            GameScale = 1f;
            WhiteFlash = 0f;
            ShakeAmount = 0f;
            if (headCamera != null) headCamera.ResetImpact();
            if (damageNumbers != null) damageNumbers.ClearAll();
            StatsPerfect = 0;
            StatsWrong = 0;
            StatsWhiff = 0;
            StatsMissed = 0;
            StatsTaken = 0;
            StatsDealt = 0;
            StatsBestStagger = 0;
            StatsCombo = 0;
            StatsTriple = 0;
            pendingPlayerHits.Clear();
            swingTargetHits = 0;
            swingDeliveredHits = 0;
            firstSwingDir = '\0';
            BannerText = null;
            BannerAlpha = 0f;
            bannerUntilUnscaled = 0f;
            Phase = RunPhase.Fight;

            CurrentCard = DrawOne();
            NextCard = DrawOne();
            ThirdCard = DrawOne();

            if (enemyRig != null) enemyRig.ResetPose();
            // 新一局：解除死亡锁定，主角站起来回待机
            if (armsRig != null) armsRig.Revive();
            if (cardHand != null)
            {
                cardHand.ClearLanded();
                cardHand.Refresh(CurrentCard, NextCard, ThirdCard);
            }
            if (hud != null) hud.Refresh();
        }

        void AdvanceCard()
        {
            if (CurrentCard != null) discardPile.Add(CurrentCard.Id);
            CurrentCard = NextCard;
            NextCard = ThirdCard;
            ThirdCard = DrawOne();
            if (cardHand != null) cardHand.Refresh(CurrentCard, NextCard, ThirdCard);
        }

        CardDef DrawOne()
        {
            if (drawPile.Count == 0)
            {
                if (discardPile.Count == 0) return null;
                drawPile.AddRange(discardPile);
                discardPile.Clear();
                Shuffle(drawPile);
            }

            int index = drawPile.Count - 1;
            string id = drawPile[index];
            drawPile.RemoveAt(index);
            return DuelData.Get(id);
        }

        void Shuffle(List<string> list)
        {
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                string tmp = list[i];
                list[i] = list[j];
                list[j] = tmp;
            }
        }

        public void Banner(string message)
        {
            BannerText = message;
            bannerUntilUnscaled = Time.unscaledTime + 1.2f;
            BannerAlpha = 1f;
        }
    }
}
