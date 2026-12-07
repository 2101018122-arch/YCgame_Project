import bpy, math, mathutils
p = r"D:\0progect_by_unity\My project\Assets\Models\Character\MalePaladin.fbx"
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=p)
arm = next(o for o in bpy.data.objects if o.type == "ARMATURE")
s = bpy.context.scene
s.frame_set(s.frame_start)
def head(name):
    for b in arm.pose.bones:
        if b.name.split(":")[-1] == name:
            return arm.matrix_world @ b.head
    return None
pairs = [("LeftFoot","LeftToeBase"), ("RightFoot","RightToeBase")]
for foot, toe in pairs:
    hf, ht = head(foot), head(toe)
    if hf is None or ht is None:
        print("MISSING", foot, toe); continue
    v = (ht - hf)
    ang = math.degrees(math.atan2(v.x, -v.y))   # 相对 -Y（Blender 前方）
    print("%-16s 脚趾相对脚跟方向=(%+.3f, %+.3f)  偏航=%+.2f deg" % (foot, v.x, v.y, ang))
# 头部朝向：用 head 骨骼的矩阵 Y 轴（骨骼朝向不一定等脸朝向，仅参考）
hb = None
for b in arm.pose.bones:
    if b.name.split(":")[-1] == "Head":
        hb = b; break
if hb:
    m = (arm.matrix_world @ hb.matrix).to_3x3()
    for axis_name, col in (("bone-Y", 1), ("bone-Z", 2)):
        v = m.col[col]
        ang = math.degrees(math.atan2(v.x, -v.y))
        print("Head %s 偏航=%+.2f deg" % (axis_name, ang))
print("DONE")
