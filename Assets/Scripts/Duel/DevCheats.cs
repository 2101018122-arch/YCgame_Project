using UnityEngine;

namespace Duel
{
    /// <summary>
    /// 开发者作弊菜单：Tab 显示/隐藏。
    /// 只在开发调试时使用，正式版把挂这个组件的对象删掉即可。
    /// </summary>
    public sealed class DevCheats : MonoBehaviour
    {
        public static bool InfiniteStamina;
        public static bool InfiniteHp;
        public static bool EnemyAlwaysDodge;
        /// <summary>第三人称俯视视角（用来看主角的动画）</summary>
        public static bool ThirdPersonCamera;
        /// <summary>敌人视角（从敌人眼睛看主角）</summary>
        public static bool EnemyCamera;
        /// <summary>主角模型朝向修正（度），用来把"天然歪"的动作回正</summary>
        public static float PlayerModelYaw;

        /// <summary>这两种视角下要藏起第一人称手牌</summary>
        public static bool HideHandCards { get { return ThirdPersonCamera || EnemyCamera; } }

        [Tooltip("打开游戏时是否显示面板")]
        public bool showPanel = true;

        [Tooltip("显示/隐藏面板的按键")]
        public KeyCode toggleKey = KeyCode.Tab;

        void Awake()
        {
            // 出包/重进 Play 时恢复默认，避免上次的开关残留
            InfiniteStamina = false;
            InfiniteHp = false;
            EnemyAlwaysDodge = false;
            ThirdPersonCamera = false;
            EnemyCamera = false;
            PlayerModelYaw = 0f;
        }

        void Update()
        {
            if (Input.GetKeyDown(toggleKey)) showPanel = !showPanel;
        }

        void OnGUI()
        {
            if (!showPanel) return;

            GUILayout.BeginArea(new Rect(14, 150, 290, 215), GUI.skin.box);
            GUILayout.Space(2);
            GUILayout.Label("开发者菜单（Tab 隐藏）");

            InfiniteStamina = GUILayout.Toggle(InfiniteStamina, " 无限体力（体力不减 / 自动回满）");
            InfiniteHp = GUILayout.Toggle(InfiniteHp, " 无限血量（玩家不掉血）");
            EnemyAlwaysDodge = GUILayout.Toggle(EnemyAlwaysDodge, " 敌人 100% 闪避（发呆窗口）");
            ThirdPersonCamera = GUILayout.Toggle(ThirdPersonCamera, " 第三人称俯视（看主角动画）");
            EnemyCamera = GUILayout.Toggle(EnemyCamera, " 敌人视角（从敌人看主角）");

            GUILayout.Space(4);
            GUILayout.Label("主角朝向修正：" + PlayerModelYaw.ToString("F0") + " 度");
            PlayerModelYaw = GUILayout.HorizontalSlider(PlayerModelYaw, -180f, 180f);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("-15")) PlayerModelYaw -= 15f;
            if (GUILayout.Button("归零")) PlayerModelYaw = 0f;
            if (GUILayout.Button("+15")) PlayerModelYaw += 15f;
            GUILayout.EndHorizontal();

            GUILayout.EndArea();
        }
    }
}
