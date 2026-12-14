# 重力走私客：Blender → Unity 匯出（只匯出，不重建場景，手動修改都會保留）
#
# 用法（三選一）：
#   1. Unity 選單「重力走私客 > Blender > 從 Blender 匯出並更新關卡」（會在背景開 Blender 跑這支腳本）
#   2. Blender 的 Scripting 視窗開啟本檔按 Run（匯出目前開著的檔案，記得先存檔不是必要的）
#   3. blender -b Blender/GravitySmuggler_Levels.blend -P Blender/export_to_unity.py
#
# 規則：
#   - 每個名稱以 L 開頭＋數字的 Scene（L1_Museum、L2_Palace、L3_Lab…）各匯出一個 LevelN_xxx.fbx，
#     Props Scene 匯出 Props_Loot.fbx，放到 Assets/GravitySmuggler/Models/。
#   - 只匯出 Mesh 與 Empty；燈光、相機（PreviewCam、預覽用 Sun）留在 Blender。
#   - 座標：Unity 的 LevelSceneBuilder 把關卡根物件繞 Y 轉 180°，所以場景裡 Blender (x, y, z) = Unity (x, z, y)：
#     走廊沿 Blender +Y = Unity +Z，左右不變，1 單位 = 1 公尺。
#   - 遊戲標記是 Empty：Marker_Start、Marker_Checkpoint（可多個，Marker_Checkpoint.001…）、Marker_Goal，
#     Empty 的 +Y 指向玩家前進方向。Unity 讀這些標記放起點、檢查點、終點。
#     沒有標記的關卡，這支腳本會依關卡預設位置自動補上（已存在就不動，可在 Blender 裡自由移動）。

import bpy, math, os, re, sys

BLEND_DIR = os.path.dirname(bpy.data.filepath) if bpy.data.filepath else r"C:\Users\umian\平衡vr\Blender"
PROJECT = os.path.dirname(BLEND_DIR)
FBX_DIR = os.path.join(PROJECT, "Assets", "GravitySmuggler", "Models")

LEVEL_FILES = {"L1_Museum": "Level1_Museum.fbx", "L2_Palace": "Level2_Palace.fbx",
               "L3_Lab": "Level3_Lab.fbx", "Props": "Props_Loot.fbx"}

# 預設標記：(名稱, (x, y), 朝向角度 rot_z 度數；0 = 朝 +Y)
L3_R = 7.5
def _ring(deg, a=0.0):
    th = math.radians(deg)
    x = L3_R - math.cos(th) * L3_R + math.sin(th) * a
    y = math.sin(th) * L3_R + math.cos(th) * a
    return (x, y), -deg

DEFAULT_MARKERS = {
    "L1_Museum": [("Marker_Start", (0, 0.5), 0), ("Marker_Checkpoint", (0, 15.5), 0), ("Marker_Goal", (0, 28.5), 0)],
    "L2_Palace": [("Marker_Start", (0, 0.5), 0), ("Marker_Checkpoint", (6.6, 13.6), -90), ("Marker_Goal", (13.2, 28.0), 0)],
    "L3_Lab": [("Marker_Start", *_ring(0, 0.5)), ("Marker_Checkpoint", *_ring(150)), ("Marker_Goal", *_ring(300, -1.3))],
}


def ensure_markers(sc):
    defaults = DEFAULT_MARKERS.get(sc.name)
    if not defaults:
        return []
    coll_name = sc.name + "_Markers"
    coll = bpy.data.collections.get(coll_name)
    if coll is None:
        coll = bpy.data.collections.new(coll_name)
        sc.collection.children.link(coll)
    added = []
    for name, (x, y), rz in defaults:
        if any(o.name.split(".")[0] == name for o in sc.objects):
            continue
        ob = bpy.data.objects.new(name, None)
        ob.empty_display_type = "SINGLE_ARROW"
        ob.empty_display_size = 0.8
        ob.location = (x, y, 0)
        # 單箭頭 Empty 指向 +Z；先轉到 +Y 再繞 Z 轉朝向，讓 Blender 裡看得到方向
        ob.rotation_euler = (math.radians(-90), 0, math.radians(rz))
        coll.objects.link(ob)
        added.append(name)
    return added


def export_scene(sc, filename):
    os.makedirs(FBX_DIR, exist_ok=True)
    path = os.path.join(FBX_DIR, filename)
    with bpy.context.temp_override(scene=sc, view_layer=sc.view_layers[0]):
        bpy.ops.export_scene.fbx(
            filepath=path, use_selection=False, use_visible=False,
            object_types={"MESH", "EMPTY"},
            apply_scale_options="FBX_SCALE_ALL",
            # -Z forward + Y up + bake：每個物件在 Unity 的旋轉都是 0（整體再由 Unity 端轉 180°）
            axis_forward="-Z", axis_up="Y", bake_space_transform=True,
            mesh_smooth_type="FACE", add_leaf_bones=False, use_mesh_modifiers=True)
    return path


def main():
    out, markers = {}, {}
    for sc in bpy.data.scenes:
        fn = LEVEL_FILES.get(sc.name)
        if fn is None and re.match(r"^L\d+_", sc.name):
            n, rest = sc.name[1:].split("_", 1)
            fn = f"Level{n}_{rest}.fbx"
        if fn is None:
            continue
        markers[sc.name] = ensure_markers(sc)
        out[sc.name] = export_scene(sc, fn)
    if any(markers.values()) and bpy.data.filepath:
        bpy.ops.wm.save_mainfile()
    return {"fbx": out, "markers_added": markers}


result = main()
print("[GravitySmuggler export]", result)
