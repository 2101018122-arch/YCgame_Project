using UnityEngine;

namespace 刀光拖尾
{
    public enum 触发模式
    {
        时间,   // 按固定时间间隔
        距离,   // 按移动距离
        每帧    // 每帧都采样
    }

    /// <summary>决定「此刻是否该记录一帧刀身点」，与渲染无关。</summary>
    public class 拖尾采样器
    {
        private float lastSampleTime;
        private Vector3 lastCenterPos;
        private bool firstRecord = true;

        public 触发模式 mode = 触发模式.时间;
        public float timeInterval = 0.05f;     // 时间模式：秒
        public float distanceThreshold = 0.1f; // 距离模式：米

        public void Reset()
        {
            firstRecord = true;
            lastSampleTime = 0f;
        }

        /// <summary>每帧调用：返回 true 表示该记录一帧。</summary>
        public bool ShouldSample(float currentTime, Vector3 centerPos)
        {
            switch (mode)
            {
                case 触发模式.每帧:
                    return true;

                case 触发模式.距离:
                    if (firstRecord)
                    {
                        firstRecord = false;
                        lastCenterPos = centerPos;
                        return true;
                    }
                    if (Vector3.Distance(centerPos, lastCenterPos) >= distanceThreshold)
                    {
                        lastCenterPos = centerPos;
                        return true;
                    }
                    return false;

                case 触发模式.时间:
                default:
                    if (currentTime - lastSampleTime >= timeInterval)
                    {
                        lastSampleTime = currentTime;
                        return true;
                    }
                    return false;
            }
        }
    }
}
