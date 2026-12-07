import bpy, math
FILES = [
    r"D:\0progect_by_unity\My project\Assets\Models\Anims\PaladinSlashL.fbx",
    r"D:\0progect_by_unity\fixed_attacks\PaladinSlashL_fixed.fbx",
    r"D:\0progect_by_unity\My project\Assets\Models\Anims\PaladinSlashR.fbx",
    r"D:\0progect_by_unity\fixed_attacks\PaladinSlashR_fixed.fbx",
]
for p in FILES:
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=p)
    arm = next((o for o in bpy.data.objects if o.type == "ARMATURE"), None)
    if arm is None:
        print("NONE", p); continue
    s = bpy.context.scene
    s.frame_set(s.frame_start)
    hips = None
    for b in arm.pose.bones:
        if b.name.split(":")[-1] == "Hips":
            hips = b
            break
    wz = math.degrees((arm.matrix_world @ hips.matrix).to_euler().z)
    print("BLENDER %-52s Hips世界Z=%+7.2f  物体旋转=%s" % (
        p.split("\\")[-1], wz,
        tuple(round(math.degrees(a),2) for a in arm.matrix_world.to_euler())))
