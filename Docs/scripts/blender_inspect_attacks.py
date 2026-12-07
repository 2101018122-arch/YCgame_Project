import bpy
import math
import sys

paths = [
    r"D:\0progect_by_unity\My project\Assets\Models\Anims\PaladinSlashL.fbx",
    r"D:\0progect_by_unity\My project\Assets\Models\Anims\PaladinSlashR.fbx",
]


def deg(v):
    return tuple(round(math.degrees(a), 2) for a in v)


for path in paths:
    print("=" * 70)
    print("FILE:", path)
    bpy.ops.wm.read_factory_settings(use_empty=True)
    try:
        bpy.ops.import_scene.fbx(filepath=path)
    except Exception as e:
        print("  IMPORT FAILED:", e)
        continue

    print("  objects:")
    for obj in bpy.data.objects:
        line = "    %-28s %-10s loc=%s rot=%s scale=%s" % (
            obj.name, obj.type,
            tuple(round(v, 3) for v in obj.location),
            deg(obj.rotation_euler),
            tuple(round(v, 3) for v in obj.scale),
        )
        print(line)

    arm = next((o for o in bpy.data.objects if o.type == 'ARMATURE'), None)
    if arm is None:
        print("  no armature")
        continue

    print("  armature.data.bones count:", len(arm.data.bones))
    roots = [b for b in arm.data.bones if b.parent is None]
    print("  root bones:", [b.name for b in roots])

    # 帧范围
    scene = bpy.context.scene
    print("  frame range: %s .. %s  fps=%s" % (scene.frame_start, scene.frame_end, scene.render.fps))

    # 打印第 0 帧和最后一帧几个关键骨的世界朝向
    key_bones = ['Hips', 'Root', 'Pelvis']
    for f in (scene.frame_start, scene.frame_end):
        scene.frame_set(f)
        print("  --- frame %s ---" % f)
        for b in arm.pose.bones:
            if b.name.split(':')[-1] in key_bones or b.name in key_bones:
                world = arm.matrix_world @ b.matrix
                print("      %-24s world_rotZ=%.2f  head=%s" % (
                    b.name,
                    math.degrees(world.to_euler().z),
                    tuple(round(v, 3) for v in (arm.matrix_world @ b.head)),
                ))
