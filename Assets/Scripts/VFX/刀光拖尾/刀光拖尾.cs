using UnityEngine;

namespace 刀光拖尾
{
    /// <summary>
    /// 刀光拖尾门面（唯一需要挂载的 MonoBehaviour）。
    ///
    /// 两种刀身点来源：
    ///   ① 自动（推荐，换新武器只拖两个点）：bladeRoot + bladeTip + bladeSegments
    ///   ② 手动：bladePoints（Transform[]），兼容技术总监原文档的用法
    ///
    /// 对外 API：
    ///   Play() / Stop()            开关（挥砍开始调用 Play，结束 Stop）
    ///   Clear()                    清空历史（新一刀前调用，避免和上一刀的尾巴连在一起）
    ///   PlayOnce(seconds)          播一次：开启 seconds 秒后自动 Stop
    /// </summary>
    [ExecuteInEditMode]
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public class 刀光拖尾 : MonoBehaviour
    {
        [Header("刀身点 · 自动生成（推荐）")]
        [Tooltip("刀根（握把处）")]
        public Transform bladeRoot;
        [Tooltip("刀尖")]
        public Transform bladeTip;
        [Tooltip("刀身采样点数：越大越平滑，4~8 足够")]
        [Range(2, 16)] public int bladeSegments = 8;
        [Tooltip("弯刀外凸量（0 = 直线刀身）")]
        public float bladeBulge = 0f;

        [Header("刀身点 · 手动指定（留空则用自动生成）")]
        public Transform[] bladePoints;
        [Tooltip("用于检测移动距离的中心点，为空则用第一个刀身点")]
        public Transform trailCenter;

        [Header("材质")]
        public Material trailMaterial;

        [Header("颜色")]
        public Gradient trailGradient;

        [Header("时间参数")]
        public float timeInterval = 0.02f;
        public float lifetime = 0.14f;

        [Header("距离触发")]
        public float distanceThreshold = 0.06f;

        [Header("更新模式")]
        public 触发模式 triggerMode = 触发模式.时间;

        [Header("渲染")]
        public bool keepCurrentFrame = true;

        [Header("状态")]
        [SerializeField] private bool enabledState = true;

        [Header("编辑器")]
        public bool runInEditMode = false;

        // —— 内部模块 ——
        readonly 拖尾缓冲 buffer = new 拖尾缓冲();
        readonly 拖尾采样器 sampler = new 拖尾采样器();
        Mesh mesh;
        MeshFilter filter;
        MeshRenderer meshRenderer;
        Vector3[] currentPoints;
        float autoStopAt = -1f;

        // —— 生命周期 ——
        void OnEnable()
        {
            InitComponents();
            sampler.Reset();
            InitGradient();
            SyncSettings();
        }

        void OnDisable()
        {
            if (mesh != null) mesh.Clear();
        }

        void Update()
        {
            bool shouldRun = Application.isPlaying || (runInEditMode && !Application.isPlaying);
            if (!shouldRun)
            {
                if (mesh != null) mesh.Clear();
                return;
            }

            // PlayOnce 计时
            if (autoStopAt > 0f && GetCurrentTime() >= autoStopAt)
            {
                autoStopAt = -1f;
                enabledState = false;
            }

            if (!UpdateCurrentPoints())
            {
                if (mesh != null) mesh.Clear();
                return;
            }

            buffer.RemoveExpired(GetCurrentTime(), lifetime);

            if (enabledState)
            {
                Vector3 center = GetCenterPos();
                if (sampler.ShouldSample(GetCurrentTime(), center))
                    buffer.Add(currentPoints, GetCurrentTime());
            }

            BuildMesh();
        }

        // —— 核心流程 ——
        void BuildMesh()
        {
            if (mesh == null) return;
            var p = new 拖尾网格构建器.构建参数
            {
                lifetime = lifetime,
                currentTime = GetCurrentTime(),
                includeCurrentFrame = keepCurrentFrame,
                gradient = trailGradient
            };
            拖尾网格构建器.Build(mesh, buffer, currentPoints, transform.worldToLocalMatrix, p);
        }

        /// <summary>更新当前帧刀身点；返回 false 表示这一帧拿不到有效点。</summary>
        bool UpdateCurrentPoints()
        {
            // ① 手动模式
            if (bladePoints != null && bladePoints.Length >= 2)
            {
                if (currentPoints == null || currentPoints.Length != bladePoints.Length)
                    currentPoints = new Vector3[bladePoints.Length];

                for (int i = 0; i < bladePoints.Length; i++)
                {
                    if (bladePoints[i] == null) return false;
                    currentPoints[i] = bladePoints[i].position;
                }
                return true;
            }

            // ② 自动模式：刀根 → 刀尖 等分
            if (bladeRoot == null || bladeTip == null) return false;

            int count = Mathf.Max(2, bladeSegments);
            currentPoints = 刀身点生成器.EnsureBuffer(currentPoints, count);

            if (Mathf.Abs(bladeBulge) > 0.0001f)
            {
                Vector3 axis = bladeRoot.up;
                return 刀身点生成器.FillWithBulge(currentPoints, bladeRoot, bladeTip, count, axis, bladeBulge);
            }
            return 刀身点生成器.Fill(currentPoints, bladeRoot, bladeTip, count);
        }

        Vector3 GetCenterPos()
        {
            if (trailCenter != null) return trailCenter.position;
            if (currentPoints != null && currentPoints.Length > 0) return currentPoints[0];
            return transform.position;
        }

        void InitComponents()
        {
            filter = GetComponent<MeshFilter>();
            if (filter == null) filter = gameObject.AddComponent<MeshFilter>();

            meshRenderer = GetComponent<MeshRenderer>();
            if (meshRenderer == null) meshRenderer = gameObject.AddComponent<MeshRenderer>();

            if (mesh == null)
            {
                mesh = new Mesh { name = "刀光拖尾网格" };
                mesh.MarkDynamic();
            }
            filter.mesh = mesh;

            if (trailMaterial != null && meshRenderer.sharedMaterial != trailMaterial)
                meshRenderer.sharedMaterial = trailMaterial;

            // 刀光自己不该投射/接收阴影，也别被剔除掉
            meshRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            meshRenderer.receiveShadows = false;
        }

        void InitGradient()
        {
            if (trailGradient == null || trailGradient.colorKeys.Length == 0)
                trailGradient = 拖尾颜色.CreateDefaultGradient();
        }

        void SyncSettings()
        {
            sampler.mode = triggerMode;
            sampler.timeInterval = timeInterval;
            sampler.distanceThreshold = distanceThreshold;
        }

        float GetCurrentTime()
        {
            if (Application.isPlaying) return Time.time;
#if UNITY_EDITOR
            return (float)UnityEditor.EditorApplication.timeSinceStartup;
#else
            return Time.timeSinceLevelLoad;
#endif
        }

        // —— 可调用式 API（供武器/技能脚本调用） ——
        public void Play() { enabledState = true; autoStopAt = -1f; }

        public void Stop() { enabledState = false; }

        /// <summary>播一次：seconds 秒后自动停（适合"一刀一个刀光"）。</summary>
        public void PlayOnce(float seconds)
        {
            enabledState = true;
            autoStopAt = GetCurrentTime() + Mathf.Max(0.01f, seconds);
        }

        public void Clear()
        {
            buffer.Clear();
            if (mesh != null) mesh.Clear();
            sampler.Reset();
        }

        /// <summary>新一刀开始：先清空上一刀的残留，再开始采样。</summary>
        public void Restart()
        {
            Clear();
            Play();
        }

        public void SetTriggerMode(触发模式 m) { triggerMode = m; SyncSettings(); sampler.Reset(); }
        public void SetLifetime(float t) { lifetime = Mathf.Max(0.02f, t); }
        public void SetInterval(float i) { timeInterval = Mathf.Max(0.001f, i); }
        public void SetDistanceThreshold(float d) { distanceThreshold = Mathf.Max(0.005f, d); }
        public void SetKeepCurrentFrame(bool keep) { keepCurrentFrame = keep; }
        public void SetBladePoints(Transform[] pts) { bladePoints = pts; }
        public void SetBlade(Transform root, Transform tip, int segments)
        {
            bladeRoot = root; bladeTip = tip; bladeSegments = Mathf.Max(2, segments);
            bladePoints = null;
        }

        public void SetMaterial(Material m)
        {
            trailMaterial = m;
            if (meshRenderer == null) meshRenderer = GetComponent<MeshRenderer>();
            if (meshRenderer != null && m != null) meshRenderer.sharedMaterial = m;
        }

        public void SetGradient(Gradient g) { trailGradient = g; }
        public void SetColor(Color c) { 拖尾颜色.SetColor(GetComponent<MeshRenderer>() != null ? GetComponent<MeshRenderer>().sharedMaterial : null, c); }
        public void SetAlpha(float a) { 拖尾颜色.SetAlpha(GetComponent<MeshRenderer>() != null ? GetComponent<MeshRenderer>().sharedMaterial : null, a); }

        public bool IsEnabled { get { return enabledState; } }
    }
}
