using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Duel.EditorTools
{
    /// <summary>
    /// 把 bn_* 自定义骨架映射成 Unity Humanoid Avatar，
    /// 这样 Humanoid 动画（Kevin Iglesias 的 Human Melee Animations）才能重定向播放。
    /// </summary>
    public static class HumanoidAvatarBuilder
    {
        const string AvatarFolder = "Assets/Models/Character";

        public static Avatar BuildOrLoad(string modelPath, string avatarPath)
        {
            Avatar existing = AssetDatabase.LoadAssetAtPath<Avatar>(avatarPath);
            if (existing != null && existing.isHuman)
            {
                return existing;
            }

            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
            if (prefab == null)
            {
                Debug.LogError("[HumanoidAvatarBuilder] 模型不存在：" + modelPath);
                return null;
            }

            GameObject instance = Object.Instantiate(prefab);
            instance.transform.position = Vector3.zero;
            instance.transform.rotation = Quaternion.identity;

            List<HumanBone> human = new List<HumanBone>();
            Add(human, "Hips", "bn_spine01");
            Add(human, "Spine", "bn_spine02");
            Add(human, "Chest", "bn_spine03");
            Add(human, "UpperChest", "bn_spine04");
            Add(human, "Neck", "bn_spine05");
            Add(human, "Head", "bn_head");

            Add(human, "LeftShoulder", "bn_shoulder.L");
            Add(human, "LeftUpperArm", "bn_upperarm01.L");
            Add(human, "LeftLowerArm", "bn_forearm01.L");
            Add(human, "LeftHand", "bn_hand.L");

            Add(human, "RightShoulder", "bn_shoulder.R");
            Add(human, "RightUpperArm", "bn_upperarm01.R");
            Add(human, "RightLowerArm", "bn_forearm01.R");
            Add(human, "RightHand", "bn_hand.R");

            Add(human, "LeftUpperLeg", "bn_thigh01.L");
            Add(human, "LeftLowerLeg", "bn_shin01.L");
            Add(human, "LeftFoot", "bn_foot.L");

            Add(human, "RightUpperLeg", "bn_thigh01.R");
            Add(human, "RightLowerLeg", "bn_shin01.R");
            Add(human, "RightFoot", "bn_foot.R");

            List<SkeletonBone> skeleton = new List<SkeletonBone>();
            foreach (Transform t in instance.GetComponentsInChildren<Transform>())
            {
                skeleton.Add(new SkeletonBone
                {
                    name = t.name,
                    position = t.localPosition,
                    rotation = t.localRotation,
                    scale = t.localScale
                });
            }

            HumanDescription description = new HumanDescription
            {
                human = human.ToArray(),
                skeleton = skeleton.ToArray(),
                upperArmTwist = 0.5f,
                lowerArmTwist = 0.5f,
                upperLegTwist = 0.5f,
                lowerLegTwist = 0.5f,
                armStretch = 0.05f,
                legStretch = 0.05f,
                feetSpacing = 0f,
                hasTranslationDoF = false
            };

            Avatar avatar = AvatarBuilder.BuildHumanAvatar(instance, description);
            Object.DestroyImmediate(instance);

            if (avatar == null || !avatar.isValid)
            {
                Debug.LogError("[HumanoidAvatarBuilder] Avatar 构建失败（骨骼映射不合法）");
                if (avatar != null) Object.DestroyImmediate(avatar);
                return null;
            }

            avatar.name = "Avatar_" + System.IO.Path.GetFileNameWithoutExtension(modelPath);
            EnsureFolder(AvatarFolder);
            AssetDatabase.CreateAsset(avatar, avatarPath);
            AssetDatabase.SaveAssets();

            Debug.Log("[HumanoidAvatarBuilder] Humanoid Avatar 已生成：" + avatarPath);
            return avatar;
        }

        static void Add(List<HumanBone> list, string humanName, string boneName)
        {
            HumanBone bone = new HumanBone
            {
                humanName = humanName,
                boneName = boneName
            };
            bone.limit.useDefaultValues = true;
            list.Add(bone);
        }

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
            string leaf = System.IO.Path.GetFileName(path);
            if (!AssetDatabase.IsValidFolder(parent)) EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, leaf);
        }
    }
}
