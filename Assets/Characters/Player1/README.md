# 主角资产包 Player1

> 《少女千机变》M0 — 主角帕拉丁（Paladin）完整资产归档
> 归档日期：2026-12-08

## 目录结构

```
Assets/Characters/Player1/
├─ Model/
│  └─ Player1_Placeholder.fbx          模型本体（帕拉丁，69 骨，含 Avatar）
├─ Animations/
│  ├─ Player1_Placeholder_Idle.fbx       Idle         3.67s
│  ├─ Player1_Placeholder_HitL.fbx       HitL         1.05s
│  ├─ Player1_Placeholder_HitR.fbx       HitR         1.05s
│  ├─ Player1_Placeholder_SlashL.fbx     SlashL       1.20s
│  ├─ Player1_Placeholder_SlashR.fbx     SlashR       1.20s
│  ├─ Player1_Placeholder_GuardL.fbx     GuardL       1.83s
│  ├─ Player1_Placeholder_GuardR.fbx     GuardR       1.83s
│  ├─ Player1_Placeholder_GuardHitL.fbx  GuardHitL    1.33s
│  ├─ Player1_Placeholder_GuardHitR.fbx  GuardHitR    1.33s
│  ├─ Player1_Placeholder_Death.fbx      Death        3.90s
│  ├─ Player1_Placeholder_DodgeL.fbx     DodgeL       1.43s
│  ├─ Player1_Placeholder_DodgeR.fbx     DodgeR       1.43s
│  ├─ Player1_Placeholder_ComboL.fbx     ComboL       1.37s
│  ├─ Player1_Placeholder_ComboR.fbx     ComboR       1.37s
│  ├─ Player1_Placeholder_TripleL.fbx    TripleL      2.10s
│  └─ Player1_Placeholder_TripleR.fbx    TripleR      2.10s
└─ README.md                             本文件
```

## 资产规格

所有 16 个动作均由彦呈在 Blender 中制作，主程序用统一参数导出：

| 项目 | 值 |
|---|---|
| Armature 旋转 | **(90, 0, -40)** — z-40 系列 |
| Armature 缩放 | **0.01**（Mixamo 标准） |
| 骨骼数 | **69** |
| 网格数 | 4（身体 / 头盔 / 盾 / 剑），全部挂在 Armature 下 |
| 网格四元数 | 与骨架一致 `(0.6645, 0.6645, -0.2418, -0.2418)` |
| 动画类型 | Humanoid（CreateFromThisModel） |

## 导出参数（可复用）

```python
bpy.ops.export_scene.fbx(
    filepath=OUT,
    use_selection=False,
    object_types={"ARMATURE", "MESH"},      # 排除相机/灯光
    use_mesh_modifiers=True,
    bake_anim=True,
    bake_anim_use_all_bones=True,
    bake_anim_use_nla_strips=False,
    bake_anim_force_startend_keying=True,
    add_leaf_bones=False,                   # ★ 关键：否则 69 骨变 86 骨
    axis_forward="-Z",
    axis_up="Y",
    global_scale=1.0,
    apply_unit_scale=True,
    apply_scale_options="FBX_SCALE_NONE",   # 保留 0.01
    bake_space_transform=False,             # 保留 Z=-40 旋转
)
```

## 16 个状态规格表

| 状态 | 时长 | 转身曲线范围 | 最大跳变 | 关键帧 |
|---|---|---|---|---|
| Idle | 3.67s | 0 ~ 4° | 0.1° | 221 |
| HitL | 1.05s | 0 ~ 38° | 6.8° | 65 |
| HitR | 1.05s | -38 ~ 0° | 7.0° | 65 |
| SlashL | 1.20s | -45 ~ 147° | 19.9° | 73 |
| SlashR | 1.20s | -147 ~ 45° | 19.9° | 73 |
| GuardL | 1.83s | 0 ~ 3° | 0.1° | 111 |
| GuardR | 1.83s | -3 ~ 0° | 0.2° | 111 |
| GuardHitL | 1.33s | -1 ~ 42° | 3.5° | 81 |
| GuardHitR | 1.33s | -43 ~ 0° | 3.8° | 81 |
| Death | 3.90s | -181 ~ 0° | 9.6° | 235 |
| DodgeL | 1.43s | -1 ~ 26° | 2.1° | 87 |
| DodgeR | 1.43s | -26 ~ 1° | 2.2° | 87 |
| ComboL | 1.37s | -85 ~ 119° | 22.2° | 84 |
| ComboR | 1.37s | -119 ~ 85° | 22.0° | 84 |
| TripleL | 2.10s | -65 ~ 128° | 17.7° | 128 |
| TripleR | 2.10s | -128 ~ 65° | 17.6° | 128 |

**所有左右动作镜像对称，最大跳变均 ≤ 22.2°，无翻转。**

## 使用方式

### 场景中的朝向配置

```csharp
PlayerAnimRig.bodyBaseYaw = 40f;                              // 基准偏航
animator.transform.localRotation = Quaternion.Euler(0, 40, 0); // PlayerBody 同步
```

两者必须一致，否则 Play 时会被 `PlayerAnimRig.LateUpdate` 的朝向逻辑拉回去。

### 构建器路径

`Assets/Editor/DuelSceneBuilder.cs` 里已更新为新路径：

```
Assets/Characters/Player1/Model/Player1_Placeholder.fbx
Assets/Characters/Player1/Animations/Player1_Placeholder_<动作>.fbx
```

## 历史说明

- 16 个动作原先放在 `Assets/Models/Anims/`，模型在 `Assets/Models/Character/`
- 2026-12-08 统一归档到 `Assets/Characters/Player1/`
- 用 `AssetDatabase.MoveAsset` 移动，GUID 与 meta 完整保留，引用不断
- 原文件备份在 `D:\0progect_by_unity\Z40_Assets\`（16 个 `*_original.fbx`，替换前的版本）
- 导出的 FBX 源在 `D:\0progect_by_unity\1_fbx_export\`（16 个 `z-40*.fbx`）
- Blender 源工程在 `E:\3d模型及动作库\blender中z=-40° 模型\`（16 个 `z-40*.blend`）
