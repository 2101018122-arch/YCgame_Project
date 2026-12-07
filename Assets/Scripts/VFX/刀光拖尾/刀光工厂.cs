using UnityEngine;

namespace 刀光拖尾
{
    /// <summary>
    /// 刀光工厂：给任意武器一键挂上刀光。
    ///
    /// 新角色 / 新武器接入步骤：
    ///   1. 在武器上确定「刀根」和「刀尖」两个 Transform（骨骼或空物体都行）
    ///   2. 调用 刀光工厂.创建(武器物体, 刀根, 刀尖, 材质)
    ///   3. 挥砍开始时 trail.Restart()，结束时 trail.Stop()
    /// 完全不需要手动摆刀身点。
    /// </summary>
    public static class 刀光工厂
    {
        public const string 默认物体名 = "刀光拖尾";

        /// <summary>创建一条刀光（返回门面，可直接 Play/Stop/Clear）。</summary>
        public static 刀光拖尾 创建(
            GameObject host,
            Transform bladeRoot,
            Transform bladeTip,
            Material material,
            int segments = 8,
            Gradient gradient = null,
            string name = 默认物体名)
        {
            if (host == null) return null;

            var go = new GameObject(name);
            go.transform.SetParent(host.transform, false);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;

            var filter = go.AddComponent<MeshFilter>();
            var renderer = go.AddComponent<MeshRenderer>();
            if (material != null) renderer.sharedMaterial = material;

            var trail = go.AddComponent<刀光拖尾>();
            trail.SetBlade(bladeRoot, bladeTip, segments);
            if (material != null) trail.SetMaterial(material);
            if (gradient != null) trail.SetGradient(gradient);

            // 默认一把刀就够用的参数
            trail.triggerMode = 触发模式.时间;
            trail.timeInterval = 0.02f;
            trail.lifetime = 0.14f;
            trail.keepCurrentFrame = true;

            filter.mesh = null;   // 交给组件自己建
            return trail;
        }

        /// <summary>
        /// 从一根骨骼自动找「刀根/刀尖」：沿骨骼的子物体链找最远的那个点。
        /// 适合武器骨骼是一整段 mesh 的情况（本工程的双剑就是这样）。
        /// </summary>
        public static void 估算刀根刀尖(Transform weaponBone, out Transform root, out Transform tip)
        {
            root = weaponBone;
            tip = weaponBone;
            if (weaponBone == null) return;

            // 找层级里最远的子物体当作刀尖
            Transform farthest = null;
            float maxDist = -1f;
            var all = weaponBone.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < all.Length; i++)
            {
                float d = Vector3.Distance(weaponBone.position, all[i].position);
                if (d > maxDist) { maxDist = d; farthest = all[i]; }
            }
            if (farthest != null && maxDist > 0.01f) tip = farthest;
        }
    }
}
