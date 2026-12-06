using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Duel.EditorTools
{
    /// <summary>
    /// A2 模型导入 + 材质重建（按《A2模型导入交接单.md》实现）。
    ///
    /// 菜单：Tools/A2/一键导入并重建材质
    ///
    /// 做的事：
    ///   1. 按命名规则批量设置 41 张贴图的导入参数（sRGB / 法线类型 / MaxSize 2048）
    ///   2. 按交接单的映射表重建 Standard 材质（Built-in 管线）
    ///   3. 把材质挂到 FBX 里对应名字的 MeshRenderer 上
    ///   4. 用 Armature 根物体生成 Prefab：Assets/Models/A2/Prefabs/A2.prefab
    ///   5. 在 Console 里打印每个材质命中了哪些贴图、哪些没找到
    ///
    /// 说明：Standard 着色器不支持"把光泽图反相当粗糙度"，这类材质用近似常数，
    ///       具体写在每条记录的后缀里，方便以后换 Shader 时对照。
    /// </summary>
    public static class A2ModelBuilder
    {
        const string FbxPath = "Assets/Models/A2/A2_Alt_Patreon_Static.fbx";
        const string TexDir = "Assets/Models/A2/Textures";
        const string PrefabDir = "Assets/Models/A2/Prefabs";
        const string PrefabPath = PrefabDir + "/A2.prefab";
        const string MatDir = "Assets/Models/A2/Materials";
        const int MaxTexSize = 2048;

        [MenuItem("Tools/A2/一键导入并重建材质")]
        public static void BuildAll()
        {
            ConfigureAllTextures();
            var mats = BuildMaterials();
            var prefab = BuildPrefab(mats);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[A2] 完成：材质 " + mats.Count + " 个，Prefab = " + (prefab != null ? PrefabPath : "失败"));
        }

        /// <summary>
        /// 把挂好材质的模型导出成 **二进制 FBX**（贴图内嵌，单文件可直接给别人用）。
        /// 注意：
        ///   · 必须显式设成 Binary —— Unity FBX 导出默认是 ASCII，同样内容会大 5 倍以上
        ///     （实测 ASCII 820MB / Binary 156MB）
        ///   · 体积主要来自内嵌贴图；不内嵌约 75MB，但需要把贴图一起拷走
        /// </summary>
        [MenuItem("Tools/A2/导出带材质 FBX")]
        public static void ExportFbx()
        {
            ExportFbxInternal(true);
        }

        [MenuItem("Tools/A2/导出 FBX（不内嵌贴图）")]
        public static void ExportFbxNoEmbed()
        {
            ExportFbxInternal(false);
        }

        static void ExportFbxInternal(bool embed)
        {
            const string outDir = "Assets/Models/A2/Export";
            if (!AssetDatabase.IsValidFolder(outDir))
                AssetDatabase.CreateFolder("Assets/Models/A2", "Export");

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (prefab == null) { Debug.LogError("[A2] 先执行「一键导入并重建材质」再导出"); return; }

            // 用临时实例导出（Prefab 资源本身不能直接导）
            var inst = (GameObject)Object.Instantiate(prefab);
            inst.name = "A2_Export";

            var exporterType = System.Type.GetType("UnityEditor.Formats.Fbx.Exporter.ModelExporter, Unity.Formats.Fbx.Editor");
            var optionsType = System.Type.GetType("UnityEditor.Formats.Fbx.Exporter.ExportModelOptions, Unity.Formats.Fbx.Editor");
            var formatType = System.Type.GetType("UnityEditor.Formats.Fbx.Exporter.ExportFormat, Unity.Formats.Fbx.Editor");
            if (exporterType == null || optionsType == null || formatType == null)
            {
                Debug.LogError("[A2] 没有 FBX 导出器，请先安装 com.unity.formats.fbx");
                Object.DestroyImmediate(inst);
                return;
            }

            object options = System.Activator.CreateInstance(optionsType);
            optionsType.GetProperty("EmbedTextures").SetValue(options, embed, null);
            optionsType.GetProperty("ExportFormat").SetValue(options, System.Enum.Parse(formatType, "Binary"), null);

            string outPath = outDir + (embed ? "/A2_Binary_Embed.fbx" : "/A2_Binary.fbx");
            var method = exporterType.GetMethod("ExportObject",
                new System.Type[] { typeof(string), typeof(Object), optionsType });
            method.Invoke(null, new object[] { outPath, inst, options });

            Object.DestroyImmediate(inst);
            AssetDatabase.Refresh();

            var fi = new System.IO.FileInfo(System.IO.Path.GetFullPath(outPath));
            Debug.Log("[A2] FBX 已导出：" + outPath + "  " +
                      (fi.Exists ? (fi.Length / 1024.0 / 1024.0).ToString("F1") + " MB" : "（未生成）") +
                      (embed ? "  贴图已内嵌（单文件可分发）" : "  贴图未内嵌（需一起拷走 Textures）"));
        }

        [MenuItem("Tools/A2/只重设贴图导入参数")]
        public static void ConfigureAllTextures()
        {
            string[] files = Directory.GetFiles(TexDir, "*.*", SearchOption.TopDirectoryOnly);
            int albedo = 0, normal = 0, linear = 0, skipped = 0;

            foreach (var f in files)
            {
                string ext = Path.GetExtension(f).ToLowerInvariant();
                if (ext != ".png" && ext != ".jpg" && ext != ".tga" && ext != ".exr") { skipped++; continue; }

                string full = f.Replace('\\', '/');
                string assetPath = full;
                // 统一成 Assets/... 相对路径
                int idx = assetPath.IndexOf("Assets/", System.StringComparison.Ordinal);
                if (idx < 0) { skipped++; continue; }
                assetPath = assetPath.Substring(idx);

                string nameLower = Path.GetFileNameWithoutExtension(f).ToLowerInvariant();

                bool isNormal = nameLower.Contains("_nnn") || nameLower.Contains("_nrm") ||
                                nameLower.Contains("_bump") || nameLower.EndsWith("_n") ||
                                nameLower.Contains("normal");
                bool isLinearGrey = nameLower.Contains("_gloss") || nameLower.Contains("_refl") ||
                                    nameLower.Contains("_roughness") || nameLower.Contains("_metalness") ||
                                    nameLower.Contains("displacement");
                bool isAlbedo = nameLower.Contains("_aaa") || nameLower.Contains("_aaaa") ||
                                nameLower.Contains("color") || nameLower.Contains("_color");

                var imp = AssetImporter.GetAtPath(assetPath) as TextureImporter;
                if (imp == null) { skipped++; continue; }

                imp.maxTextureSize = MaxTexSize;
                if (isNormal)
                {
                    imp.textureType = TextureImporterType.NormalMap;
                    imp.sRGBTexture = false;
                    normal++;
                }
                else if (isLinearGrey)
                {
                    imp.textureType = TextureImporterType.Default;
                    imp.sRGBTexture = false;
                    linear++;
                }
                else if (isAlbedo)
                {
                    imp.textureType = TextureImporterType.Default;
                    imp.sRGBTexture = true;
                    albedo++;
                }
                else
                {
                    // 其余（透明/细节/noise 等）按 sRGB 彩色处理
                    imp.textureType = TextureImporterType.Default;
                    imp.sRGBTexture = true;
                    albedo++;
                }
                imp.SaveAndReimport();
            }

            Debug.Log("[A2] 贴图导入参数：彩色(反照率) " + albedo + " 张，法线 " + normal + " 张，线性灰 " + linear +
                      " 张，跳过 " + skipped + " 张，全部 MaxSize=" + MaxTexSize);
        }

        // ---------------- 材质 ----------------

        class MatSpec
        {
            public string name;
            public string albedo;
            public string normal;
            public string metallic;
            public float smoothness = 0.35f;
            public float metallicValue;
            public bool transparent;
            public string note;
        }

        static List<MatSpec> Specs()
        {
            // 贴图文件名的短写，避免每处重复长串
            string bodyA = "t_ch003002_body_aaa_-gigapixel-standard-scale-4_00x_png";
            string bodyN = "t_ch003002_body_nnn_-gigapixel-standard-scale-4_00x_png";
            string faceA = "t_ch003002_face_aaa_-gigapixel-standard-scale-4_00x_png";
            string faceN = "t_ch003002_face_nnn__png";
            string hairA = "t_ch003002_hair_aaaa_png";
            string hairN = "t_ch003002_hair_nnn__png";
            string leatherN = "FabricLeatherLambskinPigmented001_NRM_4K_jpg";
            string leatherGloss = "FabricLeatherLambskinPigmented001_GLOSS_3K_jpg";
            string shoeN = "MetalStainlessSteelBrushedWorn002_NRM_6K_METALNESS_jpg";
            string shoeMetal = "MetalStainlessSteelBrushedWorn002_METALNESS_6K_METALNESS_jpg";
            string satinN = "FabricUpholsterySatin001_NRM_4K_jpg";
            string poreN = "T_Pore_Normals2_tga";
            string skinDetailN = "Common_Detail_Skin_N_tga";

            var list = new List<MatSpec>
            {
                new MatSpec { name = "A2_Face", albedo = faceA, normal = faceN, smoothness = 0.28f,
                              note = "细节法线可用 " + poreN + " / " + skinDetailN + "（Standard 只支持一张法线，已忽略）" },

                new MatSpec { name = "A2_Body", albedo = bodyA, normal = bodyN, smoothness = 0.35f },
                new MatSpec { name = "A2_DamagedLegs", albedo = bodyA, normal = bodyN, smoothness = 0.35f },
                new MatSpec { name = "A2_mt_body_002", albedo = bodyA, normal = bodyN, smoothness = 0.35f },

                new MatSpec { name = "A2_Leather", albedo = bodyA, normal = leatherN, smoothness = 0.45f,
                              note = "粗糙度应由 " + leatherGloss + " 反相得到，Standard 做不到，用常数近似" },

                new MatSpec { name = "A2_Hair", albedo = hairA, normal = hairN, smoothness = 0.3f },
                new MatSpec { name = "A2_mt_hair_002", albedo = hairA, normal = hairN, smoothness = 0.3f },

                new MatSpec { name = "A2_Top", albedo = bodyA, normal = bodyN, smoothness = 0.35f },
                new MatSpec { name = "A2_TopMesh", albedo = bodyA, normal = bodyN, smoothness = 0.35f },

                new MatSpec { name = "A2_ShoeBottoms", albedo = bodyA, normal = shoeN,
                              metallic = shoeMetal, metallicValue = 0.8f, smoothness = 0.55f },

                new MatSpec { name = "A2_Iris", albedo = "Iris_color0000_png_001", smoothness = 0.85f },
                new MatSpec { name = "A2_Sclera", albedo = "Sclera_color0000_png", smoothness = 0.7f,
                              note = "Alpha 应接 Sclera_transparent0000_png（需要透明材质的 Shader，Standard 会显示为不透明）" },
                new MatSpec { name = "A2_Cornea", smoothness = 0.95f, transparent = true,
                              note = "透明高光，Roughness≈0.05（=Smoothness 0.95）" },
                new MatSpec { name = "A2_ScleraWet", smoothness = 0.95f, transparent = true },
                new MatSpec { name = "A2_TopFlowers", normal = satinN, smoothness = 0.5f,
                              note = "交接单写的是 Poliigon Satin/Sheen 布料彩色，但 Textures 里只有 BUMP/NRM/GLOSS/REFL，" +
                                     "没有彩色贴图，所以反照率留空（用白），只接法线" },
            };
            return list;
        }

        static Dictionary<string, Material> BuildMaterials()
        {
            if (!AssetDatabase.IsValidFolder(MatDir))
                Directory.CreateDirectory(MatDir.Replace("Assets/", "")); // 保险
            if (!AssetDatabase.IsValidFolder(MatDir))
                AssetDatabase.CreateFolder("Assets/Models/A2", "Materials");

            var shader = Shader.Find("Standard");
            var result = new Dictionary<string, Material>();
            var missing = new List<string>();

            foreach (var spec in Specs())
            {
                string path = MatDir + "/" + spec.name + ".mat";
                var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (mat == null)
                {
                    mat = new Material(shader);
                    AssetDatabase.CreateAsset(mat, path);
                }
                else mat.shader = shader;

                mat.SetFloat("_Metallic", spec.metallicValue);
                mat.SetFloat("_Glossiness", spec.smoothness);
                mat.SetColor("_Color", Color.white);

                Texture tex;
                tex = LoadTex(spec.albedo, missing);
                if (tex != null) mat.SetTexture("_MainTex", tex);
                tex = LoadTex(spec.normal, missing);
                if (tex != null && tex is Texture2D)
                {
                    mat.SetTexture("_BumpMap", tex);
                    mat.EnableKeyword("_NORMALMAP");
                }
                tex = LoadTex(spec.metallic, missing);
                if (tex != null)
                {
                    mat.SetTexture("_MetallicGlossMap", tex);
                    mat.EnableKeyword("_METALGLOSSMAP");
                }

                if (spec.transparent)
                {
                    mat.SetFloat("_Mode", 3f);            // Transparent
                    mat.SetOverrideTag("RenderType", "Transparent");
                    mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.One);
                    mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                    mat.SetInt("_ZWrite", 0);
                    mat.DisableKeyword("_ALPHATEST_ON");
                    mat.DisableKeyword("_ALPHABLEND_ON");
                    mat.EnableKeyword("_ALPHAPREMULTIPLY_ON");
                    mat.renderQueue = 3000;
                }

                EditorUtility.SetDirty(mat);
                result[spec.name] = mat;

                Debug.Log("[A2] 材质 " + spec.name + "  Albedo=" + (spec.albedo ?? "无") +
                          "  Normal=" + (spec.normal ?? "无") +
                          (spec.metallic != null ? "  Metallic=" + spec.metallic : "") +
                          (string.IsNullOrEmpty(spec.note) ? "" : "  备注：" + spec.note));
            }

            if (missing.Count > 0)
                Debug.LogWarning("[A2] 以下贴图在 Textures 目录里没找到（材质会留空）：" + string.Join(", ", missing));

            AssetDatabase.SaveAssets();
            return result;
        }

        static Texture LoadTex(string shortName, List<string> missing)
        {
            if (string.IsNullOrEmpty(shortName)) return null;
            string[] guids = AssetDatabase.FindAssets(shortName + " t:Texture", new[] { TexDir });
            if (guids != null && guids.Length > 0)
                return AssetDatabase.LoadAssetAtPath<Texture>(AssetDatabase.GUIDToAssetPath(guids[0]));
            missing.Add(shortName);
            return null;
        }

        // ---------------- Prefab ----------------

        static GameObject BuildPrefab(Dictionary<string, Material> mats)
        {
            var fbx = AssetDatabase.LoadAssetAtPath<GameObject>(FbxPath);
            if (fbx == null)
            {
                Debug.LogError("[A2] 找不到 FBX：" + FbxPath);
                return null;
            }

            // ★ 这份 FBX 的结构：根下是「11 个身体网格 + 3 个头发 + Armature」并列。
            //   身体/头发是绑在 Armature 骨骼上的蒙皮网格、挂在根下面（不是 Armature 的子物体），
            //   Armature 里只有眼睛和嘴。所以 Prefab 必须用**整个 FBX 根**，
            //   只拿 Armature 会得到一个"只有眼珠和嘴"的空壳（实测包围盒只有 0.09m）。
            var inst = (GameObject)Object.Instantiate(fbx);
            inst.name = "A2";
            inst.transform.position = Vector3.zero;
            inst.transform.rotation = Quaternion.identity;

            // 按名字挂材质
            int applied = 0, unmatched = 0;
            foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
            {
                var arr = r.sharedMaterials;
                for (int i = 0; i < arr.Length; i++)
                {
                    string matName = arr[i] != null ? arr[i].name : null;
                    var target = MatchMaterial(matName, mats);
                    if (target != null) { arr[i] = target; applied++; }
                    else unmatched++;
                }
                r.sharedMaterials = arr;
            }

            if (!AssetDatabase.IsValidFolder(PrefabDir))
                AssetDatabase.CreateFolder("Assets/Models/A2", "Prefabs");

            var prefab = PrefabUtility.SaveAsPrefabAsset(inst, PrefabPath);
            Object.DestroyImmediate(inst);

            Debug.Log("[A2] Prefab 已生成：" + PrefabPath + "  挂材质槽 " + applied + " 个，未匹配 " + unmatched + " 个");
            return prefab;
        }

        /// <summary>把 FBX 里的材质名映射到我们建的材质上（名字不完全一样，做包含匹配）。</summary>
        static Material MatchMaterial(string fbxMatName, Dictionary<string, Material> mats)
        {
            if (string.IsNullOrEmpty(fbxMatName)) return null;
            string n = fbxMatName.ToLowerInvariant();

            // ★ 眼睛部件必须最先判断：
            //   'sclera surface material' 里含有 "sur-face"，若先判断 face 会被脸部材质抢走。
            if (n.Contains("sclera") && n.Contains("wet")) return Get(mats, "A2_ScleraWet");
            if (n.Contains("sclera")) return Get(mats, "A2_Sclera");
            if (n.Contains("cornea")) return Get(mats, "A2_Cornea");
            if (n.Contains("iris")) return Get(mats, "A2_Iris");

            if (n.Contains("leather")) return Get(mats, "A2_Leather");
            if (n.Contains("shoe")) return Get(mats, "A2_ShoeBottoms");
            if (n.Contains("hair")) return Get(mats, "A2_Hair");
            if (n.Contains("flower")) return Get(mats, "A2_TopFlowers");
            if (n.Contains("damaged")) return Get(mats, "A2_DamagedLegs");
            if (n.Contains("top") && n.Contains("mesh")) return Get(mats, "A2_TopMesh");
            if (n.Contains("top")) return Get(mats, "A2_Top");
            if (n.Contains("mt_body")) return Get(mats, "A2_mt_body_002");
            if (n.Contains("body")) return Get(mats, "A2_Body");
            if (n.Contains("face")) return Get(mats, "A2_Face");
            return Get(mats, "A2_Body");
        }

        static Material Get(Dictionary<string, Material> mats, string key)
        {
            Material m;
            return mats.TryGetValue(key, out m) ? m : null;
        }
    }
}
