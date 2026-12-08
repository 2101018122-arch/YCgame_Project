using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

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
    /// 伤害飘字系统（独立系统，只给敌人用）。
    ///
    /// ★ 2026-12-09 新增，并按制作人要求做成【完全独立的系统】：
    ///   自己创建 Canvas（排序比 HUD 高，盖在血条之上）、自己取字体、
    ///   自己管理对象池和生命周期 —— 不依赖 DuelHud，也不占用 HUD 的层级。
    ///   场景里就是一个 "DamageNumbers" 物体挂这个组件，DuelGame 持有引用直接调。
    ///
    /// 制作人要求的表现：
    ///   · 攻击判定那一下弹出来
    ///   · 白字黑描边
    ///   · 弹出来往上飘，0.7 秒淡出
    ///   · 按伤害数值定大小
    ///   · 按类型给颜色：普通白 / 拼刀灰（显示实际造成的伤害）/ 破防增益黄
    ///   · 每个数字生成位置随机偏移一点
    ///   · 半秒内砍出的伤害合成一个数往上滚
    ///
    /// 世界坐标 → 屏幕坐标 → Canvas 局部坐标，所以数字贴在敌人身上跟着镜头走。
    /// 合并不是简单相加：目标值变大后数字会从旧值"滚"到新值，看起来像计数跳动。
    /// </summary>
    public sealed class DamageNumbers : MonoBehaviour
    {
        // ---- 时间参数 ----
        const float LifeTime = 0.7f;        // 单个数字总存活
        const float FadeStart = 0.45f;      // 从这里开始淡出
        const float MergeWindow = 0.5f;     // 半秒内合并
        const float PopTime = 0.12f;        // 弹出缩放持续
        const float PopAmount = 0.35f;      // 弹出时额外放大 35%
        const float RiseDistance = 92f;     // 上飘距离（Canvas 单位）

        // ---- 颜色 ----
        static readonly Color ColorNormal = new Color(1f, 1f, 1f, 1f);
        static readonly Color ColorClash = new Color(0.74f, 0.76f, 0.80f, 1f);
        static readonly Color ColorExposed = new Color(1f, 0.86f, 0.22f, 1f);
        static readonly Color ColorOutline = new Color(0f, 0f, 0f, 1f);

        [Header("独立 Canvas 设置")]
        [Tooltip("画布排序：要高于 HUD（HUD 是 50），保证数字盖在血条上面")]
        public int canvasSortingOrder = 60;

        [Tooltip("参考分辨率，和 HUD 保持一致，避免缩放差异")]
        public Vector2 referenceResolution = new Vector2(1920f, 1080f);

        [Header("字体")]
        [Tooltip("留空则自动取 DuelFont（系统中文字体）")]
        public Font font;

        [Header("调试")]
        [Tooltip("寿命倍率：1 = 正常 0.7 秒。调大可放慢整个动画，用来观察/截图")]
        [Range(1f, 10f)] public float lifeScale = 1f;

        /// <summary>单个数字的实际存活时长（含寿命倍率）。</summary>
        float LifeSpan { get { return LifeTime * Mathf.Max(0.1f, lifeScale); } }
        float FadeAt { get { return FadeStart * Mathf.Max(0.1f, lifeScale); } }

        sealed class Label
        {
            public RectTransform rect;
            public Text text;
            public CanvasGroup group;
            public Outline outline;
            public float age;
            public float lastMergeTime;
            public float shownValue;      // 用于滚动显示
            public int target;            // 合并后的总伤害
            public DamageKind kind;
            public Vector2 basePos;       // 起点（Canvas 局部坐标）
            public float baseSize;
            public bool active;
        }

        readonly List<Label> labels = new List<Label>();

        RectTransform container;   // 覆盖整个 Canvas
        Canvas canvas;
        Camera cam;

        /// <summary>没有相机时给个提示，方便排查（只在第一次 Spawn 时打印）。</summary>
        bool warnedNoCamera;

        void Awake()
        {
            BuildOwnCanvas();
        }

        /// <summary>创建自己的 Canvas（独立于 HUD）。</summary>
        void BuildOwnCanvas()
        {
            if (font == null) font = DuelFont.Get();
            if (cam == null) cam = Camera.main;

            GameObject canvasObject = new GameObject("DamageNumbers_Canvas");
            canvasObject.transform.SetParent(transform, false);

            canvas = canvasObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = canvasSortingOrder;

            CanvasScaler scaler = canvasObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = referenceResolution;
            scaler.matchWidthOrHeight = 0.5f;

            // 不接 GraphicRaycaster：飘字不需要点击，省一层开销

            GameObject layer = new GameObject("Layer", typeof(RectTransform));
            layer.transform.SetParent(canvasObject.transform, false);
            container = (RectTransform)layer.transform;
            container.anchorMin = Vector2.zero;
            container.anchorMax = Vector2.one;
            container.offsetMin = Vector2.zero;
            container.offsetMax = Vector2.zero;
            container.pivot = new Vector2(0.5f, 0.5f);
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
                    Debug.LogWarning("[DamageNumbers] 找不到相机，无法把世界坐标转成屏幕坐标");
                }
                return;
            }
            if (font == null || container == null) return;

            Vector3 screen = cam.WorldToScreenPoint(worldPos);
            if (screen.z < 0f) return;   // 在相机背后

            Vector2 local;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    container, new Vector2(screen.x, screen.y), null, out local))
                return;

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
                // 数字变大 → 尺寸跟着长大
                merge.baseSize = SizeFor(merge.target);
                merge.text.fontSize = Mathf.RoundToInt(merge.baseSize);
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
            label.text.fontSize = Mathf.RoundToInt(label.baseSize);
            label.text.text = "0";
            label.text.color = ColorFor(kind);
            label.group.alpha = 1f;

            // 每个数字生成位置随机偏移一点，避免连击时完全重叠
            label.basePos = local + new Vector2(
                Random.Range(-38f, 38f),
                Random.Range(-14f, 22f));

            label.rect.anchoredPosition = label.basePos;
            label.rect.localScale = Vector3.one;
            label.rect.gameObject.SetActive(true);
        }

        float SizeFor(int damage)
        {
            // 按伤害定大小：基础 30，每点伤害 +2.2，上限 110
            return Mathf.Clamp(30f + damage * 2.2f, 30f, 110f);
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

        Label GetFreeLabel()
        {
            for (int i = 0; i < labels.Count; i++)
                if (!labels[i].active) return labels[i];

            Label label = CreateLabel();
            labels.Add(label);
            return label;
        }

        Label CreateLabel()
        {
            GameObject go = new GameObject("DamageNumber", typeof(RectTransform));
            go.transform.SetParent(container, false);

            RectTransform rect = (RectTransform)go.transform;
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(320f, 140f);

            Text text = go.AddComponent<Text>();
            text.font = font;
            text.fontSize = 40;
            text.alignment = TextAnchor.MiddleCenter;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.raycastTarget = false;
            text.supportRichText = false;

            // 黑描边：字号最大到 110，描边太细就看不出轮廓，这里给足厚度
            Outline outline = go.AddComponent<Outline>();
            outline.effectColor = ColorOutline;
            outline.effectDistance = new Vector2(3.6f, -3.6f);
            outline.useGraphicAlpha = true;

            CanvasGroup group = go.AddComponent<CanvasGroup>();
            group.blocksRaycasts = false;
            group.interactable = false;

            go.SetActive(false);

            return new Label
            {
                rect = rect,
                text = text,
                group = group,
                outline = outline,
                active = false
            };
        }

        void Update()
        {
            if (container == null) return;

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
                if (l.text.text != s) l.text.text = s;

                // ---- 上飘（缓出）----
                float t01 = Mathf.Clamp01(l.age / LifeSpan);
                float rise = 1f - (1f - t01) * (1f - t01);
                l.rect.anchoredPosition = l.basePos + new Vector2(0f, RiseDistance * rise);

                // ---- 弹出缩放 ----
                float pop = 1f;
                if (l.age < PopTime)
                {
                    float k = l.age / PopTime;
                    pop = 1f + PopAmount * Mathf.Sin(k * Mathf.PI);
                }
                l.rect.localScale = new Vector3(pop, pop, 1f);

                // ---- 淡出 / 回收 ----
                if (l.age >= LifeSpan)
                {
                    l.active = false;
                    l.rect.gameObject.SetActive(false);
                    continue;
                }
                if (l.age > FadeAt)
                {
                    float k = (l.age - FadeAt) / Mathf.Max(0.0001f, LifeSpan - FadeAt);
                    l.group.alpha = 1f - Mathf.Clamp01(k);
                }
                else
                {
                    l.group.alpha = 1f;
                }
            }
        }

        /// <summary>清掉所有飘字（重开一局）。</summary>
        public void ClearAll()
        {
            for (int i = 0; i < labels.Count; i++)
            {
                labels[i].active = false;
                if (labels[i].rect != null) labels[i].rect.gameObject.SetActive(false);
            }
        }
    }
}
