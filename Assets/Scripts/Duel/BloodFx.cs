using System.Collections.Generic;
using UnityEngine;

namespace Duel
{
    /// <summary>
    /// 血液特效系统（独立系统）。
    ///
    /// ★ 2026-12-09 新建。制作人要求：
    ///   "主角攻击判定时，且敌人扣血时触发特效。
    ///    特效位置选判定帧，主角模型离敌人最近那一点。"
    ///
    /// 责任划分：
    ///   · 本类只负责「在某个世界坐标喷一次血」+ 生命周期/上限管理
    ///   · 「什么时候触发」「喷在哪」由 DuelGame 决定
    ///     （触发点：DamageEnemy 里敌人真扣血；位置：GetPlayerClosestPointToEnemy）
    ///
    /// 预制体来自 KriptoFX Volumetric Blood FX（Assets/KriptoFX，按项目惯例不入库）。
    /// 每个预制体是「一次性演出」：BFX_ManualAnimationUpdate 播 2.3 秒后自己关 Renderer，
    /// 不会销毁 GameObject，所以这里到点 Destroy。
    /// </summary>
    public sealed class BloodFx : MonoBehaviour
    {
        [Header("预制体")]
        [Tooltip("血溅预制体池，每次随机取一个（fixedPrefab 为空时才用）")]
        public GameObject[] prefabs;

        [Tooltip("固定预制体。填了就只用它，不再随机（当前 = Blood3）")]
        public GameObject fixedPrefab;

        [Header("表现")]
        [Tooltip("整体缩放")]
        [Range(0.05f, 5f)] public float scale = 1f;

        [Tooltip("横向拉伸倍数（局部 X）。>1 时血雾被拉成横向喷射的形状 —— 制作人要的\"横向喷出\"")]
        [Range(0.1f, 6f)] public float horizontalStretch = 1f;

        [Header("子物体局部位置（制作人在 Play 里手工调好，写死）")]
        [Tooltip("开启后，生成时把 Decal / Blood 两个子物体的局部 transform 强制成下面这组值")]
        public bool overrideChildren = true;

        [Tooltip("Decal 局部位置")]
        public Vector3 decalLocalPos = new Vector3(2.010f, -0.951f, 0.647f);

        [Tooltip("Decal 局部欧拉角")]
        public Vector3 decalLocalEuler = new Vector3(0f, 185.28f, 1.63f);

        [Tooltip("Decal 局部缩放")]
        public Vector3 decalLocalScale = new Vector3(3.8709f, 1f, 0.67179f);

        [Tooltip("Blood 局部位置")]
        public Vector3 bloodLocalPos = new Vector3(-0.012f, 0f, 0.281f);

        [Tooltip("Blood 局部欧拉角（制作人微调过朝向）")]
        public Vector3 bloodLocalEuler = new Vector3(0f, 156.513f, 335.2426f);

        [Tooltip("缩放随机浮动（±该比例）")]
        [Range(0f, 0.5f)] public float scaleJitter = 0.12f;

        [Tooltip("实例存活多久后销毁（秒）")]
        public float lifeTime = 6f;

        [Tooltip("是否让血雾正面朝向镜头（仅 useSprayDirection=false 时生效）")]
        public bool faceCamera = false;

        [Header("喷洒方向")]
        [Tooltip("true = 沿传入的喷洒方向（敌人左右轴）；false = 面朝相机")]
        public bool useSprayDirection = true;

        [Header("左右攻击的朝向修正")]
        [Tooltip("左攻击：在喷洒方向上额外叠加的欧拉角（默认 0）")]
        public Vector3 leftHitEuler = Vector3.zero;

        [Tooltip("右攻击：在喷洒方向上额外叠加的欧拉角（默认 0 —— 左右差异由敌人左右轴决定）")]
        public Vector3 rightHitEuler = Vector3.zero;

        [Header("限制")]
        [Tooltip("同时存在的实例上限，超出销毁最旧的")]
        public int maxActive = 16;

        sealed class Instance
        {
            public GameObject go;
            public float bornAt;
        }

        readonly List<Instance> active = new List<Instance>();
        MaterialPropertyBlock mpb;

        /// <summary>
        /// 在世界坐标处喷一次血。
        /// dir 是攻击方向：'L' 左攻击 / 'R' 右攻击 —— 两者朝向不同。
        /// 朝向 = 面朝相机的基准 × 该侧的修正角（leftHitEuler / rightHitEuler）。
        /// </summary>
        public void Spawn(Vector3 worldPos, Vector3 fallbackForward, char dir)
        {
            // ★ 2026-12-09 制作人要求：由随机播放改为固定播放 Blood3
            GameObject prefab = fixedPrefab;
            if (prefab == null)
            {
                if (prefabs == null || prefabs.Length == 0) return;
                prefab = prefabs[Random.Range(0, prefabs.Length)];
            }
            if (prefab == null) return;

            PruneExpired();
            while (active.Count >= Mathf.Max(1, maxActive))
            {
                var oldest = active[0];
                active.RemoveAt(0);
                if (oldest.go != null) Destroy(oldest.go);
            }

            Quaternion rot;
            Camera cam = Camera.main;
            if (useSprayDirection)
            {
                // ★ 2026-12-09 制作人："血雾不该往相机方向喷，而是往敌人的左和右喷。"
                //   所以直接用调用方给的喷洒方向（敌人左右轴），不再朝相机。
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

            // 左右两侧的额外修正（默认 0，留作微调）
            rot = rot * Quaternion.Euler(dir == 'L' ? leftHitEuler : rightHitEuler);

            GameObject go = Instantiate(prefab, worldPos, rot, transform);
            go.name = "Blood_" + prefab.name;
            float s = scale * (1f + Random.Range(-scaleJitter, scaleJitter));
            float m = Mathf.Max(0.01f, horizontalStretch);
            // 局部 X 拉长 → 面向相机时就表现为横向喷射的血带
            go.transform.localScale = new Vector3(Mathf.Max(0.01f, s * m), Mathf.Max(0.01f, s), Mathf.Max(0.01f, s));

            // ★ 2026-12-09 制作人在 Play 里把 Decal / Blood 子物体挪到了合适位置，
            //   要求以后生成都在这里 —— 这里把它们的局部 transform 强制成那组值。
            //   Decal 身上的 BFX_DecalSettings 每帧会把 decal 拽回自己算的位置，
            //   所以先停掉该子物体上的脚本，再写 transform。
            if (overrideChildren)
            {
                foreach (Transform child in go.transform)
                {
                    string lower = child.name.ToLowerInvariant();
                    if (lower.Contains("decal"))
                    {
                        foreach (var mb in child.GetComponents<MonoBehaviour>())
                            if (mb != null) mb.enabled = false;

                        child.localPosition = decalLocalPos;
                        child.localRotation = Quaternion.Euler(decalLocalEuler);
                        child.localScale = decalLocalScale;
                    }
                    else if (lower.Contains("blood"))
                    {
                        child.localPosition = bloodLocalPos;
                        child.localRotation = Quaternion.Euler(bloodLocalEuler);
                    }
                }
            }

            active.Add(new Instance { go = go, bornAt = Time.unscaledTime });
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
