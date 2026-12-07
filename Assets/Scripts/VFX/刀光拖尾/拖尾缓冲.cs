using System.Collections.Generic;
using UnityEngine;

namespace 刀光拖尾
{
    /// <summary>保存历史帧，负责过期剔除。只存数据，不碰 Mesh。</summary>
    public class 拖尾缓冲
    {
        public readonly List<拖尾帧> frames = new List<拖尾帧>();

        public int Count { get { return frames.Count; } }

        public 拖尾帧 this[int i] { get { return frames[i]; } }

        public void Add(Vector3[] positions, float time)
        {
            frames.Add(new 拖尾帧(positions, time));
        }

        /// <summary>移除所有超过 lifetime 的旧帧（从尾部往前删）。</summary>
        public void RemoveExpired(float currentTime, float lifetime)
        {
            for (int i = frames.Count - 1; i >= 0; i--)
            {
                if (currentTime - frames[i].createTime > lifetime)
                    frames.RemoveAt(i);
            }
        }

        public void Clear()
        {
            frames.Clear();
        }
    }
}
