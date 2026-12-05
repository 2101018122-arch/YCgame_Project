using UnityEngine;

namespace Duel
{
    /// <summary>
    /// 主角动画的【占位组件】。
    ///
    /// 现状：主角身上不播放任何动画（等制作人给最终动作）。
    /// 保留这个组件的目的：
    ///   1. 让 DuelGame 里 5 处 armsRig.PlayAction(...) 调用不用改
    ///   2. 保留朝向修正（Tab 菜单里的滑条仍然能转模型）
    /// 模型停在导入时的默认姿势（A-pose），当作占位符。
    ///
    /// 将来接动画时：把 Animator / 控制器 / 片段时长表加回来，
    /// 然后在这里实现 PlayAction / PlayIdle 即可，外部调用点完全不用动。
    /// </summary>
    public sealed class PlayerAnimRig : MonoBehaviour
    {
        public DuelGame game;

        [Tooltip("模型根节点（朝向修正作用在它身上）")]
        public Transform modelRoot;

        [Tooltip("构建器给模型设的基准朝向（度）")]
        public float baseYaw = 45f;

        /// <summary>出牌动作（占位：暂时不播放任何动画）。</summary>
        public void PlayAction(CardKind kind, char dir)
        {
        }

        /// <summary>回到待机（占位：暂时不播放任何动画）。</summary>
        public void PlayIdle(bool force)
        {
        }

        void LateUpdate()
        {
            if (modelRoot == null) return;
            modelRoot.localRotation = Quaternion.Euler(0f, baseYaw + DevCheats.PlayerModelYaw, 0f);
        }
    }
}
