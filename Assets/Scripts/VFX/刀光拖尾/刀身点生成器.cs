using UnityEngine;

namespace 刀光拖尾
{
    /// <summary>
    /// 刀身点自动生成（换新武器时只需给「刀根 + 刀尖」两个 Transform）。
    ///
    /// 纯计算，不创建任何 GameObject：
    ///   每帧把刀根→刀尖等分成 N 个点写进一个复用的 Vector3[]，零 GC。
    /// 这样新角色 / 新武器接刀光，只需要在武器上标好刀根和刀尖。
    /// </summary>
    public static class 刀身点生成器
    {
        /// <summary>确保缓存数组长度正确（长度变化时重新分配，之后复用）。</summary>
        public static Vector3[] EnsureBuffer(Vector3[] buffer, int count)
        {
            if (buffer == null || buffer.Length != count)
                buffer = new Vector3[count];
            return buffer;
        }

        /// <summary>
        /// 在 root 与 tip 的世界坐标之间等分成 count 个点，写入 buffer。
        /// 返回 false 表示引用缺失（调用方应跳过错帧）。
        /// </summary>
        public static bool Fill(Vector3[] buffer, Transform root, Transform tip, int count)
        {
            if (buffer == null || buffer.Length != count || count < 2) return false;
            if (root == null || tip == null) return false;

            Vector3 a = root.position;
            Vector3 b = tip.position;

            buffer[0] = a;
            buffer[count - 1] = b;
            for (int i = 1; i < count - 1; i++)
            {
                float t = (float)i / (count - 1);
                buffer[i] = Vector3.LerpUnclamped(a, b, t);
            }
            return true;
        }

        /// <summary>
        /// 可选的「弧形刀身」：blade 不是直的（弯刀/大剑）时，按 root 的 up 方向加一点外凸。
        /// bulge = 0 时与 Fill 完全一致。
        /// </summary>
        public static bool FillWithBulge(
            Vector3[] buffer, Transform root, Transform tip, int count, Vector3 bulgeAxis, float bulge)
        {
            if (!Fill(buffer, root, tip, count)) return false;
            if (Mathf.Abs(bulge) < 0.0001f) return true;

            for (int i = 1; i < count - 1; i++)
            {
                float t = (float)i / (count - 1);
                float arc = Mathf.Sin(t * Mathf.PI);   // 两端为 0，中间最大
                buffer[i] += bulgeAxis * (arc * bulge);
            }
            return true;
        }
    }
}
