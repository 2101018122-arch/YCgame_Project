using UnityEngine;
using UnityEngine.UI;

namespace Duel
{
    /// <summary>
    /// HUD：血条、体力条、敌人血条、横幅提示、受击红晕、白闪、结算面板。全部 uGUI 代码创建。
    /// 中文用系统动态字体（制作人确认：先用系统字体跑）。
    /// </summary>
    public sealed class DuelHud : MonoBehaviour
    {
        public DuelGame game;
        public Font font;

        Text playerHpText;
        Text staminaText;
        Text enemyText;
        Text bannerText;
        Text hintText;
        Text resultTitle;
        Text resultSub;

        RectTransform playerHpFill;
        RectTransform staminaFill;
        RectTransform enemyHpFill;

        Image whiteFlash;
        Image hurtVignette;
        GameObject resultRoot;

        float hurtTimer;

        public void Refresh()
        {
            UpdateBars();
        }

        public void FlashPlayerHurt()
        {
            hurtTimer = 1f;
        }

        void Awake()
        {
            if (font == null) font = DuelFont.Get();
            BuildCanvas();
        }

        void Update()
        {
            if (game == null) return;

            UpdateBars();

            if (bannerText != null)
            {
                bannerText.text = game.BannerText ?? string.Empty;
                Color c = bannerText.color;
                c.a = game.BannerAlpha;
                bannerText.color = c;
            }

            if (whiteFlash != null)
            {
                whiteFlash.color = new Color(1f, 1f, 1f, Mathf.Clamp01(game.WhiteFlash) * 0.42f);
            }

            hurtTimer = Mathf.MoveTowards(hurtTimer, 0f, Time.deltaTime * 3.2f);
            if (hurtVignette != null)
            {
                hurtVignette.color = new Color(0.75f, 0.04f, 0.06f, hurtTimer * 0.16f);
            }

            if (resultRoot != null)
            {
                bool show = game.Phase != RunPhase.Fight;
                if (resultRoot.activeSelf != show) resultRoot.SetActive(show);

                if (show)
                {
                    bool win = game.Phase == RunPhase.Win;
                    resultTitle.text = win ? "击破" : "倒下";
                    resultTitle.color = win ? new Color(1f, 0.85f, 0.4f) : new Color(1f, 0.4f, 0.4f);
                    resultSub.text = "按 R 重开";
                }
            }
        }

        void UpdateBars()
        {
            if (game == null) return;

            float hpRatio = game.PlayerHpMax > 0 ? (float)game.PlayerHp / game.PlayerHpMax : 0f;
            float enemyRatio = game.EnemyHpMax > 0 ? (float)game.EnemyHp / game.EnemyHpMax : 0f;
            float staminaRatio = game.StaminaMax > 0 ? Mathf.Clamp01(game.StaminaValue / game.StaminaMax) : 0f;

            SetFill(playerHpFill, hpRatio);
            SetFill(enemyHpFill, enemyRatio);
            SetFill(staminaFill, staminaRatio);

            if (playerHpText != null) playerHpText.text = "生命  " + game.PlayerHp + " / " + game.PlayerHpMax;
            if (staminaText != null) staminaText.text = "体力  " + Mathf.FloorToInt(game.StaminaValue) + " / " + game.StaminaMax;
            if (enemyText != null) enemyText.text = DuelData.EnemyName + "   " + game.EnemyHp + " / " + game.EnemyHpMax;
        }

        void SetFill(RectTransform fill, float ratio)
        {
            if (fill == null) return;
            Vector2 max = fill.anchorMax;
            max.x = Mathf.Clamp01(ratio);
            fill.anchorMax = max;
        }

        // ---------------- 构建 ----------------
        void BuildCanvas()
        {
            GameObject canvasObject = new GameObject("Duel_HUD_Canvas");
            canvasObject.transform.SetParent(transform, false);

            Canvas canvas = canvasObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 50;

            CanvasScaler scaler = canvasObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            canvasObject.AddComponent<GraphicRaycaster>();

            Transform root = canvasObject.transform;

            // 白闪（全屏）
            whiteFlash = FullScreenImage(root, "WhiteFlash", new Color(1f, 1f, 1f, 0f));

            // 受击红晕
            hurtVignette = FullScreenImage(root, "HurtVignette", new Color(0.8f, 0.05f, 0.08f, 0f));

            // 玩家血条
            playerHpText = Label(root, "PlayerHpText", new Vector2(0f, 1f), new Vector2(40f, -34f),
                new Vector2(480f, 26f), 20, new Color(0.92f, 0.94f, 1f), TextAnchor.LowerLeft);
            Bar(root, "PlayerHpBg", new Vector2(0f, 1f), new Vector2(40f, -58f), new Vector2(480f, 22f),
                new Color(0.10f, 0.12f, 0.18f, 0.85f), out playerHpFill, new Color(0.86f, 0.28f, 0.30f));

            // 体力条
            staminaText = Label(root, "StaminaText", new Vector2(0f, 1f), new Vector2(40f, -92f),
                new Vector2(480f, 22f), 17, new Color(0.72f, 0.86f, 0.95f), TextAnchor.LowerLeft);
            Bar(root, "StaminaBg", new Vector2(0f, 1f), new Vector2(40f, -114f), new Vector2(480f, 14f),
                new Color(0.10f, 0.12f, 0.18f, 0.85f), out staminaFill, new Color(0.35f, 0.78f, 0.68f));

            // 敌人血条
            enemyText = Label(root, "EnemyText", new Vector2(1f, 1f), new Vector2(-40f, -34f),
                new Vector2(560f, 26f), 20, new Color(0.95f, 0.85f, 0.85f), TextAnchor.LowerRight);
            Bar(root, "EnemyHpBg", new Vector2(1f, 1f), new Vector2(-40f, -58f), new Vector2(560f, 22f),
                new Color(0.10f, 0.12f, 0.18f, 0.85f), out enemyHpFill, new Color(0.86f, 0.42f, 0.34f));

            // 横幅
            bannerText = Label(root, "Banner", new Vector2(0.5f, 0.5f), new Vector2(0f, 150f),
                new Vector2(900f, 90f), 46, new Color(1f, 0.86f, 0.45f), TextAnchor.MiddleCenter);

            // 按键提示
            hintText = Label(root, "Hint", new Vector2(0f, 0f), new Vector2(40f, 34f),
                new Vector2(760f, 30f), 20, new Color(0.75f, 0.78f, 0.88f), TextAnchor.MiddleLeft);
            hintText.text = "A 向左   ·   D 向右   ·   R 重开";

            // 结算
            BuildResult(root);
        }

        void BuildResult(Transform root)
        {
            resultRoot = new GameObject("Result", typeof(RectTransform));
            RectTransform rect = (RectTransform)resultRoot.transform;
            rect.SetParent(root, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;

            Image dim = resultRoot.AddComponent<Image>();
            dim.color = new Color(0.02f, 0.03f, 0.06f, 0.55f);
            dim.raycastTarget = false;

            resultTitle = Label(resultRoot.transform, "ResultTitle", new Vector2(0.5f, 0.5f),
                new Vector2(0f, 40f), new Vector2(800f, 120f), 80, new Color(1f, 0.85f, 0.4f), TextAnchor.MiddleCenter);
            resultSub = Label(resultRoot.transform, "ResultSub", new Vector2(0.5f, 0.5f),
                new Vector2(0f, -60f), new Vector2(800f, 40f), 26, new Color(0.8f, 0.84f, 0.92f), TextAnchor.MiddleCenter);

            resultRoot.SetActive(false);
        }

        Image FullScreenImage(Transform root, string name, Color color)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(root, false);

            RectTransform rect = (RectTransform)go.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;

            Image image = go.GetComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        Text Label(Transform root, string name, Vector2 anchor, Vector2 position, Vector2 size,
            int fontSize, Color color, TextAnchor alignment)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(root, false);

            RectTransform rect = (RectTransform)go.transform;
            rect.anchorMin = anchor;
            rect.anchorMax = anchor;

            float pivotX = 0.5f;
            if (alignment == TextAnchor.LowerLeft || alignment == TextAnchor.MiddleLeft || alignment == TextAnchor.UpperLeft) pivotX = 0f;
            else if (alignment == TextAnchor.LowerRight || alignment == TextAnchor.MiddleRight || alignment == TextAnchor.UpperRight) pivotX = 1f;
            rect.pivot = new Vector2(pivotX, 0.5f);
            rect.anchoredPosition = position;
            rect.sizeDelta = size;

            Text text = go.AddComponent<Text>();
            text.font = font;
            text.fontSize = fontSize;
            text.color = color;
            text.alignment = alignment;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.raycastTarget = false;
            return text;
        }

        void Bar(Transform root, string name, Vector2 anchor, Vector2 position, Vector2 size,
            Color backColor, out RectTransform fill, Color fillColor)
        {
            GameObject background = new GameObject(name, typeof(RectTransform), typeof(Image));
            background.transform.SetParent(root, false);

            RectTransform backgroundRect = (RectTransform)background.transform;
            backgroundRect.anchorMin = anchor;
            backgroundRect.anchorMax = anchor;
            backgroundRect.pivot = new Vector2(anchor.x < 0.5f ? 0f : 1f, 0.5f);
            backgroundRect.anchoredPosition = position;
            backgroundRect.sizeDelta = size;

            Image backgroundImage = background.GetComponent<Image>();
            backgroundImage.color = backColor;
            backgroundImage.raycastTarget = false;

            GameObject fillObject = new GameObject("Fill", typeof(RectTransform), typeof(Image));
            fillObject.transform.SetParent(background.transform, false);

            fill = (RectTransform)fillObject.transform;
            fill.anchorMin = Vector2.zero;
            fill.anchorMax = Vector2.one;
            fill.offsetMin = new Vector2(2f, 2f);
            fill.offsetMax = new Vector2(-2f, -2f);

            Image fillImage = fillObject.GetComponent<Image>();
            fillImage.color = fillColor;
            fillImage.raycastTarget = false;
        }
    }
}
