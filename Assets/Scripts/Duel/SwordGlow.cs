using UnityEngine;

namespace Duel
{
    /// <summary>
    /// 剑身发光占位特效：直接给剑的渲染器换一个「自发光」材质实例，
    /// 让整把剑亮起来，再用一盏点光跟随剑的中心做环境辉光。
    /// 左右劈砍期间由 EnemyRig 打开，动作结束或被打断时关闭。
    /// </summary>
    public sealed class SwordGlow : MonoBehaviour
    {
        [Tooltip("剑的渲染器（Maria_sword）")]
        public Renderer swordRenderer;

        [Tooltip("跟随剑中心的点光（可留空）")]
        public Light glowLight;

        [Tooltip("发光颜色")]
        public Color color = new Color(0.45f, 0.85f, 1f);

        [Tooltip("自发光强度")]
        public float emissionIntensity = 2.5f;

        [Tooltip("呼吸闪动速度（0 = 不闪）")]
        public float pulseSpeed = 6f;

        Material swordMaterial;
        Color originalColor = Color.white;
        float lightBaseIntensity = 1f;
        bool prepared;
        bool glowing;

        void Awake()
        {
            if (glowLight != null) lightBaseIntensity = glowLight.intensity;
            SetGlowing(false);
        }

        public void SetGlowing(bool on)
        {
            glowing = on;
            if (swordRenderer == null) return;

            if (on)
            {
                if (!prepared)
                {
                    Material source = swordRenderer.sharedMaterial;
                    if (source == null) return;

                    // 用一个独立实例，避免把身体材质也点亮
                    swordMaterial = new Material(source);
                    swordMaterial.name = source.name + "_Glow";
                    swordRenderer.sharedMaterial = swordMaterial;
                    if (swordMaterial.HasProperty("_Color")) originalColor = swordMaterial.GetColor("_Color");
                    else if (swordMaterial.HasProperty("_BaseColor")) originalColor = swordMaterial.GetColor("_BaseColor");
                    prepared = true;
                }

                swordMaterial.EnableKeyword("_EMISSION");
                swordMaterial.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                swordMaterial.SetColor("_EmissionColor", color * emissionIntensity);
                // 同时把基础色也染成发光色，没有 Bloom 时也能一眼看出剑变蓝
                // ★ 2026-12-08：卡通材质（ASP/Character）没有 _Color，用 _BaseColor
                if (swordMaterial.HasProperty("_Color")) swordMaterial.SetColor("_Color", color * 1.6f);
                if (swordMaterial.HasProperty("_BaseColor")) swordMaterial.SetColor("_BaseColor", color * 1.6f);
            }
            else if (prepared && swordMaterial != null)
            {
                swordMaterial.SetColor("_EmissionColor", Color.black);
                swordMaterial.DisableKeyword("_EMISSION");
                if (swordMaterial.HasProperty("_Color")) swordMaterial.SetColor("_Color", originalColor);
                if (swordMaterial.HasProperty("_BaseColor")) swordMaterial.SetColor("_BaseColor", originalColor);
            }

            if (glowLight != null)
            {
                glowLight.enabled = on;
                glowLight.color = color;
            }
        }

        void LateUpdate()
        {
            if (!glowing || swordRenderer == null) return;

            // 点光跟着剑的中心走，而不是挂在手上
            if (glowLight != null)
            {
                glowLight.transform.position = swordRenderer.bounds.center;
            }

            if (swordMaterial != null && pulseSpeed > 0.01f)
            {
                float pulse = 1f + Mathf.Sin(Time.time * pulseSpeed) * 0.15f;
                swordMaterial.SetColor("_EmissionColor", color * (emissionIntensity * pulse));
                if (glowLight != null) glowLight.intensity = lightBaseIntensity * pulse;
            }
        }
    }
}
