using UnityEngine;

namespace Duel
{
    /// <summary>
    /// 第一人称 / 第三人称俯视 两用相机。
    /// 第一人称：贴在主角头部骨骼上（挥砍时会有自然的晃动）。
    /// 第三人称俯视：从主角头顶斜后方向下看，用来检查主角的动画表现。
    /// 用开发者菜单（Tab）里的开关切换。
    /// </summary>
    public sealed class PlayerHeadCamera : MonoBehaviour
    {
        public Transform headBone;
        public Transform cameraTransform;
        public Transform bodyRoot;
        public DuelGame game;

        [Header("第一人称")]
        [Tooltip("相对头部骨骼的偏移：右 / 上 / 前")]
        public Vector3 offset = new Vector3(0f, 0.06f, 0.03f);

        [Tooltip("是否隐藏头部网格（把头部骨骼缩到很小）")]
        public bool hideHeadModel = true;

        [Tooltip("头部骨骼缩放值，越小隐藏得越彻底")]
        public float hiddenHeadScale = 0.01f;

        [Header("第三人称俯视")]
        [Tooltip("相机在主角头顶上方多高")]
        public float topDownHeight = 3.6f;
        [Tooltip("相机在主角身后多少（0 = 正上方）")]
        public float topDownBack = 1.2f;
        [Tooltip("视线落点的高度（相对玩家脚底）")]
        public float topDownLookHeight = 0.85f;

        [Header("敌人视角")]
        [Tooltip("相机在敌人头部的高度")]
        public float enemyEyeHeight = 1.5f;
        [Tooltip("相机往主角方向探出多少（避免被敌人自己的身体挡住视线）")]
        public float enemyBackOffset = 0.65f;
        [Tooltip("看向主角的高度（相对玩家脚底）")]
        public float enemyLookHeight = 1.1f;

        bool posed;
        bool wasThirdPerson;

        void Start()
        {
            ApplyHeadHidden();
        }

        /// <summary>隐藏头部：单个蒙皮网格无法单独关某一截，缩骨骼是通用做法。</summary>
        public void ApplyHeadHidden()
        {
            if (!hideHeadModel || headBone == null || posed) return;

            headBone.localScale = Vector3.one * hiddenHeadScale;
            posed = true;
        }

        void LateUpdate()
        {
            if (cameraTransform == null) return;

            Transform basis = bodyRoot != null ? bodyRoot : transform;

            // ---- 敌人视角：站在敌人头部，回头看主角 ----
            if (DevCheats.EnemyCamera)
            {
                Transform enemy = (game != null && game.enemyRig != null) ? game.enemyRig.transform : null;
                if (enemy != null)
                {
                    Vector3 toPlayer = basis.position - enemy.position;
                    toPlayer.y = 0f;
                    if (toPlayer.sqrMagnitude < 0.0001f) toPlayer = Vector3.back;
                    toPlayer.Normalize();

                    // 往主角方向探出一点：相机放在敌人"眼前"，她的身体就在镜头后面，不会挡视野
                    Vector3 position = enemy.position + Vector3.up * enemyEyeHeight + toPlayer * enemyBackOffset;
                    Vector3 lookAt = basis.position + Vector3.up * enemyLookHeight;

                    cameraTransform.position = position;
                    cameraTransform.rotation = Quaternion.LookRotation(lookAt - position, Vector3.up);
                    wasThirdPerson = true;
                    return;
                }
            }

            if (DevCheats.ThirdPersonCamera)
            {
                // ---- 第三人称：头顶斜后方向下看 ----
                Vector3 target = basis.position + Vector3.up * topDownLookHeight;
                Vector3 position = basis.position
                    - basis.forward * topDownBack
                    + Vector3.up * topDownHeight;

                cameraTransform.position = position;
                cameraTransform.rotation = Quaternion.LookRotation(target - position, Vector3.up);
                wasThirdPerson = true;
                return;
            }

            // ---- 第一人称：贴头部骨骼 ----
            if (headBone != null)
            {
                Vector3 position = headBone.position
                    + basis.up * offset.y
                    + basis.forward * offset.z
                    + basis.right * offset.x;

                if (game != null)
                    position += Random.insideUnitSphere * (game.ShakeAmount * 0.0016f);

                cameraTransform.position = position;
            }

            // 从第三人称切回来时把朝向复位（否则还会保持俯视角）
            if (wasThirdPerson)
            {
                cameraTransform.localRotation = Quaternion.identity;
                wasThirdPerson = false;
            }
        }
    }
}
