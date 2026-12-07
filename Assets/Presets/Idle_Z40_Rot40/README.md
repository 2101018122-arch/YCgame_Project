# 待机动画预设：FBX Z-40 + localRotY +40

> 制作人彦呈实机验证朝向正确的配置组合。备份保存，供后续复用。

## 配置参数

| 项目 | 值 |
|---|---|
| 源文件 | `Standing Idle.fbx`（D:\0美术资源） |
| Blender 里 Armature 旋转 Z | **-40°** |
| Blender 里 Armature 缩放 | 0.01（Mixamo 惯例） |
| 骨骼数 | 69 |
| Unity 里 `localRotY` | **+40°** |
| 动画时长 | 3.67 秒（221 帧 @ 60fps） |
| 曲线数 | 130 条 |

## 为什么是 -40 / +40

Blender 的 Z 轴偏航 ≈ Unity 的 Y 轴偏航，两边各承担一部分：

```
Blender 侧：Armature 旋转 Z = -40°
Unity  侧：Transform.localRotY = +40°
```

单独只用其中一边都不正，必须两边配合。

## 复用方法

### 场景中使用

1. 找一个带 `Animator` 的角色 GameObject
2. `Avatar` 设为 `Player1_PlaceholderAvatar`（或同源骨架的 Avatar）
3. `Controller` 设为 `Idle_Z40_Rot40.controller`
4. `Transform.localEulerAngles.y` 设为 **40**
5. `applyRootMotion` 设为 **false**

### 换到别的角色上

因为用的是 Humanoid，只要目标角色的骨架是同源的（69 骨 mixamorig），
直接换 Controller 即可，`localRotY=40` 这个补偿值保持不变。

## 本预设包含的资产

```
Assets/Presets/Idle_Z40_Rot40/
├─ Idle_Z40.fbx                 ← 源动画（Armature Z=-40°）
├─ Idle_Z40_Rot40.anim          ← 提取的动画片段（3.67s / 130 曲线）
├─ Idle_Z40_Rot40.controller    ← 只含这一个待机状态的控制器
└─ README.md                    ← 本文件
```

## 排查过程中的关键教训

1. **不要用骨骼坐标推算朝向**
   - 脚趾法、肩线法在本动作上会得出互相矛盾的结论（105.9° vs 111.7°）
   - 最终以实机目视结果为准

2. **Blender 导出必须关掉叶子骨**
   - `add_leaf_bones=False`，否则 69 骨会变成 86 骨

3. **保留原始旋转，不要烘焙**
   - `bake_space_transform=False`
   - `apply_scale_options="FBX_SCALE_NONE"`
   - 否则 Z=-40 会被烘进动画数据，导致偏差

4. **网格要挂在 Armature 下**
   - `.blend` 里 4 个网格的 parent 设为 Armature，旋转才会跟随
   - 独立的网格对象需要单独处理，容易出错

## 相关文件位置

| 内容 | 路径 |
|---|---|
| Blender 源工程 | `E:\3d模型及动作库\blender中z=-40° 模型\1.blend` |
| 导出的 FBX | `D:\0progect_by_unity\1_fbx_export\1.fbx` |
| 本预设 | `Assets/Presets/Idle_Z40_Rot40/` |
| 当前使用处 | 场景 `Duel_Arena` 里的 `PlayerCopy` |
