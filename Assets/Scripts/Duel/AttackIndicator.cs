using UnityEngine;

namespace Duel
{
    /// <summary>
    /// 敌人头顶的进攻方向提示：抬手窗口内只显示对应方向的箭头，并跟着相机转向。
    /// 没有进攻动画时，这是玩家判断「往左还是往右」的唯一依据。
    /// </summary>
    public sealed class AttackIndicator : MonoBehaviour
    {
        public DuelGame game;
        public Transform leftArrow;
        public Transform rightArrow;
        public Transform lookTarget;

        [Tooltip("箭头随抬手进度放大的程度")]
        public float minScale = 0.85f;
        public float maxScale = 1.2f;

        void Update()
        {
            if (game == null) return;

            // 始终面向相机，保证任何角度都能看清
            if (lookTarget != null)
            {
                transform.rotation = Quaternion.LookRotation(transform.position - lookTarget.position, Vector3.up);
            }

            bool winding = game.Phase == RunPhase.Fight &&
                           game.State == EnemyState.Windup &&
                           !game.Answered;

            float progress = winding ? Mathf.Clamp01(game.StateT / Mathf.Max(1f, game.WindupMs)) : 0f;
            float pulse = 0.9f + 0.1f * Mathf.Sin(Time.time * 16f);

            Show(leftArrow, winding && game.AttackDir == 'L', progress, pulse);
            Show(rightArrow, winding && game.AttackDir == 'R', progress, pulse);
        }

        void Show(Transform arrow, bool visible, float progress, float pulse)
        {
            if (arrow == null) return;

            if (arrow.gameObject.activeSelf != visible) arrow.gameObject.SetActive(visible);
            if (!visible) return;

            float scale = Mathf.Lerp(minScale, maxScale, progress) * pulse;
            arrow.localScale = new Vector3(scale, scale, 1f);
        }
    }
}
