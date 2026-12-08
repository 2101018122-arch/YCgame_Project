using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Duel.EditorTools
{
    /// <summary>
    /// 把 DuelRadialBlurFeature 自动注册到当前 URP 的 RendererData 上。
    ///
    /// ★ 2026-12-09 新增。为什么需要这个：
    ///   本项目的 URP 资产是 ASP（Anime Shading Plus）插件自带的，位于
    ///   Assets/ASP/URP/ 下，而这个目录在 .gitignore 里（插件体积大、不入库）。
    ///   如果手工把 Feature 拖进 RendererData，换机器/重装插件后就会丢。
    ///   所以改成【编辑器加载时自动补注册】：
    ///     · [InitializeOnLoad] 保证每次编译/打开工程都检查一次
    ///     · 已经存在就跳过（按类型判断，幂等）
    ///     · 直接改 SerializedObject，不依赖 URP 版本的具体 API
    ///
    /// 注册位置：RendererData 的 m_RendererFeatures + m_RendererFeatureMap
    /// （后者存 Guid，URP 用它做去重/序列化，两个都要维护）。
    /// </summary>
    [InitializeOnLoad]
    public static class DuelUrpSetup
    {
        const string FeatureLabel = "[DuelUrpSetup]";

        static DuelUrpSetup()
        {
            // 延迟到编辑器空闲，避免在资源导入/编译中途改资产
            EditorApplication.delayCall += EnsureFeature;
        }

        [MenuItem("Duel/工具/注册径向模糊后处理")]
        public static void EnsureFeatureMenu()
        {
            EnsureFeature();
        }

        /// <summary>确保当前 URP RendererData 上挂了 DuelRadialBlurFeature（幂等）。</summary>
        public static void EnsureFeature()
        {
            var pipeline = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (pipeline == null)
            {
                // 不在 URP 下就不用管
                return;
            }

            var pipelineSo = new SerializedObject(pipeline);
            var rendererList = pipelineSo.FindProperty("m_RendererDataList");
            if (rendererList == null || !rendererList.isArray || rendererList.arraySize == 0)
            {
                Debug.LogWarning(FeatureLabel + " 找不到 m_RendererDataList，跳过");
                return;
            }

            bool changedAny = false;

            for (int i = 0; i < rendererList.arraySize; i++)
            {
                var data = rendererList.GetArrayElementAtIndex(i).objectReferenceValue as ScriptableRendererData;
                if (data == null) continue;

                var dataSo = new SerializedObject(data);
                var features = dataSo.FindProperty("m_RendererFeatures");
                var featureMap = dataSo.FindProperty("m_RendererFeatureMap");
                if (features == null) continue;

                // 逐个检查需要注册的 Feature 类型（按类型判断，幂等）
                changedAny |= EnsureOne(dataSo, features, featureMap, data, typeof(DuelRadialBlurFeature), "DuelRadialBlurFeature");
                changedAny |= EnsureOne(dataSo, features, featureMap, data, typeof(DuelScanlineFeature), "DuelScanlineFeature");
            }

            if (changedAny)
            {
                AssetDatabase.SaveAssets();
                // RendererData 变了，让管线重建内部状态
                pipelineSo.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(pipeline);
                AssetDatabase.SaveAssets();
            }
        }

        /// <summary>确保某一种 Feature 已存在于 RendererData（不存在就创建并挂上去）。</summary>
        static bool EnsureOne(SerializedObject dataSo, SerializedProperty features, SerializedProperty featureMap,
            ScriptableRendererData data, System.Type featureType, string assetName)
        {
            // 已存在就跳过
            for (int k = 0; k < features.arraySize; k++)
            {
                var obj = features.GetArrayElementAtIndex(k).objectReferenceValue;
                if (obj != null && obj.GetType() == featureType) return false;
            }

            var feature = ScriptableObject.CreateInstance(featureType);
            feature.name = assetName;
            AssetDatabase.AddObjectToAsset(feature, data);
            AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feature, out string guidStr, out long localId);

            features.arraySize++;
            features.GetArrayElementAtIndex(features.arraySize - 1).objectReferenceValue = feature;

            if (featureMap != null)
            {
                featureMap.arraySize++;
                var element = featureMap.GetArrayElementAtIndex(featureMap.arraySize - 1);
                element.longValue = localId;
            }

            dataSo.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(data);
            Debug.Log(FeatureLabel + " 已注册 " + assetName + " 到 " + AssetDatabase.GetAssetPath(data));
            return true;
        }
    }
}
