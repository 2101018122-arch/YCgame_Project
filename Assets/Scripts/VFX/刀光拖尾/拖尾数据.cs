using UnityEngine;

namespace 刀光拖尾
{
    /// <summary>单帧刀身点快照（最小数据单位）。</summary>
    public struct 拖尾帧
    {
        public Vector3[] bladePoints;   // 该时刻所有刀身点的世界坐标
        public float createTime;        // 创建时间（Time.time 或编辑器时间）

        public 拖尾帧(Vector3[] positions, float time)
        {
            bladePoints = (Vector3[])positions.Clone();
            createTime = time;
        }
    }
}
