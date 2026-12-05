using UnityEngine;

namespace Duel
{
    public enum CardKind
    {
        Attack,
        Guard,
        Dodge
    }

    public enum EnemyState
    {
        Idle,
        Windup,
        Stagger,
        Recover
    }

    public enum RunPhase
    {
        Fight,
        Win,
        Lose
    }

    /// <summary>卡牌定义。数值全部照抄 m0 仓库 game.js / core.js，不做任何调整。</summary>
    public sealed class CardDef
    {
        public string Id;
        public string Name;
        public string Hint;
        public CardKind Kind;
        public int Damage;
        public int Cost;
        public Color Color;
        public float StaggerMul = 1f;
        public char DirLimit;
    }

    public struct ClashResult
    {
        public int EnemyDamage;
        public int PlayerDamage;
        public bool PlayerWins;
        public bool Tie;
    }

    /// <summary>
    /// 竖切版数据层：1 名敌人（王城守卫）+ 3 张基础牌（斩击 / 格挡 / 闪避）。
    /// 所有数字来自 m0/game.js：DIFFS[1]、ENEMIES[0]、Core.CARDS。
    /// </summary>
    public static class DuelData
    {
        public const int PlayerHpMax = 100;
        public const int EnemyHp = 75;      // DIFFS[1].hp(75) * hpMul(1.00)
        public const int EnemyPower = 10;   // ENEMIES[0].power + (10 - 10)

        public const float EnemyIdleMs = 1500f;
        public const float EnemyWindupMs = 800f;
        public const float EnemyRecoverMs = 500f;

        public const int StaminaMax = 20;
        public const int StaminaStart = 10;
        public const float StaminaRegenPerSec = 2f;  // 原作按真实时间回复

        public const float SlowScale = 0.35f;
        public const float SlowMs = 0f;              // 默认关闭慢放
        public const float HitstopMs = 100f;
        public const float WhiffStunMs = 300f;
        public const float PlayerHitStunMs = 500f;   // 玩家被打中后的硬直（不能出牌）
        public const float EnemyDodgeChance = 0.25f; // 敌人在待机窗口被攻击时闪避的概率

        public const string EnemyName = "王城守卫";

        public static readonly CardDef Slash = new CardDef
        {
            Id = "slash", Name = "斩击", Hint = "伤害 8", Kind = CardKind.Attack,
            Damage = 8, Cost = 3, Color = Hex("#e05a4a")
        };

        public static readonly CardDef Guard = new CardDef
        {
            Id = "guard", Name = "格挡", Hint = "伤害 10", Kind = CardKind.Guard,
            // 格挡卡的 Damage 当作「防御值」用：能无伤挡下 2 倍防御值的伤害
            Damage = 10, Cost = 3, Color = Hex("#4aa3e0")
        };

        public static readonly CardDef Dodge = new CardDef
        {
            Id = "dodge", Name = "闪避", Hint = "反向闪开", Kind = CardKind.Dodge,
            Damage = 0, Cost = 3, Color = Hex("#5ad1a0")
        };

        /// <summary>原作 START_DECK 去掉 focus / slow / bomb 后的构成：4 / 2 / 2。</summary>
        public static readonly string[] StartDeck =
        {
            "slash", "slash", "slash", "slash",
            "guard", "guard",
            "dodge", "dodge"
        };

        public static CardDef Get(string id)
        {
            if (id == "slash") return Slash;
            if (id == "guard") return Guard;
            if (id == "dodge") return Dodge;
            return null;
        }

        /// <summary>敌人固定出招循环：左 → 右 → 左 → 左 → 右（Core.ENEMY_SEQ）。</summary>
        public static char EnemyStep(int sequence)
        {
            int i = sequence % 5;
            if (i < 0) i += 5;
            return (i == 0 || i == 2 || i == 3) ? 'L' : 'R';
        }

        /// <summary>拼刀：数值高者造成伤害，相同则双方无伤（Core.clash）。</summary>
        public static ClashResult Clash(int cardDamage, int enemyPower)
        {
            if (cardDamage > enemyPower) return new ClashResult { EnemyDamage = cardDamage, PlayerDamage = 0, PlayerWins = true };
            if (cardDamage == enemyPower) return new ClashResult { EnemyDamage = 0, PlayerDamage = 0, Tie = true };
            return new ClashResult { EnemyDamage = 0, PlayerDamage = enemyPower };
        }

        /// <summary>
        /// 与 JS Math.round 一致的取整（四舍五入，.5 向上）。
        /// Unity 的 Mathf.RoundToInt 在 .5 时会舍入到偶数（银行家舍入），会导致半伤害少 1 点，必须用它替代。
        /// </summary>
        public static int JsRound(float value)
        {
            return Mathf.FloorToInt(value + 0.5f);
        }

        public static Color Hex(string html)
        {
            Color color;
            ColorUtility.TryParseHtmlString(html, out color);
            return color;
        }
    }
}
