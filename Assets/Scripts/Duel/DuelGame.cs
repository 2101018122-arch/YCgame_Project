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

        [Header("顿帧（打击感）")]
        [Tooltip("总开关：每次判定瞬间让整个游戏停滞一下。构建器会把它打开")]
        public bool enableHitStop;
        [Tooltip("停滞时长（秒）")]
        public float hitStopSeconds = 0.1f;
        [Tooltip("停滞时的时间缩放，0 = 完全静止")]
        [Range(0f, 1f)] public float hitStopScale = 0f;

        // ---------------- 只读状态（视图每帧读取） ----------------
        public RunPhase Phase { get; private set; }
        public EnemyState State { get; private set; }
        public float StateT { get; private set; }
        public float WindupMs { get; private set; }
        public char AttackDir { get; private set; }
        public bool Answered { get; private set; }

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

        public int StatsPerfect { get; private set; }
        public int StatsWrong { get; private set; }
        public int StatsWhiff { get; private set; }
        public int StatsMissed { get; private set; }
        public int StatsTaken { get; private set; }
        public int StatsDealt { get; private set; }
        public int StatsBestStagger { get; private set; }

        // ---------------- 内部 ----------------
        readonly List<string> drawPile = new List<string>();
        readonly List<string> discardPile = new List<string>();
        System.Random rng = new System.Random(20261205);

        float staminaFloat;
        float hitAtGameMs;
        float stunUntilGameMs;
        bool dodgedThisWindup;
        float staggerMs;
        float hitstopEndUnscaled;
        bool hitStopActive;
        float scaleBeforeHitStop = 1f;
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

            // 顿帧结束：把时间缩放还回去
            if (!frozen && hitStopActive)
            {
                hitStopActive = false;
                Time.timeScale = scaleBeforeHitStop;
            }

            if (!frozen)
            {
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
            }

            float bannerLife = bannerUntilUnscaled - Time.unscaledTime;
            BannerAlpha = Mathf.Clamp01(bannerLife / 0.35f);
        }

        void LateUpdate()
        {
            float t = Time.deltaTime;
            ShakeAmount *= Mathf.Pow(0.86f, t * 60f);
            WhiteFlash = Mathf.Max(0f, WhiteFlash - t / 0.32f);

            if (viewCamera != null && !externalCameraControl)
            {
                Vector3 jitter = Random.insideUnitSphere * (ShakeAmount * 0.0016f);
                viewCamera.localPosition = cameraBaseLocalPosition + jitter;
            }
        }

        // ---------------- 敌人状态机 ----------------
        /// <summary>
        /// 顿帧：判定命中的瞬间把整个游戏（含动画/特效）停滞一下，砸出打击感。
        /// 用 unscaledTime 计时，所以时间缩放为 0 时也能正常结束。
        /// 连续触发时取"更晚的结束时间"，避免互相覆盖。
        /// </summary>
        void HitStop(float seconds)
        {
            if (!enableHitStop || seconds <= 0f) return;

            if (!hitStopActive)
            {
                // 记住原来的时间缩放（比如慢动作 0.35），结束后恢复
                scaleBeforeHitStop = Time.timeScale > 0.01f ? Time.timeScale : 1f;
                hitStopActive = true;
            }
            Time.timeScale = hitStopScale;
            hitstopEndUnscaled = Mathf.Max(hitstopEndUnscaled, Time.unscaledTime + seconds);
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
                        if (dodgedThisWindup)
                        {
                            // 玩家闪避成功：不结算伤害，让敌人把攻击动作播完再收招
                            dodgedThisWindup = false;
                            State = EnemyState.Recover;
                            StateT = 0f;
                            Answered = false;
                            Banner("闪避成功");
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
            // 没有对应动画时退回默认 800ms。
            float contactSeconds = enemyRig != null ? enemyRig.GetAttackContactTime(AttackDir) : 0f;
            WindupMs = contactSeconds > 0.05f ? contactSeconds * 1000f : DuelData.EnemyWindupMs;

            State = EnemyState.Windup;
            StateT = 0f;
            Answered = false;
            dodgedThisWindup = false;
            flashShown = false;
            hitAtGameMs = GameTime + WindupMs;

            if (enemyRig != null) enemyRig.OnWindupStart(AttackDir);
        }

        void ResolveHit()
        {
            HurtPlayer(DuelData.EnemyPower, AttackDir);   // 被砍中：扣血 + 硬直 + 受击动画
            HitStop(hitStopSeconds);                       // 挨打也要卡一下，打击感
            State = EnemyState.Recover;
            StateT = 0f;
            Answered = false;
            if (enemyRig != null) enemyRig.OnSlash(AttackDir);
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
                    DamageEnemy(dmg, exposed, dir);
                    if (armsRig != null) armsRig.PlayAction(card.Kind, dir);
                    if (cardHand != null) cardHand.PlayCard(dir);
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
                Answered = true;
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
            //   敌方攻击 ≤ 2×防御    → 硬挡：不掉血、不破防，敌人也不受击
            //   敌方攻击 >  2×防御   → 破防：玩家吃超出部分
            int guardBlocked = -1;
            if (kind == "guard")
            {
                int defense = card.Damage;
                guardBlocked = defense * 2 - DuelData.EnemyPower;   // ≥0 表示没被破防
                if (DuelData.EnemyPower <= defense) Banner("完美格挡");
                else if (guardBlocked >= 0) Banner("硬挡");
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

            State = stagger > 0 ? EnemyState.Stagger : EnemyState.Recover;
            staggerMs = stagger;
            StateT = 0f;
            Answered = false;

            // 先让敌人归位/进僵直，再结算伤害——
            // 否则 OnParried 里的归位会把刚播出来的受击动画打断。
            if (enemyRig != null) enemyRig.OnParried(stagger);

            if (kind == "clash")
            {
                if (clashDiff >= 0)
                {
                    // 平手也播受击（伤害为 0），压制则额外吃差额
                    DamageEnemy(clashDiff, true, dir);
                }
                else
                {
                    // 被压制：玩家吃差额，敌人不受击
                    HurtPlayer(-clashDiff, dir);
                }
            }
            else if (kind == "trade")
            {
                DamageEnemy(card.Damage, true, dir);
                HurtPlayer(DuelData.EnemyPower, dir);
            }
            else if (kind == "guard")
            {
                if (DuelData.EnemyPower <= card.Damage)
                {
                    // 完美格挡：敌人受击（伤害 0），玩家不掉血
                    DamageEnemy(0, true, dir);
                    // 防住了：播格挡受击反应（被砍在刀上，身体一震）
                    if (armsRig != null) armsRig.PlayGuardImpact(dir);
                }
                else if (guardBlocked < 0)
                {
                    // 破防：玩家吃超出 2 倍防御的部分，并硬直 → 播普通受击
                    HurtPlayer(-guardBlocked, dir);
                }
                else
                {
                    // 硬挡：谁都不掉血，但姿势要顶一下
                    if (armsRig != null) armsRig.PlayGuardImpact(dir);
                }
            }

            WhiteFlash = Mathf.Max(WhiteFlash, 0.16f);
            ShakeAmount = Mathf.Max(ShakeAmount, 9f);
            // 出牌应对判定的瞬间：整个游戏停滞 0.1 秒
            HitStop(hitStopSeconds);

            if (stagger > StatsBestStagger) StatsBestStagger = stagger;
            if (stagger > 0) Banner("僵直 " + stagger + "ms");
        }

        // ---------------- 伤害 ----------------
        /// <summary>玩家挨打：扣血 + 进入硬直（硬直期间不能出牌）+ 播受击动画 + 镜头甩一下。</summary>
        void HurtPlayer(int dmg, char dir)
        {
            if (dmg <= 0) return;
            DamagePlayer(dmg);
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
            ShakeAmount = Mathf.Max(ShakeAmount, 10f);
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

        void DamageEnemy(int dmg, bool crit, char dir)
        {
            if (Phase != RunPhase.Fight) return;

            EnemyHp = Mathf.Max(0, EnemyHp - dmg);
            StatsDealt += dmg;
            ShakeAmount = Mathf.Max(ShakeAmount, crit ? 11f : 7f);
            if (enemyRig != null) enemyRig.OnHit(crit, dir);
            if (fx != null) fx.EnemyHit(crit);
            if (audio != null) audio.PlayEnemyHit(crit);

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
            Time.timeScale = 1f;   // 重开时确保时间没被顿帧卡住
            hitAtGameMs = 0f;
            GameScale = 1f;
            WhiteFlash = 0f;
            ShakeAmount = 0f;
            StatsPerfect = 0;
            StatsWrong = 0;
            StatsWhiff = 0;
            StatsMissed = 0;
            StatsTaken = 0;
            StatsDealt = 0;
            StatsBestStagger = 0;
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
