# 《少女千机变》M0 — v0.6-stable

**版本号**：`v0.6-stable`
**提交**：`8d97630`
**日期**：2026-12-08
**Unity**：2022.3.62f3c1

> 这一版清理掉了大部分影响手感和表现的 bug，可以作为后续开发的稳定基线。

---

## 一、这一版修掉的主要问题

### 1. 三连击

| 问题 | 根因 | 修法 |
|---|---|---|
| 右三连第三刀串成「左三连」动画 | `useLeftTailForRightTriple` 开关为 true | 关闭开关，三刀都播自己的动画 |
| 三连第 2、3 刀播同一片段的相邻段 | 第 1 刀后直接接 Triple，没走 Combo | 改成三段拼接 `Slash → Combo → Triple` |
| 第三刀动画完全不播 | `Animator.Play` 第 3 参是归一化时间，代码传了「秒」 | 改为 `offset / length` |
| 连段切入时刻错位 50ms | 用 `tripleContact1`(520ms) 当切入点，实际第 1 刀判定在 470ms | 改用 `GetPlayerContactTime` |
| 连段切换时身体被「硬转」90° | 跨片段 0.15s 融合期内两套转身轨迹插值 | 改硬切 `animator.Play` |
| 身体 Y 轴歪到 304° | `GetCurrentStateTime` 混用了两个状态来源 | 加状态校验（shortNameHash 比对） |

**最终连段时序**（每段都从上一刀的实际判定时刻切入）：

```
右：SlashR 470ms 判定 → ComboR @470 → 820ms 判定 → TripleR @820 → 1310ms 判定
左：SlashL 440ms 判定 → ComboL @440 → 875ms 判定 → TripleL @875 → 1370ms 判定
```

### 2. 主角死亡动画

| 问题 | 根因 | 修法 |
|---|---|---|
| 骨架不移动、原地倒下 | `LateUpdate` 里 `if (dead) return` 跳过所有重放 | 死亡仍执行位移/朝向重放 |
| 尸体滑回原点 | 位移曲线用默认 `closeLoop=true`，末帧归零 | Death 单独用 `closeLoop=false` |
| 倒地后在地上打转 | 转身曲线用「前向量投影」算角度，躺平时 atan2 噪声炸出 180° 假转身 | 改用 **Swing-Twist 分解**取偏航量 |
| 往右前方滑而非正前 | 位移 X 分量来自 RootT，符号与真实世界位移相反 | 改成**直接采样骨骼世界位置**，并把横向分量归零 |

**实测**：死亡时骨骼前扑 0.907m、下沉 0.631m，水平角 0.00°（完全正前方）。

### 3. 攻击起手的「融合期」

**现象**：游戏逻辑已经进入抬手（`State = Windup`），但动画还停在 Idle、`IsInTransition = True`、姿势是两个动画的插值。

| 角色 | 原过渡 | 现在 |
|---|---|---|
| 敌人攻击 | `CrossFadeInFixedTime` 0.12s | **硬切 `Play()`** |
| 主角攻击 | `CrossFadeInFixedTime` 0.2s | **硬切 `Play()`** |

防御 / 闪避 / 受击 / 回待机仍保留平滑过渡。

### 4. 敌人动画与朝向

- 敌人的 7 个动画（Idle / SlashL / SlashR / HitL / HitR / DodgeL / DodgeR）换成主角 z-40 最新版
  - 踩坑：替换后 Idle/HitL/HitR 动画片段为空 —— 旧 `.meta` 让 `animationType` 变成 Generic（700 条骨骼路径曲线），需强制改回 Human（130 条 Muscle 曲线）
- 敌人转身曲线恢复重放，与主角同一套口径（`曲线值 + baseYaw`）
- 敌人左右攻击状态映射对调（`attackStateL=SlashR`、`attackStateR=SlashL`）
- `baseYaw = 220`（40 动画基准 + 180 面向玩家）

### 5. 其他

- 主角左三连击换成新版（TripleL 2.10s），并确认 `stateBaseYaw = 2.59°` 与其他左向动作一致
- 主角左格挡/右格挡统一（右格挡用左格挡复制）
- 攻击判定帧按制作人实测更新：单刀 440/470ms、二连第二刀 875/830ms、右三连第三刀 1310ms

---

## 二、当前动画规格

### 主角 16 个状态

| 状态 | 时长 | 转身曲线范围 |
|---|---|---|
| Idle | 3.67s | 0.0 ~ 3.9° |
| HitL / HitR | 1.05s | 0 ~ 38.4 / -38.4 ~ 0 |
| SlashL / SlashR | 1.20s | -45 ~ +148 / -148 ~ +45 |
| GuardL / GuardR | 1.83s | 0 ~ 3.2（两者相同）|
| GuardHitL / GuardHitR | 1.33s | 0 ~ 42 / -42 ~ 0 |
| Death | 3.90s | -79 ~ 0（不闭合）|
| DodgeL / DodgeR | 1.43s | -1 ~ 26 / -26 ~ 1 |
| ComboL / ComboR | 1.37s | -85 ~ +119 / -119 ~ +85 |
| TripleL / TripleR | 2.10s | -65 ~ +128 / -128 ~ +65 |

### 敌人 8 个状态

同主角（Death 保持旧版），`baseYaw = 220`。

---

## 三、关键技术约束（改动资产前必读）

### FBX 导出参数（Blender → Unity）

```python
bpy.ops.export_scene.fbx(
    object_types={"ARMATURE","MESH"},
    add_leaf_bones=False,              # ★ 必须，否则骨骼 69→86，Humanoid 映射失败
    axis_forward="-Z", axis_up="Y",
    apply_scale_options="FBX_SCALE_NONE",   # 保持 0.01 缩放
    bake_space_transform=False,             # 保留 Armature 旋转
    bake_anim=True, bake_anim_use_all_bones=True)
```

### Armature 旋转约定

- 现有动作统一 `(90, 0, -40)`，缩放 `0.01`，69 骨骼，4 网格挂 Armature 下
- **改 Z 轴会影响 `stateBaseYaw`（片段绝对开场朝向），但不影响转身曲线**（曲线是相对变化）

### Unity API 语义差异（踩过的坑）

```csharp
CrossFadeInFixedTime(state, blend, layer, time)   // 第 4 参是【秒】
Animator.Play(state, layer, normalizedTime)       // 第 3 参是【归一化 0~1】
```

### 动画导入设置

- 必须是 `animationType = Human` + `avatarSetup = CreateFromThisModel`
- 否则得到 Generic 的骨骼路径曲线，Humanoid Animator 吃不到

---

## 四、已知遗留 / 未完成

| 项 | 说明 |
|---|---|
| 敌人右攻击朝向 | `baseYaw = 220` 时右攻击方向仍需确认；`AttackYawOffsetR` 字段可用但当前为 0 |
| 刀光拖尾手感 | 8 段 / 0.14s 生命周期，最终参数待定 |
| 敌人 Death | 仍是 2026-12-07 旧版（制作人确认保持） |
| 慢动作热键 | `DevCheats.SlowMotion` 可用，无快捷键绑定 |

---

## 五、调试工具

Tab 面板（DevCheats）：
- 无限体力 / 无敌 / 敌人 100% 闪避
- **完全自由**（关掉所有限位和朝向修正）
- 慢放、镜头俯仰
- 一键连击：小键盘 2/3 = 左二连/左三联，5/6 = 右二连/右三联

代码开关：
- `DevCheats.LogComboTiming` — 打印连段切入时序（默认关闭）

---

## 六、回退点

```bash
git tag                          # 查看所有版本
git log --oneline v0.5-feel..HEAD  # 本版所有改动
```

上一版：`v0.5-feel`
本版：`v0.6-stable`

资产备份目录：`D:\0progect_by_unity\Z40_Assets\`（16 个主角 FBX 原件 + 敌人动画备份）
导出目录：`D:\0progect_by_unity\1_fbx_export\`
