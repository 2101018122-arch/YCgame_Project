using UnityEngine;

namespace Duel
{
    /// <summary>
    /// 可替换武器系统的挂载器：按 WeaponDefinition 把武器实例化到指定手部骨骼上。
    ///
    /// ★ 2026-12-08 新增（制作人要求做可替换武器的系统）。
    ///
    /// 用法：
    ///   · 挂在角色根节点上，指定左右手骨骼 + 左右手用哪个 WeaponDefinition
    ///   · 运行时自动实例化；调用 Rebuild() 可以随时热替换武器
    ///   · 左右可以为 null（那只手空着）
    ///
    /// 缩放由 WeaponDefinition.worldLength 反算：
    ///     worldLen = meshLen × localScale × 父骨骼 lossyScale
    ///  →  localScale = worldLength / (meshLen × 父lossyScale)
    /// 这样无论外部 FBX 的单位怎么设置（有的根节点带 100 倍缩放）都能得到正确大小。
    /// </summary>
    public sealed class WeaponMount : MonoBehaviour
    {
        [Header("手部骨骼")]
        public Transform leftHand;
        public Transform rightHand;

        [Header("当前装备（可随时替换）")]
        public WeaponDefinition leftWeapon;
        public WeaponDefinition rightWeapon;

        [Header("调试")]
        [Tooltip("打印装配日志")]
        public bool logAssembly = true;

        GameObject leftInstance;
        GameObject rightInstance;

        /// <summary>左手当前实例（可能为 null）。</summary>
        public GameObject LeftInstance { get { return leftInstance; } }

        /// <summary>右手当前实例（可能为 null）。</summary>
        public GameObject RightInstance { get { return rightInstance; } }

        void Awake()
        {
            Rebuild();
        }

        /// <summary>重新装配双手武器。换 WeaponDefinition 之后调用它即可热替换。</summary>
        public void Rebuild()
        {
            DestroyInstance(ref leftInstance);
            DestroyInstance(ref rightInstance);

            // ★ 2026-12-08：还要按名字清理手骨骼下已存在的武器。
            //   原因：leftInstance/rightInstance 是私有字段、没标 [SerializeField]，
            //   编辑模式下构建器生成过一套（场景里存在），进 Play 时这两个字段
            //   是 null —— 上面两个 DestroyInstance 直接跳过，而场景里那套还在，
            //   于是又新建一套 → 实测两只手各挂了两把剑（共 6 个实例）。
            //   这里统一按前缀清理，保证任何时刻只有一套。
            CleanChildren(leftHand, "Weapon_Left");
            CleanChildren(rightHand, "Weapon_Right");

            leftInstance = Mount(leftWeapon, leftHand, "Weapon_Left");
            rightInstance = Mount(rightWeapon, rightHand, "Weapon_Right");
        }

        static void CleanChildren(Transform hand, string prefix)
        {
            if (hand == null) return;
            var toKill = new System.Collections.Generic.List<GameObject>();
            foreach (Transform c in hand)
            {
                if (c == null) continue;
                if (c.name.StartsWith(prefix)) toKill.Add(c.gameObject);
            }
            for (int i = 0; i < toKill.Count; i++)
                if (toKill[i] != null) Object.DestroyImmediate(toKill[i]);
        }

        static void DestroyInstance(ref GameObject inst)
        {
            if (inst == null) return;
            // ★ 2026-12-08：统一用 DestroyImmediate。
            //   原来运行时用 Destroy()（延迟到帧末才真正删），如果同一帧里
            //   Rebuild 被调用两次（构建器一次 + Awake 一次），旧实例还在、
            //   新实例又建了一份 —— 实测场景里出现两套剑（一套材质正常、一套被覆盖）。
            //   这里改成立即销毁，保证任何时刻只有一套。
            Object.DestroyImmediate(inst);
            inst = null;
        }

        GameObject Mount(WeaponDefinition def, Transform hand, string tag)
        {
            if (def == null || def.modelPrefab == null || hand == null)
            {
                if (def != null && def.modelPrefab == null && logAssembly)
                    Debug.LogWarning("[WeaponMount] " + tag + " 的 WeaponDefinition 没指定 modelPrefab");
                return null;
            }

            GameObject inst = Instantiate(def.modelPrefab);
            inst.name = tag + "_" + def.displayName;
            inst.transform.SetParent(hand, false);
            inst.transform.localRotation = Quaternion.Euler(def.gripRotation);
            inst.transform.localScale = Vector3.one;

            // ---- 先求 mesh 本地长轴尺寸与方向 ----
            float meshLen = 0f;
            Vector3 localAxis = Vector3.forward;
            foreach (var mf in inst.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                Vector3 bs = mf.sharedMesh.bounds.size;
                meshLen = Mathf.Max(bs.x, Mathf.Max(bs.y, bs.z));
                localAxis = bs.x >= bs.y && bs.x >= bs.z ? Vector3.right
                          : (bs.y >= bs.z ? Vector3.up : Vector3.forward);
                break;
            }
            if (meshLen < 0.0001f)
            {
                Debug.LogWarning("[WeaponMount] " + tag + " 的模型 mesh 尺寸异常，跳过装配");
                DestroyInstance(ref inst);
                return null;
            }

            // ---- 反算缩放，让世界长度 = worldLength ----
            float parentLossy = hand.lossyScale.x;
            if (parentLossy < 0.0001f) parentLossy = 1f;
            float needScale = Mathf.Max(0.0001f, def.worldLength) / (meshLen * parentLossy);
            inst.transform.localScale = Vector3.one * needScale;

            // ---- 让握点落在手骨骼原点上 ----
            // 模型本地点沿 localAxis 从 min 到 max 分布，gripAtFraction=0 表示握在起点。
            // 做法：把模型沿 localAxis 平移，使"握点"那一端对齐原点。
            float axisMin = 0f, axisMax = 0f;
            foreach (var mf in inst.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                Bounds mb = mf.sharedMesh.bounds;
                Vector3 min = mb.min, max = mb.max;
                if (localAxis == Vector3.right) { axisMin = min.x; axisMax = max.x; }
                else if (localAxis == Vector3.up) { axisMin = min.y; axisMax = max.y; }
                else { axisMin = min.z; axisMax = max.z; }
                break;
            }
            float gripAt = Mathf.Lerp(axisMin, axisMax, Mathf.Clamp01(def.gripAtFraction));
            // ★ 2026-12-08 修正：位移必须先经过 localRotation 转到【父空间】。
            //   模型本地的 -Z 方向和手骨骼空间的 -Z 方向不是一回事（剑有旋转），
            //   直接把本地位移当 localPosition 会错位。
            Vector3 shiftLocal = -localAxis * (gripAt * needScale);
            Vector3 shiftInParent = inst.transform.localRotation * shiftLocal;
            inst.transform.localPosition = shiftInParent + def.gripOffset;

            if (logAssembly)
            {
                Bounds b = new Bounds();
                bool has = false;
                foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
                {
                    if (!has) { b = r.bounds; has = true; } else b.Encapsulate(r.bounds);
                }
                Debug.Log("[WeaponMount] " + tag + " 装配完成：" + def.displayName +
                          " | mesh 长轴 " + localAxis + "=" + meshLen.ToString("F5") + "m" +
                          " | 父 lossyScale=" + parentLossy.ToString("F4") +
                          " | localScale=" + needScale.ToString("F2") +
                          " | 世界尺寸=" + (has ? b.size.ToString("F3") : "?"));
            }
            return inst;
        }
    }
}
