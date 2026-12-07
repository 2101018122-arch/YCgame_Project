using UnityEngine;

namespace Duel
{
    /// <summary>
    /// 开发者作弊菜单：Tab 显示/隐藏。
    /// 只在开发调试时使用，正式版把挂这个组件的对象删掉即可。
    /// 条目多了以后用垂直滚动条，面板高度固定在屏幕内。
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
        /// <summary>镜头左右转微调（度），正数 = 往右转</summary>
        public static float CameraYaw;

        /// <summary>
        /// 主角镜头前后偏移（米），正数 = 往前探。0 表示"用默认值"。
        /// PlayerHeadCamera 每帧读它写进 offset.z。
        /// </summary>
        public static float CameraForwardOffset;

        /// <summary>
        /// 主角左/右攻击判定时机调试（秒，从出招算到伤害结算）。
        /// -1 表示"不覆盖，用 DuelGame 里的默认值"；≥0 时每帧写进 DuelGame。
        /// </summary>
        public static float PlayerContactOverrideL = -1f;
        public static float PlayerContactOverrideR = -1f;
        /// <summary>是否正在调试判定时机（关掉就清空覆盖，用默认值）</summary>
        public static bool PlayerContactDebug;
        /// <summary>★ 动作左右互换：勾上后"按左播右动画"，用来确认左右是否接反（只影响动画，判定时间不变）</summary>
        public static bool SwapAttackSides;

        /// <summary>★ 慢放：勾上后整个游戏按 SlowMotionScale 倍速跑（看动作衔接用）</summary>
        public static bool SlowMotion;
        /// <summary>慢放倍速（1 = 正常，0.25 = 四分之一速）。由面板滑条控制</summary>
        public static float SlowMotionScale = 0.25f;

        /// <summary>★ 诊断：打印连砍/三连的动作切入时机（切入点 startSeconds、顿帧结束时刻）</summary>
        public static bool LogComboTiming;

        /// <summary>当前应该生效的时间缩放。慢放关掉时是 1</summary>
        public static float TimeScaleNow
        {
            get { return SlowMotion ? Mathf.Clamp(SlowMotionScale, 0.01f, 1f) : 1f; }
        }
        /// <summary>默认值（用于「恢复默认」按钮）</summary>
        public const float DefaultPlayerContactL = 0.42f;
        public const float DefaultPlayerContactR = 0.47f;

        DuelGame cachedGame;

        [Tooltip("俯仰调节的按键：上=抬头，下=低头")]
        public KeyCode pitchUpKey = KeyCode.PageUp;
        public KeyCode pitchDownKey = KeyCode.PageDown;
        [Tooltip("按住时的调节速度（度/秒）")]
        public float pitchSpeed = 25f;
        [Tooltip("俯仰的上下限（度）")]
        public float pitchLimit = 45f;
        [Tooltip("左右转的上下限（度）")]
        public float yawLimit = 60f;

        /// <summary>这两种视角下要藏起第一人称手牌</summary>
        public static bool HideHandCards { get { return ThirdPersonCamera || EnemyCamera; } }

        [Tooltip("打开游戏时是否显示面板")]
        public bool showPanel = true;

        [Tooltip("显示/隐藏面板的按键")]
        public KeyCode toggleKey = KeyCode.Tab;

        [Header("面板外观")]
        public float panelWidth = 300f;
        [Tooltip("面板期望高度；实际会按屏幕高度自动缩短，避免跑出屏幕外")]
        public float panelHeight = 430f;
        public float panelTop = 120f;
        public float panelLeft = 14f;
        [Tooltip("面板底部离屏幕下边缘留多少像素")]
        public float bottomMargin = 12f;

        Vector2 scroll;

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
            CameraYaw = 0f;
            CameraForwardOffset = PlayerHeadCamera.DefaultOffsetZ;
            PlayerContactOverrideL = -1f;   // -1 = 不覆盖判定时机
            PlayerContactOverrideR = -1f;
            PlayerContactDebug = false;
            SlowMotion = false;
            SlowMotionScale = 0.25f;
            Time.timeScale = 1f;
        }

        void OnDisable()
        {
            // 组件被关掉/退出时一定要把时间恢复正常，否则整个编辑器停在慢放
            Time.timeScale = 1f;
        }

        void Update()
        {
            if (Input.GetKeyDown(toggleKey)) showPanel = !showPanel;

            // ★ 慢放：每帧把时间缩放刷成目标值。
            //   用 Time.timeScale（而不是只缩游戏逻辑）——动画、位移、顿帧之外的一切
            //   都按同一比例慢下来，才看得出动作衔接。
            //   顿帧用的是 animator.speed + unscaledTime，不受这里影响。
            Time.timeScale = TimeScaleNow;

            // 局内随时可调镜头俯仰
            if (Input.GetKey(pitchUpKey)) CameraPitch += pitchSpeed * Time.unscaledDeltaTime;
            if (Input.GetKey(pitchDownKey)) CameraPitch -= pitchSpeed * Time.unscaledDeltaTime;
            CameraPitch = Mathf.Clamp(CameraPitch, -pitchLimit, pitchLimit);

            // 一键连击调试：小键盘 2/3 = 左二连/左三联，5/6 = 右二连/右三联。
            // ★ 主键盘数字 2/3/5/6 也可以触发（小键盘在 NumLock 关掉时会被系统
            //   当成方向键/Home/End 发出来，按了没反应多半是这个原因）
            if (cachedGame == null) cachedGame = Object.FindObjectOfType<DuelGame>();
            if (cachedGame != null)
            {
                if (Input.GetKeyDown(KeyCode.Keypad2) || Input.GetKeyDown(KeyCode.Alpha2)) cachedGame.DevForceCombo('L', 2);
                else if (Input.GetKeyDown(KeyCode.Keypad3) || Input.GetKeyDown(KeyCode.Alpha3)) cachedGame.DevForceCombo('L', 3);
                else if (Input.GetKeyDown(KeyCode.Keypad5) || Input.GetKeyDown(KeyCode.Alpha5)) cachedGame.DevForceCombo('R', 2);
                else if (Input.GetKeyDown(KeyCode.Keypad6) || Input.GetKeyDown(KeyCode.Alpha6)) cachedGame.DevForceCombo('R', 3);
            }
        }

        void OnGUI()
        {
            if (!showPanel) return;

            // 面板高度按屏幕自适应：游戏视口只有 424 高时，固定 430 会把底部挤出屏幕
            float available = Screen.height - panelTop - bottomMargin;
            float height = Mathf.Max(120f, Mathf.Min(panelHeight, available));

            GUILayout.BeginArea(new Rect(panelLeft, panelTop, panelWidth, height), GUI.skin.box);
            scroll = GUILayout.BeginScrollView(scroll, GUILayout.ExpandHeight(true));

            GUILayout.Label("开发者菜单（Tab 隐藏）");

            InfiniteStamina = GUILayout.Toggle(InfiniteStamina, " 无限体力（体力不减 / 自动回满）");
            InfiniteHp = GUILayout.Toggle(InfiniteHp, " 无限血量（玩家不掉血）");
            EnemyAlwaysDodge = GUILayout.Toggle(EnemyAlwaysDodge, " 敌人 100% 闪避（发呆窗口）");
            ThirdPersonCamera = GUILayout.Toggle(ThirdPersonCamera, " 第三人称俯视（看主角动画）");
            EnemyCamera = GUILayout.Toggle(EnemyCamera, " 敌人视角（从敌人看主角）");

            // ---------------- 位移限制 ----------------
            PlayerAnimRig animRig = Object.FindObjectOfType<PlayerAnimRig>();
            if (animRig != null)
            {
                GUILayout.Space(6);
                GUILayout.Label("—— 主角位移 ——");
                animRig.fullyFree = GUILayout.Toggle(animRig.fullyFree,
                    " 完全自由（关掉所有位移/朝向修正，复现旧bug）");
                if (animRig.fullyFree)
                {
                    GUILayout.Label("已完全放开：动画怎么动就怎么动");
                }
                else
                {
                    animRig.limitHorizontalDrift = GUILayout.Toggle(animRig.limitHorizontalDrift,
                        " 限制横向位移（关掉 = 完全跟着动画走）");
                    if (!animRig.limitHorizontalDrift)
                        GUILayout.Label("已放开：角色会随动画冲出原位");
                }
            }

            // ---------------- 慢放 ----------------
            GUILayout.Space(6);
            GUILayout.Label("—— 慢放（看动作衔接）——");
            SlowMotion = GUILayout.Toggle(SlowMotion, " 启用慢放");

            if (SlowMotion)
            {
                GUILayout.Label("速度：" + (SlowMotionScale * 100f).ToString("F0") + "%  （" +
                                (SlowMotionScale <= 0f ? "-" : (1f / SlowMotionScale).ToString("F1")) + " 倍慢）");
                SlowMotionScale = GUILayout.HorizontalSlider(SlowMotionScale, 0.02f, 1f);

                GUILayout.BeginHorizontal();
                if (GUILayout.Button("50%")) SlowMotionScale = 0.5f;
                if (GUILayout.Button("25%")) SlowMotionScale = 0.25f;
                if (GUILayout.Button("10%")) SlowMotionScale = 0.1f;
                if (GUILayout.Button("正常")) { SlowMotion = false; SlowMotionScale = 0.25f; }
                GUILayout.EndHorizontal();

                GUILayout.Label("当前 timeScale = " + Time.timeScale.ToString("F2"));
            }

            // ---------------- 镜头 ----------------
            GUILayout.Space(6);
            GUILayout.Label("—— 镜头 ——");
            GUILayout.Label("俯仰：" + CameraPitch.ToString("F0") + " 度   (PageUp/PageDown)");
            CameraPitch = GUILayout.HorizontalSlider(CameraPitch, -pitchLimit, pitchLimit);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("-5")) CameraPitch -= 5f;
            if (GUILayout.Button("归零")) CameraPitch = 0f;
            if (GUILayout.Button("+5")) CameraPitch += 5f;
            GUILayout.EndHorizontal();

            // ---------------- 镜头左右 ----------------
            GUILayout.Space(6);
            GUILayout.Label("—— 镜头左右 ——");
            GUILayout.Label("左右：" + CameraYaw.ToString("F0") + " 度（正 = 往右转）");
            CameraYaw = GUILayout.HorizontalSlider(CameraYaw, -yawLimit, yawLimit);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("-5")) CameraYaw -= 5f;
            if (GUILayout.Button("归零")) CameraYaw = 0f;
            if (GUILayout.Button("+5")) CameraYaw += 5f;
            GUILayout.EndHorizontal();

            // ---------------- 主角朝向 ----------------
            GUILayout.Space(6);
            GUILayout.Label("—— 主角朝向 ——");
            GUILayout.Label("修正：" + PlayerModelYaw.ToString("F0") + " 度");
            PlayerModelYaw = GUILayout.HorizontalSlider(PlayerModelYaw, -180f, 180f);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("-15")) PlayerModelYaw -= 15f;
            if (GUILayout.Button("归零")) PlayerModelYaw = 0f;
            if (GUILayout.Button("+15")) PlayerModelYaw += 15f;
            GUILayout.EndHorizontal();

            // ---------------- 主角镜头前后 ----------------
            if (CameraForwardOffset == 0f) CameraForwardOffset = PlayerHeadCamera.DefaultOffsetZ;
            GUILayout.Space(6);
            GUILayout.Label("—— 主角镜头前后 ——");
            GUILayout.Label("前后：" + CameraForwardOffset.ToString("F2") + " m（正 = 往前探）");
            CameraForwardOffset = GUILayout.HorizontalSlider(CameraForwardOffset, -0.60f, 0.60f);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("-0.1")) CameraForwardOffset -= 0.1f;
            if (GUILayout.Button("默认")) CameraForwardOffset = PlayerHeadCamera.DefaultOffsetZ;
            if (GUILayout.Button("+0.1")) CameraForwardOffset += 0.1f;
            GUILayout.EndHorizontal();

            // ---------------- 主角攻击判定时机（调试） ----------------
            DuelGame duelGame = cachedGame != null ? cachedGame : (cachedGame = Object.FindObjectOfType<DuelGame>());
            if (duelGame != null)
            {
                GUILayout.Space(6);
                GUILayout.Label("—— 主角攻击判定时机（调试）——");

                bool wasDebug = PlayerContactDebug;
                PlayerContactDebug = GUILayout.Toggle(PlayerContactDebug, " 启用判定时机调试");

                if (PlayerContactDebug)
                {
                    // 刚打开调试：用当前生效值作为起点，避免跳变
                    if (!wasDebug)
                    {
                        PlayerContactOverrideL = duelGame.GetPlayerContactTime('L');
                        PlayerContactOverrideR = duelGame.GetPlayerContactTime('R');
                    }

                    PlayerContactOverrideL = ContactRow("左斩", PlayerContactOverrideL);
                    PlayerContactOverrideR = ContactRow("右斩", PlayerContactOverrideR);

                    if (GUILayout.Button("恢复默认（左 550 / 右 420 ms）"))
                    {
                        PlayerContactOverrideL = DefaultPlayerContactL;
                        PlayerContactOverrideR = DefaultPlayerContactR;
                    }
                }
                else
                {
                    // 关掉调试：清掉覆盖，回到 DuelGame 里的值
                    PlayerContactOverrideL = -1f;
                    PlayerContactOverrideR = -1f;
                    GUILayout.Label("当前生效：左 " + (duelGame.GetPlayerContactTime('L') * 1000f).ToString("F0") +
                                    " ms ／ 右 " + (duelGame.GetPlayerContactTime('R') * 1000f).ToString("F0") + " ms");
                }

                // ---------------- 连砍 / 三联砍 判定帧（调试） ----------------
                GUILayout.Space(8);
                GUILayout.Label("—— 二连砍 判定帧 ——");
                duelGame.comboContact1L = ContactMsRow("第1刀(左)", duelGame.comboContact1L);
                duelGame.comboContact2L = ContactMsRow("第2刀(左)", duelGame.comboContact2L);
                duelGame.comboContact1R = ContactMsRow("第1刀(右)", duelGame.comboContact1R);
                duelGame.comboContact2R = ContactMsRow("第2刀(右)", duelGame.comboContact2R);

                GUILayout.Space(8);
                GUILayout.Label("—— 三联砍 判定帧 ——");
                duelGame.tripleContact1L = ContactMsRow("第1刀(左)", duelGame.tripleContact1L);
                duelGame.tripleContact2L = ContactMsRow("第2刀(左)", duelGame.tripleContact2L);
                duelGame.tripleContact3L = ContactMsRow("第3刀(左)", duelGame.tripleContact3L);
                duelGame.tripleContact1R = ContactMsRow("第1刀(右)", duelGame.tripleContact1R);
                duelGame.tripleContact2R = ContactMsRow("第2刀(右)", duelGame.tripleContact2R);
                duelGame.tripleContact3R = ContactMsRow("第3刀(右)", duelGame.tripleContact3R);

                GUILayout.BeginHorizontal();
                if (GUILayout.Button("左三联套用实测峰值 600/1170/1700"))
                {
                    // 实测：剑尖最接近敌人的三个时刻（0.01s 精度采样三联片段）
                    duelGame.tripleContact1L = 0.600f;
                    duelGame.tripleContact2L = 1.170f;
                    duelGame.tripleContact3L = 1.700f;
                }
                if (GUILayout.Button("恢复 440/800/1400"))
                {
                    duelGame.tripleContact1L = 0.44f;
                    duelGame.tripleContact2L = 0.80f;
                    duelGame.tripleContact3L = 1.40f;
                }
                GUILayout.EndHorizontal();

                // ---------------- 敌人判定时机（调试） ----------------
                EnemyRig enemyRig = Object.FindObjectOfType<EnemyRig>();
                if (enemyRig != null)
                {
                    GUILayout.Space(8);
                    GUILayout.Label("—— 敌人判定时机（一刀）——");
                    enemyRig.contactLMs = EnemyContactRow("左劈", enemyRig.contactLMs);
                    enemyRig.contactRMs = EnemyContactRow("右劈", enemyRig.contactRMs);
                    GUILayout.Label("左劈动画 " + enemyRig.GetAttackClipLengthPublic('L').ToString("F2") + "s ／ 右劈 " +
                                    enemyRig.GetAttackClipLengthPublic('R').ToString("F2") + "s");
                }

                // 一键连击（也可以用小键盘 2/3/5/6）
                GUILayout.Space(8);
                GUILayout.Label("—— 一键连击（小键盘 2/3 = 左，5/6 = 右）——");
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("左二连 (2)")) duelGame.DevForceCombo('L', 2);
                if (GUILayout.Button("左三联 (3)")) duelGame.DevForceCombo('L', 3);
                GUILayout.EndHorizontal();
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("右二连 (5)")) duelGame.DevForceCombo('R', 2);
                if (GUILayout.Button("右三联 (6)")) duelGame.DevForceCombo('R', 3);
                GUILayout.EndHorizontal();

                // 左右动作是否接反的对照开关
                GUILayout.Space(6);
                SwapAttackSides = GUILayout.Toggle(SwapAttackSides, " 动作左右互换（按左播右动画，用于对照）");
            }

            GUILayout.Space(10);
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        /// <summary>一行判定时机调节：滑条 + 毫秒级步进。返回新值。</summary>
        static float ContactRow(string label, float value)
        {
            GUILayout.Label(label + "：" + (value * 1000f).ToString("F0") + " ms");
            value = GUILayout.HorizontalSlider(value, 0f, 1.2f);

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("-50")) value -= 0.05f;
            if (GUILayout.Button("-10")) value -= 0.01f;
            if (GUILayout.Button("+10")) value += 0.01f;
            if (GUILayout.Button("+50")) value += 0.05f;
            GUILayout.EndHorizontal();

            return Mathf.Clamp(value, 0f, 1.2f);
        }

        /// <summary>敌人判定时机的一行：滑条 + 毫秒步进（直接改 EnemyRig 上的毫秒值）。返回新值。</summary>
        static float EnemyContactRow(string label, float ms)
        {
            GUILayout.Label(label + "：" + ms.ToString("F0") + " ms");
            float v = GUILayout.HorizontalSlider(ms, 0f, 3200f);

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("-50")) v -= 50f;
            if (GUILayout.Button("-10")) v -= 10f;
            if (GUILayout.Button("+10")) v += 10f;
            if (GUILayout.Button("+50")) v += 50f;
            GUILayout.EndHorizontal();

            return Mathf.Clamp(v, 0f, 3200f);
        }

        /// <summary>
        /// 连砍/三联的判定帧调节：直接改 DuelGame 上的字段（立即生效，不用覆盖机制）。
        /// 传入的是"秒"，显示成毫秒。
        /// </summary>
        static float ContactMsRow(string label, float valueSeconds)
        {
            float ms = valueSeconds * 1000f;
            GUILayout.Label(label + "：" + ms.ToString("F0") + " ms");
            float v = GUILayout.HorizontalSlider(ms, 0f, 2200f);

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("-50")) v -= 50f;
            if (GUILayout.Button("-10")) v -= 10f;
            if (GUILayout.Button("+10")) v += 10f;
            if (GUILayout.Button("+50")) v += 50f;
            GUILayout.EndHorizontal();

            return Mathf.Clamp(v, 0f, 2200f) / 1000f;
        }
    }
}
