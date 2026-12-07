import bpy, math, mathutils, os, shutil

SRC = r"D:\0progect_by_unity\My project\Assets\Models\Anims"
OUT = r"D:\0progect_by_unity\fixed_attacks"

FILES = ["WarriorIdle_Fencer","WarriorHitL_Fencer","WarriorHitR_Fencer",
         "WarriorGuardL_Fencer","WarriorGuardR_Fencer",
         "WarriorGuardHitL_Fencer","WarriorGuardHitR_Fencer",
         "WarriorDeath_Fencer","PlayerDodgeL","PlayerDodgeR"]

def iter_fcurves(action):
    if action is None: return
    fs = getattr(action, "fcurves", None)
    if fs is not None and len(fs) > 0:
        for fc in fs: yield fc
        return
    for layer in getattr(action, "layers", []):
        for strip in getattr(layer, "strips", []):
            for cb in getattr(strip, "channelbags", []):
                for fc in cb.fcurves: yield fc

def hips_z(arm):
    s = bpy.context.scene; s.frame_set(s.frame_start)
    for b in arm.pose.bones:
        if b.name.split(":")[-1] == "Hips":
            return math.degrees((arm.matrix_world @ b.matrix).to_euler().z)
    return None

for n in FILES:
    src = os.path.join(SRC, n + ".fbx")
    dst = os.path.join(OUT, n + "_fixed.fbx")
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=src)
    arm = next(o for o in bpy.data.objects if o.type == "ARMATURE")
    before = hips_z(arm)
    delta = math.radians(-before)

    ad = arm.animation_data
    target = None
    for fc in iter_fcurves(ad.action):
        if fc.data_path == "rotation_euler" and fc.array_index == 2:
            target = fc; break
    if target is None:
        print("RESULT %-26s NO_OBJECT_Z_CURVE" % n); continue

    for kp in target.keyframe_points:
        kp.co.y += delta
        kp.handle_left.y += delta
        kp.handle_right.y += delta
    target.update()

    after = hips_z(arm)
    bpy.ops.export_scene.fbx(filepath=dst, use_selection=False, object_types={"ARMATURE","MESH"},
        bake_anim=True, bake_anim_use_all_bones=True, bake_anim_use_nla_strips=False,
        bake_anim_force_startend_keying=True, axis_forward="-Z", axis_up="Y")
    shutil.copy2(dst, os.path.join(SRC, n + "_fixed.fbx"))
    print("RESULT %-26s %+7.2f -> %+7.2f" % (n, before, after))
print("DONE")
