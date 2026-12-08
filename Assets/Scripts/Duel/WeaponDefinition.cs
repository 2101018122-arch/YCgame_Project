using UnityEngine;

namespace Duel
{
    /// <summary>
    /// 一把武器的定义（数据资产）。换武器 = 换这个引用，不需要改代码或场景。
    ///
    /// ★ 2026-12-08 新增。制作人要求做可替换武器的系统。
    ///
    /// 缩放不要手填 —— 用 worldLength 指定"这把武器在世界里应该多长"，
    /// 挂载时按 mesh 实际尺寸自动反算 localScale。原因：
    /// 外部 FBX 的单位五花八门（标准单手剑那个 FBX 的根节点带 100 倍缩放、
    /// fileScale=0.01、mesh 本地长轴只有 0.02234m），直接填 localScale 极易搞错量级
    /// —— 之前就因为直接把 localScale 设成 0.38（覆盖掉了 100 倍），
    /// 剑小了 100 倍、世界长度只剩 0.009m。
    /// </summary>
    [CreateAssetMenu(fileName = "WeaponDefinition", menuName = "Duel/武器定义 WeaponDefinition")]
    public sealed class WeaponDefinition : ScriptableObject
    {
        [Header("标识")]
        [Tooltip("显示名，仅用于调试/UI")]
        public string displayName = "未命名武器";

        [Header("模型")]
        [Tooltip("武器模型预制体（FBX 或 Prefab 都行）")]
        public GameObject modelPrefab;

        [Tooltip("这把武器在游戏世界里的目标长度（米）。挂载时按 mesh 实际尺寸自动算缩放")]
        public float worldLength = 0.90f;

        [Header("握持")]
        [Tooltip("相对手部骨骼的旋转（欧拉角）。让剑身朝合适的方向伸出")]
        public Vector3 gripRotation = new Vector3(-45f, 270f, 180f);

        [Tooltip("相对手部骨骼的位移微调（米，手骨骼空间）。用于把剑柄精确压进掌心")]
        public Vector3 gripOffset = Vector3.zero;

        [Header("握点（模型本地空间）")]
        [Tooltip("握点占模型长轴的比例：0 = 模型起点，1 = 模型末端。\n" +
                 "剑类通常填 0（剑柄在起点）；若模型的剑柄在中间/末端，改这个值")]
        [Range(0f, 1f)] public float gripAtFraction = 0f;
    }
}
