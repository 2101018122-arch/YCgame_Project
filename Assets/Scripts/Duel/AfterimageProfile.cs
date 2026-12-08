using UnityEngine;

namespace Duel
{
    /// <summary>
    /// 闪避残影的表现配置（数据资产）。换风格 = 换这个引用。
    ///
    /// ★ 2026-12-09 新增。制作人要求做闪避残影，并且"要有一个状态机负责这部分"。
    ///   状态机见 DodgeAfterimageMachine，这里只放视觉参数。
    /// </summary>
    [CreateAssetMenu(fileName = "AfterimageProfile", menuName = "Duel/残影配置 AfterimageProfile")]
    public sealed class AfterimageProfile : ScriptableObject
    {
        [Header("颜色")]
        [Tooltip("残影主色（fresnel 边缘光会乘上它）")]
        public Color tint = new Color(0.35f, 0.75f, 1f, 1f);

        [Header("采样")]
        [Tooltip("每隔多少秒抓一次姿势快照。越小越密、越吃性能")]
        public float spawnInterval = 0.055f;

        [Tooltip("单次闪避最多抓多少个快照（防止异常情况下无限抓）")]
        public int maxSamples = 10;

        [Header("淡出")]
        [Tooltip("每个快照从生成到消失用多久（秒）")]
        public float fadeoutTime = 0.32f;

        [Header("质感")]
        [Tooltip("菲涅尔指数：越大边缘光越锐利（0.01~5）")]
        public float fresnelStrength = 1.2f;

        [Tooltip("边缘光颜色强度（0~5）")]
        public float fresnelColorStrength = 1.6f;

        [Tooltip("整体透明度（0~5）")]
        public float alpha = 1.0f;

        [Tooltip("把原材质贴图混进来的比例。0 = 纯色残影（更快，会合并网格）；>0 = 带贴图（更贵）")]
        [Range(0f, 1f)] public float mainTexStrength = 0f;
    }
}
