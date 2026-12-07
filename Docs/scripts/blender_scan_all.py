import bpy, math, os
DIRS = r"D:\0progect_by_unity\My project\Assets\Models\Anims"
FILES = ["WarriorIdle_Fencer","WarriorHitL_Fencer","WarriorHitR_Fencer",
         "PaladinComboL","PaladinComboR","PaladinTripleL","PaladinTripleR",
         "WarriorGuardL_Fencer","WarriorGuardR_Fencer",
         "WarriorGuardHitL_Fencer","WarriorGuardHitR_Fencer",
         "WarriorDeath_Fencer","PlayerDodgeL","PlayerDodgeR"]
print("NAME,HIPS_Z")
for n in FILES:
    p = os.path.join(DIRS, n + ".fbx")
    if not os.path.exists(p):
        print("%-26s MISSING" % n); continue
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=p)
    arm = next((o for o in bpy.data.objects if o.type == "ARMATURE"), None)
    if arm is None:
        print("%-26s NO-ARM" % n); continue
    s = bpy.context.scene; s.frame_set(s.frame_start)
    hz = None
    for b in arm.pose.bones:
        if b.name.split(":")[-1] == "Hips":
            hz = math.degrees((arm.matrix_world @ b.matrix).to_euler().z); break
    print("%-26s %+7.2f" % (n, hz if hz is not None else 0.0))
print("DONE")
