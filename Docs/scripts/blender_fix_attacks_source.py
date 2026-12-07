import bpy, math, mathutils, os
OUT = r"D:\0progect_by_unity\fixed_attacks"
JOBS = [
    (r"D:\0progect_by_unity\My project\Assets\Models\Anims\PaladinSlashL.fbx", os.path.join(OUT,"PaladinSlashL_fixed.fbx"), -50.40),
    (r"D:\0progect_by_unity\My project\Assets\Models\Anims\PaladinSlashR.fbx", os.path.join(OUT,"PaladinSlashR_fixed.fbx"), +50.40),
]
def hips_z(arm):
    s = bpy.context.scene; s.frame_set(s.frame_start)
    for b in arm.pose.bones:
        if b.name.split(":")[-1] == "Hips":
            return math.degrees((arm.matrix_world @ b.matrix).to_euler().z)
    return None
for src, dst, delta in JOBS:
    print("FIX", os.path.basename(src), "delta=", round(delta,2))
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=src)
    arm = next(o for o in bpy.data.objects if o.type == "ARMATURE")
    print("  before HipsZ =", round(hips_z(arm),2))
    arm.matrix_world = mathutils.Matrix.Rotation(math.radians(delta), 4, "Z") @ arm.matrix_world
    bpy.context.view_layer.update()
    print("  after  HipsZ =", round(hips_z(arm),2), "  <-- 模型本体也是 0，对齐")
    bpy.ops.export_scene.fbx(filepath=dst, use_selection=False, object_types={"ARMATURE","MESH"},
        bake_anim=True, bake_anim_use_all_bones=True, bake_anim_use_nla_strips=False,
        bake_anim_force_startend_keying=True, axis_forward="-Z", axis_up="Y")
    print("  exported", os.path.exists(dst), os.path.getsize(dst))
print("DONE")
