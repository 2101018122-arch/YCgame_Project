using UnityEngine;

namespace Duel
{
    /// <summary>
    /// 第一人称 / 第三人称俯视 两用相机。
    /// 第一人称：贴在主角头部骨骼上（挥砍时会有自然的晃动）。
    /// 第三人称俯视：从主角头顶斜后方向下看，用来检查主角的动画表现。
    /// 用开发者菜单（Tab）里的开关切换。
    /// </summary>
    public sealed class PlayerHeadCamera : MonoBehaviour
    {
        public Transform headBone;
        public Transform cameraTransform;
        public Transform bodyRoot;
        public DuelGame game;

        [Header("第一人称")]
        [Tooltip("相对头部骨骼的偏移：右 / 上 / 前")]
        // 2026-12-08：放开高度锁定后，y 重新决定高度。0.075 = 在头骨基础上抬高 7.5cm
        // 2026-12-08 制作人要求：前后偏移由 0.03 改为 0.10（镜头往前多探 7cm）
        public Vector3 offset = new Vector3(0f, 0.075f, 0.10f);

        [Tooltip("默认的前后偏移（米）：开发者面板的「默认」按钮会回到这个值")]
        // ★ 这个值同时决定 DevCheats.Awake() 里 CameraForwardOffset 的初始值 ——
        //   而 PlayerHeadCamera.LateUpdate 只要发现 CameraForwardOffset 非 0，
        //   就会用它覆盖 offset.z。所以真正生效的是这个常量，改它才会在游戏里生效。
        public const float DefaultOffsetZ = 0.10f;

        [Tooltip("是否把相机的水平位置锁死（不跟头骨的横向移动，只保留高度起伏）")]
        public bool pinCameraHorizontal = true;

        [Tooltip("是否把相机高度固定住（不再跟头骨的上下起伏）")]
        // 2026-12-08 制作人定：放开锁定，高度重新跟随头骨起伏（offset.y 仍抬高 5cm）
        public bool pinCameraHeight = false;

        [Tooltip("固定高度（世界坐标绝对高度，单位米）")]
        public float fixedCameraHeight = 1.810f;

        [Tooltip("头骨相对玩家根节点的固定水平偏移（构建器写入，静止姿态的头骨位置）")]
        public Vector3 fixedHeadLocalOffset;

        [Tooltip("是否隐藏头部网格（把头部骨骼缩到很小）")]
        // 2026-12-08 制作人定：第一人称下把头部缩到最小（构建器里也会显式写入这两个值）
        public bool hideHeadModel = true;

        [Tooltip("头部骨骼缩放值，越小隐藏得越彻底")]
        public float hiddenHeadScale = 0.01f;

        [Header("始终朝向敌人胸口")]
        [Tooltip("自动把镜头对准敌人的胸口（关掉就保持正前方）")]
        public bool aimAtEnemyChest = true;

        [Tooltip("找不到胸骨时，用敌人位置 + 这个高度当胸口")]
        public float chestFallbackHeight = 1.15f;

        [Tooltip("胸口骨骼名字（按顺序找，取第一个存在的；骨骼带 mixamorig: 前缀也能匹配）")]
        public string[] chestBoneNames = new string[] { "Spine2", "Spine1", "Chest", "Spine" };

        [Tooltip("瞄准敌人胸口后的俯仰偏移（度）：正数 = 抬头，负数 = 低头")]
        // 2026-12-08 制作人定：低头 5 度（-5）—— 在"瞄准敌人胸口"的基础上再低 5°，
        // 敌人在画面里会上移一点。和开发者面板的 CameraPitch 是两套独立的值，会叠加。
        public float aimPitchOffset = -5f;

        [Header("受击镜头偏转（被打时镜头甩一下再慢慢回正）")]
        [Tooltip("名义基准朝向（度）：制作人按 45 描述")]
        public float hitYawBase = 45f;
        [Tooltip("名义峰值（度）：制作人按 48 描述")]
        public float hitYawPeak = 48f;
        [Tooltip("强度倍率：(48-45)×2.667 = 实际甩 8 度")]
        public float hitYawStrength = 2.667f;
        [Tooltip("甩过去用多久（秒）")]
        public float hitYawAttackTime = 0.25f;
        [Tooltip("回正用多久（秒）")]
        public float hitYawReturnTime = 0.75f;

        [Header("受击镜头推挤")]
        [Tooltip("被打时相机往侧面顶出去的距离（米），0 = 关闭")]
        public float hitPushDistance = 0.06f;

        [Header("第三人称俯视")]
        [Tooltip("相机在主角头顶上方多高")]
        public float topDownHeight = 3.6f;
        [Tooltip("相机在主角身后多少（0 = 正上方）")]
        public float topDownBack = 1.2f;
        [Tooltip("视线落点的高度（相对玩家脚底）")]
        public float topDownLookHeight = 0.85f;

        [Header("敌人视角")]
        [Tooltip("相机在敌人头部的高度")]
        public float enemyEyeHeight = 1.5f;
        [Tooltip("相机往主角方向探出多少（避免被敌人自己的身体挡住视线）")]
        public float enemyBackOffset = 0.65f;
        [Tooltip("看向主角的高度（相对玩家脚底）")]
        public float enemyLookHeight = 1.1f;

        bool posed;
        bool wasThirdPerson;
        Transform chestBone;
        bool chestSearched;

        // 受击镜头偏转的运行状态
        float hitYawTime = -1f;
        float hitYawSign = 1f;
        float currentHitYaw;
        float currentHitPush;

        // ★ 2026-12-09 打击镜头反馈，拆成两个独立系统（制作人要求分开）：
        //   shake    = 位移震动（上下/左右摆动）
        //   rollTilt = Roll 轴倾斜（画面绕视线轴转，附带下沉补偿）
        //   两者各有独立的开关/振幅/频率/时长/包络，互不影响。
        [Header("震动系统（位移）")]
        [Tooltip("攻击判定时的镜头位移动荡。可单独关闭，不影响 Roll 倾斜")]
        public CameraShake shake = new CameraShake();

        [Header("Roll 轴倾斜系统")]
        [Tooltip("攻击判定时的画面倾斜。可单独关闭，不影响震动")]
        public CameraRollTilt rollTilt = new CameraRollTilt();

        [Header("FOV 缩放系统")]
        [Tooltip("判定命中时拉一下视野。与震动同源触发，可单独关闭")]
        public CameraFovZoom fovZoom = new CameraFovZoom();

        [Header("径向模糊（后处理，与震动同源触发）")]
        [Tooltip("独立系统：自己的时长/曲线，只是和震动在同一个判定点触发")]
        public CameraRadialBlur radialBlur = new CameraRadialBlur();

        [Header("噪波垂直扫描线（后处理，与 Roll 侧倾同源）")]
        [Tooltip("独立系统：触发点跟 Roll 倾斜一致（扣血/格挡成功/拼刀成功）")]
        public CameraScanlines scanlines = new CameraScanlines();

        // FOV 基准值：第一次运行时从相机上抓一次，之后所有缩放都叠加在它上面，
        // 保证效果结束后严格回到原值（不会越跑越偏）。
        float baseFov;
        bool baseFovCaptured;

        /// <summary>只触发 FOV 缩放。</summary>
        public void TriggerFov(float strength)
        {
            if (fovZoom != null) fovZoom.Trigger(strength);
        }

        /// <summary>触发一次完整的命中反馈（震动 + FOV + 径向模糊）。三者【同源】触发。</summary>
        public void TriggerImpact(float strength, float hitSide = 0f)
        {
            TriggerShake(strength);
            TriggerRollTilt(strength, hitSide);
        }

        /// <summary>只触发震动。</summary>
        public void TriggerShake(float strength)
        {
            if (shake != null) shake.Trigger(strength);
        }

        /// <summary>只触发径向模糊（后处理）。</summary>
        public void TriggerRadialBlur(float strength)
        {
            if (radialBlur != null) radialBlur.Trigger(strength);
        }

        /// <summary>
        /// 震动 + FOV + 径向模糊 —— 这三者【同源】。
        /// DuelGame.Shake() 调它，所以三个效果永远在同一个判定点一起出现。
        /// （Roll 倾斜有独立的触发时机，不在这里。）
        /// </summary>
        public void TriggerShakeAndFov(float strength)
        {
            TriggerShake(strength);
            TriggerFov(strength);
            TriggerRadialBlur(strength);
        }

        /// <summary>只触发 Roll 倾斜。hitSide 仅当 direction = FollowHit 时生效。</summary>
        public void TriggerRollTilt(float strength, float hitSide = 0f)
        {
            if (rollTilt != null) rollTilt.Trigger(strength, hitSide);
        }

        /// <summary>只触发噪波垂直扫描线（后处理）。</summary>
        public void TriggerScanlines(float strength)
        {
            if (scanlines != null) scanlines.Trigger(strength);
        }

        /// <summary>
        /// Roll 倾斜 + 噪波扫描线 —— 这两者【同源】。
        /// DuelGame.TiltHit() 调它（扣血 / 格挡成功 / 拼刀成功），
        /// 和"震动 + FOV + 径向模糊"那条线完全分开。
        /// </summary>
        public void TriggerTiltAndScanlines(float strength, float hitSide = 0f)
        {
            TriggerRollTilt(strength, hitSide);
            TriggerScanlines(strength);
        }

        /// <summary>中断两套系统的当前反馈（重开/切场景）。</summary>
        public void ResetImpact()
        {
            if (shake != null) shake.Reset();
            if (rollTilt != null) rollTilt.Reset();
            if (fovZoom != null) fovZoom.Reset();
            if (radialBlur != null) radialBlur.Reset();
            if (scanlines != null) scanlines.Reset();
            Shader.SetGlobalFloat(DuelRadialBlurFeature.IntensityProperty, 0f);
            Shader.SetGlobalFloat(DuelScanlineFeature.IntensityProperty, 0f);
        }

        void Start()
        {
            ApplyHeadHidden();
        }

        /// <summary>
        /// 编辑模式下也应用头部缩放（制作人 2026-12-08）。
        /// Start() 只在运行时跑，所以之前在 Scene 视图里 Head 骨骼一直是 1.0，
        /// 摆位时看到的头是正常的、一进 Play 才消失，两边的观感对不上。
        /// OnValidate 在 Inspector 改动或组件加载时调用，正好用来把编辑态同步过去。
        /// </summary>
        void OnValidate()
        {
            if (Application.isPlaying) return;   // 运行时交给 Start / LateUpdate 管
            posed = false;                       // 允许重新应用（改缩放值后要能立刻看到）
            ApplyHeadHidden();
        }

        /// <summary>主角被某一侧击中：镜头按方向甩一下，随后慢慢回正。</summary>
        public void OnPlayerHit(char dir)
        {
            hitYawTime = 0f;
            // 左边被打 → 往右甩（正角度）；右边被打 → 往左甩
            hitYawSign = (dir == 'L') ? 1f : -1f;
        }

        /// <summary>当前的受击偏转角（度）。attack 时间内甩到峰值，再用 return 时间缓回。</summary>
        float EvaluateHitYaw(float dt)
        {
            if (hitYawTime < 0f) { currentHitYaw = 0f; currentHitPush = 0f; return 0f; }

            hitYawTime += dt;
            float total = hitYawAttackTime + hitYawReturnTime;
            if (hitYawTime >= total)
            {
                hitYawTime = -1f;
                currentHitYaw = 0f;
                currentHitPush = 0f;
                return 0f;
            }

            // (48-45)=3 度乘强度倍率，默认 4 倍 = 12 度，肉眼才看得出来
            float delta = (hitYawPeak - hitYawBase) * hitYawStrength;
            float k;
            if (hitYawTime <= hitYawAttackTime)
                k = Mathf.SmoothStep(0f, 1f, hitYawTime / Mathf.Max(0.01f, hitYawAttackTime));
            else
                k = 1f - Mathf.SmoothStep(0f, 1f, (hitYawTime - hitYawAttackTime) / Mathf.Max(0.01f, hitYawReturnTime));

            currentHitYaw = delta * k * hitYawSign;
            currentHitPush = hitPushDistance * k;      // 同时往侧面顶一下
            return currentHitYaw;
        }

        /// <summary>找敌人的胸口骨骼（找不到就退回"敌人位置 + 高度"）。</summary>
        Transform FindChestBone()
        {
            if (chestSearched) return chestBone;
            chestSearched = true;

            Transform enemy = (game != null && game.enemyRig != null) ? game.enemyRig.transform : null;
            if (enemy == null) return null;

            if (chestBoneNames == null || chestBoneNames.Length == 0) return null;

            // 骨骼名可能带 mixamorig: 之类的命名空间前缀，用后缀匹配
            var all = enemy.GetComponentsInChildren<Transform>(true);
            foreach (string wanted in chestBoneNames)
            {
                foreach (Transform t in all)
                {
                    if (t.name == wanted || t.name.EndsWith(":" + wanted))
                    {
                        chestBone = t;
                        return chestBone;
                    }
                }
            }
            return null;
        }

        /// <summary>敌人的胸口世界坐标。</summary>
        Vector3 GetChestPosition()
        {
            Transform bone = FindChestBone();
            if (bone != null) return bone.position;

            Transform enemy = (game != null && game.enemyRig != null) ? game.enemyRig.transform : null;
            if (enemy != null) return enemy.position + Vector3.up * chestFallbackHeight;

            return transform.position + transform.forward * 3f;
        }

        /// <summary>隐藏头部：单个蒙皮网格无法单独关某一截，缩骨骼是通用做法。</summary>
        public void ApplyHeadHidden()
        {
            if (!hideHeadModel || headBone == null || posed) return;

            headBone.localScale = Vector3.one * hiddenHeadScale;
            posed = true;
        }

        void LateUpdate()
        {
            if (cameraTransform == null) return;

            // ★ 两套系统的计时推进都放在最前面：这样即使切到敌人视角/第三人称，
            //   也会正常走完计时，不会因为没走第一人称分支而卡在中间。
            if (shake != null) shake.Tick(Time.deltaTime);
            if (rollTilt != null) rollTilt.Tick(Time.deltaTime);

            // ★ 噪波垂直扫描线：和 Roll 倾斜同源（TriggerTiltAndScanlines）。
            //   独立计时，这里只负责推进 + 写全局参数给后处理。
            if (scanlines != null)
            {
                scanlines.Tick(Time.deltaTime);
                Shader.SetGlobalFloat(DuelScanlineFeature.IntensityProperty, scanlines.Evaluate());
            }
            else
            {
                Shader.SetGlobalFloat(DuelScanlineFeature.IntensityProperty, 0f);
            }

            // ★ 径向模糊：独立系统，和震动同源触发（同一个 Shake 入口调 TriggerRadialBlur）。
            //   这里只负责推进它自己的计时、把强度写进全局参数给后处理用。
            if (radialBlur != null)
            {
                radialBlur.Tick(Time.deltaTime);
                Shader.SetGlobalFloat(DuelRadialBlurFeature.IntensityProperty, radialBlur.Evaluate());
            }
            else
            {
                Shader.SetGlobalFloat(DuelRadialBlurFeature.IntensityProperty, 0f);
            }

            // ★ FOV 缩放：放在所有视角分支之前统一应用，
            //   第一人称 / 第三人称 / 敌人视角都能看到镜头缩放。
            //   基准值只抓一次，之后永远写「基准 + 偏移」，回正时严格回到基准。
            if (fovZoom != null)
            {
                fovZoom.Tick(Time.deltaTime);
                Camera cam = cameraTransform.GetComponent<Camera>();
                if (cam != null)
                {
                    if (!baseFovCaptured)
                    {
                        baseFov = cam.fieldOfView;
                        baseFovCaptured = true;
                    }
                    cam.fieldOfView = baseFov + fovZoom.Evaluate();
                }
            }

            Transform basis = bodyRoot != null ? bodyRoot : transform;
            float hitYaw = EvaluateHitYaw(Time.deltaTime);

            // 开发者面板的"主角镜头前后"滑条（0 = 不接管，用 Inspector 里的值）
            if (Mathf.Abs(DevCheats.CameraForwardOffset) > 0.0001f)
                offset.z = DevCheats.CameraForwardOffset;

            // ---- 敌人视角：站在敌人头部，回头看主角 ----
            if (DevCheats.EnemyCamera)
            {
                Transform enemy = (game != null && game.enemyRig != null) ? game.enemyRig.transform : null;
                if (enemy != null)
                {
                    Vector3 toPlayer = basis.position - enemy.position;
                    toPlayer.y = 0f;
                    if (toPlayer.sqrMagnitude < 0.0001f) toPlayer = Vector3.back;
                    toPlayer.Normalize();

                    // 往主角方向探出一点：相机放在敌人"眼前"，她的身体就在镜头后面，不会挡视野
                    Vector3 position = enemy.position + Vector3.up * enemyEyeHeight + toPlayer * enemyBackOffset;
                    Vector3 lookAt = basis.position + Vector3.up * enemyLookHeight;

                    cameraTransform.position = position;
                    cameraTransform.rotation = Quaternion.LookRotation(lookAt - position, Vector3.up);
                    wasThirdPerson = true;
                    return;
                }
            }

            if (DevCheats.ThirdPersonCamera)
            {
                // ---- 第三人称：头顶斜后方向下看 ----
                Vector3 target = basis.position + Vector3.up * topDownLookHeight;
                Vector3 position = basis.position
                    - basis.forward * topDownBack
                    + Vector3.up * topDownHeight;

                cameraTransform.position = position;
                cameraTransform.rotation = Quaternion.LookRotation(target - position, Vector3.up);
                wasThirdPerson = true;
                return;
            }

            // ---- 第一人称：水平/高度是否跟随头骨都可以单独开关 ----
            if (headBone != null)
            {
                // ★ 水平方向：pinCameraHorizontal 打开时锁在"玩家根节点 + 头骨的固定水平偏移"上，
                //   关掉就恢复成完全跟头骨（角色转身时镜头会跟着绕）。
                Vector3 position;
                if (pinCameraHorizontal)
                {
                    Vector3 anchor = basis.position
                        + basis.rotation * new Vector3(fixedHeadLocalOffset.x, 0f, fixedHeadLocalOffset.z);

                    position = anchor
                        + basis.right * offset.x
                        + basis.forward * offset.z;

                    // 高度仍然跟头骨，保留呼吸/挥砍时的上下起伏
                    position.y = headBone.position.y + offset.y * basis.up.y;
                }
                else
                {
                    // 恢复成"完全贴头骨"：位置随头骨的横向移动/转身一起走
                    position = headBone.position
                        + basis.up * offset.y
                        + basis.forward * offset.z
                        + basis.right * offset.x;
                }

                // ★ 高度固定：不跟头骨的上下起伏（呼吸/挥砍/闪避时镜头高度纹丝不动）
                if (pinCameraHeight)
                    position.y = fixedCameraHeight;

                // ★ 2026-12-09：原来是 Random.insideUnitSphere 白噪声抖动，
                //   现在拆成两套独立系统，各自输出偏移后在这里相加：
                //     shake    → posRight / posUp（位移震荡）
                //     rollTilt → sinkUp（倾斜带来的下沉补偿）
                //   局部空间：x = 相机右、y = 相机上。用基准物体的 right/up 转世界。
                float shakeRight = 0f, shakeUp = 0f;
                if (shake != null) shake.Evaluate(out shakeRight, out shakeUp);

                float rollDeg = 0f, tiltSinkUp = 0f;
                if (rollTilt != null) rollTilt.Evaluate(out rollDeg, out tiltSinkUp);

                float offRight = shakeRight;
                float offUp = shakeUp + tiltSinkUp;
                if (Mathf.Abs(offRight) > 0.00001f || Mathf.Abs(offUp) > 0.00001f)
                    position += basis.right * offRight + basis.up * offUp;

                // 受击推挤：往被打的反方向顶出去（左被打 → 往右顶）
                if (Mathf.Abs(currentHitPush) > 0.0001f)
                    position += basis.right * (currentHitPush * hitYawSign);

                cameraTransform.position = position;

                if (aimAtEnemyChest)
                {
                    Vector3 dir = GetChestPosition() - position;
                    if (dir.sqrMagnitude > 0.0001f)
                    {
                        // ★ 2026-12-08：俯仰偏移要在 LookRotation【之前】作用到方向向量上。
                        //   原先写法 look *= Quaternion.Euler(...) 是"局部空间"旋转：
                        //   LookRotation 已经带着 19° 左右的下压角，在那个倾斜坐标系里再转 5°，
                        //   实际只挪了 0.3°（实测），而且方向还反了。
                        //   改成先绕相机的 right 轴旋转 dir，再拿它算朝向，角度就是准确的。
                        //   正数 = 抬头（dir.y 变大），负数 = 低头。
                        Quaternion pitchFix = Quaternion.AngleAxis(-aimPitchOffset, Vector3.right);
                        dir = pitchFix * dir;

                        Quaternion look = Quaternion.LookRotation(dir.normalized, Vector3.up);
                        // 局内可调的俯仰微调（正数 = 抬头）—— 同样改为作用在角度上
                        if (Mathf.Abs(DevCheats.CameraPitch) > 0.0001f)
                            look *= Quaternion.Euler(-DevCheats.CameraPitch, 0f, 0f);
                        if (Mathf.Abs(DevCheats.CameraYaw) > 0.0001f)
                            look *= Quaternion.Euler(0f, DevCheats.CameraYaw, 0f);
                        // 受击偏转：绕世界 Y 轴甩一下（正角度 = 画面往左转）
                        if (Mathf.Abs(hitYaw) > 0.0001f)
                            look = Quaternion.AngleAxis(hitYaw, Vector3.up) * look;
                        // ★ Roll 轴倾斜：绕相机自身前向轴转（局部空间乘法，所以放在最后）
                        if (Mathf.Abs(rollDeg) > 0.0001f)
                            look = look * Quaternion.Euler(0f, 0f, rollDeg);
                        cameraTransform.rotation = look;
                    }
                }
                else if (wasThirdPerson)
                {
                    cameraTransform.localRotation = Quaternion.identity;
                    wasThirdPerson = false;
                }
            }
        }
    }
}
