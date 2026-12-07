using UnityEngine;

namespace 刀光拖尾
{
    /// <summary>管理渐变默认值、材质颜色与透明度（只碰挂在渲染器上的材质）。</summary>
    public static class 拖尾颜色
    {
        /// <summary>初始化/重置渐变到默认（白 -> 透明）并返回。</summary>
        public static Gradient CreateDefaultGradient()
        {
            var g = new Gradient();
            var colorKeys = new GradientColorKey[2];
            colorKeys[0] = new GradientColorKey(Color.white, 0f);
            colorKeys[1] = new GradientColorKey(new Color(1, 1, 1, 0), 1f);

            var alphaKeys = new GradientAlphaKey[2];
            alphaKeys[0] = new GradientAlphaKey(1f, 0f);
            alphaKeys[1] = new GradientAlphaKey(0f, 1f);

            g.SetKeys(colorKeys, alphaKeys);
            return g;
        }

        /// <summary>创建一个「外亮内透」的刀光渐变：刀锋明亮 → 尾部淡出。</summary>
        public static Gradient CreateBladeGradient(Color core)
        {
            var g = new Gradient();
            g.SetKeys(
                new[]
                {
                    new GradientColorKey(core, 0f),
                    new GradientColorKey(Color.Lerp(core, Color.white, 0.35f), 0.35f),
                    new GradientColorKey(core, 1f)
                },
                new[]
                {
                    new GradientAlphaKey(1f, 0f),
                    new GradientAlphaKey(0.75f, 0.35f),
                    new GradientAlphaKey(0f, 1f)
                });
            return g;
        }

        /// <summary>把材质颜色设为指定色（自动适配常见颜色属性名）。</summary>
        public static void SetColor(Material mat, Color color)
        {
            if (mat == null) return;
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", color);
            else if (mat.HasProperty("_TintColor")) mat.SetColor("_TintColor", color);
            else if (mat.HasProperty("_MainColor")) mat.SetColor("_MainColor", color);
        }

        /// <summary>设置材质透明度，保留原有 RGB。</summary>
        public static void SetAlpha(Material mat, float alpha)
        {
            if (mat == null) return;
            alpha = Mathf.Clamp01(alpha);
            if (mat.HasProperty("_Color"))
            {
                var c = mat.GetColor("_Color"); c.a = alpha; mat.SetColor("_Color", c);
            }
            else if (mat.HasProperty("_TintColor"))
            {
                var c = mat.GetColor("_TintColor"); c.a = alpha; mat.SetColor("_TintColor", c);
            }
        }
    }
}
