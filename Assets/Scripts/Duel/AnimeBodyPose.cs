using UnityEngine;

namespace Duel
{
    /// <summary>
    /// 给没有动画片段的角色模型摆一个自然的 A-pose（T-pose 的手臂放下来）。
    /// 只做一次静态摆位，不参与任何程序化动作；动作全部交给以后的动画。
    /// </summary>
    public sealed class AnimeBodyPose : MonoBehaviour
    {
        public Transform armLeft;
        public Transform armRight;
        public Transform forearmLeft;
        public Transform forearmRight;

        [Tooltip("手臂下垂时向外张开的程度")]
        public float outward = 0.30f;

        void Start()
        {
            PoseArms();
        }

        public void PoseArms()
        {
            Pose(armLeft, forearmLeft);
            Pose(armRight, forearmRight);
        }

        void Pose(Transform upper, Transform fore)
        {
            if (upper == null || fore == null) return;

            float sign = upper.position.x >= transform.position.x ? 1f : -1f;
            Vector3 direction = (fore.position - upper.position).normalized;
            Vector3 hanging = new Vector3(sign * outward, -1f, 0f).normalized;

            upper.rotation = Quaternion.FromToRotation(direction, hanging) * upper.rotation;
        }
    }
}
