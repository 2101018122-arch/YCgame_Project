using System.Collections.Generic;
using UnityEngine;

namespace Duel
{
    /// <summary>
    /// 血液特效参数集：一套完整的"长什么样"。左右攻击各有一套。
    ///
    /// ★ 2026-12-09 新增。制作人定的结构：
    ///   第一层 = 命中主特效
    ///     ├─ 1. 左攻击特效
    ///     └─ 2. 右攻击特效
    ///   两层共用同一个预制体（Blood3），缩放/拉伸/子物体偏移可以各自不同。
    /// </summary>
    [System.Serializable]
    public sealed class BloodSet
    {
        [Header("预制体与整体")]
        [Tooltip("血溅预制体")]
        public GameObject prefab;

        [Tooltip("整体缩放")]
        [Range(0.05f, 5f)] public float scale = 1f;

        [Tooltip("横向拉伸倍数（局部 X）。>1 = 横向喷射的形状")]
        [Range(0.1f, 6f)] public float horizontalStretch = 1.5f;

        [Header("播放速度")]
        [Tooltip("动画播放速度倍率（写入 BFX_BloodSettings.AnimationSpeed）。1 = 原速 2.3 秒，2.5 ≈ 0.9 秒")]
        [Range(0.2f, 8f)] public float animationSpeed = 1f;

        [Header("分层时长（秒，除以 animationSpeed 得到实际时长）")]
        [Tooltip("血雾时长（写入 BFX_ManualAnimationUpdate.TimeLimit）。调小 = 血雾消失更快")]
        public float bloodTimeLimit = 2.3f;

        [Tooltip("地面痕迹时长（写入 BFX_ShaderProperies.GraphTimeMultiplier）。调大 = 痕迹留更久")]
        public float decalGraphTime = 15f;

        [Header("生成位置")]
        [Tooltip("true = 用下面写死的世界坐标生成；false = 用 DuelGame 实时算的「主角离敌人最近点」")]
        public bool useFixedPosition = true;

        [Tooltip("固定生成位置（世界坐标）。制作人按调好的那一次记录下来的值")]
        public Vector3 fixedPosition = Vector3.zero;

        [Header("Decal 子物体（局部）")]
        [Header("根节点朝向")]
        [Tooltip("true = 用下面写死的固定朝向（结果稳定、不随相机变）；false = 面朝相机 / 沿喷洒方向")]
        public bool useFixedRootRotation = true;

        [Tooltip("固定根朝向（世界欧拉角）")]
        public Vector3 fixedRootEuler = Vector3.zero;

        [Tooltip("true = 把根节点搬到 Blood 子物体的位置上（blood 局部偏移折算进根位置，child 归零）。视觉不变，但根 = blood")]
        public bool rebaseRootToBlood = true;

        [Tooltip("true = 根节点的朝向也取 Blood 的世界朝向，Blood 的局部旋转归零。根坐标系 == Blood 坐标系")]
        public bool rebaseRootRotationToBlood = true;

        [Header("Decal 子物体")]
        [Tooltip("true = Decal 恢复自动贴地（保留 BFX_DecalSettings，让它自己找地面）；false = 用下面的写死值")]
        public bool decalAutoGround = true;

        [Tooltip("自动贴地时覆盖 BFX_DecalSettings.TimeOffsetMax。原包默认 (5,0,0) 会把血迹推到侧面很远，清零后落在血雾正下方")]
        public bool overrideDecalTimeOffset = true;

        [Tooltip("把预制体自带的 decal 底数（startOffset，约 2.8m）替换成这个值；高度插值(TimeOffsetMax)保持不变")]
        public Vector3 decalBaseOffset = new Vector3(2.799f, -2f, -0.06f);

        [Tooltip("decal 的【世界坐标】额外偏移。相机朝 +Z 看时：左 = -X，上 = +Y，远 = +Z")]
        public Vector3 decalWorldOffset = Vector3.zero;

        [Tooltip("覆盖 decal 的【局部】旋转（相对根节点）。预制体原始为 (0,180,0)")]
        public bool overrideDecalLocalRotation = true;

        [Tooltip("decal 的局部欧拉角 (X, Y, Z)")]
        public Vector3 decalLocalRotationEuler = new Vector3(0f, -180f, -90f);

        [Tooltip("在最终世界朝向上再绕【世界竖直轴】旋转的角度。地面血迹想转方向就调这个")]
        public float decalWorldYaw = -25f;

        [Header("每次生成的随机")]
        [Tooltip("yaw 是否每次在下面的区间内随机")]
        public bool decalRandomYaw = true;

        [Tooltip("yaw 随机区间（x=最小, y=最大）")]
        public Vector2 decalYawRange = new Vector2(-35f, -20f);

        [Tooltip("世界偏移的随机幅度（每个轴 ±该值）。z 分量 = 前后随机")]
        public Vector3 decalWorldOffsetJitter = new Vector3(0f, 0f, 0.35f);

        [Header("直接写死世界朝向")]
        [Tooltip("开启后，decal 的最终世界朝向直接等于 decalWorldEulerOverride（忽略局部旋转和 yaw）")]
        public bool overrideDecalWorldRotation = false;

        [Tooltip("decal 的世界欧拉角（仅 overrideDecalWorldRotation = true 时生效）")]
        public Vector3 decalWorldEulerOverride = Vector3.zero;

        [Header("定死世界姿态（最省事的方式）")]
        [Tooltip("开启后，decal 的世界位置/朝向每帧被强制写成下面这两个值，不再走任何计算")]
        public bool pinDecalWorldPose = false;

        public Vector3 decalPinWorldPos = Vector3.zero;
        public Vector3 decalPinWorldEuler = Vector3.zero;

        public Vector3 decalLocalPos = new Vector3(2.010f, -0.951f, 0.647f);
        public Vector3 decalLocalEuler = new Vector3(0f, 185.28f, 1.63f);
        public Vector3 decalLocalScale = new Vector3(3.8709f, 1f, 0.67179f);

        [Header("Blood 子物体（局部）")]
        public Vector3 bloodLocalPos = new Vector3(-0.012f, 0f, 0.281f);
        public Vector3 bloodLocalEuler = new Vector3(0f, 156.513f, 335.2426f);

        /// <summary>把另一套的值整体复制过来（用于给右攻击做初值）。</summary>
        public void CopyFrom(BloodSet src)
        {
            if (src == null) return;
            prefab = src.prefab;
            scale = src.scale;
            horizontalStretch = src.horizontalStretch;
            animationSpeed = src.animationSpeed;
            decalLocalPos = src.decalLocalPos;
            decalLocalEuler = src.decalLocalEuler;
            decalLocalScale = src.decalLocalScale;
            bloodLocalPos = src.bloodLocalPos;
            bloodLocalEuler = src.bloodLocalEuler;
        }
    }

    /// <summary>
    /// 血液特效系统（独立系统）。
    ///
    /// ★ 2026-12-09 新建。触发条件由 DuelGame 决定：
    ///   主角攻击判定帧 + 敌人真扣血 → 在「主角模型离敌人最近的那一点」喷血。
    ///
    /// 左右攻击各用一套 BloodSet 参数（第一层：命中主特效）。
    /// </summary>
    public sealed class BloodFx : MonoBehaviour
    {
        [Header("第一层：命中主特效")]
        [Tooltip("左攻击参数集")]
        public BloodSet leftSet = new BloodSet();

        [Tooltip("右攻击参数集")]
        public BloodSet rightSet = new BloodSet();

        [Header("公用")]
        [Tooltip("缩放随机浮动（±该比例）")]
        [Range(0f, 0.5f)] public float scaleJitter = 0.12f;

        [Tooltip("实例存活多久后销毁（秒）")]
        public float lifeTime = 6f;

        [Tooltip("同时存在的实例上限，超出销毁最旧的")]
        public int maxActive = 16;

        [Header("调试")]
        [Tooltip("开启后：每次生成都会在 Console 打印 Decal 落点，并在该位置留一个青色标记球（便于在 Scene 视图里定位）")]
        public bool debugDecalMarker = false;

        [Tooltip("true = 沿传入的喷洒方向；false = 面朝相机")]
        public bool useSprayDirection = false;

        [Tooltip("useSprayDirection=false 时才生效：让血雾正面朝向镜头")]
        public bool faceCamera = true;

        sealed class Instance
        {
            public GameObject go;
            public float bornAt;
        }

        readonly List<Instance> active = new List<Instance>();

        /// <summary>在世界坐标处喷一次血。dir: 'L' 左攻击 / 'R' 右攻击，决定用哪套参数。</summary>
        public void Spawn(Vector3 worldPos, Vector3 fallbackForward, char dir)
        {
            BloodSet set = dir == 'L' ? leftSet : rightSet;
            if (set == null || set.prefab == null) return;

            // ★ 2026-12-09 制作人："现在不靠检测生成" —— 用写死的世界坐标，不用实时最近点
            if (set.useFixedPosition) worldPos = set.fixedPosition;

            PruneExpired();
            while (active.Count >= Mathf.Max(1, maxActive))
            {
                var oldest = active[0];
                active.RemoveAt(0);
                if (oldest.go != null) Destroy(oldest.go);
            }

            Quaternion rot;
            Camera cam = Camera.main;
            if (set.useFixedRootRotation)
            {
                // ★ 2026-12-09 固定根朝向：原来根节点"面朝相机"，相机的俯仰/位置稍有变化，
                //   血雾的世界朝向就跟着变，decal 的自动落点也跟着漂。
                //   改成写死朝向之后，每次生成的世界姿态完全一致。
                rot = Quaternion.Euler(set.fixedRootEuler);
            }
            else if (useSprayDirection)
            {
                Vector3 d = fallbackForward.sqrMagnitude > 0.0001f ? fallbackForward.normalized : Vector3.forward;
                rot = Quaternion.LookRotation(d, Vector3.up);
            }
            else if (faceCamera && cam != null)
            {
                Vector3 d = worldPos - cam.transform.position;
                if (d.sqrMagnitude < 0.0001f) d = fallbackForward;
                rot = Quaternion.LookRotation(d.normalized, Vector3.up);
            }
            else
            {
                rot = Quaternion.LookRotation(
                    fallbackForward.sqrMagnitude > 0.0001f ? fallbackForward : Vector3.forward, Vector3.up);
            }

            float s = set.scale * (1f + Random.Range(-scaleJitter, scaleJitter));
            float m = Mathf.Max(0.01f, set.horizontalStretch);

            // ★ 2026-12-09 根节点必须保持【均匀缩放】。
            //   父物体非均匀缩放 + 子物体带旋转 = 剪切（shear），
            //   decal 的立方体网格会被拉成扭曲的盒子。
            //   横向拉伸改由 Blood 子物体承担（世界缩放完全等价）。
            Vector3 scaleVec = new Vector3(
                Mathf.Max(0.01f, s), Mathf.Max(0.01f, s), Mathf.Max(0.01f, s));

            // ★ 2026-12-09 制作人："可以把根节点向 blood 匹配起来吗？"
            //   把 Blood 的局部偏移（含缩放/旋转）折算成世界偏移，加到生成点上；
            //   随后 ApplyChildren 里把 Blood 的局部位置归零 —— 视觉完全不变，但根 = Blood。
            //   好处：decal 的自动落点是以「父物体位置/高度」算的，根对上 blood 之后
            //         落点才不会偏。
            if (set.rebaseRootToBlood)
            {
                Vector3 localOff = set.bloodLocalPos;
                Vector3 worldOff = rot * Vector3.Scale(scaleVec, localOff);
                worldPos += worldOff;
            }

            // ★ 2026-12-09 根节点朝向也对齐到 Blood：
            //   根的世界朝向 = 原朝向 × Blood 的局部旋转；Blood 的局部旋转随后归零。
            //   这样「根坐标系 == Blood 坐标系」，视觉完全不变，
            //   但 decal 的偏移轴（局部 X）就变成 Blood 自己的方向了。
            Quaternion bloodLocalRot = Quaternion.Euler(set.bloodLocalEuler);
            if (set.rebaseRootRotationToBlood)
                rot = rot * bloodLocalRot;

            GameObject go = Instantiate(set.prefab, worldPos, rot, transform);
            go.name = "Blood_" + (dir == 'L' ? "L_" : "R_") + set.prefab.name;
            go.transform.localScale = scaleVec;

            // ★ 2026-12-09 每次生成随机：yaw 在区间内取，世界偏移每个轴 ±jitter
            float yawThis = set.decalRandomYaw
                ? Random.Range(Mathf.Min(set.decalYawRange.x, set.decalYawRange.y),
                               Mathf.Max(set.decalYawRange.x, set.decalYawRange.y))
                : set.decalWorldYaw;

            Vector3 offsetThis = set.decalWorldOffset + new Vector3(
                Random.Range(-set.decalWorldOffsetJitter.x, set.decalWorldOffsetJitter.x),
                Random.Range(-set.decalWorldOffsetJitter.y, set.decalWorldOffsetJitter.y),
                Random.Range(-set.decalWorldOffsetJitter.z, set.decalWorldOffsetJitter.z));

            ApplyChildren(go.transform, set, yawThis, offsetThis);

            // ★ 2026-12-09 播放速度：BFX_ManualAnimationUpdate 每帧用
            //   BloodSettings.AnimationSpeed 乘 deltaTime，所以直接改它就能整体加速。
            //   这里用「按类型名反射」而不是直接引用类型 —— KriptoFX 是 gitignore 的第三方包，
            //   直接写类型会让没有该包的环境编译失败。
            foreach (var mb in go.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (mb == null) continue;
                var ty = mb.GetType();

                if (ty.Name == "BFX_BloodSettings")
                {
                    var field = ty.GetField("AnimationSpeed");
                    if (field != null) field.SetValue(mb, Mathf.Max(0.05f, set.animationSpeed));
                }
                // ★ 2026-12-09 分层时长：血雾和地面痕迹各有自己的时长参数，
                //   可以做到"血雾更快消失、痕迹留更久"。
                else if (ty.Name == "BFX_ManualAnimationUpdate")
                {
                    var f = ty.GetField("TimeLimit");
                    if (f != null) f.SetValue(mb, Mathf.Max(0.1f, set.bloodTimeLimit));
                }
                else if (ty.Name == "BFX_ShaderProperies")
                {
                    var f = ty.GetField("GraphTimeMultiplier");
                    if (f != null) f.SetValue(mb, Mathf.Max(0.5f, set.decalGraphTime));
                }
            }

            active.Add(new Instance { go = go, bornAt = Time.unscaledTime });

            if (debugDecalMarker) StartCoroutine(DebugDecalAfterInit(go, set));
        }

        /// <summary>
        /// 调试：等 BFX_DecalSettings 把 decal 摆好（它是在 Update 里初始化的），
        /// 再把落点打进 Console 并在该世界位置留一个青色小球。
        /// </summary>
        System.Collections.IEnumerator DebugDecalAfterInit(GameObject go, BloodSet set)
        {
            // 等两帧，确保 InitializePosition 已经跑过
            yield return null;
            yield return null;

            if (go == null) yield break;

            Transform decal = null;
            foreach (Transform c in go.transform)
                if (c.name.ToLowerInvariant().Contains("decal")) { decal = c; break; }

            if (decal == null)
            {
                Debug.LogWarning("[BloodFx] 没找到 Decal 子物体");
                yield break;
            }

            Vector3 dp = decal.position;
            Vector3 bp = go.transform.position;
            Debug.Log("[BloodFx] Decal 落点 = " + V(dp)
                + "   根/Blood = " + V(bp)
                + "   水平偏移 = (" + (dp.x - bp.x).ToString("F2") + ", " + (dp.z - bp.z).ToString("F2") + ")"
                + "   根朝向 = " + V(go.transform.eulerAngles));

            var marker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            marker.name = "DecalMarker";
            var col = marker.GetComponent<Collider>();
            if (col != null) Destroy(col);
            marker.transform.position = dp;
            marker.transform.localScale = Vector3.one * 0.12f;
            var r = marker.GetComponent<Renderer>();
            if (r != null) r.sharedMaterial = DebugMarkerMaterial();
            Destroy(marker, 20f);
        }

        Material debugMat;

        Material DebugMarkerMaterial()
        {
            if (debugMat != null) return debugMat;
            var sh = Shader.Find("Universal Render Pipeline/Unlit");
            if (sh == null) sh = Shader.Find("Unlit/Color");
            debugMat = new Material(sh);
            debugMat.name = "DecalDebugMarker";
            Color c = new Color(0.1f, 0.9f, 1f);
            if (debugMat.HasProperty("_BaseColor")) debugMat.SetColor("_BaseColor", c);
            if (debugMat.HasProperty("_Color")) debugMat.SetColor("_Color", c);
            return debugMat;
        }

        /// <summary>
        /// 写死 Decal / Blood 两个子物体的局部 transform。
        /// Decal 身上的 BFX_DecalSettings 每帧会把 decal 拽回自己算的位置，
        /// 所以必须先停掉该子物体上的脚本，再写 transform。
        /// </summary>
        void ApplyChildren(Transform root, BloodSet set, float yawThis, Vector3 offsetThis)
        {
            foreach (Transform child in root)
            {
                string lower = child.name.ToLowerInvariant();

                if (lower.Contains("decal"))
                {
                    // ★ 2026-12-10 最省事的方式：制作人转好的世界姿态直接钉死。
                    //   BFX_DecalSettings 在 Update 里改位置，这里用 LateUpdate 强制覆盖。
                    if (set.pinDecalWorldPose)
                    {
                        var pin = child.GetComponent<Duel.DecalPin>();
                        if (pin == null) pin = child.gameObject.AddComponent<Duel.DecalPin>();
                        pin.worldPos = set.decalPinWorldPos;
                        pin.worldEuler = set.decalPinWorldEuler;
                        continue;
                    }
                    // ★ 2026-12-09 制作人要求「Decal 恢复自动贴地」：
                    //   保留 BFX_DecalSettings，让它自己把血迹贴到地面，不写死 transform。
                    // ★ 2026-12-09 让 decal 落在血雾正下方。
                    //   包的最终位置 = 预制体初始局部位置(startOffset) + lerp(TimeOffsetMin, TimeOffsetMax, 高度比)
                    //   所以把 Min/Max 都设成 -startOffset(x,z)，两项正好抵消 → decal 对齐到根节点(=Blood)。
                    //   按类型名反射，避免硬依赖 KriptoFX 类型。
                    if (set.overrideDecalTimeOffset)
                    {
                        // 目标：把底数 startOffset 换成 decalBaseOffset，同时保留原来的高度插值。
                        //   最终局部位置 = startOffset + lerp(Min, Max, diff)
                        //   原式           = startOffset + lerp(0, origMax, diff)
                        //   想要           = baseOffset  + lerp(0, origMax, diff)
                        //   → 令 delta = baseOffset - startOffset
                        //        Min = delta,  Max = delta + origMax
                        Vector3 start = child.localPosition;
                        Vector3 delta = set.decalBaseOffset - start;

                        // ★ 世界偏移 → 局部偏移（dec 的局部位置是被根的旋转和缩放变换过的）
                        Vector3 localDelta = Vector3.zero;
                        if (set.decalWorldOffset.sqrMagnitude > 0.000001f)
                        {
                            Vector3 inRootSpace = Quaternion.Inverse(root.rotation) * offsetThis;
                            Vector3 ls = root.lossyScale;
                            localDelta = new Vector3(
                                Mathf.Abs(ls.x) < 0.0001f ? inRootSpace.x : inRootSpace.x / ls.x,
                                Mathf.Abs(ls.y) < 0.0001f ? inRootSpace.y : inRootSpace.y / ls.y,
                                Mathf.Abs(ls.z) < 0.0001f ? inRootSpace.z : inRootSpace.z / ls.z);
                        }

                        foreach (var mb in child.GetComponents<MonoBehaviour>())
                        {
                            if (mb == null || mb.GetType().Name != "BFX_DecalSettings") continue;
                            var t = mb.GetType();

                            var fMax = t.GetField("TimeOffsetMax");
                            var fMin = t.GetField("TimeOffsetMin");
                            if (fMax == null) continue;

                            // 先读出预制体原来的 TimeOffsetMax，保留高度插值幅度
                            Vector3 origMax = (Vector3)fMax.GetValue(mb);

                            fMax.SetValue(mb, delta + origMax + localDelta);
                            if (fMin != null) fMin.SetValue(mb, delta + localDelta);
                        }
                    }

                    // ★ 2026-12-09 制作人指定：decal 的局部旋转 = (0, -180, -90)
                    //   注意用【局部】旋转，不是世界朝向 —— 包的投影/UV 是按局部坐标系做的。
                    if (set.overrideDecalLocalRotation)
                        child.localRotation = Quaternion.Euler(set.decalLocalRotationEuler);

                    // ★ 2026-12-09 世界竖直轴旋转：根朝向带 268° 滚转，改局部 Z 观感反直觉，
                    //   这里给一个"绕世界 Y 轴转 N 度"的直白旋钮（在地面上转血迹方向）。
                    if (Mathf.Abs(yawThis) > 0.001f)
                        child.rotation = Quaternion.AngleAxis(yawThis, Vector3.up) * child.rotation;

                    // ★ 2026-12-09 直接写死世界朝向（制作人"就要现在这个样子"时用）
                    if (set.overrideDecalWorldRotation)
                        child.rotation = Quaternion.Euler(set.decalWorldEulerOverride);

                    if (set.decalAutoGround) continue;

                    foreach (var mb in child.GetComponents<MonoBehaviour>())
                        if (mb != null) mb.enabled = false;

                    child.localPosition = set.decalLocalPos;
                    child.localRotation = Quaternion.Euler(set.decalLocalEuler);
                    child.localScale = set.decalLocalScale;
                }
                else if (lower.Contains("blood"))
                {
                    // rebase 模式下根已经搬到 blood 上，这里必须归零，否则会二次位移
                    child.localPosition = set.rebaseRootToBlood ? Vector3.zero : set.bloodLocalPos;
                    // 根朝向已吸收 blood 的局部旋转 → 局部旋转归零
                    child.localRotation = set.rebaseRootRotationToBlood
                        ? Quaternion.identity
                        : Quaternion.Euler(set.bloodLocalEuler);

                    // ★ 横向拉伸落在 Blood 自己身上（根保持均匀缩放 → decal 不被剪切变形）
                    if (!Mathf.Approximately(set.horizontalStretch, 1f))
                    {
                        Vector3 ls = child.localScale;
                        child.localScale = new Vector3(ls.x * set.horizontalStretch, ls.y, ls.z);
                    }
                }
            }
        }

        void PruneExpired()
        {
            float now = Time.unscaledTime;
            for (int i = active.Count - 1; i >= 0; i--)
            {
                var inst = active[i];
                if (inst.go == null || now - inst.bornAt >= lifeTime)
                {
                    if (inst.go != null) Destroy(inst.go);
                    active.RemoveAt(i);
                }
            }
        }

        void Update()
        {
            PruneExpired();

            // ★ 2026-12-09 自动快照：每 2 秒把当前所有实例的 transform 写盘。
            //   原因：F9 依赖 Game 视图有键盘焦点，焦点不在时收不到按键 → 调好的数据丢失。
            //   改成自动保存后完全不依赖按键。
            if (Time.unscaledTime - lastAutoDump > 2f && active.Count > 0)
            {
                lastAutoDump = Time.unscaledTime;
                DumpTunedValues();
            }

            if (Input.GetKeyDown(KeyCode.F9)) DumpTunedValues();
        }

        float lastAutoDump;

        /// <summary>退出 Play 时再存一次，保住最后一次调整。</summary>
        void OnApplicationQuit()
        {
            if (active.Count > 0) DumpTunedValues();
        }

        void OnDisable()
        {
            if (active.Count > 0) DumpTunedValues();
        }

        /// <summary>把当前所有血液实例的 transform 转储到项目根目录的 _blood_tuned.txt。</summary>
        public void DumpTunedValues()
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("=== BloodFx 调参快照  " + System.DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " ===");
            sb.AppendLine();

            for (int i = 0; i < active.Count; i++)
            {
                var go = active[i].go;
                if (go == null) continue;
                sb.AppendLine(go.name);
                sb.AppendLine("  root pos=" + V(go.transform.position) + "  rot=" + V(go.transform.eulerAngles) + "  scale=" + V(go.transform.localScale));
                foreach (Transform c in go.transform)
                {
                    sb.AppendLine("  " + c.name + "  localPos=" + V(c.localPosition)
                        + "  localRot=" + V(c.localRotation.eulerAngles)
                        + "  localScale=" + V(c.localScale));
                }
                sb.AppendLine();
            }

            string path = System.IO.Path.Combine(Application.dataPath, "..", "_blood_tuned.txt");
            try
            {
                System.IO.File.WriteAllText(path, sb.ToString());
                Debug.Log("[BloodFx] 已保存调参快照 → " + System.IO.Path.GetFullPath(path));
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[BloodFx] 保存失败：" + e.Message);
            }
        }

        static string V(Vector3 v)
        {
            return "(" + v.x.ToString("F5") + ", " + v.y.ToString("F5") + ", " + v.z.ToString("F5") + ")";
        }

        /// <summary>清掉所有实例（重开一局时用）。</summary>
        public void ClearAll()
        {
            for (int i = 0; i < active.Count; i++)
                if (active[i].go != null) Destroy(active[i].go);
            active.Clear();
        }
    }
}

namespace Duel
{
    /// <summary>
    /// 把 decal 的世界位置/朝向钉死。BFX_DecalSettings 在 Update 里改位置，
    /// 这里在 LateUpdate 里强制覆盖（LateUpdate 一定在其后执行）。
    /// </summary>
    [UnityEngine.DisallowMultipleComponent]
    public class DecalPin : UnityEngine.MonoBehaviour
    {
        public UnityEngine.Vector3 worldPos;
        public UnityEngine.Vector3 worldEuler;

        void LateUpdate()
        {
            transform.position = worldPos;
            transform.rotation = UnityEngine.Quaternion.Euler(worldEuler);
        }
    }
}
