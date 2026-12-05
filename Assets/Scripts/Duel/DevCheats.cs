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
        /// <summary>镜头俯仰微调（度），正数 = 抬头</summary>
        public static float CameraPitch;

        [Tooltip("俯仰调节的按键：上=抬头，下=低头")]
        public KeyCode pitchUpKey = KeyCode.PageUp;
        public KeyCode pitchDownKey = KeyCode.PageDown;
        [Tooltip("按住时的调节速度（度/秒）")]
        public float pitchSpeed = 25f;
        [Tooltip("俯仰的上下限（度）")]
        public float pitchLimit = 45f;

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
            CameraPitch = 0f;
        }

        void Update()
        {
            if (Input.GetKeyDown(toggleKey)) showPanel = !showPanel;

            // 局内随时可调镜头俯仰
            if (Input.GetKey(pitchUpKey)) CameraPitch += pitchSpeed * Time.deltaTime;
            if (Input.GetKey(pitchDownKey)) CameraPitch -= pitchSpeed * Time.deltaTime;
            CameraPitch = Mathf.Clamp(CameraPitch, -pitchLimit, pitchLimit);
        }

        void OnGUI()
        {
            if (!showPanel) return;

            GUILayout.BeginArea(new Rect(14, 150, 290, 290), GUI.skin.box);
            GUILayout.Space(2);
            GUILayout.Label("开发者菜单（Tab 隐藏）");

            InfiniteStamina = GUILayout.Toggle(InfiniteStamina, " 无限体力（体力不减 / 自动回满）");
            InfiniteHp = GUILayout.Toggle(InfiniteHp, " 无限血量（玩家不掉血）");
            EnemyAlwaysDodge = GUILayout.Toggle(EnemyAlwaysDodge, " 敌人 100% 闪避（发呆窗口）");
            ThirdPersonCamera = GUILayout.Toggle(ThirdPersonCamera, " 第三人称俯视（看主角动画）");
            EnemyCamera = GUILayout.Toggle(EnemyCamera, " 敌人视角（从敌人看主角）");

            GUILayout.Space(4);
            GUILayout.Label("镜头俯仰：" + CameraPitch.ToString("F0") + " 度   (PageUp/PageDown)");
            CameraPitch = GUILayout.HorizontalSlider(CameraPitch, -pitchLimit, pitchLimit);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("-5")) CameraPitch -= 5f;
            if (GUILayout.Button("归零")) CameraPitch = 0f;
            if (GUILayout.Button("+5")) CameraPitch += 5f;
            GUILayout.EndHorizontal();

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
