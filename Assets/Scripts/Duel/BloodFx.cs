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

        [Tooltip("缩放随机浮动（±该比例）")]
        [Range(0f, 0.5f)] public float scaleJitter = 0.12f;

        [Tooltip("实例存活多久后销毁（秒）")]
        public float lifeTime = 6f;

        [Tooltip("是否让血雾正面朝向镜头（Blood shader 是 Cull Back，背面看不见）")]
        public bool faceCamera = true;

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

        /// <summary>在世界坐标处喷一次血。fallbackForward 用于不朝向相机时定朝向。</summary>
        public void Spawn(Vector3 worldPos, Vector3 fallbackForward)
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
            if (faceCamera && cam != null)
            {
                Vector3 dir = worldPos - cam.transform.position;
                if (dir.sqrMagnitude < 0.0001f) dir = fallbackForward;
                rot = Quaternion.LookRotation(dir.normalized, Vector3.up);
            }
            else
            {
                rot = Quaternion.LookRotation(
                    fallbackForward.sqrMagnitude > 0.0001f ? fallbackForward : Vector3.forward, Vector3.up);
            }

            GameObject go = Instantiate(prefab, worldPos, rot, transform);
            go.name = "Blood_" + prefab.name;
            float s = scale * (1f + Random.Range(-scaleJitter, scaleJitter));
            go.transform.localScale = Vector3.one * Mathf.Max(0.01f, s);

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
