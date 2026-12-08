using System.Collections.Generic;
using UnityEngine;

namespace Duel
{
    /// <summary>伤害数字的类型（决定颜色）。</summary>
    public enum DamageKind
    {
        Normal,   // 普通命中 —— 白色
        Clash,    // 拼刀差额 —— 灰色
        Exposed   // 敌人破防状态下挨打（有增益）—— 黄色
    }

    /// <summary>
    /// 伤害飘字系统（独立系统，只给敌人用）—— 世界空间版。
    ///
    /// ★ 2026-12-09 新增，随后按制作人要求改成【世界空间贴片】形态：
    ///   "在镜头里出现太违和了，去掉描边，让文字在敌人身边出现，类似贴图。"
    ///   · 用 TextMesh 直接生成在场景里（不是 Screen Space Canvas），
    ///     所以它跟敌人一样受透视影响，看起来是"场景里的一块字"而不是 HUD。
    ///   · 去掉黑描边（纯色字形 + alpha 淡出）。
    ///   · 每帧朝相机 billboard，保证始终正对镜头可读。
    ///
    /// 其余表现保持原需求：
    ///   · 判定那一刻弹出、往上飘、0.7 秒淡出
    ///   · 按伤害数值定大小
    ///   · 普通白 / 拼刀灰 / 破防增益黄
    ///   · 每个数字位置随机偏移
    ///   · 半秒内砍出的伤害合成一个数往上滚
    ///
    /// 场景里就是一个 "DamageNumbers" 物体挂这个组件，DuelGame 持有引用直接调。
    /// </summary>
    public sealed class DamageNumbers : MonoBehaviour
    {
        // ---- 时间参数 ----
        const float LifeTime = 0.7f;        // 单个数字总存活
        const float FadeStart = 0.45f;      // 从这里开始淡出
        const float MergeWindow = 0.5f;     // 半秒内合并
        const float PopTime = 0.12f;        // 弹出缩放持续
        const float PopAmount = 0.35f;      // 弹出时额外放大 35%

        // ---- 世界空间尺寸 ----
        // TextMesh 的 characterSize 直接对应世界单位下的字高（约）。
        const float CharacterSizePerUnit = 0.0011f;   // 字号 1 → 0.0011 世界单位
        const float RiseDistance = 0.55f;             // 上飘距离（米）

        // ---- 颜色（无描边，纯色）----
        static readonly Color ColorNormal = new Color(1f, 1f, 1f, 1f);
        static readonly Color ColorClash = new Color(0.78f, 0.80f, 0.84f, 1f);
        static readonly Color ColorExposed = new Color(1f, 0.86f, 0.22f, 1f);

        [Header("字体")]
        [Tooltip("留空则自动取 DuelFont（系统中文字体，数字够用）")]
        public Font font;

        [Header("排版")]
        [Tooltip("字的世界大小倍率。整体觉得字太大/太小就调这个")]
        // 2026-12-09 制作人反馈"字太大了"：1.0 → 0.95 → 0.50
        public float worldScale = 0.50f;

        [Tooltip("把飘字往【敌人后方】推多远（米，沿相机→命中点的水平方向）。0 = 贴在命中点")]
        // 2026-12-09 制作人："字离远一点，出现在敌人后"
        // 往远离相机的方向推，配合深度测试，敌人身体会挡住字的一部分，
        // 视觉上就是"字在敌人背后"，不会糊在脸上。
        public float distanceBehind = 1.0f;

        [Tooltip("每次生成时水平方向的随机偏移范围（米）")]
        public float spawnJitterX = 0.42f;

        [Tooltip("每次生成时垂直方向的随机偏移范围（米）")]
        public float spawnJitterY = 0.18f;

        [Tooltip("同时存在的飘字上限（超过就回收最旧的那个）")]
        public int maxLabels = 12;

        [Tooltip("让文字始终正对相机（关掉就固定朝向）")]
        public bool billboard = true;

        [Header("调试")]
        [Tooltip("寿命倍率：1 = 正常 0.7 秒。调大可放慢整个动画，用来观察/截图")]
        [Range(1f, 20f)] public float lifeScale = 1f;

        /// <summary>单个数字的实际存活时长（含寿命倍率）。</summary>
        float LifeSpan { get { return LifeTime * Mathf.Max(0.1f, lifeScale); } }
        float FadeAt { get { return FadeStart * Mathf.Max(0.1f, lifeScale); } }

        sealed class Label
        {
            public Transform tr;
            public TextMesh mesh;
            public float age;
            public float lastMergeTime;
            public float shownValue;      // 用于滚动显示
            public int target;            // 合并后的总伤害
            public DamageKind kind;
            public Vector3 basePos;       // 起点（世界坐标）
            public float baseSize;        // 字号
            public bool active;
        }

        readonly List<Label> labels = new List<Label>();

        Camera cam;
        bool warnedNoCamera;

        void Awake()
        {
            if (font == null) font = DuelFont.Get();
            if (cam == null) cam = Camera.main;
        }

        /// <summary>
        /// 弹一个伤害数字（或合并进已有的）。
        /// worldPos：命中位置（世界坐标）。amount：本次伤害。kind：决定颜色。
        /// </summary>
        public void Spawn(Vector3 worldPos, int amount, DamageKind kind)
        {
            if (cam == null) cam = Camera.main;
            if (cam == null)
            {
                if (!warnedNoCamera)
                {
                    warnedNoCamera = true;
                    Debug.LogWarning("[DamageNumbers] 找不到相机，无法做 billboard");
                }
            }
            if (font == null) return;

            float now = Time.unscaledTime;

            // ---- 合并：半秒内、同类型的数字合成一个 ----
            Label merge = null;
            for (int i = 0; i < labels.Count; i++)
            {
                Label l = labels[i];
                if (!l.active || l.kind != kind) continue;
                if (now - l.lastMergeTime > MergeWindow) continue;
                merge = l;
                break;
            }

            if (merge != null)
            {
                merge.target += Mathf.Max(1, amount);
                merge.lastMergeTime = now;
                // 把寿命往回拨一点，让合并后的数字不会马上消失
                merge.age = Mathf.Min(merge.age, FadeStart * 0.5f);
                // 数字变大 → 字号跟着长大
                merge.baseSize = SizeFor(merge.target);
                ApplyCharacterSize(merge);
                return;
            }

            Label label = GetFreeLabel();
            label.active = true;
            label.age = 0f;
            label.lastMergeTime = now;
            label.target = Mathf.Max(1, amount);
            label.shownValue = 0f;
            label.kind = kind;
            label.baseSize = SizeFor(label.target);
            label.mesh.text = "0";
            label.mesh.color = ColorFor(kind);

            // 位置：命中点 → 沿"远离相机"的方向推到敌人后方
            // ★ 只用水平分量：否则从上方看会把字推到天上/地里
            Vector3 spawnPos = worldPos;
            if (cam != null && distanceBehind > 0.0001f)
            {
                Vector3 away = worldPos - cam.transform.position;
                away.y = 0f;
                if (away.sqrMagnitude > 0.0001f) away.Normalize();
                else away = cam.transform.forward;
                spawnPos += away * distanceBehind;
            }

            // 再叠加随机偏移（世界单位），像贴在敌人身边
            label.basePos = spawnPos + new Vector3(
                Random.Range(-spawnJitterX, spawnJitterX),
                Random.Range(-spawnJitterY, spawnJitterY),
                0f);

            label.tr.position = label.basePos;
            ApplyCharacterSize(label);
            FaceCamera(label);
            label.tr.gameObject.SetActive(true);
        }

        float SizeFor(int damage)
        {
            // 按伤害定大小：基础 30，每点伤害 +2.2，上限 130
            return Mathf.Clamp(30f + damage * 2.2f, 30f, 130f);
        }

        static Color ColorFor(DamageKind kind)
        {
            switch (kind)
            {
                case DamageKind.Clash: return ColorClash;
                case DamageKind.Exposed: return ColorExposed;
                default: return ColorNormal;
            }
        }

        void ApplyCharacterSize(Label label)
        {
            float charSize = label.baseSize * CharacterSizePerUnit * Mathf.Max(0.05f, worldScale);
            label.mesh.characterSize = charSize;
            label.mesh.fontSize = 64;   // 纹理分辨率，越大越清晰（世界尺寸由 characterSize 决定）
        }

        void FaceCamera(Label label)
        {
            if (!billboard || cam == null) return;
            label.tr.rotation = cam.transform.rotation;
        }

        Label GetFreeLabel()
        {
            for (int i = 0; i < labels.Count; i++)
                if (!labels[i].active) return labels[i];

            // ★ 同时在场上限：达到 maxLabels 就回收最旧的那个，
            //   保证新伤害永远看得见，也不会无限堆积。
            int cap = Mathf.Max(1, maxLabels);
            if (labels.Count >= cap)
            {
                Label oldest = null;
                for (int i = 0; i < labels.Count; i++)
                {
                    Label l = labels[i];
                    if (!l.active) return l;
                    if (oldest == null || l.age > oldest.age) oldest = l;
                }
                if (oldest != null)
                {
                    oldest.active = false;
                    oldest.tr.gameObject.SetActive(false);
                    return oldest;
                }
            }

            Label label = CreateLabel();
            labels.Add(label);
            return label;
        }

        Label CreateLabel()
        {
            GameObject go = new GameObject("DamageNumber");
            go.transform.SetParent(transform, false);

            TextMesh mesh = go.AddComponent<TextMesh>();
            mesh.font = font;
            mesh.fontSize = 64;
            mesh.anchor = TextAnchor.MiddleCenter;
            mesh.alignment = TextAlignment.Center;
            mesh.color = ColorNormal;
            mesh.richText = false;

            // TextMesh 需要 MeshRenderer 上的材质来显示字形。
            // 用字体自带的 "GUI/Text Shader" 材质（支持透明度），
            // 并且【不加 Outline】—— 制作人要求去掉描边。
            MeshRenderer mr = go.GetComponent<MeshRenderer>();
            if (mr == null) mr = go.AddComponent<MeshRenderer>();
            if (font != null && font.material != null)
                mr.sharedMaterial = font.material;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            mr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;

            go.SetActive(false);

            return new Label
            {
                tr = go.transform,
                mesh = mesh,
                active = false
            };
        }

        void Update()
        {
            float dt = Time.unscaledDeltaTime;

            for (int i = 0; i < labels.Count; i++)
            {
                Label l = labels[i];
                if (!l.active) continue;

                l.age += dt;

                // ---- 数字滚动：从当前显示值追向目标值 ----
                if (!Mathf.Approximately(l.shownValue, l.target))
                {
                    float k = 1f - Mathf.Exp(-22f * dt);
                    l.shownValue = Mathf.Lerp(l.shownValue, l.target, k);
                    if (Mathf.Abs(l.target - l.shownValue) < 0.5f) l.shownValue = l.target;
                }
                int shown = Mathf.RoundToInt(l.shownValue);
                string s = shown.ToString();
                if (l.mesh.text != s) l.mesh.text = s;

                // ---- 上飘（缓出，世界空间向上）----
                float t01 = Mathf.Clamp01(l.age / LifeSpan);
                float rise = 1f - (1f - t01) * (1f - t01);
                l.tr.position = l.basePos + Vector3.up * (RiseDistance * rise);

                // ---- 弹出缩放 ----
                float pop = 1f;
                if (l.age < PopTime)
                {
                    float k = l.age / PopTime;
                    pop = 1f + PopAmount * Mathf.Sin(k * Mathf.PI);
                }
                l.tr.localScale = new Vector3(pop, pop, pop);

                // ---- 淡出 / 回收（改 alpha，不碰 RGB）----
                if (l.age >= LifeSpan)
                {
                    l.active = false;
                    l.tr.gameObject.SetActive(false);
                    continue;
                }

                float alpha = 1f;
                if (l.age > FadeAt)
                {
                    float k = (l.age - FadeAt) / Mathf.Max(0.0001f, LifeSpan - FadeAt);
                    alpha = 1f - Mathf.Clamp01(k);
                }
                Color c = ColorFor(l.kind);
                c.a = alpha;
                l.mesh.color = c;

                // ---- 始终正对相机 ----
                FaceCamera(l);
            }
        }

        /// <summary>清掉所有飘字（重开一局）。</summary>
        public void ClearAll()
        {
            for (int i = 0; i < labels.Count; i++)
            {
                labels[i].active = false;
                if (labels[i].tr != null) labels[i].tr.gameObject.SetActive(false);
            }
        }
    }
}
