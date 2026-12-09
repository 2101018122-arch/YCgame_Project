using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using System.Collections.Generic;

namespace Duel.EditorTools
{
    /// <summary>
    /// 生成 3D 竖切场景：竞技场 + 第一人称手臂 + 王城守卫占位骨架 + 3D 实体牌 + HUD。
    /// 菜单：Tools/Duel/Build 3D Vertical Slice
    /// 所有几何体都是占位，等制作人提供的 FBX 到位后逐个替换。
    /// </summary>
    public static class DuelSceneBuilder
    {
        /// <summary>
        /// 敌人模型的朝向基准（modelHolder 的本地 Y 轴角度）。
        /// 待机 / 左砍 / 受击 / 死亡 都由这个值决定，转身曲线在它之上叠加。
        ///
        /// ★ 2026-12-08 制作人定：baseYaw 是固定基准，取值 40°（与主角 bodyBaseYaw 一致），
        ///   不参与任何调节。需要修正的**单个动作**一律走 AttackYawOffsetL/R。
        ///   注意 Enemy_Guard 根节点本身是 identity（2026-12-07 去掉过 180°），
        ///   补偿集中放在这里和 AttackYawOffset 上，不要往根节点上加。
        /// </summary>
        const float EnemyFacingYaw = 220f;   // 固定基准 40° + 180°

        /// <summary>敌人在父节点下的水平偏移。
        /// Enemy_Guard 根节点是 identity（2026-12-07 去掉过 180° 补偿），
        /// 所以 local 轴就是世界轴，这里的值直接对应世界坐标偏移。</summary>
        const float EnemyHolderX = 0f;     // 制作人 2026-12-07：归零，让敌人正对站位中心
        const float EnemyHolderZ = 0f;

        /// <summary>模型在容器内部的额外偏移/朝向（制作人手调确认的值）。</summary>
        const float EnemyModelLocalX = 0f;   // 制作人 2026-12-07：归零，模型不再偏离容器中心
        const float EnemyModelYaw = 0f;

        /// <summary>
        /// 劈砍动画自带的朝向补偿角。
        /// 右攻击是旋身斩，容器 Y 需要落在 -60°（制作人确认过），
        /// 待机 baseYaw = 38.06，所以补偿 = -60 - 38.06 = -98.06°。
        /// 动画被打断时 EnemyRig.ResetToHome() 会把角度和位置一起归零。
        /// </summary>
        /// <summary>
        /// 劈砍动画自带的朝向补偿角（叠加在 baseYaw 之上，见 EnemyRig.ApplyFacing）。
        ///
        /// ★ 2026-12-08 制作人定：右砍单独补 140°。
        ///   推导：最初是 40° 基准；整体转 180° 后（baseYaw 220）右砍表现出的方向是错的，
        ///   说明这条动画在 180° 翻转后需要单独的修正量，取值 140°。
        ///   左砍不需要额外补偿，保持 0。
        /// </summary>
        const float AttackYawOffsetL = 0f;
        const float AttackYawOffsetR = 0f;

        const string ScenePath = "Assets/Scenes/Duel_Arena.unity";
        const string MaterialFolder = "Assets/Materials/Duel";

        static Material stoneDark;
        static Material stoneLight;
        static Material pillar;
        static Material armor;
        static Material armorEdge;
        static Material blade;
        static Material visor;
        static Material skin;
        static Material sleeve;
        static Material arrowLeft;
        static Material arrowRight;

        [MenuItem("Tools/Duel/Build 3D Vertical Slice", priority = 0)]
        public static void Build()
        {
            var active = EditorSceneManager.GetActiveScene();
            if (active.isDirty && !string.IsNullOrEmpty(active.path))
            {
                EditorSceneManager.SaveScene(active);
            }

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            CreateMaterials();
            ConfigureEnvironment();

            Camera camera = BuildCamera();
            Transform playerRoot = BuildPlayerRoot(camera.transform);
            BuildLighting();
            BuildArena();

            EnemyRig enemyRig = BuildEnemy();
            // 主角：全身蒙皮模型 + 动画（不再用占位几何体手臂）
            PlayerAnimRig armsRig = playerRoot.GetComponent<PlayerAnimRig>();
            DuelHud hud = BuildHud();
            // ★ 2026-12-09 伤害飘字：独立系统 + 独立 Canvas（制作人要求单独一个系统）
            DamageNumbers damageNumbers = BuildDamageNumbers();
            // ★ 2026-12-09 血液特效系统（KriptoFX 预制体池）
            BloodFx bloodFx = BuildBloodFx();
            CardHandView cards = BuildCardHand(camera.transform);
            DuelFx fx = BuildFx(camera.transform);
            DuelAudio audio = BuildAudio();

            DuelGame game = BuildGameSystem(enemyRig, armsRig, hud, cards, fx, camera.transform);
            game.damageNumbers = damageNumbers;
            game.bloodFx = bloodFx;
            // ★ 2026-12-09 制作人：血液等顿帧结束再播，延迟 = 顿帧时长 150ms
            game.bloodSpawnDelay = 0.15f;

            enemyRig.game = game;
            // 敌人一刀的接触时刻（毫秒，从攻击动画开头算）。
            // ★ 2026-12-08 制作人实测更新：左 475 / 右 430（原 940 / 1051）。
            //   这个值大于 0 时会直接生效，不再走 attackContactFraction / AdvanceMs 那套推算
            //   （见 EnemyRig.GetAttackContactTime）。
            enemyRig.contactLMs = 475f;
            enemyRig.contactRMs = 430f;
            // ★ 2026-12-08 受击闪白（制作人定的最终形态）：
            //   最早是「0~1 线性衰减、封顶 85% 白」的渐变，但换卡通材质后完全失效
            //   （baseColor 本身就是 (1,1,1)，Lerp 到白等于没变）。
            //   中途改成「纯白定格 2 帧硬切」，制作人反馈"恢复太快，之前 15 帧带淡出的好"。
            //   现在是「倍率渐变」：hitFlash 1→0，boost 在 hitFlashBoost→1 之间插值，
            //   淡出时长 hitFlashFadeTime = 0.25s ≈ 60fps 下 15 帧。
            enemyRig.hitFlashFadeTime = 0.25f;
            enemyRig.hitFlashBoost = 3f;
            // ★ 2026-12-08 受击形变强度（制作人逐步收敛的结果）：
            //   0.85/1.10 → 太明显 → 0.94/1.04 → 还是太明显
            //   → 最终定：横向压 1.5%、纵向拉 0.7%，即 0.985 / 1.007。
            //   纵向尤其要小，稍大一点就会觉得人物被扯长了。
            enemyRig.squashScaleX = 0.985f;
            enemyRig.squashScaleY = 1.007f;
            armsRig.game = game;
            hud.game = game;
            cards.game = game;
            fx.game = game;
            audio.game = game;
            game.audio = audio;

            AttackIndicator indicator = Object.FindObjectOfType<AttackIndicator>();
            if (indicator != null)
            {
                indicator.game = game;
                indicator.lookTarget = camera.transform;
            }

            // 相机位置改由头部骨骼接管，震屏也交给它
            PlayerHeadCamera headCamera = Object.FindObjectOfType<PlayerHeadCamera>();
            if (headCamera != null)
            {
                headCamera.game = game;
                game.headCamera = headCamera;
                game.externalCameraControl = true;
                // 顿帧（hit stop）分档：轻 125 / 中 150 / 重 175ms（制作人 2026-12-06 调短）
                game.hitStopLightMs = 125f;
                game.hitStopMediumMs = 150f;
                game.hitStopHeavyMs = 175f;
                // 分档门槛：伤害 ≤8 轻，9~19 中，≥20 重
                game.lowDamageCap = 8f;
                game.highDamageMin = 20f;
                game.maxEnemyReactionDelayMs = 0f;
                // 主角攻击判定时机（2026-12-09 更新：左斩 430ms / 右斩 470ms）
                game.playerContactTimeL = 0.430f;
                game.playerContactTimeR = 0.470f;
                // 主角攻击命中时，主角自己的挥砍也顿帧（命中瞬间双方一起定住）
                game.playerAttackFreezesSelf = true;
                // 连砍两刀的两个判定时刻
                //   2026-12-08 修正右二刀：830 → 820ms（830 是旧代码遗留的错误值）
                game.comboContact1L = 0.42f;
                game.comboContact2L = 0.875f;
                game.comboContact1R = 0.50f;
                game.comboContact2R = 0.820f;
                game.comboSecondHitMultiplier = 1.2f;
                // 三联砍三个判定点（2026-12-08 更新右三刀：左 440/900/1370ms，右 520/820/1310ms）
                game.tripleContact1L = 0.44f;
                game.tripleContact2L = 0.900f;
                game.tripleContact3L = 1.370f;
                game.tripleContact1R = 0.52f;
                game.tripleContact2R = 0.820f;
                game.tripleContact3R = 1.310f;
                game.comboThirdHitMultiplier = 1.5f;
                // ★ 2026-12-08 关闭：之前让右三联第三段借用左三联动画（旧 z-40 动作的权宜方案），
                //   现在左右三连都是 z-40 新版、时长一致（2.10s），各自播自己的动画，
                //   判定时刻用 tripleContact3R(1.26s)。关掉后右三联第三刀不再串成左三联。
                game.useLeftTailForRightTriple = false;
            }

            // ★ 2026-12-08：工程已切到 URP，收尾前把残留的 Standard 材质统一换成 URP 版本。
            //   构建器内部有十几处 new Material(Shader.Find("Standard"))（地板、柱子、路、占位几何体等），
            //   每次重建都会把材质改回 Standard —— 在 URP 下就是一片粉红。
            //   与其逐个改那十几处，不如在保存前统一扫一遍场景里的 Renderer，
            //   把 Standard 材质就地换成 URP/Lit（属性名一一对应，贴图/颜色都能带过去）。
            FixStandardMaterialsForUrp(scene);

            // ★ 2026-12-08：把主角 / 敌人换成卡通材质（ASP/Character）。
            //   放在 URP 兜底之后，这样不会被 Standard→URP/Lit 那一步覆盖回去。
            ApplyToonMaterials(scene);

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, ScenePath);
            AssetDatabase.Refresh();

            Debug.Log("[DuelSceneBuilder] 3D 竖切场景已生成：" + ScenePath +
                      "（A 向左 / D 向右 / R 重开；1 敌人 + 斩击/格挡/闪避）");
        }

        // ---------------- 环境 ----------------
        static void ConfigureEnvironment()
        {
            // ★ 2026-12-08：加天空盒（ASP 包里的 Skybox Anime，基于 sky3.hdr 晴空全景图）。
            //   相机原来用 SolidColor 纯色（近黑），换成 Skybox 之后才看得到天空。
            //   曝光 0.59 是 AnimeScene 用的值，最亮，配卡通角色风格统一。
            Material sky = AssetDatabase.LoadAssetAtPath<Material>(
                "Assets/ASP/Demo/Materials/DemoMaterials/Skybox Anime.mat");
            if (sky != null)
            {
                RenderSettings.skybox = sky;
                RenderSettings.sun = null;   // 让 URP 用场景里的主光，不用天空盒里的太阳
            }

            // ★ 环境光改用天空盒采样（原来 Flat 的深蓝会把天空盖掉）：
            //   AmbientMode.Skybox 让天空盒参与间接光，雪地会被天空染上淡淡的蓝。
            if (sky != null)
            {
                RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Skybox;
                RenderSettings.ambientIntensity = 1f;
            }
            else
            {
                RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
                RenderSettings.ambientLight = new Color(0.16f, 0.19f, 0.27f);
            }

            // 雾：原来近黑的雾色会和明亮天空撞得很突兀，改成贴近天空的淡蓝白。
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = new Color(0.62f, 0.74f, 0.88f);
            RenderSettings.fogStartDistance = 26f;
            RenderSettings.fogEndDistance = 90f;
        }

        static Camera BuildCamera()
        {
            GameObject go = new GameObject("Main Camera");
            go.tag = "MainCamera";
            go.transform.position = new Vector3(0f, 1.62f, 0f);

            Camera camera = go.AddComponent<Camera>();
            camera.fieldOfView = 70f;
            camera.nearClipPlane = 0.03f;
            camera.farClipPlane = 240f;
            // ★ 2026-12-08：SolidColor → Skybox，否则渲染设置里的天空盒不会显示
            camera.clearFlags = CameraClearFlags.Skybox;
            camera.backgroundColor = new Color(0.04f, 0.05f, 0.08f);
            camera.allowHDR = true;
            camera.allowMSAA = true;

            go.AddComponent<AudioListener>();
            return camera;
        }

        static void BuildLighting()
        {
            GameObject keyObject = new GameObject("Light_Key");
            keyObject.transform.rotation = Quaternion.Euler(48f, -28f, 0f);
            Light key = keyObject.AddComponent<Light>();
            key.type = LightType.Directional;
            key.color = new Color(0.62f, 0.72f, 0.95f);
            key.intensity = 0.72f;
            key.shadows = LightShadows.Soft;

            // 地面换成雪地后反光强得多，补光灯强度整体压低，否则地面中心会一片死白
            PointLight("Light_EnemyWarm", new Vector3(0f, 2.2f, 1.6f), new Color(1f, 0.88f, 0.76f), 1.5f, 9f);
            PointLight("Light_Rim", new Vector3(0f, 2.6f, 4.3f), new Color(0.45f, 0.6f, 1f), 1.1f, 11f);
            PointLight("Light_Player", new Vector3(0f, 1.4f, -2.2f), new Color(0.55f, 0.62f, 0.85f), 0.7f, 8f);
        }

        static void PointLight(string name, Vector3 position, Color color, float intensity, float range)
        {
            GameObject go = new GameObject(name);
            go.transform.position = position;
            Light light = go.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = color;
            light.intensity = intensity;
            light.range = range;
            light.shadows = LightShadows.None;
        }

        // 雪地长街参数
        const float RoadTileSize = 8f;      // 每块正方形地砖边长（米）
        const int RoadTileCount = 12;       // 向 +Z 延伸多少块（12 × 8 = 96m）
        const float HexPillarSpacing = 5f;  // 立柱前后间距
        const float HexPillarOffsetX = 4f;  // 立柱横向位置（±4m，两排相距 8m）
        const float HexPillarHeight = 10f;  // 立柱高度

        static void BuildArena()
        {
            GameObject arena = new GameObject("Arena");

            // 地面：制作人给的雪地鹅卵石贴图（贴图缺失时自动退回纯色石材）
            Material snowFloor = EnsureSnowFloorMaterial();
            Material floorMat = snowFloor != null ? snowFloor : stoneDark;

            // ★ 正方形地砖，朝主角正前方（+Z）一块接一块铺过去；玩家背后也垫一块
            for (int i = -1; i < RoadTileCount; i++)
            {
                float z = (i + 0.5f) * RoadTileSize;
                Cube(arena.transform, "Road_" + (i + 1), new Vector3(0f, -0.2f, z),
                    new Vector3(RoadTileSize, 0.4f, RoadTileSize), floorMat);
            }

            float roadLength = RoadTileCount * RoadTileSize;

            // 地面碰撞体：覆盖整条路（顶面 y ≈ 0）
            GameObject floorPhysics = new GameObject("Floor_Physics");
            floorPhysics.transform.SetParent(arena.transform, false);
            floorPhysics.transform.localPosition = new Vector3(0f, -4.0f, (roadLength - RoadTileSize) * 0.5f);
            BoxCollider floorBox = floorPhysics.AddComponent<BoxCollider>();
            floorBox.size = new Vector3(24f, 8f, roadLength + 40f);

            // ★ 六角形立柱：横向 ±4m，每 5m 一对，10m 高，一直排到路的尽头
            Mesh hexMesh = BuildHexPrism(0.5f, HexPillarHeight);
            Material pillarMat = EnsurePillarMaterial() ?? pillar;
            int pillarCount = Mathf.Max(1, Mathf.FloorToInt((roadLength - HexPillarSpacing) / HexPillarSpacing) + 1);
            for (int i = 0; i < pillarCount; i++)
            {
                float z = i * HexPillarSpacing;
                HexPillar(arena.transform, "Hex_L" + i, new Vector3(-HexPillarOffsetX, HexPillarHeight * 0.5f, z), hexMesh, pillarMat);
                HexPillar(arena.transform, "Hex_R" + i, new Vector3(HexPillarOffsetX, HexPillarHeight * 0.5f, z), hexMesh, pillarMat);
            }

            // 地面中心标记：制作人 2026-12-07 要求去掉（地板上不要圆片）
            // Cylinder(arena.transform, "CenterMark", new Vector3(0f, 0.030f, 0f), new Vector3(1.2f, 0.01f, 1.2f), visor);
        }

        /// <summary>生成一个六角棱柱网格（半径 radius、总高 height，以中心为原点）。</summary>
        static Mesh BuildHexPrism(float radius, float height)
        {
            const int sides = 6;
            float half = height * 0.5f;
            var vertices = new System.Collections.Generic.List<Vector3>();
            var triangles = new System.Collections.Generic.List<int>();
            var uvs = new System.Collections.Generic.List<Vector2>();

            // 侧面：每个面一个四边形（两三角形），顶点不共享 → 法线是平的，棱角分明
            for (int i = 0; i < sides; i++)
            {
                float a0 = (i * Mathf.PI * 2f) / sides;
                float a1 = ((i + 1) * Mathf.PI * 2f) / sides;
                Vector3 p0 = new Vector3(Mathf.Cos(a0) * radius, -half, Mathf.Sin(a0) * radius);
                Vector3 p1 = new Vector3(Mathf.Cos(a1) * radius, -half, Mathf.Sin(a1) * radius);
                Vector3 p2 = new Vector3(p1.x, half, p1.z);
                Vector3 p3 = new Vector3(p0.x, half, p0.z);

                int v = vertices.Count;
                vertices.Add(p0); vertices.Add(p1); vertices.Add(p2); vertices.Add(p3);
                // 六面横向展开到 0~1，纵向 0~1（材质里再平铺）
                float u0 = (float)i / sides;
                float u1 = (float)(i + 1) / sides;
                uvs.Add(new Vector2(u0, 0f)); uvs.Add(new Vector2(u1, 0f));
                uvs.Add(new Vector2(u1, 1f)); uvs.Add(new Vector2(u0, 1f));

                triangles.Add(v); triangles.Add(v + 2); triangles.Add(v + 1);
                triangles.Add(v); triangles.Add(v + 3); triangles.Add(v + 2);
            }

            // 顶/底盖
            for (int cap = 0; cap < 2; cap++)
            {
                float y = cap == 0 ? -half : half;
                Vector3 center = new Vector3(0f, y, 0f);
                int cIndex = vertices.Count;
                vertices.Add(center);
                uvs.Add(new Vector2(0.5f, 0.5f));
                int ringStart = vertices.Count;
                for (int i = 0; i < sides; i++)
                {
                    float a = (i * Mathf.PI * 2f) / sides;
                    vertices.Add(new Vector3(Mathf.Cos(a) * radius, y, Mathf.Sin(a) * radius));
                    uvs.Add(new Vector2(Mathf.Cos(a) * 0.5f + 0.5f, Mathf.Sin(a) * 0.5f + 0.5f));
                }
                for (int i = 0; i < sides; i++)
                {
                    int n = (i + 1) % sides;
                    triangles.Add(cIndex);
                    if (cap == 0) { triangles.Add(ringStart + n); triangles.Add(ringStart + i); }
                    else { triangles.Add(ringStart + i); triangles.Add(ringStart + n); }
                }
            }

            var mesh = new Mesh();
            mesh.name = "HexPrism";
            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0);
            mesh.SetUVs(0, uvs);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();

            string assetPath = "Assets/Meshes/HexPrism_" + radius.ToString("F2") + "x" + height.ToString("F0") + ".asset";
            EnsureFolder("Assets/Meshes");
            if (AssetDatabase.LoadAssetAtPath<Mesh>(assetPath) != null) AssetDatabase.DeleteAsset(assetPath);
            AssetDatabase.CreateAsset(mesh, assetPath);
            AssetDatabase.SaveAssets();
            return AssetDatabase.LoadAssetAtPath<Mesh>(assetPath);
        }

        static GameObject HexPillar(Transform parent, string name, Vector3 localPosition, Mesh mesh, Material material)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPosition;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = material;
            return go;
        }

        // ---------------- 敌人 ----------------
        static EnemyRig BuildEnemy()
        {
            GameObject root = new GameObject("Enemy_Guard");
            // ★ 2026-12-08 制作人定：敌人靠近主角，Z 由 2.55 改 1.75（拉近 0.8m）
            root.transform.position = new Vector3(0f, 0.02f, 1.75f);
            // 制作人 2026-12-07：去掉 180° 补偿，根节点朝正前方
            root.transform.rotation = Quaternion.identity;

            EnemyRig rig = root.AddComponent<EnemyRig>();

            // 腿
            Capsule(root.transform, "Leg_L", new Vector3(0.24f, 0.52f, 0f), new Vector3(0.34f, 0.52f, 0.34f), armor);
            Capsule(root.transform, "Leg_R", new Vector3(-0.24f, 0.52f, 0f), new Vector3(0.34f, 0.52f, 0.34f), armor);

            GameObject body = new GameObject("Body");
            body.transform.SetParent(root.transform, false);

            Cube(body.transform, "Pelvis", new Vector3(0f, 0.92f, 0f), new Vector3(0.58f, 0.34f, 0.46f), armor);
            Cube(body.transform, "Torso", new Vector3(0f, 1.36f, 0f), new Vector3(0.78f, 0.92f, 0.48f), armor);
            Cube(body.transform, "Belt", new Vector3(0f, 0.98f, 0f), new Vector3(0.62f, 0.1f, 0.5f), armorEdge);

            GameObject head = new GameObject("Head");
            head.transform.SetParent(body.transform, false);
            head.transform.localPosition = new Vector3(0f, 1.98f, 0f);
            Sphere(head.transform, "Skull", Vector3.zero, new Vector3(0.42f, 0.44f, 0.42f), armor);
            Cube(head.transform, "Visor", new Vector3(0f, 0.01f, 0.19f), new Vector3(0.3f, 0.06f, 0.05f), visor);

            Sphere(body.transform, "Pauldron_L", new Vector3(0.45f, 1.74f, 0f), new Vector3(0.3f, 0.26f, 0.3f), armorEdge);
            Sphere(body.transform, "Pauldron_R", new Vector3(-0.45f, 1.74f, 0f), new Vector3(0.3f, 0.26f, 0.3f), armorEdge);

            Transform armLeft = BuildArm(body.transform, "Arm_ScreenLeft", 1f);
            Transform armRight = BuildArm(body.transform, "Arm_ScreenRight", -1f);

            rig.torso = body.transform;
            rig.head = head.transform;
            rig.shoulderScreenLeft = armLeft;
            rig.shoulderScreenRight = armRight;
            rig.weaponLeft = armLeft.Find("Elbow/Weapon");
            rig.weaponRight = armRight.Find("Elbow/Weapon");
            rig.tipLeft = rig.weaponLeft.Find("Tip");
            rig.tipRight = rig.weaponRight.Find("Tip");

            rig.bodyRenderers = root.GetComponentsInChildren<Renderer>();
            rig.weaponRenderers = new Renderer[0];
            var weaponMeshes = new System.Collections.Generic.List<Renderer>();
            weaponMeshes.AddRange(rig.weaponLeft.GetComponentsInChildren<Renderer>());
            weaponMeshes.AddRange(rig.weaponRight.GetComponentsInChildren<Renderer>());
            rig.weaponRenderers = weaponMeshes.ToArray();

            AttachEnemyModel(root.transform, rig);

            // ★ 2026-12-09 敌人闪避残影（必须放在 AttachEnemyModel 之后 ——
            //   GhostEffect 靠 GetComponentsInChildren<SkinnedMeshRenderer>() 收集身体，
            //   模型还没挂上时收集到的是空列表，残影就什么也画不出来）
            //   收集范围限定 Enemy_Character：Enemy_Guard 下还有占位几何体（Body/Leg_* 等），
            //   那些是敌人模型挂上来之前的占位方块，不该进残影。
            Transform enemyBody = FindBone(root.transform, "Enemy_Character");
            rig.afterimage = AttachAfterimage(root, enemyBody != null ? enemyBody : root.transform);

            return rig;
        }

        /// <summary>敌人换成「待机动作」里自带的女角色，并接上待机 + 左劈砍两段动画。</summary>
        static void AttachEnemyModel(Transform enemyRoot, EnemyRig rig)
        {
            // ★ 2026-12-08 制作人要求"敌人不要再引用主角的资源"：
            //   原来敌人直接加载主角的 Assets/Characters/Player1/Model/Player1_Placeholder.fbx，
            //   avatar 也是共用的 Player1_PlaceholderAvatar。
            //   现在独立出一份 Assets/Characters/Enemy1/Model/Enemy_Placeholder.fbx
            //   （AssetDatabase.CopyAsset 复制，会生成新 GUID + 独立 avatar
            //    Enemy_PlaceholderAvatar，已验证 isHuman=True / isValid=True）。
            //   好处：以后单独改敌人模型不会影响主角。
            //   注意：两者骨架仍是同一套 Paladin（美术只有这一套），所以动画重定向依旧成立。
            const string modelPath = "Assets/Characters/Enemy1/Model/Enemy_Placeholder.fbx";
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
            if (prefab == null)
            {
                Debug.LogWarning("[DuelSceneBuilder] 找不到敌人模型：" + modelPath + "，保留占位几何体。");
                return;
            }

            // FBX 里内嵌了 diffuse / normal / specular 三张贴图，但导入时没生成材质。
            // 打开「导入材质」，Unity 会自动提取贴图并建材质。
            EnsureTexturedImport("Assets/Models/Anims/Enemy1_Placeholder_Idle.fbx");
            EnsureTexturedImport("Assets/Models/Anims/Enemy1_Placeholder_HitL.fbx");
            EnsureTexturedImport("Assets/Models/Anims/Enemy1_Placeholder_HitR.fbx");

            // 关闭占位几何体
            foreach (string partName in new[] { "Body", "Leg_L", "Leg_R" })
            {
                Transform part = enemyRoot.Find(partName);
                if (part != null) part.gameObject.SetActive(false);
            }

            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            instance.name = "Enemy_Character";

            // ★★ 2026-12-08 制作人要求"全修命名"：这个 FBX 里 4 个网格的名字
            //   和真实内容完全错位，先把它们改对，后续所有逻辑都用新名字。
            //   实测特征（顶点数是该模型的固定属性）：
            //     Paladin_J_Nordstrom          197 顶点 → 其实是【剑】
            //     Paladin_J_Nordstrom_Helmet    83 顶点 → 其实是【盾】（在左手边）
            //     Paladin_J_Nordstrom_Shield   932 顶点 → 其实是【头盔】（在头顶）
            //     Paladin_J_Nordstrom_Sword   8587 顶点 → 其实是【身体】
            //   改完后：Body / Helmet / Shield / Sword 各自名副其实。
            RenameEnemyMeshes(instance);


            // ★ 2026-12-08：把 FBX 内嵌的材质换成工程里的独立材质。
            //   EnsureTexturedImport 把 materialLocation 设成 InPrefab，材质是嵌在 FBX
            //   prefab 内部的（资产路径为空），换成 URP 后它们仍是 Standard shader →
            //   在 URP 下渲染成粉红。这里统一替换成 Assets/Materials/Duel/ 下的材质，
            //   以后调材质（换卡通 shader 等）就只需要改那些独立资产。
            ReplaceEnemyEmbeddedMaterials(instance);

            // ★ 敌人尺寸（制作人 2026-12-07）：回退"缩到 2m"的操作，改为**自动对齐主角身高**
            //   （对应提交 6c851a8 的做法：量模型原始总高，按 主角身高/原始总高 缩放）
            //   enemyBodyHeight <= 0 表示"对齐主角"，> 0 表示"指定绝对身高"。
            const float enemyBodyHeight = 0f;   // 0 = 对齐主角身高（回退到 a08511b 之前）
            Transform hips = null;
            float rawHipsY = 1f, rawToeY = 0f;
            bool hasToe = false;
            foreach (var t in instance.GetComponentsInChildren<Transform>(true))
            {
                string n = t.name.ToLowerInvariant();
                Vector3 lp = instance.transform.InverseTransformPoint(t.position);
                if (hips == null && (n.EndsWith(":hips") || n == "hips")) { hips = t; rawHipsY = lp.y; }
                if (!hasToe && (n.EndsWith(":lefttoebase") || n.EndsWith(":lefttoe"))) { rawToeY = lp.y; hasToe = true; }
            }
            if (rawHipsY < 0.1f) rawHipsY = 1f;

            const float playerFootY = 0.170f;   // 主角脚趾世界高度（实测，两边统一悬空量）
            float rawBodyH = hasToe ? Mathf.Abs(rawHipsY - rawToeY) : rawHipsY;
            if (rawBodyH < 0.05f) rawBodyH = rawHipsY;

            // 以"整体视觉身高"定缩放
            float rawTopY = 0f;
            bool hasTop = false;
            foreach (var t in instance.GetComponentsInChildren<Transform>(true))
            {
                string n = t.name.ToLowerInvariant();
                if (n.EndsWith(":headtop_end")) { rawTopY = instance.transform.InverseTransformPoint(t.position).y; hasTop = true; break; }
            }
            float rawTotalH = hasTop ? Mathf.Abs(rawTopY - rawToeY) : rawBodyH;
            if (rawTotalH < 0.1f) rawTotalH = rawBodyH;

            // 目标身高：enemyBodyHeight > 0 时用它，否则对齐主角身高 1.799m
            const float playerBodyHeight = 1.799f;   // 主角实测身高（脚底 0.170 → 头顶 1.969）
            float targetBodyH = enemyBodyHeight > 0.01f ? enemyBodyHeight : playerBodyHeight;
            float baseScale = targetBodyH / rawTotalH;

            // ★ 2026-12-08：原来叫 "myHolderder"（拼写错误 + 不明所以），改成 "EnemyHolder"。
            GameObject holder = new GameObject("EnemyHolder");
            holder.transform.SetParent(enemyRoot, false);
            holder.transform.localScale = Vector3.one * baseScale;
            holder.transform.localPosition = new Vector3(EnemyHolderX, 0f, EnemyHolderZ);
            holder.transform.localRotation = Quaternion.Euler(0f, EnemyFacingYaw, 0f);

            instance.transform.SetParent(holder.transform, false);
            instance.transform.localPosition = new Vector3(EnemyModelLocalX, 0f, 0f);
            instance.transform.localRotation = Quaternion.Euler(0f, EnemyModelYaw, 0f);
            instance.transform.localScale = Vector3.one;

            // 量缩放后的实际脚底，抬到主角的悬空高度（只做这一次修正）
            float curToeY = 0f;
            bool gotToe = false;
            foreach (var t in instance.GetComponentsInChildren<Transform>(true))
            {
                string n = t.name.ToLowerInvariant();
                if (n.EndsWith(":lefttoebase") || n.EndsWith(":lefttoe")) { curToeY = t.position.y; gotToe = true; break; }
            }
            float lift = gotToe ? (playerFootY - curToeY) : 0f;
            holder.transform.localPosition = new Vector3(EnemyHolderX, lift, EnemyHolderZ);
            Debug.Log("[DuelSceneBuilder] 敌人尺寸对齐：原始总高 " + rawTotalH.ToString("F3") + "m → 缩放 " +
                      baseScale.ToString("F3") + " → 脚底抬升 " + lift.ToString("F3") + "m");

            // 只要蒙皮身体，别把 FBX 里附带的其他网格一起显示
            foreach (Renderer r in instance.GetComponentsInChildren<Renderer>(true))
            {
                if (!(r is SkinnedMeshRenderer)) r.enabled = false;
            }

            ApplyExtractedTextures(instance, modelPath);

            Animator animator = instance.GetComponent<Animator>();
            if (animator == null) animator = instance.AddComponent<Animator>();

            // 直接用这个角色自带的 Humanoid Avatar
            Avatar avatar = null;
            foreach (Object o in AssetDatabase.LoadAllAssetsAtPath(modelPath))
            {
                Avatar candidate = o as Avatar;
                if (candidate != null && candidate.isHuman) { avatar = candidate; break; }
            }
            if (avatar != null) animator.avatar = avatar;

            // ★ 敌人动画 = 主角动作的副本（制作人 2026-12-07）
            //   Enemy1_Placeholder_*.fbx 是从 Player1_Placeholder_*.fbx 复制的，
            //   所以两边动作完全一致，Humanoid 重定向零偏差。
            //   不做 RootQ 归一化（主角动作的俯仰基准 18.29° 保留）。
            AnimationClip idleClip = FilteredClip("Assets/Models/Anims/Enemy1_Placeholder_Idle.fbx", "EnemyIdle", true, false, true, false);
            AnimationClip slashClip = FilteredClip("Assets/Models/Anims/Enemy1_Placeholder_SlashL.fbx", "EnemySlashL", false, false, true, false);
            AnimationClip slashRightClip = FilteredClip("Assets/Models/Anims/Enemy1_Placeholder_SlashR.fbx", "EnemySlashR", false, false, true, false);
            AnimationClip hitRightClip = FilteredClip("Assets/Models/Anims/Enemy1_Placeholder_HitR.fbx", "EnemyHitR", false, false, true, false);
            AnimationClip hitLeftClip = FilteredClip("Assets/Models/Anims/Enemy1_Placeholder_HitL.fbx", "EnemyHitL", false, false, true, false);
            AnimationClip deathClip = FilteredClip("Assets/Models/Anims/Enemy1_Placeholder_Death.fbx", "EnemyDeath", false, false, true, false);
            AnimationClip dodgeLeftClip = FilteredClip("Assets/Models/Anims/Enemy1_Placeholder_DodgeL.fbx", "EnemyDodgeL", false, false, true, false);
            AnimationClip dodgeRightClip = FilteredClip("Assets/Models/Anims/Enemy1_Placeholder_DodgeR.fbx", "EnemyDodgeR", false, false, true, false);
            animator.runtimeAnimatorController = BuildEnemyController(
                idleClip, slashClip, slashRightClip, hitLeftClip, hitRightClip, deathClip,
                dodgeLeftClip, dodgeRightClip);
            animator.applyRootMotion = false;   // ★ 敌人全程关根运动（制作人 2026-12-07）：死亡/受击不再被推出原位
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

            rig.modelAnimator = animator;
            rig.SaveModelHome();
            rig.modelHolder = holder.transform;
            rig.baseYaw = EnemyFacingYaw;
            rig.attackYawOffsetL = AttackYawOffsetL;
            rig.attackYawOffsetR = AttackYawOffsetR;
            rig.idleState = "Idle";
            // 拼刀扭身用的骨骼：Spine2 下面挂着双肩/双臂/脖子，扭它等于上半身整体被磕开
            rig.torsoTwistBone = FindBone(animator.transform, "Spine2");
            // 拼刀扭身数值（每次构建都固化，避免场景里残留旧值）
            rig.torsoTwistAngleLeft = 30f;
            rig.torsoTwistAngleRight = 60f;
            rig.torsoTwistInTime = 0.08f;
            rig.torsoTwistOutTime = 1.2f;
            // ★ 2026-12-08 制作人实测（对照箭头方向和敌人实际挥砍动作）：
            //   敌人这两条动画的左右是反的 —— SlashL 播出来其实是右砍，SlashR 是左砍。
            //   所以状态名对调：左攻击指向 SlashR、右攻击指向 SlashL。
            rig.attackStateL = slashRightClip != null ? "SlashR" : string.Empty;
            rig.attackStateR = slashClip != null ? "SlashL" : string.Empty;
            rig.hitLayer = 0;      // 受击也在基础层（全身 + Root Motion）
            rig.attackLayer = 0;   // 基础层 + Root Motion（角色真的转身）
            rig.maskedLayer = 0;   // 不再使用上半身遮罩层
            rig.lockRotationWhileAttacking = false;   // 左右劈砍都允许旋转（动作才自然）
            rig.hitStateLeft = hitLeftClip != null ? "HitL" : string.Empty;
            rig.hitStateRight = hitRightClip != null ? "HitR" : string.Empty;
            rig.dodgeStateLeft = dodgeLeftClip != null ? "DodgeL" : string.Empty;
            rig.dodgeStateRight = dodgeRightClip != null ? "DodgeR" : string.Empty;
            rig.deathState = deathClip != null ? "Death" : string.Empty;
            rig.strikeSpeed = 1.6f;
            // 原速播放：动画长度就是判定窗口长度（DuelGame 会读这个片段的时长）
            rig.windupAttackSpeed = 1f;

            // 状态名 → 片段时长，交给 EnemyRig 用来对齐窗口/受击时长
            rig.stateNames = new[] { "Idle", "SlashL", "SlashR", "HitL", "HitR", "Death", "DodgeL", "DodgeR" };
            rig.stateLengths = new[]
            {
                idleClip != null ? idleClip.length : 0f,
                slashClip != null ? slashClip.length : 0f,
                slashRightClip != null ? slashRightClip.length : 0f,
                hitLeftClip != null ? hitLeftClip.length : 0f,
                hitRightClip != null ? hitRightClip.length : 0f,
                deathClip != null ? deathClip.length : 0f,
                dodgeLeftClip != null ? dodgeLeftClip.length : 0f,
                dodgeRightClip != null ? dodgeRightClip.length : 0f
            };
            // ★★ 2026-12-08 制作人指出：这个模型里四个 SkinnedMeshRenderer 的【名字是错乱的】。
            //   实测世界包围盒位置 + 顶点数可以确定真实身份：
            //     "Paladin_J_Nordstrom_Helmet"  center x=0.560，紧邻 LeftHand(x=0.554)
            //                                   → 其实是【盾牌】（制作人确认）
            //     "Paladin_J_Nordstrom_Shield"  center y=1.646，紧邻 Head(y=1.591)
            //                                   → 其实是【头盔】，绝不能隐藏
            //     "Paladin_J_Nordstrom_Sword"   8587 顶点、覆盖全身 1.78m
            //                                   → 其实是【身体】
            //     "Paladin_J_Nordstrom"         197 顶点、细长
            //                                   → 其实是【剑】
            //   所以按名字找 "Shield" 会隐藏错东西（把头盔去掉）。
            // ★ 制作人要求：去掉敌人手上的盾（保留剑）。这里显式隐藏真正的盾。
            //   同时把内嵌的【剑】也隐藏 —— 现在武器由 WeaponMount 系统接管，
            //   见下面的 ReplaceEnemyWeapons。
            // ★ 2026-12-08：网格已在 RenameEnemyMeshes 里改成真名，所以这里按新名字找。
            {
                var kept = new System.Collections.Generic.List<Renderer>();
                foreach (var r in enemyRoot.GetComponentsInChildren<Renderer>(true))
                {
                    if (r == null) continue;
                    string rn = r.gameObject.name;
                    if (rn == "Shield")
                    {
                        r.enabled = false;
                        Debug.Log("[DuelSceneBuilder] 已隐藏敌人盾牌：" + rn);
                        continue;
                    }
                    if (rn == "Sword")
                    {
                        r.enabled = false;
                        Debug.Log("[DuelSceneBuilder] 已隐藏敌人内嵌剑：" + rn);
                        continue;
                    }
                    kept.Add(r);
                }
                rig.bodyRenderers = kept.ToArray();
            }

            // ★ 2026-12-08 制作人要求：可替换武器的系统。
            //   内嵌的剑已在上一步隐藏，武器完全由 WeaponMount + WeaponDefinition 接管。
            //   左右手各挂一把「标准单手剑」，换武器 = 换 WeaponDefinition 引用。
            {
                var mount = enemyRoot.GetComponent<Duel.WeaponMount>();
                if (mount == null) mount = enemyRoot.gameObject.AddComponent<Duel.WeaponMount>();

                Transform lh = FindBone(instance.transform, "LeftHand");
                Transform rh = FindBone(instance.transform, "RightHand");
                mount.leftHand = lh;
                mount.rightHand = rh;

                // ★ 2026-12-08：左右手各用一份 WeaponDefinition。
                //   原因：mixamo 左右手骨骼的局部朝向是镜像的，实测同一个
                //   gripRotation 在两只手上效果完全不同（左手 (8.79,270,270)、
                //   右手 (3.38,90,270)）。这两个值来自制作人在 Scene 里手动摆好的剑，
                //   反推得到 —— 见 commit 说明。
                var swordL = AssetDatabase.LoadAssetAtPath<Duel.WeaponDefinition>(
                    "Assets/Weapons/Sword_OneHand_Left.asset");
                var swordR = AssetDatabase.LoadAssetAtPath<Duel.WeaponDefinition>(
                    "Assets/Weapons/Sword_OneHand_Right.asset");
                mount.leftWeapon = swordL;
                mount.rightWeapon = swordR;

                Debug.Log("[DuelSceneBuilder] 武器系统已配置：左手=" + (lh != null ? lh.name : "null") +
                          " 右手=" + (rh != null ? rh.name : "null") +
                          " 左武器=" + (swordL != null ? swordL.displayName : "null") +
                          " 右武器=" + (swordR != null ? swordR.displayName : "null"));

                // ★ 2026-12-08：在【编辑模式】也生成一次武器实例，
                //   这样制作人可以直接在 Scene 视图里拖动剑调整握持位置/朝向，
                //   调好之后把值反推回 WeaponDefinition 即可。
                //   注意：gripRotation 是相对手骨骼的局部旋转，而手腕的世界朝向虽然
                //   在 T-pose 和动画中不同，但"相对手骨骼"这个关系不变 ——
                //   所以在编辑模式摆好的角度放到动画里同样正确。
                //   重建场景时这些实例会被清掉并重新按 WeaponDefinition 生成，
                //   不会覆盖已经写进资产的值。
                mount.Rebuild();
            }

            // ★ 敌人全程关根运动，转身/位移靠烘焙曲线重放（制作人 2026-12-07）。
            //   现在敌人用的是主角动作的副本，所以直接复用同一套烘焙逻辑：
            //   · stateRootYaw       → 转身（绝对角度，不累积）
            //   · stateRootMoveX/Y/Z → 位移（相对原位，首尾归零不漂移）
            if (rig.modelAnimator != null) rig.modelAnimator.applyRootMotion = false;
            rig.lockPositionWhileAttacking = false;   // 位置改由位移曲线驱动，锁定会把它抹掉
            rig.lockRotationWhileAttacking = false;

            var enemyClips = new AnimationClip[]
            {
                idleClip, slashClip, slashRightClip, hitLeftClip,
                hitRightClip, deathClip, dodgeLeftClip, dodgeRightClip
            };

            rig.stateRootYaw = new AnimationCurve[enemyClips.Length];
            for (int i = 0; i < enemyClips.Length; i++)
            {
                // SlashR 是旋身斩、Death 倒地后朝向要保留，这两个不做末帧归零
                bool closeLoop = rig.stateNames[i] != "SlashR" && rig.stateNames[i] != "Death";
                rig.stateRootYaw[i] = BuildRootYawCurve(enemyClips[i], closeLoop);
            }
            rig.stateRootMoveX = BuildRootMoveCurves(enemyClips, "RootT.x");
            rig.stateRootMoveY = BuildRootMoveCurves(enemyClips, "RootT.y");
            rig.stateRootMoveZ = BuildRootMoveCurves(enemyClips, "RootT.z");
            Debug.Log("[DuelSceneBuilder] 敌人烘焙曲线已恢复：转身 " + rig.stateRootYaw.Length +
                      " 条 + 位移 " + rig.stateRootMoveX.Length + " 条");

            BuildAttackIndicator(enemyRoot);

            // ★ 2026-12-08 制作人要求：删掉剑光特效，不需要了。
            //   原来这里会生成一个名为 SwordGlow 的对象，它做两件事：
            //     1) 把剑的材质复制一份染成蓝色并发光（PlayerToon_Glow）
            //     2) 在剑的位置挂一个蓝色 Point Light（range 1.1、intensity 2.2）
            //   问题在 2)：点光源的范围覆盖到了身体、头盔、盾牌
            //   （实测距离 0.82/0.91/1.07m，全在 1.1m 内），所以攻击时整个敌人都在冒蓝光。
            //   现在整个特效不再生成。SwordGlow.cs 和 EnemyRig.swordGlow 都保留着，
            //   以后想恢复只需把下面这行注释解开。
            // BuildSwordGlow(instance, rig);
        }

        static void LogEnemyBakedCurves(EnemyRig rig)
        {
            var log = new System.Text.StringBuilder("[DuelSceneBuilder] 敌人烘焙曲线：");
            for (int i = 0; i < rig.stateNames.Length && i < rig.stateRootYaw.Length; i++)
            {
                var yaw = rig.stateRootYaw[i];
                string yawTxt = yaw != null ? CurveRange(yaw) : "无";
                var mv = (rig.stateRootMoveX != null && i < rig.stateRootMoveX.Length) ? rig.stateRootMoveX[i] : null;
                string mvTxt = mv != null ? CurveRange(mv) : "无";
                log.Append("\n  " + rig.stateNames[i].PadRight(7) + " 转身 " + yawTxt + "   横移 " + mvTxt);
            }
            Debug.Log(log.ToString());
        }

        /// <summary>取 FBX 里的主片段（跳过 __preview__）。</summary>
        static AnimationClip LoadClip(string path)
        {
            AnimationClip fallback = null;

            foreach (Object o in AssetDatabase.LoadAllAssetsAtPath(path))
            {
                AnimationClip clip = o as AnimationClip;
                if (clip == null) continue;
                if (clip.name.StartsWith("__preview__")) continue;
                if (clip.length < 0.3f) continue;

                if (clip.name.Contains("mixamo")) return clip;
                if (fallback == null) fallback = clip;
            }

            return fallback;
        }

        /// <summary>
        /// controller 结构：
        ///   Layer 0 Base       —— 待机（全身）
        ///   Layer 1 UpperBody  —— 受击/劈砍，套上半身 AvatarMask，腿部不会被动画带走（不漂移）
        /// </summary>
        static RuntimeAnimatorController BuildEnemyController(AnimationClip idleClip, AnimationClip slashClip,
            AnimationClip slashRightClip, AnimationClip hitLeftClip, AnimationClip hitRightClip, AnimationClip deathClip,
            AnimationClip dodgeLeftClip, AnimationClip dodgeRightClip)
        {
            const string controllerPath = "Assets/Animators/Enemy_IdleSlash.controller";
            EnsureFolder("Assets/Animators");

            if (AssetDatabase.LoadAssetAtPath<Object>(controllerPath) != null)
            {
                AssetDatabase.DeleteAsset(controllerPath);
            }

            var controller = UnityEditor.Animations.AnimatorController.CreateAnimatorControllerAtPath(controllerPath);

            // ---- 所有动作都在基础层：全身 + Root Motion（脚跟着动）----
            var baseMachine = controller.layers[0].stateMachine;
            if (idleClip != null)
            {
                var idle = baseMachine.AddState("Idle");
                idle.motion = idleClip;
                baseMachine.defaultState = idle;
            }
            if (slashClip != null)
            {
                var slash = baseMachine.AddState("SlashL");
                slash.motion = slashClip;
            }
            if (slashRightClip != null)
            {
                var slashR = baseMachine.AddState("SlashR");
                slashR.motion = slashRightClip;
            }
            if (hitLeftClip != null)
            {
                var hitL = baseMachine.AddState("HitL");
                hitL.motion = hitLeftClip;
            }
            if (hitRightClip != null)
            {
                var hitR = baseMachine.AddState("HitR");
                hitR.motion = hitRightClip;
            }
            if (deathClip != null)
            {
                var death = baseMachine.AddState("Death");
                death.motion = deathClip;
            }
            if (dodgeLeftClip != null)
            {
                var dodgeL = baseMachine.AddState("DodgeL");
                dodgeL.motion = dodgeLeftClip;
            }
            if (dodgeRightClip != null)
            {
                var dodgeR = baseMachine.AddState("DodgeR");
                dodgeR.motion = dodgeRightClip;
            }

            // ---- Layer 1：上半身遮罩层，专门给「右砍」用 ----
            // 右砍是 360° 旋身斩，直接全身播会把下半身转走；套上遮罩后只让上半身动，
            // 下半身继续由基础层的待机驱动，站姿固定不旋转。
            if (slashRightClip != null)
            {
                AvatarMask upperBodyMask = EnsureUpperBodyMask();
                controller.AddLayer("UpperBody");

                var layers = controller.layers;
                layers[0].defaultWeight = 1f;
                layers[1].avatarMask = upperBodyMask;
                layers[1].blendingMode = UnityEditor.Animations.AnimatorLayerBlendingMode.Override;
                layers[1].defaultWeight = 0f;   // 平时关闭，右砍时由 EnemyRig 打开
                controller.layers = layers;

                var maskedMachine = controller.layers[1].stateMachine;
                if (idleClip != null)
                {
                    var maskedIdle = maskedMachine.AddState("Idle");
                    maskedIdle.motion = idleClip;
                    maskedMachine.defaultState = maskedIdle;
                }

                var maskedSlashR = maskedMachine.AddState("SlashR");
                maskedSlashR.motion = slashRightClip;
            }

            return controller;
        }

        /// <summary>上半身遮罩（现在不再使用，保留给以后需要"只上半身"的场合）。</summary>
        static AvatarMask EnsureUpperBodyMask()
        {
            const string maskPath = "Assets/Animators/UpperBody.mask";
            var existing = AssetDatabase.LoadAssetAtPath<AvatarMask>(maskPath);
            if (existing != null) return existing;

            var mask = new AvatarMask();
            for (int i = 1; i < (int)AvatarMaskBodyPart.LastBodyPart; i++)
            {
                mask.SetHumanoidBodyPartActive((AvatarMaskBodyPart)i, true);
            }

            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.Root, false);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftLeg, false);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.RightLeg, false);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftFootIK, false);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.RightFootIK, false);

            AssetDatabase.CreateAsset(mask, maskPath);
            return mask;
        }

        /// <summary>
        /// FBX 里的贴图是内嵌的，Unity 默认不抽。这里用 ModelImporter.ExtractTextures 抽到
        /// Assets/Models/Anims/Textures_&lt;模型名&gt;/，再用 diffuse + normal 建一个材质贴到角色身上。
        /// </summary>
        static void ApplyExtractedTextures(GameObject modelInstance, string fbxPath)
        {
            string modelName = System.IO.Path.GetFileNameWithoutExtension(fbxPath);
            string folderName = "Textures_" + modelName;
            string folderPath = "Assets/Models/Anims/" + folderName;

            ModelImporter importer = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
            if (importer == null) return;

            if (!AssetDatabase.IsValidFolder(folderPath))
            {
                EnsureFolder(folderPath);
                importer.ExtractTextures(folderPath);
                AssetDatabase.Refresh();
            }

            Texture2D diffuse = null;
            Texture2D normal = null;
            string[] guids = AssetDatabase.FindAssets("t:Texture2D", new[] { folderPath });
            foreach (string guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                string lower = path.ToLowerInvariant();
                Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                if (texture == null) continue;

                if (lower.Contains("diffuse") || lower.Contains("basecolor")) diffuse = texture;
                else if (lower.Contains("normal")) normal = texture;
            }

            if (diffuse == null && normal == null)
            {
                Debug.LogWarning("[DuelSceneBuilder] 没抽到贴图：" + fbxPath);
                return;
            }

            Material material = new Material(Shader.Find("Standard"));
            material.name = "Enemy_" + modelName;
            if (diffuse != null) material.mainTexture = diffuse;
            if (normal != null)
            {
                material.SetTexture("_BumpMap", normal);
                material.EnableKeyword("_NORMALMAP");
            }
            material.SetFloat("_Glossiness", 0.25f);

            foreach (Renderer renderer in modelInstance.GetComponentsInChildren<Renderer>(true))
            {
                if (renderer is SkinnedMeshRenderer) renderer.sharedMaterial = material;
            }
        }

        /// <summary>
        /// 把主角 / 敌人换成卡通材质（Assets/Materials/Duel/PlayerToon.mat，shader = ASP/Character）。
        ///
        /// ★ 2026-12-08 新增（工程切到 URP 之后）。
        ///   PlayerToon.mat 是从 Anime Shading Plus 的 Demo 角色材质 Body_M.mat 复制来的 ——
        ///   ASP/Character 有 119 个属性、10 个 keyword（_STYLE_CELSHADING、_ALPHATEST_ON、
        ///   _SSSMAP、_RECEIVE_OFFSETED_SHADOW_ON ...），手工 new Material 再逐项赋值的做法
        ///   会因为 keyword 不全而走到错误的 Pass，渲染出来就是一片粉红。复制现成材质能保证
        ///   序列化数据完整，只把 _BaseMap 换成主角自己的贴图。
        ///   在此基础上调了两项：_RampMap 用 HardRampMap（硬边明暗分级，卡通感最强）、
        ///   _OutlineWidth 调到 4（描边更明显）。
        ///
        ///   注意：主角在第一人称下看不到自己（头部骨骼缩到 0.01），所以效果主要在敌人身上看。
        /// </summary>
        static void ApplyToonMaterials(UnityEngine.SceneManagement.Scene scene)
        {
            var toonMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Duel/PlayerToon.mat");
            if (toonMat == null) return;   // 没做卡通材质就跳过

            int applied = 0;
            // ★ 注意：PlayerBody / Enemy_Character 不是场景根节点，
            //   它们的根分别是 Player 和 Enemy_Guard（中间还隔着 PlayerBodyYaw / EnemyHolder）。
            //   所以这里遍历全部 Renderer，再顺着父级链判断它属于哪一侧。
            foreach (var root in scene.GetRootGameObjects())
            {
                foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                {
                    bool isPlayer = false, isEnemy = false;
                    for (Transform t = r.transform; t != null; t = t.parent)
                    {
                        if (t.name == "PlayerBody") { isPlayer = true; break; }
                        if (t.name == "Enemy_Character") { isEnemy = true; break; }
                    }
                    if (!isPlayer && !isEnemy) continue;

                    // ★★ 2026-12-08 两个必须跳过的情形（原来无脑全刷成 PlayerToon，
                    //   把武器的材质也冲掉了，表现为"剑的贴图错误"）：
                    //   ① 武器实例：WeaponMount 生成的剑自带 mat_Grey Matte / mat_Metal /
                    //      mat_Withe 三个 URP/Lit 材质（Basemesh 包只给纯色，没有贴图），
                    //      被换成主角的 PlayerToon + Paladin_diffuse 后看起来就像贴了皮肤。
                    //   ② 已经是 ASP/* 的材质：保留它自己的贴图和 RampMap，
                    //      否则多部位模型（比如 Hayakawa_Aoi 的 7 个网格）会全用同一张贴图。
                    bool isWeapon = false;
                    for (Transform t = r.transform; t != null; t = t.parent)
                    {
                        if (t.name.StartsWith("Weapon_")) { isWeapon = true; break; }
                        if (t.name == "PlayerBody" || t.name == "Enemy_Character") break;
                    }
                    if (isWeapon) continue;

                    var mats = r.sharedMaterials;
                    bool changed = false;
                    for (int i = 0; i < mats.Length; i++)
                    {
                        Material m = mats[i];
                        if (m != null && m.shader != null && m.shader.name.StartsWith("ASP/")) continue;
                        mats[i] = toonMat;
                        changed = true;
                    }
                    if (!changed) continue;
                    r.sharedMaterials = mats;
                    applied++;
                }
            }
            if (applied > 0)
                Debug.Log("[DuelSceneBuilder] 卡通材质已应用：主角 + 敌人共 " + applied + " 个 Renderer");
        }

        /// <summary>
        /// 把场景里所有 Standard 材质换成 URP/Lit。
        ///
        /// ★ 2026-12-08 新增（工程切到 URP 之后）。构建器里有十几处
        ///   new Material(Shader.Find("Standard"))，重建时会把地板/柱子/路/占位体
        ///   重新变回 Standard —— URP 下渲染成粉红。这里在保存场景前统一兜底：
        ///     · 有独立资产路径的材质：直接把 .mat 资产的 shader 换掉（永久生效）
        ///     · 内嵌材质（路径为空，来自 FBX）：换成工程里的 EnemarArmor / PlayerPaladin
        ///   属性名 URP/Lit 与 Standard 一一对应：_MainTex→_BaseMap、_Color→_BaseColor、
        ///   _Glossiness→_Smoothness，贴图和颜色都能无损带过去。
        /// </summary>
        static void FixStandardMaterialsForUrp(UnityEngine.SceneManagement.Scene scene)
        {
            var urpLit = Shader.Find("Universal Render Pipeline/Lit");
            if (urpLit == null) return;   // 没装 URP 就不管

            var enemyMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Duel/EnemyArmor.mat");
            int converted = 0, embedded = 0;

            foreach (var root in scene.GetRootGameObjects())
            {
                foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                {
                    var mats = r.sharedMaterials;
                    bool changed = false;
                    for (int i = 0; i < mats.Length; i++)
                    {
                        Material m = mats[i];
                        if (m == null || m.shader == null || m.shader.name != "Standard") continue;

                        string assetPath = AssetDatabase.GetAssetPath(m);
                        if (!string.IsNullOrEmpty(assetPath))
                        {
                            // 独立资产：直接改 shader，永久生效
                            Color col = m.HasProperty("_Color") ? m.GetColor("_Color") : Color.white;
                            Texture tex = m.HasProperty("_MainTex") ? m.GetTexture("_MainTex") : null;
                            Texture bump = m.HasProperty("_BumpMap") ? m.GetTexture("_BumpMap") : null;
                            float metal = m.HasProperty("_Metallic") ? m.GetFloat("_Metallic") : 0f;
                            float smooth = m.HasProperty("_Glossiness") ? m.GetFloat("_Glossiness") : 0.5f;

                            m.shader = urpLit;
                            m.SetColor("_BaseColor", col);
                            if (tex != null) m.SetTexture("_BaseMap", tex);
                            if (bump != null) { m.SetTexture("_BumpMap", bump); m.EnableKeyword("_NORMALMAP"); }
                            m.SetFloat("_Metallic", metal);
                            m.SetFloat("_Smoothness", smooth);
                            EditorUtility.SetDirty(m);
                            converted++;
                        }
                        else if (enemyMat != null)
                        {
                            // 内嵌材质（FBX 自带）：换成工程材质
                            mats[i] = enemyMat;
                            changed = true;
                            embedded++;
                        }
                    }
                    if (changed) r.sharedMaterials = mats;
                }
            }

            if (converted > 0 || embedded > 0)
                Debug.Log("[DuelSceneBuilder] URP 材质兜底：独立材质转换 " + converted +
                          " 处、内嵌材质替换 " + embedded + " 处");
        }

        /// <summary>
        /// 把敌人模型里 4 个名字错位的网格改成真名。
        ///
        /// ★ 2026-12-08 新增（制作人要求"全修命名"）。
        ///   这个 FBX（Player1_Placeholder.fbx）导出的网格名和内容完全错位：
        ///     索引0  "Paladin_J_Nordstrom"          197 顶点 → 剑
        ///     索引1  "Paladin_J_Nordstrom_Helmet"    83 顶点 → 盾
        ///     索引2  "Paladin_J_Nordstrom_Shield"   932 顶点 → 头盔
        ///     索引3  "Paladin_J_Nordstrom_Sword"   8587 顶点 → 身体
        ///   判断依据是顶点数 + 世界包围盒位置（都实测过）：
        ///     · 顶点最多的（8587）一定是身体 —— 全身蒙皮
        ///     · 顶点最少的（83）是盾 —— 一块简单平板
        ///     · 剩下两个里，包围盒中心 y 最高的（1.646）是头盔 —— 在头顶
        ///     · 另一个（中心 x 最大，靠左手）是剑
        ///   这样即使以后换了模型，只要还是"1 身体 + 1 头盔 + 1 盾 + 1 剑"的结构，
        ///   这套相对判断依然成立，不需要硬编码顶点数。
        /// </summary>
        static void RenameEnemyMeshes(GameObject instance)
        {
            var list = new List<SkinnedMeshRenderer>();
            foreach (var s in instance.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if (s.sharedMesh != null) list.Add(s);
            if (list.Count < 4)
            {
                Debug.LogWarning("[DuelSceneBuilder] 网格数不足 4（" + list.Count + "），跳过重命名");
                return;
            }

            // ① 顶点最多 = 身体
            SkinnedMeshRenderer body = list[0];
            foreach (var s in list) if (s.sharedMesh.vertexCount > body.sharedMesh.vertexCount) body = s;

            // ② 剩下三个里顶点最少 = 盾（一块简单平板）
            var rest = new List<SkinnedMeshRenderer>();
            foreach (var s in list) if (s != body) rest.Add(s);
            SkinnedMeshRenderer shield = rest[0];
            foreach (var s in rest) if (s.sharedMesh.vertexCount < shield.sharedMesh.vertexCount) shield = s;

            // ③ 剩下的两个里，包围盒中心 y 更高 = 头盔（在头顶），另一个 = 剑
            var two = new List<SkinnedMeshRenderer>();
            foreach (var s in rest) if (s != shield) two.Add(s);
            SkinnedMeshRenderer helmet, sword;
            if (two.Count >= 2)
            {
                if (two[0].bounds.center.y >= two[1].bounds.center.y) { helmet = two[0]; sword = two[1]; }
                else { helmet = two[1]; sword = two[0]; }
            }
            else { helmet = two[0]; sword = null; }

            var map = new List<KeyValuePair<SkinnedMeshRenderer, string>>();
            map.Add(new KeyValuePair<SkinnedMeshRenderer, string>(body, "Body"));
            map.Add(new KeyValuePair<SkinnedMeshRenderer, string>(shield, "Shield"));
            map.Add(new KeyValuePair<SkinnedMeshRenderer, string>(helmet, "Helmet"));
            if (sword != null) map.Add(new KeyValuePair<SkinnedMeshRenderer, string>(sword, "Sword"));

            foreach (var kv in map)
            {
                string oldName = kv.Key.gameObject.name;
                kv.Key.gameObject.name = kv.Value;
                if (oldName != kv.Value)
                    Debug.Log("[DuelSceneBuilder] 网格重命名：" + oldName + " → " + kv.Value +
                              "（" + kv.Key.sharedMesh.vertexCount + " 顶点）");
            }
        }


        /// <summary>
        /// 把 FBX 内嵌材质换成工程里的独立材质（Assets/Materials/Duel/）。
        ///
        /// ★ 2026-12-08 新增。背景：EnsureTexturedImport 把 ModelImporter.materialLocation
        ///   设成 InPrefab，于是 FBX 的材质是嵌在 prefab 内部的、资产路径为空。
        ///   工程切到 URP 后这些内嵌材质仍然是 Standard shader，在 URP 下渲染成粉红，
        ///   而且没法当独立资产去改。这里按网格名字把内嵌材质替换掉：
        ///     Paladin_J_Nordstrom*  → PlayerPaladin
        ///     其它（剑 / 盾 / 盔甲等）→ EnemyArmor
        ///   贴图本身来自 FBX 内嵌的 diffuse，替换时把原材质的 _BaseMap / _Color 带过去，
        ///   保证外观和替换前一致。
        /// </summary>
        static void ReplaceEnemyEmbeddedMaterials(GameObject instance)
        {
            if (instance == null) return;
            var armorMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Duel/EnemyArmor.mat");
            var paladinMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Duel/PlayerPaladin.mat");
            if (armorMat == null && paladinMat == null) return;

            int replaced = 0;
            foreach (var r in instance.GetComponentsInChildren<Renderer>(true))
            {
                // 内嵌材质的资产路径为空；有独立资产的说明已经是工程材质，跳过
                Material cur = r.sharedMaterial;
                if (cur != null && !string.IsNullOrEmpty(AssetDatabase.GetAssetPath(cur))) continue;

                Material target = paladinMat != null ? paladinMat : armorMat;
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++) mats[i] = target;
                r.sharedMaterials = mats;

                // 保留原有贴图/颜色（内嵌材质自带 diffuse）
                if (cur != null && target != null && target.HasProperty("_BaseMap"))
                {
                    var tex = cur.HasProperty("_MainTex") ? cur.GetTexture("_MainTex")
                            : (cur.HasProperty("_BaseMap") ? cur.GetTexture("_BaseMap") : null);
                    if (tex != null) target.SetTexture("_BaseMap", tex);
                }
                replaced++;
            }
            if (replaced > 0)
                Debug.Log("[DuelSceneBuilder] 敌人内嵌材质已替换为工程材质：" + replaced + " 个 Renderer");
        }

        /// <summary>打开 FBX 的材质导入，让内嵌贴图（diffuse / normal / specular）生效。</summary>
        static void EnsureTexturedImport(string path)
        {
            ModelImporter importer = AssetImporter.GetAtPath(path) as ModelImporter;
            if (importer == null) return;

            if (importer.materialImportMode == ModelImporterMaterialImportMode.ImportStandard &&
                importer.materialLocation == ModelImporterMaterialLocation.InPrefab)
            {
                return;
            }

            importer.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
            importer.materialLocation = ModelImporterMaterialLocation.InPrefab;
            importer.SaveAndReimport();
            Debug.Log("[DuelSceneBuilder] 已开启材质导入：" + path);
        }

        /// <summary>头顶的左右进攻箭头（没有进攻动画时用来提示方向）。</summary>
        static void BuildAttackIndicator(Transform enemyRoot)
        {
            GameObject root = new GameObject("AttackIndicator");
            root.transform.SetParent(enemyRoot, false);
            // 跟着敌人位置走（EnemyHolder 的偏移已同步过来）
            root.transform.localPosition = new Vector3(EnemyHolderX, 2.03f, EnemyHolderZ + 0.16f);
            root.transform.localScale = Vector3.one * 1.15f;

            AttackIndicator indicator = root.AddComponent<AttackIndicator>();
            indicator.leftArrow = BuildChevron(root.transform, "ArrowLeft", -1f, arrowLeft);
            indicator.rightArrow = BuildChevron(root.transform, "ArrowRight", 1f, arrowRight);
        }

        /// <summary>用三块几何体拼一个「&lt;」或「&gt;」箭头，dir = -1 左、+1 右。</summary>
        static Transform BuildChevron(Transform parent, string name, float dir, Material material)
        {
            GameObject root = new GameObject(name);
            root.transform.SetParent(parent, false);

            // 箭杆（尾部那一截）
            Cube(root.transform, "Shaft", new Vector3(dir * 0.08f, 0f, 0f),
                new Vector3(0.18f, 0.045f, 0.045f), material);

            // 箭头两条斜边：交汇点在 x = dir * 0.21
            GameObject headA = Cube(root.transform, "HeadA", new Vector3(dir * 0.12f, 0.05f, 0f),
                new Vector3(0.19f, 0.04f, 0.04f), material);
            headA.transform.localRotation = Quaternion.Euler(0f, 0f, -dir * 32f);

            GameObject headB = Cube(root.transform, "HeadB", new Vector3(dir * 0.12f, -0.05f, 0f),
                new Vector3(0.19f, 0.04f, 0.04f), material);
            headB.transform.localRotation = Quaternion.Euler(0f, 0f, dir * 32f);

            return root.transform;
        }

        static string FirstStateName(RuntimeAnimatorController controller)
        {
            var animatorController = controller as UnityEditor.Animations.AnimatorController;
            if (animatorController == null) return null;

            var states = animatorController.layers[0].stateMachine.states;
            return states.Length > 0 ? states[0].state.name : null;
        }

        /// <summary>取待机动作里的人形片段（跳过 __preview__）。</summary>
        static AnimationClip LoadIdleClip()
        {
            const string path = "Assets/Models/Anims/Enemy1_Placeholder_Idle.fbx";
            AnimationClip fallback = null;

            foreach (Object o in AssetDatabase.LoadAllAssetsAtPath(path))
            {
                AnimationClip clip = o as AnimationClip;
                if (clip == null) continue;
                if (clip.name.StartsWith("__preview__")) continue;
                if (clip.length < 0.3f) continue;

                if (clip.name.Contains("mixamo")) return clip;
                if (fallback == null) fallback = clip;
            }

            return fallback;
        }

        /// <summary>只放一个待机状态的 controller。</summary>
        static RuntimeAnimatorController BuildIdleController(AnimationClip idleClip)
        {
            const string controllerPath = "Assets/Animators/WhiteEnemy_Idle.controller";
            EnsureFolder("Assets/Animators");

            var existing = AssetDatabase.LoadAssetAtPath<UnityEditor.Animations.AnimatorController>(controllerPath);
            if (existing != null) return existing;

            UnityEditor.Animations.AnimatorController controller =
                UnityEditor.Animations.AnimatorController.CreateAnimatorControllerAtPath(controllerPath);
            controller.AddMotion(idleClip);
            return controller;
        }

        /// <summary>
        /// 玩家根节点：把相机挂到玩家身上，再把女主白膜挂进来（第一人称可见身体）。
        /// </summary>
        static Transform BuildPlayerRoot(Transform cameraTransform)
        {
            GameObject player = new GameObject("Player");
            player.tag = "Player";
            // 主角整体抬高：和敌人保持同样的悬空高度（制作人 2026-12-07）
            // 原来脚趾离地 3cm（贴着地），敌人是 16.6cm（悬空）——这里把主角抬到同一水平
            const float playerHoverLift = 0.14f;
            player.transform.position = new Vector3(0f, 0.03f + playerHoverLift, 0f);

            cameraTransform.SetParent(player.transform, true);
            cameraTransform.localPosition = new Vector3(0f, 1.59f, 0f);
            cameraTransform.localRotation = Quaternion.identity;

            AttachPlayerModel(player.transform);

            // 相机跟随主角头部骨骼；模型未蒙皮无法靠缩骨头藏头，所以相机往前推一点
            PlayerHeadCamera headCamera = player.AddComponent<PlayerHeadCamera>();
            headCamera.headBone = FindBone(player.transform, "Head");
            headCamera.cameraTransform = cameraTransform;
            headCamera.bodyRoot = player.transform;
            // ★ 2026-12-08：放开高度锁定后，高度重新由本偏移决定。
            //   制作人试过 5cm 觉得不够，改为抬高 7.5cm（0.075）。
            // 前后偏移：制作人 2026-12-08 要求 0.03 → 0.10（往前多探 7cm）。
            // ★ 注意：实际运行时 offset.z 会被 DevCheats.CameraForwardOffset 覆盖
            //   （PlayerHeadCamera.LateUpdate 里只要那个值非 0 就用它），
            //   而那个值的初始来源是 PlayerHeadCamera.DefaultOffsetZ 常量。
            //   所以真正决定手感的常量在 PlayerHeadCamera，这里保持同值避免困惑。
            headCamera.offset = new Vector3(0f, 0.075f, 0.10f);
            // ★ 2026-12-08 制作人定：第一人称下头部缩到最小。
            //   单个蒙皮网格没法单独关掉头部那一截，缩骨骼是通用做法（见 ApplyHeadHidden）。
            //   取 0.01（1%）而不是 0：骨骼零缩放会让子骨骼（眼睛、HeadTop_End）一起塌成零，
            //   1% 肉眼同样看不见，但不会破坏骨骼层级。
            headCamera.hideHeadModel = true;
            headCamera.hiddenHeadScale = 0.01f;
            // ★ 编辑模式下也要是这个缩放：重建场景会重新实例化模型、Head 骨骼回到 1.0，
            //   所以这里直接写一次 —— 摆位时看到的头就是隐藏后的样子，和 Play 里一致。
            //   （PlayerHeadCamera.OnValidate 也会应用，但重建时不走 Inspector 流程）
            if (headCamera.headBone != null)
                headCamera.headBone.localScale = Vector3.one * headCamera.hiddenHeadScale;

            // ★ 2026-12-09 打击镜头反馈：拆成两个独立系统（制作人要求分开）
            //   震动系统 = 位移震荡；Roll 倾斜系统 = 画面倾斜 + 下沉补偿。
            //   这里显式写一遍参数 —— 它们是 [Serializable] 类字段，场景会存一份副本，
            //   不写的话以后改代码默认值也不会作用到已有场景
            //   （和之前 hitFlashBoost 踩过的是同一个坑）。
            if (headCamera.shake == null) headCamera.shake = new CameraShake();
            headCamera.shake.enabled = true;
            headCamera.shake.positionAmplitude = 0.020f;
            headCamera.shake.horizontalRatio = 0.32f;
            headCamera.shake.frequency = 16f;
            headCamera.shake.duration = 0.30f;
            headCamera.shake.decayPower = 1.8f;
            headCamera.shake.punchAmount = 0.6f;
            headCamera.shake.referenceStrength = 10f;

            if (headCamera.rollTilt == null) headCamera.rollTilt = new CameraRollTilt();
            headCamera.rollTilt.enabled = true;
            // 2026-12-09 制作人要求：单次单向倾斜（0 → 峰值 → 0），只朝一边倒一次。
            //   触发时机由 DuelGame 控制：扣血 / 格挡成功 / 拼刀成功，打中敌人不倾斜。
            headCamera.rollTilt.angleAmplitude = 4.0f;
            headCamera.rollTilt.duration = 0.32f;
            headCamera.rollTilt.peakPosition = 0.28f;
            headCamera.rollTilt.direction = CameraRollTilt.DirectionMode.FollowHit;
            // ★ 2026-12-09 制作人定：开启反向 —— 左侧受击向【右】倒
            //   （画面被推开的感觉，且不会把视野往攻击来源方向带）
            headCamera.rollTilt.reverse = true;
            headCamera.rollTilt.ySink = 0.030f;
            headCamera.rollTilt.referenceStrength = 10f;
            headCamera.rollTilt.retriggerBoost = 1.15f;

            // ★ 2026-12-09 FOV 缩放系统（独立系统，与震动同源触发）
            //   参考图："FOV拉高视野变广边缘畸变" / "Zoom 减少信息量增加压迫感" / "缓动跟随"
            //   这里取 Zoom 方向（负值 = 视野变窄）——打击瞬间压缩视野更有压迫感。
            if (headCamera.fovZoom == null) headCamera.fovZoom = new CameraFovZoom();
            headCamera.fovZoom.enabled = true;
            headCamera.fovZoom.fovDelta = -6f;      // 负 = 拉近
            headCamera.fovZoom.duration = 0.26f;
            headCamera.fovZoom.peakPosition = 0.25f;
            headCamera.fovZoom.easePower = 1f;
            headCamera.fovZoom.referenceStrength = 10f;
            headCamera.fovZoom.retriggerBoost = 1.15f;

            // ★ 2026-12-09 径向模糊（独立系统，与震动同源触发 / 强度 1:8）
            //   注意：不是读震动的内部状态，而是自己的计时 + 自己的曲线，
            //   只是由同一个 Shake 入口触发（PlayerHeadCamera.TriggerShakeAndFov）。
            if (headCamera.radialBlur == null) headCamera.radialBlur = new CameraRadialBlur();
            headCamera.radialBlur.enabled = true;
            headCamera.radialBlur.intensityRatio = 0.125f;   // 1:8（试过 2:8，制作人最终选回 1:8）
            headCamera.radialBlur.duration = 0.22f;
            headCamera.radialBlur.peakPosition = 0.22f;
            headCamera.radialBlur.easePower = 1f;
            headCamera.radialBlur.referenceStrength = 10f;
            headCamera.radialBlur.retriggerBoost = 1.15f;
            // ★ 2026-12-08 制作人定案：放开高度锁定，镜头重新跟随头骨起伏。
            //   高度 = 头骨高度 + offset.y，offset.y 取 0.05 —— 也就是保留之前
            //   "抬高 5cm" 的结论（1.76 → 1.81 那一档），只是不再硬锁死。
            //   注意：pinCameraHeight 为 false 时 fixedCameraHeight 完全不参与计算，
            //   下面的值只是留着备查/随时可切回固定高度用。
            headCamera.pinCameraHeight = false;
            headCamera.fixedCameraHeight = 1.810f;
            // ★ 2026-12-08 制作人要求低头 5 度：在"瞄准敌人胸口"的基础上再压 5°，
            //   敌人在画面里上移一点。见 PlayerHeadCamera.aimPitchOffset（负数 = 低头）。
            headCamera.aimPitchOffset = -5f;
            // 相机水平位置：false = 完全跟头骨（制作人 2026-12-06 选定：回到原来的手感）
            headCamera.pinCameraHorizontal = false;
            if (headCamera.headBone != null)
            {
                Vector3 headLocal = player.transform.InverseTransformPoint(headCamera.headBone.position);
                headCamera.fixedHeadLocalOffset = new Vector3(headLocal.x, 0f, headLocal.z);
            }

            return player.transform;
        }

        /// <summary>
        /// 把制作人提供的主角模型挂到玩家节点下：
        /// 正常化比例（头顶对齐摄像机高度）、脚底贴地、挂材质、建 Animator。
        /// </summary>
        static void AttachPlayerModel(Transform playerRoot)
        {
            // ★ 主角模型：男圣骑士（标准 Mixamo 骨架，单位=米，自带剑/盾专用骨骼）
            const string modelPath = "Assets/Characters/Player1/Model/Player1_Placeholder.fbx";
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
            if (prefab == null)
            {
                Debug.LogWarning("[DuelSceneBuilder] 找不到主角模型：" + modelPath);
                return;
            }

            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            instance.name = "PlayerBody";

            // ★ 朝向放在外面一层 wrapper 上，模型自身的旋转交给根运动：
            //   这样挥砍动画里的转体（旋身斩）才能真正作用到模型上，
            //   而制作人定的 45° 基准朝向不会和根运动打架。
            GameObject yawNode = new GameObject("PlayerBodyYaw");
            yawNode.transform.SetParent(playerRoot, false);
            // 制作人 2026-12-07：动画已在 Blender 里对齐到模型原始朝向（Hips=0），
            // 模型不再需要 45°/25° 这种整体旋转补丁。
            // 但主角身体（PlayerBody）需要一个 40° 的基准偏航（见下方 rig.bodyBaseYaw）。
            const float playerBaseYaw = 0f;
            yawNode.transform.localRotation = Quaternion.Euler(0f, playerBaseYaw, 0f);

            // 新模型是真实米制：身体高 1.724、脚底正好在 0
            const float targetHeight = 1.80f;                     // 目测比旧模型高一点更威武
            const float rawHeight = 1.724f;
            float baseScale = targetHeight / rawHeight;

            instance.transform.SetParent(yawNode.transform, false);
            instance.transform.localScale = Vector3.one * baseScale;
            instance.transform.localPosition = Vector3.zero;       // 脚底就在 0，不用抬
            instance.transform.localRotation = Quaternion.identity;

            // ★ 蒙皮渲染器必须每帧重算包围盒：
            //   默认 updateWhenOffscreen = false 时会用一份"固定"的包围盒做视锥剔除，
            //   挥砍/三联把胳膊甩到包围盒外时，剑就会整个消失（第一人称下尤其明显）。
            foreach (var smrFix in instance.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                smrFix.updateWhenOffscreen = true;

            // 材质（贴图是从 FBX 里提取出来的 Paladin_diffuse/normal/specular）
            ApplyPaladinMaterial(instance);

            // 去掉盾：制作人要求双剑
            RemoveShieldMesh(instance);

            // 左手补一把剑（双剑）
            AddLeftSword(instance);

            // ★ 2026-12-08 制作人要求：主角左手也换成自备的标准单手剑。
            //   AddLeftSword 生成的 LeftSword 是程序烘焙出来的旧剑网格，
            //   这里只隐藏它的【MeshRenderer】，不删 GameObject ——
            //   因为刀光的两个锚点（BladeRoot_L / BladeTip_L）和拖尾（刀光_左手）
            //   都挂在这个节点下面，删了刀光就没了。
            //   新剑由 WeaponMount 挂到 mixamorig:LeftHand 上。
            {
                Transform oldSword = FindBone(instance.transform, "LeftSword");
                if (oldSword != null)
                {
                    var oldMr = oldSword.GetComponent<MeshRenderer>();
                    if (oldMr != null)
                    {
                        oldMr.enabled = false;
                        Debug.Log("[DuelSceneBuilder] 已隐藏主角旧左手剑网格（保留刀光锚点）：" + oldSword.name);
                    }
                }

                Transform leftHandBone = FindBone(instance.transform, "LeftHand");
                var pMount = playerRoot.GetComponent<Duel.WeaponMount>();
                if (pMount == null) pMount = playerRoot.gameObject.AddComponent<Duel.WeaponMount>();
                pMount.leftHand = leftHandBone;
                pMount.rightHand = null;   // 主角右手仍是模型自带的剑，不走这套
                // 复用敌人的左手配置：主角和敌人是同一套 Paladin 骨架，
                // 手骨骼的局部坐标系一致，所以 gripRotation/gripOffset 可以直接复用。
                pMount.leftWeapon = AssetDatabase.LoadAssetAtPath<Duel.WeaponDefinition>(
                    "Assets/Weapons/Sword_OneHand_Left.asset");
                pMount.rightWeapon = null;
                pMount.Rebuild();
                Debug.Log("[DuelSceneBuilder] 主角左手武器系统已配置：" +
                          (pMount.leftWeapon != null ? pMount.leftWeapon.displayName : "null"));
                // 注意：刀光锚点（BladeRoot_L / BladeTip_L）不在这里重绑。
                // 它们是由后面的 BuildMeshSwordTrails 创建的，必须等它跑完再挂到新剑上，
                // 见下面 "刀光锚点重绑" 那段。
            }

            // 剑是独立蒙皮网格、绑在 Sword_joint 上，不会再被手臂动画拉弯，
            // 所以不再需要给旧模型做的"手部刚体化"。

            // 刀光：改用「六模块网格刀光」（Assets/Scripts/VFX/刀光拖尾）。
            //   · 旧的 TrailRenderer 方案（BuildSwordTrails）保留但不再调用
            //   · 新方案刀身点自动生成：只要给每条刀光「刀根 + 刀尖」两个点
            const bool enableMeshSwordTrails = true;
            if (enableMeshSwordTrails) BuildMeshSwordTrails(instance, playerRoot);

            // ★ 2026-12-08 刀光锚点重绑（必须在 BuildMeshSwordTrails 之后！）
            //   BuildMeshSwordTrails 会把 BladeRoot_L / BladeTip_L 创建出来、
            //   挂到【旧剑 LeftSword】下面，位置按旧剑（0.8m）算。
            //   但主角左手已经换成新剑（0.9m），实测两者差 0.94m，刀光会飘。
            //   刀光驱动只用这两个 Transform 的【世界位置】（刀身点生成器按线性插值），
            //   所以把它们重绑到新剑下面、localPosition 设成新剑 mesh 的剑根/剑尖即可，
            //   之后它们自动跟着剑一起移动缩放，永远匹配。
            {
                var pMount2 = playerRoot.GetComponent<Duel.WeaponMount>();
                if (pMount2 != null && pMount2.LeftInstance != null)
                {
                    MeshFilter newMf = pMount2.LeftInstance.GetComponentInChildren<MeshFilter>();
                    if (newMf != null && newMf.sharedMesh != null)
                    {
                        Bounds mb = newMf.sharedMesh.bounds;
                        Vector3 bs = mb.size;
                        Vector3 rootLocal, tipLocal;
                        if (bs.x >= bs.y && bs.x >= bs.z)
                        {
                            rootLocal = new Vector3(mb.min.x, mb.center.y, mb.center.z);
                            tipLocal = new Vector3(mb.max.x, mb.center.y, mb.center.z);
                        }
                        else if (bs.y >= bs.z)
                        {
                            rootLocal = new Vector3(mb.center.x, mb.min.y, mb.center.z);
                            tipLocal = new Vector3(mb.center.x, mb.max.y, mb.center.z);
                        }
                        else
                        {
                            rootLocal = new Vector3(mb.center.x, mb.center.y, mb.min.z);
                            tipLocal = new Vector3(mb.center.x, mb.center.y, mb.max.z);
                        }

                        Transform newSwordT = pMount2.LeftInstance.transform;
                        Transform bRoot = FindBone(instance.transform, "BladeRoot_L");
                        Transform bTip = FindBone(instance.transform, "BladeTip_L");
                        if (bRoot != null)
                        {
                            bRoot.SetParent(newSwordT, false);
                            bRoot.localPosition = rootLocal;
                            bRoot.localRotation = Quaternion.identity;
                        }
                        if (bTip != null)
                        {
                            bTip.SetParent(newSwordT, false);
                            bTip.localPosition = tipLocal;
                            bTip.localRotation = Quaternion.identity;
                        }
                        Debug.Log("[DuelSceneBuilder] 刀光锚点已重绑到主角新剑：root=" + rootLocal.ToString("F5") +
                                  " tip=" + tipLocal.ToString("F5") +
                                  " (root=" + (bRoot != null) + " tip=" + (bTip != null) + ")");
                    }
                }
            }

            // ★ 主角目前只有待机动画（女战士待机.fbx，11.25s）。
            //   Animator 挂在模型上、关掉根运动：动画不会推动角色位移，
            //   镜头（Player 的子节点）也不会被带着乱跑。
            Animator onRoot = playerRoot.GetComponent<Animator>();
            if (onRoot != null) Object.DestroyImmediate(onRoot);

            Animator animator = instance.GetComponent<Animator>();
            if (animator == null) animator = instance.AddComponent<Animator>();
            // ★ 关闭 Apply Root Motion：动画照常播放（骨骼动作全在），
            //   但根运动的位移/旋转不再作用到人物身上。
            //   这样不会再有"挨打被打断时下沉量累积"、"旋身斩残留转向"这类问题，
            //   人物永远站在原位；动作本身该有的转身/踏步由骨骼姿势（Hips 等）表现。
            animator.applyRootMotion = false;

            // 过滤掉手腕/手指/面部曲线：主角手里绑着剑，手腕动了剑就变形
            AnimationClip idleClip = FilteredClip("Assets/Characters/Player1/Animations/Player1_Placeholder_Idle.fbx", "PlayerIdle", false);
            // ★ 受击片段：与源文件保持一致（保留根旋转 + 根位移）。
            //   实测这两个片段的 RootQ 首末值相同（转出去会转回来，不会累积），
            //   RootT 也是踏步后回位，所以完整保留才是原动画的样子。
            //   残留旋转由 PlayerAnimRig 的"待机回正"统一收尾（已改为永远生效）。
            AnimationClip hitLClip = FilteredClip("Assets/Characters/Player1/Animations/Player1_Placeholder_HitL.fbx", "PlayerHitL");
            AnimationClip hitRClip = FilteredClip("Assets/Characters/Player1/Animations/Player1_Placeholder_HitR.fbx", "PlayerHitR");
            // ★ 攻击动作：用制作人给的「男骑士左斩 / 右斩」（各 1.2s，与男圣骑士模型配套）
            // ★ 左右攻击：用 Blender 修正过初始角度的 FBX（基准朝向已归零）。
            //   原文件本身开场就偏 ±50.4°（Hips 世界 Z 角），是"只有右攻击正常"的根源。
            AnimationClip slashLClip = FilteredClip("Assets/Characters/Player1/Animations/Player1_Placeholder_SlashL.fbx", "PlayerSlashL");
            AnimationClip slashRClip = FilteredClip("Assets/Characters/Player1/Animations/Player1_Placeholder_SlashR.fbx", "PlayerSlashR");
            AnimationClip guardLClip = FilteredClip("Assets/Characters/Player1/Animations/Player1_Placeholder_GuardL.fbx", "PlayerGuardL");
            AnimationClip guardRClip = FilteredClip("Assets/Characters/Player1/Animations/Player1_Placeholder_GuardR.fbx", "PlayerGuardR");
            // ★ 防御受击：同样关闭根旋转（和连击/三连一致）
            AnimationClip guardHitLClip = FilteredClip("Assets/Characters/Player1/Animations/Player1_Placeholder_GuardHitL.fbx", "PlayerGuardHitL", false, false, true);
            AnimationClip guardHitRClip = FilteredClip("Assets/Characters/Player1/Animations/Player1_Placeholder_GuardHitR.fbx", "PlayerGuardHitR", false, false, true);
            AnimationClip deathClip = FilteredClip("Assets/Characters/Player1/Animations/Player1_Placeholder_Death.fbx", "PlayerDeath");
            // 闪避：制作人给的左右两段（各 1.433s）。保留根位移，让角色真的侧移闪开
            AnimationClip dodgeLClip = FilteredClip("Assets/Characters/Player1/Animations/Player1_Placeholder_DodgeL.fbx", "PlayerDodgeL", false, false);
            AnimationClip dodgeRClip = FilteredClip("Assets/Characters/Player1/Animations/Player1_Placeholder_DodgeR.fbx", "PlayerDodgeR", false, false);
            // 连砍两刀 / 三联砍：剥掉根旋转（keepRootRotation=false）。
            //   这些片段的转体是给"整段从 0 播放"设计的，接进连段后根旋转会持续累积，
            //   三段打完角色会转向 90°。剥掉后身体朝向保持在接缝时的角度，
            //   挥砍的视觉转动仍由骨骼姿势（Hips）提供，正面始终对着敌人。
            // ★ 复现旧 bug 用：把下面四行的最后一个参数改成 true（= 保留根旋转）再重建场景，
            //   配合 PlayerAnimRig.fullyFree 就能看到当年"人物方向乱动、背对敌人"的表现。
            // ★ 连击/三连/防御受击：**关闭根旋转**（制作人 2026-12-07）。
            //   这是最初那版、旋转表现正常的状态：片段里不带 RootQ，
            //   角色只按动作摆姿势，不会自己转。根运动也全程关闭。
            // ★ 连击/三连/防御受击：和单刀统一，保留根旋转（制作人 2026-12-07 确认）。
            //   当初剥离是为了修"连段方向乱动"，但那是旧条件下的权宜之计；
            //   现在 baseYaw=0、FBX 初始角已归零、角度烘焙已修，条件完全不同了。
            AnimationClip comboLClip = FilteredClip("Assets/Characters/Player1/Animations/Player1_Placeholder_ComboL.fbx", "PlayerComboL", false, false, true);
            AnimationClip comboRClip = FilteredClip("Assets/Characters/Player1/Animations/Player1_Placeholder_ComboR.fbx", "PlayerComboR", false, false, true);
            AnimationClip tripleLClip = FilteredClip("Assets/Characters/Player1/Animations/Player1_Placeholder_TripleL.fbx", "PlayerTripleL", false, false, true);
            AnimationClip tripleRClip = FilteredClip("Assets/Characters/Player1/Animations/Player1_Placeholder_TripleR.fbx", "PlayerTripleR", false, false, true);

            animator.avatar = LoadAvatar("Assets/Characters/Player1/Model/Player1_Placeholder.fbx");
            animator.runtimeAnimatorController = EnsurePlayerController(idleClip, hitLClip, hitRClip, slashLClip, slashRClip,
                guardLClip, guardRClip, guardHitLClip, guardHitRClip, deathClip, dodgeLClip, dodgeRClip,
                comboLClip, comboRClip, tripleLClip, tripleRClip);
            // ★ 关闭根运动（制作人 2026-12-06 定）：
            //   动画照常播，但根位移/根旋转不作用到人物身上——人物永远站在原位，
            //   彻底消除"挨打被打断时下沉量累积"、"旋身斩残留转向"、"三联前冲"这些副作用。
            //   动作该有的转身/踏步由骨骼姿势（Hips 等）表现。
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

            PlayerAnimRig rig = item_AddAnimRig(playerRoot.gameObject);
            rig.animator = animator;

            // ★ 2026-12-09 主角闪避残影（制作人要求：左右闪避都要有残影 + 状态机）
            //   收集范围必须限定在 PlayerBody —— 挂在 Player 根上的话，
            //   子树里的 Main Camera/Card_3D（手牌 3D 卡）会被一起复制，
            //   残影里会冒出一堆蓝色方板。
            rig.afterimage = AttachAfterimage(playerRoot.gameObject, instance.transform);

            // 刀光驱动：在这一步把 rig 补上（刀光是在更早的步骤创建的，那时还没有 rig）
            var trailDriver = playerRoot.GetComponent<刀光驱动>();
            if (trailDriver != null) trailDriver.rig = rig;
            rig.modelRoot = yawNode.transform;                 // 朝向修正作用在 wrapper 上
            rig.baseYaw = 0f;                                 // 模型无需整体旋转补丁（动画已在 Blender 对齐）
            // ★ 制作人 2026-12-07：主角身体基准偏航 40°。
            //   PlayerAnimRig 会用 bodyBaseYaw 作为 body 的朝向基准，
            //   所以 PlayerBody 的 localRotY 也要同步设成同一个值。
            const float playerBodyBaseYaw = 40f;
            rig.bodyBaseYaw = playerBodyBaseYaw;
            if (rig.animator != null)
                rig.animator.transform.localRotation = Quaternion.Euler(0f, playerBodyBaseYaw, 0f);
            rig.bodyHomeLocalPosition = instance.transform.localPosition;   // 模型原位（出招前归位用）
            // 动作过渡淡入时长（每次构建都固化，避免场景里残留旧值）
            // ★ 根运动：放开（不钉原位）。位置有 maxDrift 限位兜底，不会被推出战场
            rig.pinBodyInPlace = false;
            // ★ 完全自由：制作人 2026-12-06 要求先全部解开（位移 + 朝向修正全关），
            //   用来复现之前的 bug。Tab 面板「主角位移」里可以随时关掉恢复修正。
            rig.fullyFree = true;
            rig.limitHorizontalDrift = false;
            rig.blendToIdle = 0.3f;
            rig.blendToAction = 0.2f;
            rig.blendToHit = 0.1f;
            rig.blendToDeath = 0.2f;
            rig.idleState = "Idle";
            rig.hitStateL = "HitL";
            rig.hitStateR = "HitR";
            rig.attackStateL = "SlashL";
            rig.attackStateR = "SlashR";
            rig.guardStateL = "GuardL";
            rig.guardStateR = "GuardR";
            rig.guardHitStateL = "GuardHitL";
            rig.guardHitStateR = "GuardHitR";
            rig.deathState = "Death";
            rig.dodgeStateL = "DodgeL";
            rig.dodgeStateR = "DodgeR";
            rig.comboStateL = "ComboL";
            rig.comboStateR = "ComboR";
            rig.tripleStateL = "TripleL";
            rig.tripleStateR = "TripleR";
            // 连段/受击期间把朝向拉回正前方的速度（度/秒）。1440 ≈ 0.03s 转正 115°，
            // 基本是"瞬转"，靠击中顿帧把这一下藏在定格里。
            rig.facingReturnSpeed = 1440f;
            rig.stateNames = new string[] { "Idle", "HitL", "HitR", "SlashL", "SlashR", "GuardL", "GuardR", "GuardHitL", "GuardHitR", "Death", "DodgeL", "DodgeR", "ComboL", "ComboR", "TripleL", "TripleR" };
            rig.stateLengths = new float[]
            {
                idleClip != null ? idleClip.length : 11.25f,
                hitLClip != null ? hitLClip.length : 1.05f,
                hitRClip != null ? hitRClip.length : 1.05f,
                slashLClip != null ? slashLClip.length : 1.58f,
                slashRClip != null ? slashRClip.length : 1.58f,
                guardLClip != null ? guardLClip.length : 1.83f,
                guardRClip != null ? guardRClip.length : 1.83f,
                guardHitLClip != null ? guardHitLClip.length : 1.33f,
                guardHitRClip != null ? guardHitRClip.length : 1.33f,
                deathClip != null ? deathClip.length : 3.9f,
                dodgeLClip != null ? dodgeLClip.length : 1.43f,
                dodgeRClip != null ? dodgeRClip.length : 1.43f,
                comboLClip != null ? comboLClip.length : 1.37f,
                comboRClip != null ? comboRClip.length : 1.37f,
                tripleLClip != null ? tripleLClip.length : 2.10f,
                tripleRClip != null ? tripleRClip.length : 2.10f
            };
            rig.enabled = true;                               // 保险：组件被禁用会导致更新不跑

            // ★ 根旋转朝向曲线：主角关了根运动，动画靠根旋转的转身要靠这条曲线补回来
            rig.stateRootYaw = new AnimationCurve[]
            {
                BuildRootYawCurve(idleClip),
                BuildRootYawCurve(hitLClip),
                BuildRootYawCurve(hitRClip),
                BuildRootYawCurve(slashLClip),
                BuildRootYawCurve(slashRClip),
                BuildRootYawCurve(guardLClip),
                BuildRootYawCurve(guardRClip),
                BuildRootYawCurve(guardHitLClip),
                BuildRootYawCurve(guardHitRClip),
                BuildRootYawCurve(deathClip, false),   // 死亡不闭合：倒地朝向要保留，否则结尾会弹回正前方
                BuildRootYawCurve(dodgeLClip),
                BuildRootYawCurve(dodgeRClip),
                BuildRootYawCurve(comboLClip),
                BuildRootYawCurve(comboRClip),
                BuildRootYawCurve(tripleLClip),
                BuildRootYawCurve(tripleRClip)
            };

            // ★ 根位移曲线：片段里本来就有 RootT（受击约 16cm），关掉根运动后被丢弃，
            //   这里烘焙出来，运行时只对受击类状态重放（连砍/三联仍按原地处理）。
            var playerOrderedClips = new AnimationClip[]
            {
                idleClip, hitLClip, hitRClip, slashLClip, slashRClip,
                guardLClip, guardRClip, guardHitLClip, guardHitRClip, deathClip,
                dodgeLClip, dodgeRClip, comboLClip, comboRClip, tripleLClip, tripleRClip
            };
            // ★ 2026-12-08 改：位移不再用 RootT 烘焙，改为直接采样骨骼世界位置。
            //   RootT 和 Blender 里骨骼的真实世界位移对不上（死亡动画 dX 符号相反），
            //   导致"人往前扑却一直往右横移"。详见 BuildWorldMoveCurvesFromBones 的注释。
            int deathIdx = System.Array.IndexOf(rig.stateNames, "Death");
            BuildPlayerMoveCurvesFromBones(rig, playerOrderedClips, deathIdx);

            if (false) { /* 旧的 RootT 烘焙路径已停用，保留说明便于回溯 */ }

            // ★ 每个片段自带的基准朝向（t=0 的 RootQ 偏航角）：
            //   动作是从不同朝向导出的（右攻击≈+37°、左向动作≈-37°），
            //   模型本体又被整体转了 45°，两者之差就是这个动作需要补的角度。
            rig.stateBaseYaw = new float[playerOrderedClips.Length];
            // 默认全关：已经正确的动作不能被改坏。
            // 制作人已确认正确的 5 个动作：右攻击 SlashR / 左防御 GuardL / 左格挡 GuardHitL /
            // 左闪避 DodgeL / 右闪避 DodgeR —— 先只给这 5 个套补正，用来验证补正角公式。
            rig.stateApplyBaseYawFix = new bool[playerOrderedClips.Length];
            {
                // ★ 补丁已全部关闭：动画在 Blender 里对齐到模型原始朝向，不需要任何逐动作补正
                string[] trialStates = { };
                for (int i = 0; i < rig.stateNames.Length && i < rig.stateApplyBaseYawFix.Length; i++)
                    for (int k = 0; k < trialStates.Length; k++)
                        if (rig.stateNames[i] == trialStates[k]) rig.stateApplyBaseYawFix[i] = true;
            }
            {
                var baseLog = new System.Text.StringBuilder("[DuelSceneBuilder] 各片段基准朝向（补正角 = 片段 - 模型45°）：");
                for (int i = 0; i < playerOrderedClips.Length; i++)
                {
                    float b = GetClipBaseYaw(playerOrderedClips[i]);
                    rig.stateBaseYaw[i] = b;
                    if (playerOrderedClips[i] == null) continue;
                    baseLog.Append("\n  " + rig.stateNames[i].PadRight(9) + " 片段=" + b.ToString("F1") +
                                   "°  补正=" + Mathf.DeltaAngle(45f, b).ToString("F1") + "°  套用=" + rig.stateApplyBaseYawFix[i]);
                }
                Debug.Log(baseLog.ToString());
            }
            Debug.Log("[DuelSceneBuilder] 主角根位移曲线：HitL=" + CurveRange(rig.stateRootMoveX[1]) +
                      "m  HitR=" + CurveRange(rig.stateRootMoveX[2]) + "m（X 轴）");

            // ★ 连击 / 三连 / 防御受击现在和单刀统一：保留根旋转 + 正常烘焙转身曲线。
            //   （旧版这里会把它们的曲线置空，那是 baseYaw=45、FBX 角度歪的时期的权宜之计，
            //     现在 FBX 已归零、baseYaw=0、角度烘焙已修，不再需要。）

            // 刀光：旧 TrailRenderer 方案（SwordTrail）已停用，改用下面的网格刀光。
            //   这里保留一个引用，方便以后对比；不再启用组件。
            SwordTrail legacyTrail = playerRoot.GetComponent<SwordTrail>();
            if (legacyTrail != null) legacyTrail.enabled = false;

            // 网格刀光驱动：把 rig 接上（刀光在更早步骤创建，那时还没有 rig）
            var meshTrailDriver = playerRoot.GetComponent<刀光驱动>();
            if (meshTrailDriver != null) meshTrailDriver.rig = rig;
        }

        /// <summary>
        /// 把"手骨主导"的顶点改成 100% 绑到手骨上。
        ///
        /// 为什么需要：剑是长条刚体，但蒙皮权重被自动算法分摊到手/手指/前臂多个骨骼上，
        /// 只要手臂一旋转，剑身就会被拉弯（T-pose 正常，一动就弯）。
        /// 把所有手部主导的顶点锁死到单根手骨后，剑和拳头变回刚体，怎么挥都不会形变。
        /// </summary>
        static void MakeHandsRigid(GameObject instance)
        {
            var smr = instance.GetComponentInChildren<SkinnedMeshRenderer>(true);
            if (smr == null || smr.sharedMesh == null) return;

            var bones = smr.bones;
            int handL = -1, handR = -1;
            for (int i = 0; i < bones.Length; i++)
            {
                if (bones[i] == null) continue;
                if (handL < 0 && bones[i].name.EndsWith("LeftHand")) handL = i;
                if (handR < 0 && bones[i].name.EndsWith("RightHand")) handR = i;
            }
            if (handL < 0 && handR < 0) return;

            // 复制一份网格，别改 FBX 里的原始资产
            Mesh mesh = Object.Instantiate(smr.sharedMesh);
            mesh.name = smr.sharedMesh.name + "_RigidHands";

            var weights = mesh.boneWeights;
            int changed = 0;
            for (int v = 0; v < weights.Length; v++)
            {
                var w = weights[v];
                int dominant = w.boneIndex0;
                float max = w.weight0;
                if (w.weight1 > max) { max = w.weight1; dominant = w.boneIndex1; }
                if (w.weight2 > max) { max = w.weight2; dominant = w.boneIndex2; }
                if (dominant < 0 || dominant >= bones.Length || bones[dominant] == null) continue;

                string n = bones[dominant].name;
                int target = -1;
                if (n.StartsWith("LeftHand")) target = handL;
                else if (n.StartsWith("RightHand")) target = handR;
                if (target < 0) continue;

                weights[v] = new BoneWeight
                {
                    boneIndex0 = target, weight0 = 1f,
                    boneIndex1 = 0, weight1 = 0f,
                    boneIndex2 = 0, weight2 = 0f,
                    boneIndex3 = 0, weight3 = 0f
                };
                changed++;
            }

            mesh.boneWeights = weights;

            // 存成独立资产（运行期才不会丢）
            const string meshPath = "Assets/Models/Character/Player_Fencer_RigidHands.asset";
            if (AssetDatabase.LoadAssetAtPath<Mesh>(meshPath) != null) AssetDatabase.DeleteAsset(meshPath);
            AssetDatabase.CreateAsset(mesh, meshPath);
            AssetDatabase.SaveAssets();

            smr.sharedMesh = mesh;
            Debug.Log("[DuelSceneBuilder] 手部刚体化：" + changed + " 个顶点锁到手骨（剑不再变形）");
        }

        static PlayerAnimRig item_AddAnimRig(GameObject player)
        {
            PlayerAnimRig rig = player.GetComponent<PlayerAnimRig>();
            if (rig == null) rig = player.AddComponent<PlayerAnimRig>();
            return rig;
        }

        /// <summary>
        /// 给角色挂「闪避残影」系统：GhostEffect（抓快照 + DrawMesh）+ DodgeAfterimageMachine（状态机）。
        ///
        /// ★ 2026-12-09 新增。制作人要求闪避残影，并且由一个状态机负责。
        ///
        /// ★★ collectRoot 必须指定成【只包含角色网格的那个节点】，不能留空。
        ///   原版 GhostEffect 用自己的 gameObject 往下收集全部网格，而主角是 Player 根节点 ——
        ///   它的子树里有 Main Camera/Card_3D（手牌 3D 卡，3 张 × 每张 3 个 quad）。
        ///   留空的话每次闪避都会把 3 张卡一起复制，表现为身后冒出一堆蓝色方板。
        ///   主角传 PlayerBody、敌人传 Enemy_Character。
        /// </summary>
        static DodgeAfterimageMachine AttachAfterimage(GameObject charRoot, Transform collectRoot)
        {
            if (charRoot == null) return null;

            // GhostEffect 在全局命名空间（第三方脚本），不需要命名空间前缀
            var ghost = charRoot.GetComponent<GhostEffect>();
            if (ghost == null) ghost = charRoot.AddComponent<GhostEffect>();
            ghost.collectRoot = collectRoot;

            var machine = charRoot.GetComponent<DodgeAfterimageMachine>();
            if (machine == null) machine = charRoot.AddComponent<DodgeAfterimageMachine>();
            machine.profile = AssetDatabase.LoadAssetAtPath<AfterimageProfile>(
                "Assets/Afterimage/DefaultAfterimage.asset");

            int meshCount = 0;
            if (collectRoot != null)
                meshCount = collectRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true).Length
                          + collectRoot.GetComponentsInChildren<MeshFilter>(true).Length;

            Debug.Log("[DuelSceneBuilder] 闪避残影已挂载于 " + charRoot.name +
                      "  收集范围=" + (collectRoot != null ? collectRoot.name : "（未指定，用自身）") +
                      "  候选网格=" + meshCount +
                      "  profile=" + (machine.profile != null ? machine.profile.name : "null"));
            return machine;
        }

        /// <summary>
        /// 双剑：把右手的剑烘焙一份、挂到左手上。
        ///
        /// 做法：剑网格 100% 绑在 Sword_joint 上（等于刚体），所以直接把顶点
        /// 用"绑定姿势 × 从剑渲染器到右手的变换"烘焙进**右手局部空间**，
        /// 再把这块网格挂到 LeftHand 下（本地变换为单位矩阵）——
        /// 左右手骨骼是镜像的，于是左手的剑自动是镜像姿态，不需要额外调角度。
        /// </summary>
        static void AddLeftSword(GameObject instance)
        {
            Transform swordJoint = FindBone(instance.transform, "Sword_joint");
            Transform leftHand = FindBone(instance.transform, "LeftHand");
            if (swordJoint == null || leftHand == null)
            {
                Debug.LogWarning("[DuelSceneBuilder] 双剑：找不到 Sword_joint 或 LeftHand");
                return;
            }

            // 找剑的渲染器：主导骨骼 = Sword_joint 的那块
            SkinnedMeshRenderer swordSmr = null;
            foreach (var smr in instance.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var m = smr.sharedMesh;
                if (m == null || smr.bones == null) continue;
                var w = m.boneWeights;
                int total = 0, bySword = 0;
                for (int v = 0; v < w.Length; v++)
                {
                    int dom = w[v].boneIndex0; float mx = w[v].weight0;
                    if (w[v].weight1 > mx) { mx = w[v].weight1; dom = w[v].boneIndex1; }
                    if (w[v].weight2 > mx) { mx = w[v].weight2; dom = w[v].boneIndex2; }
                    if (dom < 0 || dom >= smr.bones.Length || smr.bones[dom] == null) continue;
                    total++;
                    if (smr.bones[dom] == swordJoint) bySword++;
                }
                if (total > 0 && bySword * 2 > total) { swordSmr = smr; break; }
            }
            if (swordSmr == null) { Debug.LogWarning("[DuelSceneBuilder] 双剑：没找到剑网格"); return; }

            int jointIndex = System.Array.IndexOf(swordSmr.bones, swordJoint);
            if (jointIndex < 0) { Debug.LogWarning("[DuelSceneBuilder] 双剑：剑网格里没有 Sword_joint"); return; }

            Mesh src = swordSmr.sharedMesh;
            Matrix4x4 bind = src.bindposes[jointIndex];
            Transform rightHand = swordJoint.parent;

            // ★ 顶点烘焙进 **Sword_joint 局部空间**（只乘绑定姿势的逆矩阵）。
            //   这样左手只要有一个"和右手剑关节姿态相同"的关节，把同一块网格挂上去就行，
            //   不需要知道左手骨骼的坐标系朝向。
            Matrix4x4 normalMatrix = bind.inverse.transpose;

            Vector3[] verts = src.vertices;
            for (int i = 0; i < verts.Length; i++) verts[i] = bind.MultiplyPoint3x4(verts[i]);
            Vector3[] normals = src.normals;
            for (int i = 0; i < normals.Length; i++) normals[i] = normalMatrix.MultiplyVector(normals[i]).normalized;

            Mesh baked = Object.Instantiate(src);
            baked.name = "LeftSwordMesh";
            baked.vertices = verts;
            if (normals.Length == verts.Length) baked.normals = normals;
            baked.bindposes = new Matrix4x4[0];
            baked.boneWeights = new BoneWeight[0];
            // ★ 必须重算包围盒：改完顶点后 bounds 还是原蒙皮网格的（中心在很远的地方），
            //   不重算的话相机的视锥剔除会把左手剑当成"不在视野里"直接剔掉——表现就是剑看不见。
            baked.RecalculateBounds();

            EnsureFolder("Assets/Meshes");
            const string meshPath = "Assets/Meshes/LeftSword.asset";
            if (AssetDatabase.LoadAssetAtPath<Mesh>(meshPath) != null) AssetDatabase.DeleteAsset(meshPath);
            AssetDatabase.CreateAsset(baked, meshPath);

            // 左手挂点：把右剑关节的**世界姿态**关于身体中轴做镜像，再塞进左手。
            // 直接复制 localRotation 是错的——左右手的骨骼朝向差很多（前面量过：一个 258° 一个 165°）。
            GameObject leftJointGo = new GameObject("LeftSword_joint");
            Transform leftJoint = leftJointGo.transform;
            leftJoint.SetParent(leftHand, false);

            Vector3 mirrorAxis = instance.transform.right;   // 模型的左右轴（世界）≈ 身体中轴法线
            Vector3 center = instance.transform.position;
            leftJoint.position = Vector3.Reflect(swordJoint.position - center, mirrorAxis) + center;
            Vector3 mf = Vector3.Reflect(swordJoint.forward, mirrorAxis);
            Vector3 mu = Vector3.Reflect(swordJoint.up, mirrorAxis);
            leftJoint.rotation = Quaternion.LookRotation(mf, mu);
            leftJoint.localScale = Vector3.one;

            GameObject leftSword = new GameObject("LeftSword");
            leftSword.transform.SetParent(leftJoint, false);
            leftSword.transform.localPosition = Vector3.zero;
            leftSword.transform.localRotation = Quaternion.identity;
            leftSword.transform.localScale = Vector3.one;
            leftSword.AddComponent<MeshFilter>().sharedMesh = baked;
            MeshRenderer mr = leftSword.AddComponent<MeshRenderer>();
            mr.sharedMaterial = swordSmr.sharedMaterial;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;

            Debug.Log("[DuelSceneBuilder] 双剑：左手剑已生成（" + verts.Length + " 顶点）");
        }

        /// <summary>
        /// 去掉盾。
        /// ★ 这个 FBX 的网格名字和内容是错位的（叫 "_Helmet" 的其实是盾），
        ///   所以按"过半顶点归 Shield_joint"来认，不按名字认。
        /// </summary>
        static void RemoveShieldMesh(GameObject instance)
        {
            Transform shieldJoint = FindBone(instance.transform, "Shield_joint");
            if (shieldJoint == null) return;

            foreach (var smr in instance.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var mesh = smr.sharedMesh;
                if (mesh == null || smr.bones == null) continue;

                var weights = mesh.boneWeights;
                int total = 0, byShield = 0;
                for (int v = 0; v < weights.Length; v++)
                {
                    var w = weights[v];
                    int dom = w.boneIndex0; float mx = w.weight0;
                    if (w.weight1 > mx) { mx = w.weight1; dom = w.boneIndex1; }
                    if (w.weight2 > mx) { mx = w.weight2; dom = w.boneIndex2; }
                    if (dom < 0 || dom >= smr.bones.Length || smr.bones[dom] == null) continue;
                    total++;
                    if (smr.bones[dom] == shieldJoint) byShield++;
                }

                if (total > 0 && byShield * 2 > total)
                {
                    smr.gameObject.SetActive(false);
                    Debug.Log("[DuelSceneBuilder] 去掉盾网格：" + smr.name + "（" + byShield + "/" + total + " 顶点归属 Shield_joint）");
                }
            }
        }

        /// <summary>
        /// 男圣骑士的材质：贴图是运行时从 FBX 里提取出来的
        /// （Assets/Models/Character/PaladinTextures/Paladin_diffuse|normal|specular.png）
        /// </summary>
        static void ApplyPaladinMaterial(GameObject instance)
        {
            EnsureFolder("Assets/Materials");
            EnsureFolder(MaterialFolder);

            const string materialPath = "Assets/Materials/Duel/PlayerPaladin.mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
            if (mat == null)
            {
                mat = new Material(Shader.Find("Standard"));
                AssetDatabase.CreateAsset(mat, materialPath);
            }

            Texture2D diffuse = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Models/Character/PaladinTextures/Paladin_diffuse.png");
            Texture2D normal = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Models/Character/PaladinTextures/Paladin_normal.png");
            Texture2D specular = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Models/Character/PaladinTextures/Paladin_specular.png");

            mat.mainTexture = diffuse;
            if (normal != null)
            {
                mat.SetTexture("_BumpMap", normal);
                mat.EnableKeyword("_NORMALMAP");
            }
            if (specular != null)
            {
                // 原模型的 specular 贴图当金属/光滑度遮罩用
                mat.SetTexture("_MetallicGlossMap", specular);
                mat.EnableKeyword("_METALLICGLOSSMAP");
            }
            mat.SetFloat("_Glossiness", 0.45f);
            mat.SetFloat("_Metallic", 0.25f);
            EditorUtility.SetDirty(mat);

            foreach (var renderer in instance.GetComponentsInChildren<Renderer>(true))
            {
                Material[] mats = renderer.sharedMaterials;
                for (int i = 0; i < mats.Length; i++) mats[i] = mat;
                renderer.sharedMaterials = mats;
            }
        }

        /// <summary>用 Project 里的 PBR 贴图建材质并赋予模型。</summary>
        static void ApplyPlayerMaterial(GameObject instance)
        {
            const string materialPath = "Assets/Materials/Player_Fencer.mat";
            if (!AssetDatabase.IsValidFolder("Assets/Materials"))
                AssetDatabase.CreateFolder("Assets", "Materials");

            Material mat = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
            if (mat == null)
            {
                mat = new Material(Shader.Find("Standard"));
                AssetDatabase.CreateAsset(mat, materialPath);
            }

            Texture2D diffuse = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Textures/Character/Fencer_Diffuse.png");
            Texture2D normal = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Textures/Character/Fencer_Normal.png");

            if (diffuse != null) mat.mainTexture = diffuse;
            if (normal != null)
            {
                mat.SetTexture("_BumpMap", normal);
                mat.EnableKeyword("_NORMALMAP");
            }
            mat.SetFloat("_Glossiness", 0.35f);
            mat.SetFloat("_Metallic", 0.05f);
            EditorUtility.SetDirty(mat);

            foreach (var renderer in instance.GetComponentsInChildren<Renderer>(true))
            {
                Material[] mats = renderer.sharedMaterials;
                for (int i = 0; i < mats.Length; i++) mats[i] = mat;
                renderer.sharedMaterials = mats;
            }
        }

        /// <summary>创建主角的 AnimatorController（Idle/Hit/Slash/Guard/GuardHit/Death）。</summary>
        static RuntimeAnimatorController EnsurePlayerController(AnimationClip idle, AnimationClip hitL, AnimationClip hitR,
            AnimationClip slashL, AnimationClip slashR, AnimationClip guardL, AnimationClip guardR,
            AnimationClip guardHitL, AnimationClip guardHitR, AnimationClip death,
            AnimationClip dodgeL, AnimationClip dodgeR,
            AnimationClip comboL, AnimationClip comboR,
            AnimationClip tripleL, AnimationClip tripleR)
        {
            const string controllerPath = "Assets/Animators/Player_Fencer.controller";
            if (!AssetDatabase.IsValidFolder("Assets/Animators"))
                AssetDatabase.CreateFolder("Assets", "Animators");

            // 每次都重建控制器：反复删/加状态会把资产的 Entry 节点搞坏，
            // 表现为 Animator.Play("SlashL") 无效、状态一直卡在默认态。
            if (AssetDatabase.LoadAssetAtPath<UnityEditor.Animations.AnimatorController>(controllerPath) != null)
                AssetDatabase.DeleteAsset(controllerPath);

            var controller = UnityEditor.Animations.AnimatorController.CreateAnimatorControllerAtPath(controllerPath);

            var stateMachine = controller.layers[0].stateMachine;

            AddState(stateMachine, "Idle", idle, new Vector3(300f, 120f, 0f));
            AddState(stateMachine, "HitL", hitL, new Vector3(300f, 240f, 0f));
            AddState(stateMachine, "HitR", hitR, new Vector3(300f, 340f, 0f));
            AddState(stateMachine, "SlashL", slashL, new Vector3(300f, 440f, 0f));
            AddState(stateMachine, "SlashR", slashR, new Vector3(300f, 540f, 0f));
            AddState(stateMachine, "GuardL", guardL, new Vector3(540f, 440f, 0f));
            AddState(stateMachine, "GuardR", guardR, new Vector3(540f, 540f, 0f));
            AddState(stateMachine, "GuardHitL", guardHitL, new Vector3(780f, 440f, 0f));
            AddState(stateMachine, "GuardHitR", guardHitR, new Vector3(780f, 540f, 0f));
            AddState(stateMachine, "Death", death, new Vector3(540f, 120f, 0f));
            AddState(stateMachine, "DodgeL", dodgeL, new Vector3(300f, 640f, 0f));
            AddState(stateMachine, "DodgeR", dodgeR, new Vector3(300f, 740f, 0f));
            AddState(stateMachine, "ComboL", comboL, new Vector3(540f, 240f, 0f));
            AddState(stateMachine, "ComboR", comboR, new Vector3(540f, 340f, 0f));
            AddState(stateMachine, "TripleL", tripleL, new Vector3(540f, 440f, 0f));
            AddState(stateMachine, "TripleR", tripleR, new Vector3(540f, 540f, 0f));

            if (stateMachine.states.Length > 0)
                stateMachine.defaultState = stateMachine.states[0].state;

            EditorUtility.SetDirty(controller);
            // ★ 必须存盘：控制器是先 CreateAsset 再挂 motion 的，
            //   不保存的话磁盘上的控制器里 motion 全是 null（运行时就播不出动作）
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            return controller;
        }

        static void AddState(UnityEditor.Animations.AnimatorStateMachine machine, string stateName,
            AnimationClip clip, Vector3 position)
        {
            var state = machine.AddState(stateName, position);
            state.motion = clip;
            state.writeDefaultValues = true;
        }

        static AnimationClip LoadFirstClip(string fbxPath)
        {
            foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(fbxPath))
            {
                var clip = asset as AnimationClip;
                if (clip != null) return clip;
            }
            return null;
        }

        static Avatar LoadAvatar(string fbxPath)
        {
            foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(fbxPath))
            {
                var avatar = asset as Avatar;
                if (avatar != null && avatar.isHuman) return avatar;
            }
            return null;
        }

        /// <summary>
        /// 把根运动的"位移"烘焙进姿势、只保留"旋转"。
        /// 主角模型缩放极小（0.000134），根位移按原始单位会被放大几千倍，一出手就飞出场景。
        /// </summary>
        static void BakeRootPositionOnly(string fbxPath)
        {
            var imp = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
            if (imp == null) return;

            var clips = imp.clipAnimations;
            if (clips == null || clips.Length == 0) clips = imp.defaultClipAnimations;
            if (clips == null || clips.Length == 0) return;

            bool changed = false;
            for (int i = 0; i < clips.Length; i++)
            {
                if (!clips[i].lockRootPositionXZ) { clips[i].lockRootPositionXZ = true; changed = true; }
                if (!clips[i].lockRootHeightY) { clips[i].lockRootHeightY = true; changed = true; }
                if (clips[i].lockRootRotation) { clips[i].lockRootRotation = false; changed = true; }
            }

            if (changed)
            {
                imp.clipAnimations = clips;
                imp.SaveAndReimport();
                Debug.Log("[DuelSceneBuilder] 根位移已烘焙进姿势（只保留旋转）：" + fbxPath);
            }
        }

        /// <summary>
        /// 主角用的动画要过滤掉手指/眼睛/下巴的肌肉曲线。
        /// 模型的手没有手指绑定，这些曲线会把手指拧成畸形。
        /// 过滤后另存为 .anim 资产（运行时无法直接给 Animator 用内存片段）。
        /// </summary>
        static AnimationClip FilteredClip(string fbxPath, string assetName)
        {
            return FilteredClip(fbxPath, assetName, false);
        }

        /// <summary>loop = true 时片段会循环播放（待机必须循环，攻击不能循环）。</summary>
        static AnimationClip FilteredClip(string fbxPath, string assetName, bool loop)
        {
            return FilteredClip(fbxPath, assetName, loop, false);
        }

        /// <summary>
        /// stripRootMoveXZ = true 时把根位移的 X/Z 曲线整条丢掉（角色在原地做动作，不会往后走）。
        /// 受击动画自带"换脚后退一步"，就是这段根位移造成的，必须去掉。
        /// keepRootRotation = false 时把根旋转（RootQ）也丢掉：
        ///   连砍/三联砍是从单刀中途接上的，两段动画的根旋转累积量对不上，
        ///   接上那一帧角色会突然转头（"人物方向乱动"）。剥掉根旋转后朝向就连续了。
        /// </summary>
        /// <summary>
        /// 把片段里的根旋转（RootQ）烘焙成一条"朝向变化曲线"（度，Y 轴，首尾为 0）。
        /// 用途：主角关了 Apply Root Motion，动画靠根旋转做的转身会丢，
        ///       用这条曲线在运行时单独把转身补回去（只转不位移、绝对角度不累积）。
        /// 没有 RootQ 曲线的片段返回 null。
        /// </summary>
        /// <summary>
        /// 从四元数取「水平朝向角」。用于烘焙转身曲线（逐帧累加相邻差值，所以必须单调可靠）。
        ///
        /// ★ 2026-12-08 修：原来只用前向量 fwd 投影到水平面算 atan2(x, z)。
        ///   死亡/倒地这类动作身体会躺平，fwd 变成几乎垂直向下（实测 fwd.y 一路到 -0.985），
        ///   水平投影长度只剩 0.17，atan2 完全由噪声决定，相邻帧算出虚假大跳变，
        ///   逐帧累加后炸出一个 -180° 的假转身——表现就是"人倒地后在地上打转"。
        ///   现在按投影长度切换参考轴：
        ///     · fwd 投影够长（站立/倾斜）→ 用 fwd（正常情况）
        ///     · fwd 投影太短（躺平）     → 用上向量 up 的投影，此时 up 反而接近水平，可靠
        ///   两个轴在切换点用同一个 yaw 定义，结果连续。
        /// </summary>
        static float YawOf(Quaternion q)
        {
            // ★ Swing-Twist 分解：把 q 拆成「绕世界 Y 轴的扭转 tw」和「其余摆动 swing」。
            //   tw 就是这条四元数里纯粹的偏航部分，姿态怎么翻滚都稳定——不会像
            //   "前向量投影到水平面"那样在身体躺平时被 atan2 噪声带飞。
            //
            //   四元数写成 (x, y, z, w)，绕 Y 轴的分量只有 y 和 w：
            //     twist = normalize(y, w)，再转成角度即可。
            float twistY = q.y;
            float twistW = q.w;
            float mag = Mathf.Sqrt(twistY * twistY + twistW * twistW);

            // 摆动接近 180° 时 twist 退化（身体完全翻转），此时退回 fwd 投影
            if (mag < 0.05f)
            {
                Vector3 fwdFallback = q * Vector3.forward;
                return Mathf.Atan2(fwdFallback.x, fwdFallback.z) * Mathf.Rad2Deg;
            }

            // atan2(y, w) * 2 得到绕 Y 的扭转角（度）
            return Mathf.Atan2(twistY / mag, twistW / mag) * 2f * Mathf.Rad2Deg;
        }

        /// <summary>
        /// 给整条转身曲线的每个关键帧都加上一个固定角度偏移（度）。
        /// 用途：某个动作的朝向需要单独修正时，直接改烘焙出来的曲线，
        /// 这样补偿是真的作用在骨架旋转上，而不是加在外层容器上被动画自身的大小盖掉。
        /// </summary>
        static AnimationCurve OffsetYawCurve(AnimationCurve src, float degrees)
        {
            if (src == null || src.length == 0) return src;
            var keys = new Keyframe[src.length];
            for (int i = 0; i < src.length; i++)
            {
                Keyframe k = src.keys[i];
                keys[i] = new Keyframe(k.time, k.value + degrees, k.inTangent, k.outTangent);
            }
            return new AnimationCurve(keys);
        }

        static AnimationCurve BuildRootYawCurve(AnimationClip clip, bool closeLoop = true)
        {
            if (clip == null) return null;

            AnimationCurve cx = null, cy = null, cz = null, cw = null;
            foreach (var b in AnimationUtility.GetCurveBindings(clip))
            {
                if (b.path != "") continue;
                if (b.propertyName == "RootQ.x") cx = AnimationUtility.GetEditorCurve(clip, b);
                else if (b.propertyName == "RootQ.y") cy = AnimationUtility.GetEditorCurve(clip, b);
                else if (b.propertyName == "RootQ.z") cz = AnimationUtility.GetEditorCurve(clip, b);
                else if (b.propertyName == "RootQ.w") cw = AnimationUtility.GetEditorCurve(clip, b);
            }
            if (cx == null || cy == null || cz == null || cw == null) return null;

            Quaternion q0 = new Quaternion(cx.Evaluate(0f), cy.Evaluate(0f), cz.Evaluate(0f), cw.Evaluate(0f));
            float baseYaw = q0.eulerAngles.y;

            int frames = Mathf.Clamp(Mathf.CeilToInt(clip.length * 60f), 8, 600);
            var keys = new Keyframe[frames + 1];

            // ★ 角度展开：四元数转欧拉角在 ±180 处会翻符号（死亡/倒地这类大转身必然跨过），
            //   直接取 DeltaAngle(base, y) 会出现 -123° → +53° 的 176° 假跳变。
            //   这里改成"逐帧累加相邻差值"，并先做 q/-q 符号归一（同姿态两种四元数表示），
            //   得到真正连续的角度曲线。
            Quaternion prevQ = q0;
            float prevRaw = YawOf(q0);
            float accum = 0f;
            for (int i = 0; i <= frames; i++)
            {
                float t = clip.length * i / frames;
                Quaternion q = new Quaternion(cx.Evaluate(t), cy.Evaluate(t), cz.Evaluate(t), cw.Evaluate(t));

                // 同姿态的另一种表示：点积为负时取反，避免欧拉角突然翻 ±180
                if (Quaternion.Dot(prevQ, q) < 0f) q = new Quaternion(-q.x, -q.y, -q.z, -q.w);
                prevQ = q;

                float raw = YawOf(q);
                accum += Mathf.DeltaAngle(prevRaw, raw);   // 连续累加，不会绕回
                prevRaw = raw;

                float yaw = accum;
                if (i == 0) yaw = 0f;                      // 首帧归零：从基准朝向起步
                if (i == frames && closeLoop) yaw = 0f;     // 末帧归零：闭合动作不残留（死亡不闭合）
                keys[i] = new Keyframe(t, yaw);
            }
            return new AnimationCurve(keys);
        }

        /// <summary>
        /// 把片段的根位移（RootT.x/y/z）烘焙成"位移偏移曲线"（米，相对第一帧，首尾为 0）。
        /// 关掉根运动后这段位移会丢，用它还原"踏步/后退/倒地滑移"，且保证不漂移。
        /// </summary>
        static AnimationCurve BuildRootMoveCurve(AnimationClip clip, string axisProperty, bool closeLoop = true)
        {
            if (clip == null) return null;

            AnimationCurve src = null;
            foreach (var b in AnimationUtility.GetCurveBindings(clip))
            {
                if (b.path == "" && b.propertyName == axisProperty) { src = AnimationUtility.GetEditorCurve(clip, b); break; }
            }
            if (src == null) return null;

            float baseValue = src.Evaluate(0f);
            int frames = Mathf.Clamp(Mathf.CeilToInt(clip.length * 60f), 8, 600);
            var keys = new Keyframe[frames + 1];
            for (int i = 0; i <= frames; i++)
            {
                float t = clip.length * i / frames;
                float v = src.Evaluate(t) - baseValue;
                if (i == 0) v = 0f;                        // 首帧归零：从原位起步
                if (i == frames && closeLoop) v = 0f;      // 末帧归零：闭合动作不残留（死亡不闭合）
                keys[i] = new Keyframe(t, v);
            }
            return new AnimationCurve(keys);
        }

        /// <summary>
        /// 直接采样骨骼世界位移，烘焙成三条曲线（X/Y/Z，米，相对首帧）。
        ///
        /// ★ 2026-12-08 新增，替代 BuildRootMoveCurve（RootT 版本）。
        ///   原因：Unity 的 RootT 曲线和 Blender 里的骨骼世界位移对不上——
        ///   死亡动画实测 dX=+0.1295，而 Blender 里 Hips 世界位移是 -0.2408（符号相反），
        ///   Z 分量（+0.9426 vs +0.9322）却基本吻合。结果就是"人往前扑但一直往右横移"。
        ///   RootT 是 root motion 专用的曲线，坐标系跟骨骼实际世界位置不是简单一一对应。
        ///
        ///   这里改成：临时建一个空场景 → 实例化带骨骼的模型 → 逐帧 SampleAnimation →
        ///   记录根骨骼的世界坐标 → 相对首帧做差。这样拿到的是动画真实把角色带到的位置，
        ///   直接从源头上绕开 RootT 的坐标转换问题。
        /// </summary>
        static AnimationCurve[] BuildWorldMoveCurvesFromBones(GameObject boneSource, AnimationClip clip,
                                                              string rootBoneName, bool closeLoop,
                                                              bool flattenLateral = false)
        {
            var result = new AnimationCurve[3];
            if (clip == null || boneSource == null) return result;

            float length = clip.length;
            int frames = Mathf.Clamp(Mathf.CeilToInt(length * 60f), 8, 600);
            var kx = new Keyframe[frames + 1];
            var ky = new Keyframe[frames + 1];
            var kz = new Keyframe[frames + 1];

            // 找根骨骼
            Transform root = null;
            foreach (var t in boneSource.GetComponentsInChildren<Transform>(true))
            {
                if (rootBoneName == null || t.name == rootBoneName || t.name.EndsWith(":" + rootBoneName))
                { root = t; break; }
            }
            if (root == null) return result;

            // 记下采样前的状态，结束时恢复
            var savePos = boneSource.transform.position;
            var saveRot = boneSource.transform.rotation;

            Vector3 basePos = Vector3.zero;
            for (int i = 0; i <= frames; i++)
            {
                float t = length * i / frames;
                clip.SampleAnimation(boneSource, Mathf.Min(t, length - 0.0001f));

                Vector3 w = root.position;      // 骨骼世界坐标（boneSource 在原点时即为模型空间位移）
                if (i == 0) { basePos = w; }

                Vector3 d = w - basePos;
                if (i == 0) d = Vector3.zero;
                if (i == frames && closeLoop) d = Vector3.zero;

                // ★ 横向归零（2026-12-08，制作人要求死亡动画完全正前方扑倒）
                //   采样出来的位移带一点点横向分量（死亡是 +14.7°，即前方偏右），
                //   扣掉之后只保留"沿 +Z 前进 + 沿 Y 下沉"，角色就是笔直往前扑。
                if (flattenLateral) d.x = 0f;

                kx[i] = new Keyframe(t, d.x);
                ky[i] = new Keyframe(t, d.y);
                kz[i] = new Keyframe(t, d.z);
            }

            boneSource.transform.position = savePos;
            boneSource.transform.rotation = saveRot;

            result[0] = new AnimationCurve(kx);
            result[1] = new AnimationCurve(ky);
            result[2] = new AnimationCurve(kz);
            return result;
        }

        /// <summary>
        /// 给主角的 16 个状态烘焙位移曲线：逐个片段实例化一份模型副本做采样，
        /// 取根骨骼 Hips 的世界坐标相对首帧的差值。死亡状态不闭合（倒地位置要保留）。
        /// </summary>
        static void BuildPlayerMoveCurvesFromBones(Duel.PlayerAnimRig rig, AnimationClip[] clips, int deathIdx)
        {
            const string modelPath = "Assets/Characters/Player1/Model/Player1_Placeholder.fbx";
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
            if (model == null)
            {
                Debug.LogWarning("[DuelSceneBuilder] 位移采样找不到主角模型，回退到 RootT 烘焙");
                rig.stateRootMoveX = BuildRootMoveCurves(clips, "RootT.x");
                rig.stateRootMoveY = BuildRootMoveCurves(clips, "RootT.y");
                rig.stateRootMoveZ = BuildRootMoveCurves(clips, "RootT.z");
                return;
            }

            int n = clips.Length;
            rig.stateRootMoveX = new AnimationCurve[n];
            rig.stateRootMoveY = new AnimationCurve[n];
            rig.stateRootMoveZ = new AnimationCurve[n];

            // 建一个临时副本专门用来采样（放到很远的地方，不影响场景）
            GameObject probe = (GameObject)PrefabUtility.InstantiatePrefab(model);
            probe.name = "PlayerMoveProbe";
            probe.transform.position = new Vector3(0f, -1000f, 0f);
            probe.transform.rotation = Quaternion.identity;

            for (int i = 0; i < n; i++)
            {
                bool isDeath = (i == deathIdx);
                bool closeLoop = !isDeath;          // 死亡不闭合：倒地位置要留住
                // 死亡额外把横向分量归零：制作人要求完全正前方扑倒（原始采样偏右 14.7°）
                var curves = BuildWorldMoveCurvesFromBones(probe, clips[i], "Hips", closeLoop, isDeath);
                rig.stateRootMoveX[i] = curves[0];
                rig.stateRootMoveY[i] = curves[1];
                rig.stateRootMoveZ[i] = curves[2];
            }

            Object.DestroyImmediate(probe);
        }

        /// <summary>取片段 t=0 时根节点朝向的偏航角（度）；没有 RootQ 返回 0。</summary>
        static float GetClipBaseYaw(AnimationClip clip)
        {
            if (clip == null) return 0f;
            AnimationCurve cx = null, cy = null, cz = null, cw = null;
            foreach (var b in AnimationUtility.GetCurveBindings(clip))
            {
                if (b.path != "") continue;
                if (b.propertyName == "RootQ.x") cx = AnimationUtility.GetEditorCurve(clip, b);
                else if (b.propertyName == "RootQ.y") cy = AnimationUtility.GetEditorCurve(clip, b);
                else if (b.propertyName == "RootQ.z") cz = AnimationUtility.GetEditorCurve(clip, b);
                else if (b.propertyName == "RootQ.w") cw = AnimationUtility.GetEditorCurve(clip, b);
            }
            if (cx == null || cy == null || cz == null || cw == null) return 0f;
            var q = new Quaternion(cx.Evaluate(0f), cy.Evaluate(0f), cz.Evaluate(0f), cw.Evaluate(0f));
            return q.eulerAngles.y;
        }

        static AnimationCurve[] BuildRootMoveCurves(AnimationClip[] clips, string axisProperty)
        {
            var arr = new AnimationCurve[clips.Length];
            for (int i = 0; i < clips.Length; i++) arr[i] = BuildRootMoveCurve(clips[i], axisProperty);
            return arr;
        }

        /// <summary>给日志用的曲线范围描述。</summary>
        static string CurveRange(AnimationCurve c)
        {
            if (c == null || c.length == 0) return "无";
            float mn = 999f, mx = -999f;
            for (int i = 0; i < c.length; i++)
            {
                float v = c.keys[i].value;
                if (v < mn) mn = v;
                if (v > mx) mx = v;
            }
            return mn.ToString("F2") + "~" + mx.ToString("F2");
        }

        static AnimationClip FilteredClip(string fbxPath, string assetName, bool loop, bool stripRootMoveXZ,
            bool keepRootRotation = true, bool normalizeRootBasis = false)
        {
            AnimationClip source = LoadFirstClip(fbxPath);
            if (source == null) return null;

            string assetPath = "Assets/Animators/Filtered_" + assetName + ".anim";
            var clip = new AnimationClip();
            clip.name = assetName;
            clip.frameRate = source.frameRate;
            clip.legacy = false;
            // ★ 新建的片段默认 WrapMode.Once，播完停在最后一帧（待机看起来就"只播一次"）
            clip.wrapMode = loop ? WrapMode.Loop : WrapMode.ClampForever;

            int kept = 0, dropped = 0;
            foreach (var binding in AnimationUtility.GetCurveBindings(source))
            {
                if (IsHandOrFaceMuscle(binding.propertyName)) { dropped++; continue; }
                // 去掉根位移的横向分量：角色留在原地，不会退步
                if (stripRootMoveXZ && (binding.propertyName == "RootT.x" || binding.propertyName == "RootT.z"))
                { dropped++; continue; }
                // 去掉根旋转：连砍/三联接到单刀后面时朝向才不会跳
                if (!keepRootRotation && binding.propertyName.StartsWith("RootQ"))
                { dropped++; continue; }
                var curve = AnimationUtility.GetEditorCurve(source, binding);
                if (curve != null) { AnimationUtility.SetEditorCurve(clip, binding, curve); kept++; }
            }

            // ★ RootQ 基准对齐（制作人 2026-12-07 方案 A 修正版）
            //   不是归零，而是对齐到「主角 Idle 的开场四元数」——
            //   主角动画开场带 18.29° 俯仰，敌人只有 10.7~14.6°，
            //   归零会让敌人站姿后仰；对齐后才能和主角一致。
            if (normalizeRootBasis && keepRootRotation)
                AlignRootQBasis(clip, GetPlayerIdleBasis());

            // 事件也一起带过去（一般没有，保险）
            AnimationUtility.SetAnimationEvents(clip, AnimationUtility.GetAnimationEvents(source));

            if (AssetDatabase.LoadAssetAtPath<AnimationClip>(assetPath) != null)
                AssetDatabase.DeleteAsset(assetPath);
            AssetDatabase.CreateAsset(clip, assetPath);
            AssetDatabase.SaveAssets();

            Debug.Log("[DuelSceneBuilder] 过滤动画 " + assetName + "：保留 " + kept + " 条曲线，剔除 " + dropped + " 条手腕/手指/面部曲线");
            return clip;
        }

        /// <summary>
        /// 把片段 RootQ 的**起始朝向**替换成指定基准（默认对齐主角动画的开场四元数）。
        ///
        /// 为什么需要（2026-12-07 排查结论）：
        ///   主角动画开场 RootQ 是 (18.29° 俯仰, 348.73° 偏航)，
        ///   敌人动画开场只有 (10.7~14.6° 俯仰)，差了几度。
        ///   Humanoid 重定向把这个"开场姿态"算进 Hips，导致敌人站姿偏后仰、朝向也歪。
        ///   做法：整条曲线左乘 (基准 × 开场逆)，让开场刚好等于基准，相对运动完整保留。
        /// </summary>
        static void AlignRootQBasis(AnimationClip clip, Quaternion targetBasis)
        {
            AnimationCurve cx = null, cy = null, cz = null, cw = null;
            EditorCurveBinding? bx = null, by = null, bz = null, bw = null;
            foreach (var b in AnimationUtility.GetCurveBindings(clip))
            {
                if (b.path != "") continue;
                if (b.propertyName == "RootQ.x") { cx = AnimationUtility.GetEditorCurve(clip, b); bx = b; }
                else if (b.propertyName == "RootQ.y") { cy = AnimationUtility.GetEditorCurve(clip, b); by = b; }
                else if (b.propertyName == "RootQ.z") { cz = AnimationUtility.GetEditorCurve(clip, b); bz = b; }
                else if (b.propertyName == "RootQ.w") { cw = AnimationUtility.GetEditorCurve(clip, b); bw = b; }
            }
            if (cx == null || cy == null || cz == null || cw == null) return;
            if (!bx.HasValue || !by.HasValue || !bz.HasValue || !bw.HasValue) return;

            Quaternion q0 = new Quaternion(cx.Evaluate(0f), cy.Evaluate(0f), cz.Evaluate(0f), cw.Evaluate(0f));
            float len = Mathf.Sqrt(q0.x * q0.x + q0.y * q0.y + q0.z * q0.z + q0.w * q0.w);
            if (len < 0.0001f) return;
            q0 = new Quaternion(q0.x / len, q0.y / len, q0.z / len, q0.w / len);

            // 让开场等于 targetBasis：pre = targetBasis * inverse(q0)
            Quaternion pre = targetBasis * Quaternion.Inverse(q0);

            int n = cx.length;
            var nx = new Keyframe[n]; var ny = new Keyframe[n]; var nz = new Keyframe[n]; var nw = new Keyframe[n];
            for (int i = 0; i < n; i++)
            {
                float t = cx.keys[i].time;
                Quaternion q = new Quaternion(cx.Evaluate(t), cy.Evaluate(t), cz.Evaluate(t), cw.Evaluate(t));
                Quaternion r = pre * q;
                nx[i] = new Keyframe(t, r.x);
                ny[i] = new Keyframe(t, r.y);
                nz[i] = new Keyframe(t, r.z);
                nw[i] = new Keyframe(t, r.w);
            }
            AnimationUtility.SetEditorCurve(clip, bx.Value, new AnimationCurve(nx));
            AnimationUtility.SetEditorCurve(clip, by.Value, new AnimationCurve(ny));
            AnimationUtility.SetEditorCurve(clip, bz.Value, new AnimationCurve(nz));
            AnimationUtility.SetEditorCurve(clip, bw.Value, new AnimationCurve(nw));

            Debug.Log("[DuelSceneBuilder] RootQ 对齐基准 " + clip.name +
                      "：开场 " + q0.eulerAngles.ToString("F2") + " → " + targetBasis.eulerAngles.ToString("F2"));
        }

        /// <summary>主角 Idle 的开场 RootQ，作为敌人动画的对齐基准。</summary>
        static Quaternion GetPlayerIdleBasis()
        {
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/Animators/Filtered_PlayerIdle.anim");
            if (clip == null) return Quaternion.identity;
            AnimationCurve cx = null, cy = null, cz = null, cw = null;
            foreach (var b in AnimationUtility.GetCurveBindings(clip))
            {
                if (b.path != "") continue;
                if (b.propertyName == "RootQ.x") cx = AnimationUtility.GetEditorCurve(clip, b);
                else if (b.propertyName == "RootQ.y") cy = AnimationUtility.GetEditorCurve(clip, b);
                else if (b.propertyName == "RootQ.z") cz = AnimationUtility.GetEditorCurve(clip, b);
                else if (b.propertyName == "RootQ.w") cw = AnimationUtility.GetEditorCurve(clip, b);
            }
            if (cx == null || cy == null || cz == null || cw == null) return Quaternion.identity;
            Quaternion q = new Quaternion(cx.Evaluate(0f), cy.Evaluate(0f), cz.Evaluate(0f), cw.Evaluate(0f));
            float len = Mathf.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
            return len < 0.0001f ? Quaternion.identity : new Quaternion(q.x / len, q.y / len, q.z / len, q.w / len);
        }

        /// <summary>
        /// 是否剔除某条曲线（历史上用于去手腕/手指/面部，现在只去面部）。
        ///
        /// 历史：旧模型（女剑士）把剑焊在同一块蒙皮网格里，手腕/手指一动剑就变形，
        ///       所以当时把「小臂→指尖」整条链 + 面部全部屏蔽掉。
        ///
        /// 现在（2026-12-06 换男圣骑士）：剑是**独立网格**，右剑绑在 Sword_joint、
        ///       左剑是刚体网格绑在 LeftSword_joint，都只跟手骨刚性变换、不会变形。
        ///       所以手/小臂/手指的曲线**全部放行**，只剔掉面部（眼睛/下巴）——
        ///       这些曲线在 Humanoid 重定向里没有意义，留着反而可能让脸抽动。
        /// </summary>
        static bool IsHandOrFaceMuscle(string propertyName)
        {
            if (string.IsNullOrEmpty(propertyName)) return false;

            // 面部：眼睛、下巴（Humanoid 的 Head/Eye/Jaw 肌肉）
            if (propertyName.Contains("Eye") || propertyName.Contains("Jaw")) return true;

            return false;
        }

        /// <summary>
        /// 把制作人提供的白膜模型挂到敌人根节点下：正常化比例、贴地、关闭占位几何体，
        /// 并把上臂/前臂骨骼交给 EnemyRig 驱动抬手动作。
        /// </summary>
        static void AttachAnimeModel(Transform enemyRoot, EnemyRig rig)
        {
            const string modelPath = "Assets/Models/Character/Anime_Female_A.fbx";
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
            if (prefab == null)
            {
                Debug.LogWarning("[DuelSceneBuilder] 找不到模型：" + modelPath + "，保留占位几何体。");
                return;
            }

            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            instance.name = "Model_AnimeFemale";
            instance.transform.SetParent(enemyRoot, false);

            float enemyScale = enemyRoot.localScale.x;
            float baseScale = 1.7f / 10.124f;   // 原始模型高 10.124 单位 → 1.7m
            instance.transform.localScale = Vector3.one * (baseScale / enemyScale);

            // 原始模型脚底在 -0.589 单位，需要抬起来贴地
            float desiredFeetY = 0.03f;
            float localY = (desiredFeetY - enemyRoot.position.y + 0.589f * baseScale) / enemyScale;
            instance.transform.localPosition = new Vector3(0f, localY, 0f);
            instance.transform.localRotation = Quaternion.identity;

            // 关闭占位几何体
            Transform body = enemyRoot.Find("Body");
            if (body != null) body.gameObject.SetActive(false);
            Transform legL = enemyRoot.Find("Leg_L");
            if (legL != null) legL.gameObject.SetActive(false);
            Transform legR = enemyRoot.Find("Leg_R");
            if (legR != null) legR.gameObject.SetActive(false);

            // 骨骼绑定（按世界 X 判断哪只手在画面左侧）
            // 注：程序化的手臂抬起已删除，这里不再绑定 modelArm* 引用。

            // 让僵直变灰也作用到模型上
            rig.bodyRenderers = enemyRoot.GetComponentsInChildren<Renderer>(true);
        }

        /// <summary>
        /// 剑身发光占位特效：给剑的渲染器换一个自发光材质实例，让整把剑亮起来，
        /// 再放一盏点光跟随剑的中心。之后换成正式描边/粒子都可以。
        /// </summary>
        static void BuildSwordGlow(GameObject modelInstance, EnemyRig rig)
        {
            Renderer sword = null;
            foreach (Renderer r in modelInstance.GetComponentsInChildren<Renderer>(true))
            {
                if (r.name.ToLower().Contains("sword")) { sword = r; break; }
            }

            if (sword == null)
            {
                Debug.LogWarning("[DuelSceneBuilder] 找不到剑的渲染器（Maria_sword），跳过剑光特效");
                return;
            }

            GameObject glow = new GameObject("SwordGlow");
            glow.transform.SetParent(modelInstance.transform, false);

            Light light = glow.AddComponent<Light>();
            light.type = LightType.Point;
            light.range = 1.1f;
            light.intensity = 2.2f;
            light.shadows = LightShadows.None;

            SwordGlow component = glow.AddComponent<SwordGlow>();
            component.swordRenderer = sword;
            component.glowLight = light;
            component.color = new Color(0.15f, 0.45f, 1f);   // 蓝色刀光
            component.emissionIntensity = 4.5f;

            rig.swordGlow = component;
        }

        static Transform FindBone(Transform root, string boneName)
        {
            if (root == null) return null;

            Transform[] all = root.GetComponentsInChildren<Transform>(true);
            // 先精确匹配
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i].name == boneName) return all[i];
            }
            // 再按后缀匹配（Mixamo 的骨骼叫 "mixamorig:Spine2" 这种）
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i].name.EndsWith(":" + boneName)) return all[i];
            }

            return null;
        }

        static Transform BuildArm(Transform parent, string name, float side)
        {
            GameObject shoulder = new GameObject(name);
            shoulder.transform.SetParent(parent, false);
            shoulder.transform.localPosition = new Vector3(side * 0.45f, 1.62f, 0f);

            // 上臂（沿 -Y 垂下）
            Capsule(shoulder.transform, "UpperArm", new Vector3(0f, -0.24f, 0f), new Vector3(0.2f, 0.24f, 0.2f), armor);

            GameObject elbow = new GameObject("Elbow");
            elbow.transform.SetParent(shoulder.transform, false);
            elbow.transform.localPosition = new Vector3(0f, -0.48f, 0f);

            Capsule(elbow.transform, "Forearm", new Vector3(0f, -0.2f, 0f), new Vector3(0.18f, 0.2f, 0.18f), armor);
            Sphere(elbow.transform, "Hand", new Vector3(0f, -0.44f, 0f), new Vector3(0.2f, 0.2f, 0.2f), armor);

            GameObject weapon = new GameObject("Weapon");
            weapon.transform.SetParent(elbow.transform, false);
            weapon.transform.localPosition = new Vector3(0f, -0.46f, 0f);

            Cube(weapon.transform, "Grip", new Vector3(0f, -0.08f, 0f), new Vector3(0.07f, 0.22f, 0.07f), armorEdge);
            Cube(weapon.transform, "GuardPieces", new Vector3(0f, -0.22f, 0f), new Vector3(0.28f, 0.06f, 0.09f), armorEdge);
            GameObject bladeMesh = Cube(weapon.transform, "Blade", new Vector3(0f, -0.72f, 0f),
                new Vector3(0.08f, 1.0f, 0.17f), blade);

            GameObject tip = new GameObject("Tip");
            tip.transform.SetParent(weapon.transform, false);
            tip.transform.localPosition = new Vector3(0f, -1.2f, 0f);

            bladeMesh.GetComponent<Renderer>().sharedMaterial = blade;
            return shoulder.transform;
        }

        // ---------------- 牌 ----------------
        static CardHandView BuildCardHand(Transform cameraTransform)
        {
            GameObject go = new GameObject("CardHand");
            CardHandView view = go.AddComponent<CardHandView>();
            view.viewCamera = cameraTransform;
            // font 留空：运行时用 DuelFont.Get() 取系统字体（非资产对象不能存进场景）
            return view;
        }

        // ---------------- FX / HUD / 系统 ----------------
        static DuelFx BuildFx(Transform cameraTransform)
        {
            GameObject go = new GameObject("DuelFX");
            DuelFx fx = go.AddComponent<DuelFx>();
            fx.viewCamera = cameraTransform;
            return fx;
        }

        /// <summary>把白膜的手装到第一人称手臂末端（剑保留几何体）。</summary>
        static void AttachFpHand(Transform armRoot)
        {
            const string handPath = "Assets/Models/Character/Anime_Female_A_Hand01.fbx";
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(handPath);
            if (prefab == null)
            {
                Debug.LogWarning("[DuelSceneBuilder] 找不到手部模型：" + handPath);
                return;
            }

            GameObject anchor = new GameObject("HandAnchor");
            anchor.transform.SetParent(armRoot, false);
            anchor.transform.localPosition = new Vector3(0f, -0.012f, 0.40f);

            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            instance.name = "Hand_AnimeFemale";
            instance.transform.SetParent(anchor.transform, false);

            // 先定朝向，再按包围盒缩放，最后把网格中心对齐到 anchor
            instance.transform.localRotation = Quaternion.Euler(0f, -90f, 0f);
            instance.transform.localPosition = Vector3.zero;

            Renderer measure = instance.GetComponentInChildren<Renderer>();
            if (measure != null)
            {
                float rawHeight = Mathf.Max(0.0001f, measure.bounds.size.y);   // 约 0.87
                float scale = 0.17f / rawHeight;
                instance.transform.localScale = Vector3.one * scale;

                // 网格中心在 anchor 局部空间的位置，取反即对齐
                Vector3 centerInAnchor = anchor.transform.InverseTransformPoint(measure.bounds.center);
                instance.transform.localPosition = -centerInAnchor;
            }
        }

        /// <summary>白膜敌人 controller：待机 / 左右长剑攻击 / 死亡（Humanoid 动画，靠 Avatar 重定向）。</summary>
        static RuntimeAnimatorController BuildEnemyController()
        {
            const string controllerPath = "Assets/Animators/WhiteEnemy_Duel.controller";
            EnsureFolder("Assets/Animators");

            var existing = AssetDatabase.LoadAssetAtPath<UnityEditor.Animations.AnimatorController>(controllerPath);
            if (existing != null) return existing;

            UnityEditor.Animations.AnimatorController controller =
                UnityEditor.Animations.AnimatorController.CreateAnimatorControllerAtPath(controllerPath);

            string[] clipNames =
            {
                "HumanM@CombatIdle1H01",
                "HumanM@Attack1H01_L",
                "HumanM@Attack1H01_R",
                "HumanM@CombatDeath01"
            };

            foreach (string clipName in clipNames)
            {
                AnimationClip clip = FindClipByName(clipName);
                if (clip != null) controller.AddMotion(clip);
                else Debug.LogWarning("[DuelSceneBuilder] 找不到动画片段：" + clipName);
            }

            return controller;
        }

        static AnimationClip FindClipByName(string clipName)
        {
            string[] guids = AssetDatabase.FindAssets(clipName + " t:AnimationClip", new[] { "Assets/Kevin Iglesias" });
            foreach (string guid in guids)
            {
                AnimationClip clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(AssetDatabase.GUIDToAssetPath(guid));
                if (clip != null && clip.name == clipName) return clip;
            }

            return null;
        }

        static DuelHud BuildHud()
        {
            GameObject go = new GameObject("DuelHUD");
            DuelHud hud = go.AddComponent<DuelHud>();
            return hud;
        }

        /// <summary>
        /// 伤害飘字系统：独立物体，世界空间贴片文字（不是 HUD 画布）。
        /// ★ 2026-12-09 制作人要求"飘字单独做成一个系统"，
        ///   之后又要求"在敌人身边出现，类似贴图" → 改成 TextMesh 世界空间。
        /// </summary>
        static DamageNumbers BuildDamageNumbers()
        {
            GameObject go = new GameObject("DamageNumbers");
            DamageNumbers dn = go.AddComponent<DamageNumbers>();
            dn.font = DuelFont.Get();
            dn.worldScale = 0.50f;   // 2026-12-09 制作人反馈"字太大了"，1.0 → 0.95 → 0.50
            dn.distanceBehind = 1.0f; // 推到敌人后方（制作人："字离远一点，出现在敌人后"）
            dn.spawnJitterX = 0.42f;
            dn.spawnJitterY = 0.18f;
            dn.maxLabels = 12;     // 同时存在上限（制作人定）
            return dn;
        }

        /// <summary>
        /// 血液特效系统：独立物体，挂 BloodFx。
        /// ★ 2026-12-09：第一层（命中主特效）分左右两套参数，都用 Blood3。
        /// </summary>
        static BloodFx BuildBloodFx()
        {
            var go = new GameObject("BloodFx");
            var fx = go.AddComponent<BloodFx>();

            var blood3 = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/KriptoFX/VolumetricBloodFX/Prefabs/Blood3.prefab");

            // ── 第一层：命中主特效 ──
            // 1) 左攻击（制作人已在 Play 里调好并写死）
            fx.leftSet = new BloodSet
            {
                prefab = blood3,
                scale = 1f,
                horizontalStretch = 1.5f,
                animationSpeed = 1.5f,
                bloodTimeLimit = 1.35f,   // 1.35/1.5 = 0.90s（血雾更快消失）
                decalGraphTime = 27f,     // 27/1.5 = 18s（地面痕迹留更久）
                // 固定生成位置（制作人调好那一刻的根位置，不再靠实时检测）
                useFixedPosition = true,
                fixedPosition = new Vector3(0.05653f, 1.10199f, 1.07968f),
                // ★ 2026-12-09 左攻击改为固定根朝向（原来跟敌人朝向变，调好的姿态无法复现）
                useFixedRootRotation = true,
                fixedRootEuler = new Vector3(0f, 0f, 0f),
                // Decal 交回 BFX_DecalSettings 自动贴地（不写死 transform）
                decalAutoGround = true,
                // ★ 2026-12-09 制作人："startOffset.x (2.8) 改成 0.5" → 只换底数，高度插值保留
                overrideDecalTimeOffset = true,
                decalBaseOffset = new Vector3(0.5f, -2f, -0.06f),
                // ★ 2026-12-09 左攻击：根朝向和右边相反，decal 原本偏左后 2.9m；
                //   这里往世界 +X（右）推 2.8m 拉回来
                decalWorldOffset = new Vector3(2.880f, 0f, -0.170f),
                // ★ 2026-12-10 制作人："直接将我转的定死就好了"
                //   → decal 的世界位置/朝向每帧强制写成这组值，不再走任何计算
                pinDecalWorldPose = true,
                decalPinWorldPos = new Vector3(1.94259f, 0.05002f, 3.04443f),
                decalPinWorldEuler = new Vector3(300.0588f, 124.4968f, 358.7074f),
                decalWorldYaw = 0f,
                decalRandomYaw = false,
                decalWorldOffsetJitter = Vector3.zero,
                decalLocalPos = new Vector3(2.010f, -0.951f, 0.647f),
                decalLocalEuler = new Vector3(0f, 185.28f, 1.63f),
                decalLocalScale = new Vector3(3.8709f, 1f, 0.67179f),
                // ★ 2026-12-09 制作人在 Play 里调好的左攻击血雾世界姿态：
                //   位置 (-0.13443, 0.73359, 1.42137)  朝向 (76.2692, 46.8593, 226.0304)
                //   由 rebase 公式反解（误差 0.000000m / 0.0000°）
                bloodLocalPos = new Vector3(-0.10269f, -0.11103f, 0.33058f),
                bloodLocalEuler = new Vector3(78.1323f, 140.2955f, 332.7231f),
            };

            // 2) 右攻击（制作人单独调好并写死）
            fx.rightSet = new BloodSet
            {
                prefab = blood3,
                scale = 1f,
                horizontalStretch = 1.5f,
                animationSpeed = 1.5f,
                bloodTimeLimit = 1.35f,   // 1.35/1.5 = 0.90s（血雾更快消失）
                decalGraphTime = 27f,     // 27/1.5 = 18s（地面痕迹留更久）
                useFixedPosition = true,
                fixedPosition = new Vector3(0.04760f, 1.10596f, 1.07784f),
                useFixedRootRotation = true,
                fixedRootEuler = new Vector3(29.1419f, 351.3693f, 0f),
                // ★ 2026-12-09 制作人："startOffset.x (2.8) 改成 0.5" → 只换底数，高度插值保留
                overrideDecalTimeOffset = true,
                decalBaseOffset = new Vector3(0.5f, -2f, -0.06f),
                decalWorldOffset = new Vector3(-0.5f, 0f, 0f),   // 屏幕左 0.5m
                decalAutoGround = true,
                decalLocalPos = new Vector3(-1.836f, 0.577f, 1.949f),
                decalLocalEuler = new Vector3(33.9080f, 210.8988f, 21.3837f),
                decalLocalScale = new Vector3(3.97859f, 1f, 0.68152f),
                bloodLocalPos = new Vector3(-0.018f, 0.514f, 0.364f),
                bloodLocalEuler = new Vector3(293.9860f, 136.3838f, 183.7350f),
            };

            fx.scaleJitter = 0.12f;
            fx.lifeTime = 20f;   // 必须大于 decal 的有效时长，否则痕迹会被提前销毁
            fx.faceCamera = true;
            fx.useSprayDirection = false;
            fx.maxActive = 16;
            // ★ 2026-12-09 调试：打印 decal 落点 + 留青色标记球
            fx.debugDecalMarker = true;

            Debug.Log("[DuelSceneBuilder] 血液系统已配置：左/右两套参数，预制体 = "
                + (blood3 != null ? blood3.name : "✗ 未找到 Blood3"));
            return fx;
        }

        static DuelAudio BuildAudio()
        {
            GameObject go = new GameObject("DuelAudio");
            go.AddComponent<AudioSource>();
            DuelAudio audio = go.AddComponent<DuelAudio>();
            return audio;
        }

        static DuelGame BuildGameSystem(EnemyRig enemyRig, PlayerAnimRig armsRig, DuelHud hud,
            CardHandView cards, DuelFx fx, Transform cameraTransform)
        {
            GameObject go = new GameObject("DuelSystem");
            DuelGame game = go.AddComponent<DuelGame>();
            game.enemyRig = enemyRig;
            game.armsRig = armsRig;
            game.hud = hud;
            game.cardHand = cards;
            game.fx = fx;
            game.viewCamera = cameraTransform;

            // 开发者作弊菜单（F1 开关面板）；出正式版时删掉这一个对象即可
            go.AddComponent<DevCheats>();

            return game;
        }

        // ---------------- 材质 ----------------
        static void CreateMaterials()
        {
            EnsureFolder("Assets/Materials");
            EnsureFolder(MaterialFolder);

            stoneDark = EnsureMaterial("ArenaStoneDark", new Color(0.105f, 0.13f, 0.19f), 0.15f, 0f);
            stoneLight = EnsureMaterial("ArenaStoneLight", new Color(0.15f, 0.18f, 0.26f), 0.12f, 0f);
            pillar = EnsureMaterial("ArenaPillar", new Color(0.30f, 0.32f, 0.37f), 0.12f, 0f);   // 雪地场景里太暗会变纯黑剪影
            armor = EnsureMaterial("EnemyArmor", new Color(0.10f, 0.13f, 0.20f), 0.35f, 0.3f);
            armorEdge = EnsureMaterial("EnemyEdge", new Color(0.24f, 0.32f, 0.48f), 0.5f, 0.55f);
            blade = EnsureMaterial("Blade", new Color(0.72f, 0.82f, 0.95f), 0.8f, 0.85f);
            visor = EnsureMaterial("VisorGlow", new Color(0.9f, 0.42f, 0.28f), 0.4f, 0f, true);
            skin = EnsureMaterial("PlayerSkin", new Color(0.93f, 0.78f, 0.69f), 0.35f, 0f);
            sleeve = EnsureMaterial("PlayerSleeve", new Color(0.42f, 0.08f, 0.13f), 0.25f, 0f);
            arrowLeft = EnsureUnlitMaterial("ArrowLeft", new Color(0.25f, 0.72f, 1f));
            arrowRight = EnsureUnlitMaterial("ArrowRight", new Color(1f, 0.55f, 0.16f));
        }

        static Material EnsureUnlitMaterial(string name, Color color)
        {
            string path = MaterialFolder + "/" + name + ".mat";
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            Shader shader = Shader.Find("Unlit/Color");

            if (material == null)
            {
                material = new Material(shader);
                AssetDatabase.CreateAsset(material, path);
            }
            else if (shader != null && material.shader != shader)
            {
                material.shader = shader;
            }

            material.color = color;
            EditorUtility.SetDirty(material);
            return material;
        }

        /// <summary>
        /// 地面雪地鹅卵石材质：albedo + 法线 + AO，平铺 6×6。
        /// 贴图在 Assets/Textures/Floor/（制作人提供的 2048² PBR 套图）。
        /// </summary>
        static Material EnsureSnowFloorMaterial()
        {
            const string path = "Assets/Materials/Duel/FloorSnow.mat";
            var albedo = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Textures/Floor/snowcoveredpath_albedo.png");
            var normal = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Textures/Floor/snowcoveredpath_normal-ogl.png");
            var ao = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Textures/Floor/snowcoveredpath_ao.png");

            if (albedo == null) return null;   // 贴图没导入就保持原材质

            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(Shader.Find("Standard"));
                AssetDatabase.CreateAsset(material, path);
            }

            material.shader = Shader.Find("Standard");
            material.color = new Color(0.86f, 0.87f, 0.90f);   // 雪太亮，压一点点，避免中心过曝
            material.mainTexture = albedo;
            material.mainTextureScale = new Vector2(10f, 10f);   // 圆盘 UV 铺 10 次，石子更细
            material.mainTextureOffset = Vector2.zero;

            material.SetFloat("_Glossiness", 0f);   // 雪面几乎完全漫反射
            material.SetFloat("_Metallic", 0f);

            if (normal != null)
            {
                material.SetTexture("_BumpMap", normal);
                material.SetFloat("_BumpScale", 1f);
                material.EnableKeyword("_NORMALMAP");
            }
            if (ao != null)
            {
                material.SetTexture("_OcclusionMap", ao);
                material.SetFloat("_OcclusionStrength", 1f);
                material.EnableKeyword("_OCCLUSIONMAP");
            }

            EditorUtility.SetDirty(material);
            return material;
        }

        /// <summary>六角立柱材质：青色斑块风化墙漆水泥（albedo + 法线 + AO）。</summary>
        static Material EnsurePillarMaterial()
        {
            const string path = "Assets/Materials/Duel/PillarCement.mat";
            var albedo = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Textures/Pillar/wornpaintedcement-albedo.png");
            var normal = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Textures/Pillar/wornpaintedcement-norrmal.png");
            var ao = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Textures/Pillar/wornpaintedcement-ao.png");
            if (albedo == null) return null;

            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(Shader.Find("Standard"));
                AssetDatabase.CreateAsset(material, path);
            }

            material.shader = Shader.Find("Standard");
            // 场景基调偏暗，贴图整体压暗一点，青色斑块才不刺眼
            material.color = new Color(0.55f, 0.58f, 0.62f);
            material.mainTexture = albedo;
            material.mainTextureScale = new Vector2(2f, 3f);   // 每根柱子纵向铺 3 次
            material.mainTextureOffset = Vector2.zero;
            material.SetFloat("_Glossiness", 0.18f);           // 风化漆面基本无光
            material.SetFloat("_Metallic", 0f);

            if (normal != null)
            {
                material.SetTexture("_BumpMap", normal);
                material.SetFloat("_BumpScale", 1f);
                material.EnableKeyword("_NORMALMAP");
            }
            if (ao != null)
            {
                material.SetTexture("_OcclusionMap", ao);
                material.SetFloat("_OcclusionStrength", 1f);
                material.EnableKeyword("_OCCLUSIONMAP");
            }

            EditorUtility.SetDirty(material);
            return material;
        }

        /// <summary>
        /// 给剑尖挂一条橙色残影（TrailRenderer），锚点用网格分析算出的"剑尖"位置。
        /// emitting / 存活时长由运行时的 SwordTrail 组件控制。
        ///
        /// ★ 新模型（男圣骑士）：剑是独立蒙皮网格、绑在 mixamorig:Sword_joint（右手子骨）上，
        ///   所以直接以这根骨骼为父、算出网格里离它最远的顶点当剑尖。
        ///   左手是盾（Shield_joint），不给它加残影。
        /// </summary>
        static void BuildSwordTrails(GameObject instance)
        {
            Material trailMat = EnsureTrailMaterial();

            // ---- 优先：新模型有专用剑骨骼 ----
            Transform swordJoint = FindBone(instance.transform, "Sword_joint");
            if (swordJoint != null)
            {
                Vector3 tipLocal = FindFarthestVertexOfBone(instance, swordJoint);
                if (tipLocal.sqrMagnitude > 0.0001f)
                {
                    AddTrailObject(swordJoint, "BladeTrailR_Tip", tipLocal, trailMat);

                    // 左手剑（AddLeftSword 生成的普通网格，挂在 LeftHand 下）
                    // 顶点是烘焙进右手空间的，所以剑尖的局部坐标和右手那把完全一样
                    Transform leftSword = null;
                    foreach (Transform t in instance.GetComponentsInChildren<Transform>(true))
                        if (t.name == "LeftSword") { leftSword = t; break; }
                    if (leftSword != null)
                        AddTrailObject(leftSword.transform, "BladeTrailL_Tip", tipLocal, trailMat);
                }
                else
                {
                    Debug.LogWarning("[DuelSceneBuilder] 找到 Sword_joint 但没算到剑尖位置");
                }
                return;
            }

            // ---- 兜底：旧模型（剑和身体同一块网格）按左右手分析 ----
            var smr = instance.GetComponentInChildren<SkinnedMeshRenderer>(true);
            if (smr == null || smr.sharedMesh == null) return;

            var mesh = smr.sharedMesh;
            var bones = smr.bones;
            var weights = mesh.boneWeights;
            var verts = mesh.vertices;
            Matrix4x4 toWorld = smr.transform.localToWorldMatrix;

            foreach (var spec in new[] { new { prefix = "LeftHand", name = "BladeTrailL" },
                                         new { prefix = "RightHand", name = "BladeTrailR" } })
            {
                Transform hand = null;
                for (int i = 0; i < bones.Length; i++)
                    if (bones[i] != null && bones[i].name == spec.prefix) { hand = bones[i]; break; }
                if (hand == null) continue;

                // 找出这只手主导的顶点里、离手心最远的那个 = 剑尖
                float bestD = 0f;
                Vector3 bestLocal = Vector3.zero;
                for (int v = 0; v < verts.Length; v++)
                {
                    var w = weights[v];
                    int dom = w.boneIndex0; float mx = w.weight0;
                    if (w.weight1 > mx) { mx = w.weight1; dom = w.boneIndex1; }
                    if (w.weight2 > mx) { mx = w.weight2; dom = w.boneIndex2; }
                    if (dom < 0 || dom >= bones.Length || bones[dom] == null) continue;
                    if (!bones[dom].name.StartsWith(spec.prefix)) continue;

                    Vector3 world = toWorld.MultiplyPoint3x4(verts[v]);
                    Vector3 local = hand.InverseTransformPoint(world);
                    float d = local.magnitude;
                    if (d > bestD) { bestD = d; bestLocal = local; }
                }
                if (bestD < 0.001f) continue;

                // 只保留最远端那一条（剑尖），片状刀光
                AddTrailObject(hand, spec.name + "_Tip", bestLocal, trailMat);
            }
        }

        /// <summary>
        /// 找出"由指定骨骼主导"的所有顶点里、离这块骨骼最远的那个（=剑尖），
        /// 返回它在骨骼局部空间里的坐标。
        /// </summary>
        static Vector3 FindFarthestVertexOfBone(GameObject instance, Transform bone)
        {
            float bestD = 0f;
            Vector3 bestLocal = Vector3.zero;

            foreach (var smr in instance.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var mesh = smr.sharedMesh;
                if (mesh == null || smr.bones == null) continue;

                var bones = smr.bones;
                var weights = mesh.boneWeights;
                var verts = mesh.vertices;
                Matrix4x4 toWorld = smr.transform.localToWorldMatrix;

                for (int v = 0; v < verts.Length && v < weights.Length; v++)
                {
                    var w = weights[v];
                    int dom = w.boneIndex0; float mx = w.weight0;
                    if (w.weight1 > mx) { mx = w.weight1; dom = w.boneIndex1; }
                    if (w.weight2 > mx) { mx = w.weight2; dom = w.boneIndex2; }
                    if (dom < 0 || dom >= bones.Length || bones[dom] != bone) continue;

                    Vector3 world = toWorld.MultiplyPoint3x4(verts[v]);
                    Vector3 local = bone.InverseTransformPoint(world);
                    float d = local.magnitude;
                    if (d > bestD) { bestD = d; bestLocal = local; }
                }
            }

            return bestLocal;
        }

        /// <summary>
        /// 用「六模块网格刀光」给主角双剑挂刀光（Assets/Scripts/VFX/刀光拖尾）。
        ///
        /// 关键点：刀身点不需要手动摆——每条刀光只给「刀根(剑柄骨骼)」和「刀尖(空物体)」，
        /// 组件每帧自己等分出 bladeSegments 个采样点。以后换武器只改这两个点。
        /// </summary>
        static void BuildMeshSwordTrails(GameObject instance, Transform playerRoot)
        {
            Material trailMat = EnsureTrailMaterial();
            if (trailMat == null) return;

            var gradient = 刀光拖尾.拖尾颜色.CreateBladeGradient(new Color(1f, 0.62f, 0.18f, 1f));

            var trails = new System.Collections.Generic.List<刀光拖尾.刀光拖尾>();

            // ---- 右手剑：绑在 Sword_joint 骨骼上，剑尖用网格分析算出来 ----
            Transform swordJoint = FindBone(instance.transform, "Sword_joint");
            if (swordJoint != null)
            {
                Vector3 tipLocal = FindFarthestVertexOfBone(instance, swordJoint);
                if (tipLocal.sqrMagnitude > 0.0001f)
                {
                    var rootR = new GameObject("BladeRoot_R").transform;
                    rootR.SetParent(swordJoint, false);

                    var tipR = new GameObject("BladeTip_R").transform;
                    tipR.SetParent(swordJoint, false);
                    tipR.localPosition = tipLocal;

                    var trailR = 刀光拖尾.刀光工厂.创建(
                        swordJoint.gameObject, rootR, tipR, trailMat, 8, gradient, "刀光_右手");
                    if (trailR != null) { trailR.lifetime = 0.14f; trails.Add(trailR); }

                    // ---- 左手剑（AddLeftSword 生成的网格，顶点烘焙在右手空间）----
                    Transform leftSword = null;
                    foreach (Transform t in instance.GetComponentsInChildren<Transform>(true))
                        if (t.name == "LeftSword") { leftSword = t; break; }

                    if (leftSword != null)
                    {
                        var rootL = new GameObject("BladeRoot_L").transform;
                        rootL.SetParent(leftSword, false);

                        var tipL = new GameObject("BladeTip_L").transform;
                        tipL.SetParent(leftSword, false);
                        tipL.localPosition = tipLocal;

                        var trailL = 刀光拖尾.刀光工厂.创建(
                            leftSword.gameObject, rootL, tipL, trailMat, 8, gradient, "刀光_左手");
                        if (trailL != null) { trailL.lifetime = 0.14f; trails.Add(trailL); }
                    }
                }
                else
                {
                    Debug.LogWarning("[DuelSceneBuilder] 找到 Sword_joint 但没算到剑尖，跳过网格刀光");
                }
            }
            else
            {
                Debug.LogWarning("[DuelSceneBuilder] 没找到 Sword_joint，跳过网格刀光");
            }

            // ---- 驱动组件 ----
            var driver = playerRoot.GetComponent<刀光驱动>();
            if (driver == null) driver = playerRoot.gameObject.AddComponent<刀光驱动>();
            driver.rig = playerRoot.GetComponent<PlayerAnimRig>();
            driver.trails = trails.ToArray();

            Debug.Log("[DuelSceneBuilder] 网格刀光已挂载：共 " + trails.Count + " 条（刀身点自动生成，每条 5 段）");
        }

        static void AddTrailObject(Transform parent, string name, Vector3 localPosition, Material material)
        {            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPosition;
            go.transform.localRotation = Quaternion.identity;

            var trail = go.AddComponent<TrailRenderer>();
            trail.sharedMaterial = material;
            trail.time = 0.18f;                       // 运行时由 SwordTrail 动态改
            trail.startWidth = 0.085f;                 // 片状：比之前宽，但别糊满屏幕
            trail.endWidth = 0.045f;                   // 首尾宽度接近 → 整条是"片"不是"锥"
            trail.minVertexDistance = 0.006f;          // 慢速移动也要留下痕迹
            trail.autodestruct = false;
            trail.emitting = false;                   // 只在挥砍时开
            trail.numCapVertices = 4;
            trail.alignment = LineAlignment.View;      // 始终面向镜头 → 平摊成片
            trail.textureMode = LineTextureMode.Stretch;
            trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            trail.receiveShadows = false;

            // 橙色，整体半透明（50%）
            var gradient = new Gradient();
            gradient.SetKeys(
                new[] { new GradientColorKey(new Color(1f, 0.62f, 0.16f), 0f),
                        new GradientColorKey(new Color(1f, 0.86f, 0.45f), 0.4f),
                        new GradientColorKey(new Color(1f, 0.45f, 0.05f), 1f) },
                new[] { new GradientAlphaKey(0.5f, 0f),
                        new GradientAlphaKey(0.42f, 0.35f),
                        new GradientAlphaKey(0f, 1f) });   // 整体 50% 透明，尾部淡出
            trail.colorGradient = gradient;
        }

        /// <summary>残影材质：无光照 + 叠加感的橙色。</summary>
        static Material EnsureTrailMaterial()
        {
            const string path = "Assets/Materials/Duel/BladeTrail.mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                var shader = Shader.Find("Sprites/Default");
                if (shader == null) shader = Shader.Find("Unlit/Transparent");
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.color = new Color(1f, 0.55f, 0.15f, 1f);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        static Material EnsureMaterial(string name, Color color, float smoothness, float metallic, bool emissive = false)
        {
            string path = MaterialFolder + "/" + name + ".mat";
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(Shader.Find("Standard"));
                AssetDatabase.CreateAsset(material, path);
            }

            material.color = color;
            material.SetFloat("_Glossiness", smoothness);
            material.SetFloat("_Metallic", metallic);

            if (emissive)
            {
                material.EnableKeyword("_EMISSION");
                material.SetColor("_EmissionColor", color * 1.6f);
                material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            }

            EditorUtility.SetDirty(material);
            return material;
        }

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;

            string parent = System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
            string leaf = System.IO.Path.GetFileName(path);
            if (!AssetDatabase.IsValidFolder(parent)) EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, leaf);
        }

        // ---------------- 几何体 ----------------
        static GameObject Primitive(PrimitiveType type, Transform parent, string name,
            Vector3 localPosition, Vector3 localScale)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;

            Collider collider = go.GetComponent<Collider>();
            if (collider != null) Object.DestroyImmediate(collider);

            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPosition;
            go.transform.localScale = localScale;
            return go;
        }

        static GameObject Cube(Transform parent, string name, Vector3 localPosition, Vector3 localScale, Material material)
        {
            GameObject go = Primitive(PrimitiveType.Cube, parent, name, localPosition, localScale);
            go.GetComponent<Renderer>().sharedMaterial = material;
            return go;
        }

        static GameObject Sphere(Transform parent, string name, Vector3 localPosition, Vector3 localScale, Material material)
        {
            GameObject go = Primitive(PrimitiveType.Sphere, parent, name, localPosition, localScale);
            go.GetComponent<Renderer>().sharedMaterial = material;
            return go;
        }

        static GameObject Capsule(Transform parent, string name, Vector3 localPosition, Vector3 localScale, Material material)
        {
            GameObject go = Primitive(PrimitiveType.Capsule, parent, name, localPosition, localScale);
            go.GetComponent<Renderer>().sharedMaterial = material;
            return go;
        }

        static GameObject Cylinder(Transform parent, string name, Vector3 localPosition, Vector3 localScale, Material material)
        {
            GameObject go = Primitive(PrimitiveType.Cylinder, parent, name, localPosition, localScale);
            go.GetComponent<Renderer>().sharedMaterial = material;
            return go;
        }
    }
}
