using UnityEngine;

namespace 刀光拖尾
{
    /// <summary>
    /// 纯函数：把「历史的刀身点序列 + 当前刀身点」构建成一个 Mesh。
    /// 不依赖 Transform、不依赖时间，可独立复用。
    /// </summary>
    public static class 拖尾网格构建器
    {
        public struct 构建参数
        {
            public float lifetime;              // 用于计算帧年龄 -> 颜色
            public float currentTime;
            public bool includeCurrentFrame;    // 是否把当前帧作为最新顶点
            public Gradient gradient;           // 颜色渐变
        }

        /// <summary>构建网格；历史帧为旧->新顺序，currentPoints 可为 null。</summary>
        public static void Build(
            Mesh mesh,
            拖尾缓冲 buffer,
            Vector3[] currentPoints,
            Matrix4x4 worldToLocal,
            构建参数 p)
        {
            if (mesh == null) return;

            // ★ 段数取「最新一帧」的刀身点数：刀身点数量若在运行中被改过（换武器），
            //   旧帧的段数会和新帧不一致，直接用旧帧段数会越界。
            int segCount = 0;
            if (buffer.Count > 0) segCount = buffer[buffer.Count - 1].bladePoints.Length;
            else if (currentPoints != null) segCount = currentPoints.Length;

            if (segCount < 2) { mesh.Clear(); return; }

            bool hasCurrent = p.includeCurrentFrame && currentPoints != null && currentPoints.Length == segCount;

            // 只收段数一致的帧（换武器/改段数时，旧帧直接丢弃，避免错位）
            int validHistory = 0;
            for (int i = 0; i < buffer.Count; i++)
                if (buffer[i].bladePoints != null && buffer[i].bladePoints.Length == segCount) validHistory++;

            int totalFrames = validHistory + (hasCurrent ? 1 : 0);
            if (totalFrames < 2) { mesh.Clear(); return; }

            Vector3[] verts = new Vector3[totalFrames * segCount];
            Vector2[] uvs = new Vector2[totalFrames * segCount];
            Color[] cols = new Color[totalFrames * segCount];
            int[] tris = new int[(totalFrames - 1) * (segCount - 1) * 6];

            // 历史帧（旧->新）
            int f = 0;
            for (int i = 0; i < buffer.Count; i++)
            {
                var frame = buffer[i];
                if (frame.bladePoints == null || frame.bladePoints.Length != segCount) continue;

                float age = p.currentTime - frame.createTime;
                float t = p.lifetime > 0f ? Mathf.Clamp01(age / p.lifetime) : 0f;
                Color c = p.gradient != null ? p.gradient.Evaluate(t) : Color.white;

                for (int s = 0; s < segCount; s++)
                {
                    int idx = f * segCount + s;
                    verts[idx] = worldToLocal.MultiplyPoint3x4(frame.bladePoints[s]);
                    uvs[idx] = new Vector2((float)f / (totalFrames - 1), (float)s / (segCount - 1));
                    cols[idx] = c;
                }
                f++;
            }

            // 当前帧（最新，年龄 0）
            if (hasCurrent)
            {
                int cf = totalFrames - 1;
                Color c0 = p.gradient != null ? p.gradient.Evaluate(0f) : Color.white;
                for (int s = 0; s < segCount; s++)
                {
                    int idx = cf * segCount + s;
                    verts[idx] = worldToLocal.MultiplyPoint3x4(currentPoints[s]);
                    uvs[idx] = new Vector2(1f, (float)s / (segCount - 1));
                    cols[idx] = c0;
                }
            }

            // 三角形（相邻两帧之间成带）
            int tIdx = 0;
            for (int fi = 0; fi < totalFrames - 1; fi++)
            {
                for (int s = 0; s < segCount - 1; s++)
                {
                    int a = fi * segCount + s;
                    int b = a + 1;
                    int c = (fi + 1) * segCount + s;
                    int d = c + 1;

                    tris[tIdx++] = a;
                    tris[tIdx++] = c;
                    tris[tIdx++] = b;

                    tris[tIdx++] = c;
                    tris[tIdx++] = d;
                    tris[tIdx++] = b;
                }
            }

            mesh.Clear();
            mesh.vertices = verts;
            mesh.triangles = tris;
            mesh.uv = uvs;
            mesh.colors = cols;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
        }
    }
}
