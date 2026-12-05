using UnityEngine;

namespace Duel
{
    /// <summary>
    /// 第一人称手臂 + 单手剑的挂点。
    ///
    /// 【重要】程序化的挥砍/格挡/闪避动作已经全部删除，
    /// 这里只负责把手部模型摆到镜头前的固定位置。
    /// 以后接入手部动画时，在 PlayAction 里调用 Animator.Play("SlashL"/"SlashR"/"Guard"/"Dodge") 即可。
    /// </summary>
    public sealed class PlayerArmsRig : MonoBehaviour
    {
        [Tooltip("手臂模型根节点（会被摆到镜头前的固定位置）")]
        public Transform armRoot;

        [Tooltip("剑的挂点（未来挂到手骨上）")]
        public Transform swordPivot;

        public DuelGame game;

        [Header("基准姿态（摄像机局部空间）")]
        public Vector3 basePosition = new Vector3(0.44f, -0.50f, 0.72f);
        public Vector3 baseEuler = new Vector3(0f, -6f, 0f);

        void Awake()
        {
            if (armRoot == null) armRoot = transform;
        }

        void Start()
        {
            ApplyBasePose();
        }

        /// <summary>把手部模型摆到固定的基准位置（不含任何动画）。</summary>
        public void ApplyBasePose()
        {
            if (armRoot == null) return;

            armRoot.localPosition = basePosition;
            armRoot.localRotation = Quaternion.Euler(baseEuler);
        }

        /// <summary>
        /// 出牌时的动作入口。目前留空——动作全部交给以后的动画。
        /// 接入动画时改成：animator.Play(kind/dir 对应的 clip)。
        /// </summary>
        public void PlayAction(CardKind kind, char dir)
        {
            // 程序化动作已移除，等动画素材接入
        }
    }
}
