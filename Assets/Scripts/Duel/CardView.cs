using UnityEngine;

namespace Duel
{
    /// <summary>
    /// 一张 3D 实体牌：牌框（按类型上色）+ 深色牌面 + 四段文字（用系统动态字体，支持中文）。
    /// </summary>
    public sealed class CardView : MonoBehaviour
    {
        public Renderer frameRenderer;
        public Renderer faceRenderer;
        public TextMesh nameText;
        public TextMesh valueText;
        public TextMesh hintText;
        public TextMesh costText;
        public BoxCollider hitBox;
        public Rigidbody body;

        Vector3 pendingVelocity;
        Vector3 pendingAngularVelocity;
        bool hasPendingLaunch;

        Material frameMaterial;

        /// <summary>
        /// 创建卡牌用的不透明材质。
        /// ★ 2026-12-08：工程已切到 URP。原来这里写死 Shader.Find("Standard")，
        ///   Standard 在 URP 下渲染出来就是粉红（没有可用的 URP Pass）。
        ///   优先取 URP/Lit，取不到再回退 Standard（保 Built-in 兼容）。
        /// </summary>
        public static Material CreateOpaqueMaterial()
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Lit");
            if (sh == null) sh = Shader.Find("Standard");
            return new Material(sh);
        }

        /// <summary>设底色：URP/Lit 用 _BaseColor，Standard 用 _Color，两个都试。</summary>
        public static void SetBaseColor(Material m, Color c)
        {
            if (m == null) return;
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            if (m.HasProperty("_Color")) m.SetColor("_Color", c);
        }

        /// <summary>设光滑度：URP/Lit 用 _Smoothness，Standard 用 _Glossiness。</summary>
        public static void SetSmoothness(Material m, float v)
        {
            if (m == null) return;
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", v);
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", v);
        }

        public static CardView Create(Transform parent, Font font, string objectName, Material faceMaterial)
        {
            GameObject root = new GameObject(objectName);
            root.transform.SetParent(parent, false);

            CardView view = root.AddComponent<CardView>();

            // 牌框
            GameObject frame = Primitive(PrimitiveType.Cube, root.transform, "Frame",
                new Vector3(0f, 0f, 0f), new Vector3(0.30f, 0.42f, 0.012f));
            view.frameRenderer = frame.GetComponent<Renderer>();
            view.frameMaterial = CreateOpaqueMaterial();
            view.frameRenderer.sharedMaterial = view.frameMaterial;

            // 牌面
            GameObject face = Primitive(PrimitiveType.Cube, root.transform, "Face",
                new Vector3(0f, 0f, -0.0025f), new Vector3(0.268f, 0.388f, 0.008f));
            view.faceRenderer = face.GetComponent<Renderer>();
            view.faceRenderer.sharedMaterial = faceMaterial;

            // 顶部高光条
            GameObject strip = Primitive(PrimitiveType.Cube, root.transform, "Strip",
                new Vector3(0f, 0.158f, -0.004f), new Vector3(0.252f, 0.012f, 0.006f));
            strip.GetComponent<Renderer>().sharedMaterial = faceMaterial;

            view.nameText = MakeText(root.transform, "Name", font, new Vector3(0f, 0.132f, -0.006f),
                new Color(0.95f, 0.96f, 1f), TextAnchor.MiddleCenter);
            view.valueText = MakeText(root.transform, "Value", font, new Vector3(0f, -0.008f, -0.006f),
                new Color(1f, 1f, 1f), TextAnchor.MiddleCenter);
            view.hintText = MakeText(root.transform, "Hint", font, new Vector3(0f, -0.150f, -0.006f),
                new Color(0.72f, 0.76f, 0.86f), TextAnchor.MiddleCenter);
            view.costText = MakeText(root.transform, "Cost", font, new Vector3(-0.104f, 0.168f, -0.006f),
                new Color(1f, 0.86f, 0.45f), TextAnchor.MiddleCenter);

            // 物理：飞行时用真实刚体，手牌状态是 kinematic（不动）
            view.hitBox = root.AddComponent<BoxCollider>();
            view.hitBox.size = new Vector3(0.30f, 0.42f, 0.02f);
            view.hitBox.enabled = false;

            view.body = root.AddComponent<Rigidbody>();
            view.body.mass = 0.05f;
            view.body.drag = 0.05f;
            view.body.angularDrag = 0f;
            view.body.useGravity = true;
            view.body.isKinematic = true;
            view.body.interpolation = RigidbodyInterpolation.Interpolate;
            view.body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            // ★ 关键：Unity 默认 maxAngularVelocity = 7 rad/s，
            //   高速自旋（6 圈/0.6 秒 ≈ 60 rad/s）会被压到 7，看起来只转一圈。
            view.body.maxAngularVelocity = 200f;
            // 旋转不让物理管（改由代码精确驱动），否则物理会覆盖 transform 的旋转
            view.body.constraints = RigidbodyConstraints.FreezeRotation;

            return view;
        }

        /// <summary>换成飞行状态：开碰撞、开物理。</summary>
        public void BeginPhysics(PhysicMaterial physicsMaterial)
        {
            if (hitBox != null)
            {
                if (physicsMaterial != null) hitBox.material = physicsMaterial;
                hitBox.enabled = true;
            }
            if (body != null)
            {
                body.isKinematic = false;
                body.WakeUp();
            }
        }

        /// <summary>出手：速度要等到下一个物理步才设得进去，
        /// 否则 Unity 会报 "Setting velocity of a kinematic body is not supported"。</summary>
        public void Launch(Vector3 velocity, Vector3 angularVelocity)
        {
            pendingVelocity = velocity;
            pendingAngularVelocity = angularVelocity;
            hasPendingLaunch = true;
        }

        void FixedUpdate()
        {
            if (!hasPendingLaunch) return;

            // 刚体可能还没从 kinematic 切换到 dynamic，保留请求等下一个物理步
            if (body == null || body.isKinematic) return;

            hasPendingLaunch = false;
            body.velocity = pendingVelocity;
            body.angularVelocity = pendingAngularVelocity;
        }

        /// <summary>落定后冻结，保持躺在地上的样子。</summary>
        public void FreezePhysics()
        {
            if (body == null || body.isKinematic) return;   // 已经是 kinematic 就别再赋值（会报警告）

            body.velocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            body.isKinematic = true;
        }

        /// <summary>回到手牌状态：关碰撞、关物理。</summary>
        public void EndPhysics()
        {
            FreezePhysics();
            if (hitBox != null) hitBox.enabled = false;
        }

        static GameObject Primitive(PrimitiveType type, Transform parent, string objectName,
            Vector3 localPosition, Vector3 localScale)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = objectName;
            Collider collider = go.GetComponent<Collider>();
            if (collider != null) Destroy(collider);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPosition;
            go.transform.localScale = localScale;
            return go;
        }

        static TextMesh MakeText(Transform parent, string objectName, Font font, Vector3 localPosition,
            Color color, TextAnchor anchor)
        {
            GameObject go = new GameObject(objectName);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPosition;

            TextMesh text = go.AddComponent<TextMesh>();
            text.font = font;
            text.fontSize = 64;
            text.characterSize = 0.0022f;
            text.anchor = anchor;
            text.alignment = TextAlignment.Center;
            text.color = color;
            text.richText = false;

            MeshRenderer renderer = go.GetComponent<MeshRenderer>();
            if (font != null) renderer.sharedMaterial = font.material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;

            return text;
        }

        /// <summary>第二、三张牌只露出牌边，文字会互相叠在一起，所以直接关掉。
        /// 注意：只关渲染器，不关 GameObject —— 关掉对象会让包围盒失效，
        /// 字号计算会量错（表现为升牌时字突然变大）。</summary>
        public void SetTextVisible(bool visible)
        {
            SetTextRenderer(nameText, visible);
            SetTextRenderer(valueText, visible);
            SetTextRenderer(hintText, visible);
            SetTextRenderer(costText, visible);

            // ★ 文字重新可见时重新自适应一次：渲染器关闭期间量不到真实高度，
            //   必须等可见后补算，否则这张牌升到最上面时会用错误的字号显示。
            if (visible)
            {
                fitPending = true;
                fitPassCount = 0;
            }
        }

        static void SetTextRenderer(TextMesh text, bool visible)
        {
            if (text == null) return;

            Renderer renderer = text.GetComponent<Renderer>();
            if (renderer != null) renderer.enabled = visible;
            else text.gameObject.SetActive(visible);
        }

        public void SetCard(CardDef card)
        {
            if (card == null) return;

            SetBaseColor(frameMaterial, card.Color);
            SetSmoothness(frameMaterial, 0.35f);
            frameMaterial.EnableKeyword("_EMISSION");
            frameMaterial.SetColor("_EmissionColor", card.Color * 0.35f);

            nameText.text = card.Name;
            hintText.text = card.Hint;
            costText.text = card.Cost.ToString();

            switch (card.Kind)
            {
                case CardKind.Attack:
                    valueText.text = card.Damage.ToString();
                    valueText.color = new Color(1f, 0.82f, 0.78f);
                    break;
                case CardKind.Guard:
                    valueText.text = "";
                    break;
                default:
                    valueText.text = "";
                    break;
            }

            fitPending = true;
            fitPassCount = 0;
        }

        // 字号自适应：TextMesh 改完 characterSize / text 后网格要下一帧才重建，
        // 所以不能在同一帧里量两次（会来回放大）。放在 LateUpdate 里分几帧收敛。
        // 数值是按"世界高度"给的目标，已按美术认可的字号校正过。
        const float NameHeight = 0.023f;
        const float ValueHeight = 0.044f;
        const float HintHeight = 0.0126f;
        const float CostHeight = 0.0185f;

        // ★ 收敛判定：误差 <2% 就算到位；最多跑 10 帧兜底（原来固定 3 帧，
        //   卡牌连续 SetCard 时会在收敛途中被强行结束，字号停在错误的 77%）。
        const float FitTolerance = 0.02f;
        const int MaxFitPasses = 10;

        bool fitPending;
        int fitPassCount;

        void LateUpdate()
        {
            if (!fitPending) return;

            fitPassCount++;
            bool done = true;
            done &= FitPass(nameText, NameHeight);
            done &= FitPass(valueText, ValueHeight);
            done &= FitPass(hintText, HintHeight);
            done &= FitPass(costText, CostHeight);

            if (done || fitPassCount >= MaxFitPasses) fitPending = false;
        }

        /// <summary>返回 true 表示这一项已经到位（或无需调整）。</summary>
        static bool FitPass(TextMesh text, float targetHeight)
        {
            if (text == null) return true;
            // 空文字没有意义：此时包围盒可能还是上一张卡的残留
            if (string.IsNullOrEmpty(text.text)) return true;

            // ★ 渲染器关闭时绝对不能调字号：
            //   TextMesh 在渲染器关闭时不会重建网格，拿不到真实高度。
            //   等文字重新可见时由 SetTextVisible 重新触发一次自适应。
            Renderer renderer = text.GetComponent<Renderer>();
            if (renderer == null || !renderer.enabled) return true;

            // ★ 用【本地】包围盒 + 卡牌落地缩放来算，完全不看当前世界缩放。
            //   否则升牌动画途中（卡牌正在被插值缩放）量到的是中间值，
            //   落到 0.74 之后文字就会偏大/偏小。
            float localHeight = renderer.localBounds.size.y;
            if (localHeight <= 0.00001f) return true;   // 网格还没生成，下帧再看

            float localTarget = targetHeight / Mathf.Max(0.0001f, CardHandView.CurrentScale);
            float ratio = localTarget / localHeight;
            if (Mathf.Abs(ratio - 1f) <= FitTolerance) return true;

            text.characterSize = Mathf.Clamp(text.characterSize * ratio, 0.0005f, 0.2f);
            return false;
        }
    }
}
