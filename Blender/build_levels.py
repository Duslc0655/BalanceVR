# 重力走私客：前兩關簡易場景生成腳本（Blender 5.x）
# 執行：在 Blender 的 Scripting 視窗開啟本檔後按 Run，或 blender -b -P build_levels.py
# 產生三個 Scene：L1_Museum、L2_Palace、Props，並匯出 FBX 到 Unity 專案。
# 只想重新匯出（保留手動修改）請用 export_to_unity.py。
# 座標：Blender (x, y, z) 匯出後對應 Unity (x, z, y)，走廊沿 Blender +Y = Unity +Z，
# 尺寸與 WhiteboxSceneBuilder 一致（寬 3.2 m，起點 z=0.5，第一關長 30 m）。

import bpy, bmesh, math, os
from mathutils import Matrix, Vector

ROOT = r"C:\Users\umian\平衡vr\Blender"   # 專案內 Blender 資料夾
PROJECT = os.path.dirname(ROOT)
FBX_DIR = os.path.join(PROJECT, "Assets", "GravitySmuggler", "Models")
BLEND_PATH = os.path.join(ROOT, "GravitySmuggler_Levels.blend")

HALF = 1.6   # 走廊半寬
WALL_T = 0.2

# ---------------------------------------------------------------- 工具
MATS = {}

def mat(name, color, metallic=0.0, rough=0.6, emit=None, emit_strength=0.0, alpha=1.0):
    full = "GS_" + name
    m = bpy.data.materials.get(full) or bpy.data.materials.new(full)
    m.use_nodes = True
    b = m.node_tree.nodes.get("Principled BSDF")
    b.inputs["Base Color"].default_value = (*color, 1)
    b.inputs["Metallic"].default_value = metallic
    b.inputs["Roughness"].default_value = rough
    if emit:
        b.inputs["Emission Color"].default_value = (*emit, 1)
        b.inputs["Emission Strength"].default_value = emit_strength
    if alpha < 1:
        b.inputs["Alpha"].default_value = alpha
        if hasattr(m, "surface_render_method"):
            m.surface_render_method = "BLENDED"
    m.diffuse_color = (*color, alpha)
    MATS[name] = m
    return m

def _obj(name, coll, bm, material, loc=(0, 0, 0), rot_z=0.0, smooth=False):
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me); bm.free()
    for p in me.polygons:
        p.use_smooth = smooth
    if material:
        me.materials.append(material)
    ob = bpy.data.objects.new(name, me)
    ob.location = loc
    ob.rotation_euler.z = rot_z
    coll.objects.link(ob)
    return ob

def box(name, coll, center, size, material, rot_z=0.0):
    bm = bmesh.new()
    bmesh.ops.create_cube(bm, size=1.0, matrix=Matrix.Diagonal((*size, 1)))
    return _obj(name, coll, bm, material, center, rot_z)

def cyl(name, coll, center, r1, r2, depth, material, segs=16, caps=True, smooth=True):
    bm = bmesh.new()
    bmesh.ops.create_cone(bm, cap_ends=caps, cap_tris=False, segments=segs,
                          radius1=r1, radius2=r2, depth=depth)
    return _obj(name, coll, bm, material, center, smooth=smooth)

def sphere(name, coll, center, r, material, subdiv=1):
    bm = bmesh.new()
    bmesh.ops.create_icosphere(bm, subdivisions=subdiv, radius=r)
    return _obj(name, coll, bm, material, center)

def new_scene(name):
    old = bpy.data.scenes.get(name)
    if old:
        for ob in list(old.objects):
            bpy.data.objects.remove(ob, do_unlink=True)
        bpy.data.scenes.remove(old)
    sc = bpy.data.scenes.new(name)
    sc.unit_settings.system = "METRIC"
    return sc

def sub(sc, name):
    c = bpy.data.collections.new(sc.name + "_" + name)
    sc.collection.children.link(c)
    return c

def preview_light(sc):
    ld = bpy.data.lights.new(sc.name + "_Sun", "SUN")
    ld.energy = 2.0
    ob = bpy.data.objects.new(sc.name + "_Sun", ld)
    ob.rotation_euler = (math.radians(50), 0, math.radians(30))
    sc.collection.objects.link(ob)

# ---------------------------------------------------------------- 道具
def sapphire(coll, loc, name="Prop_Sapphire"):
    bm = bmesh.new()
    # 冠部（上）與亭部（下）組成一顆八面切割寶石，約 6 cm
    bmesh.ops.create_cone(bm, cap_ends=True, segments=8, radius1=0.03, radius2=0.018,
                          depth=0.012, matrix=Matrix.Translation((0, 0, 0.006)))
    bmesh.ops.create_cone(bm, cap_ends=True, segments=8, radius1=0.0, radius2=0.03,
                          depth=0.03, matrix=Matrix.Translation((0, 0, -0.015)))
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-4)
    return _obj(name, coll, bm, MATS["sapphire"], loc)

def goblet(coll, loc, name="Prop_GoldenGoblet"):
    x, y, z = loc
    root = bpy.data.objects.new(name, None)
    root.location = loc
    coll.objects.link(root)
    parts = [
        cyl(name + "_Base", coll, (0, 0, 0.005), 0.04, 0.035, 0.01, MATS["gold"], 24),
        cyl(name + "_Stem", coll, (0, 0, 0.05), 0.009, 0.009, 0.08, MATS["gold"], 12),
        cyl(name + "_Knot", coll, (0, 0, 0.05), 0.016, 0.016, 0.015, MATS["gold"], 12),
        cyl(name + "_Cup", coll, (0, 0, 0.13), 0.014, 0.045, 0.08, MATS["gold"], 24, caps=False),
        cyl(name + "_CupFloor", coll, (0, 0, 0.092), 0.017, 0.017, 0.004, MATS["gold"], 24),
        cyl(name + "_Wine", coll, (0, 0, 0.155), 0.036, 0.036, 0.003, MATS["wine"], 24),
    ]
    for p in parts:
        p.parent = root
    return root

# ---------------------------------------------------------------- 材質
def build_materials():
    mat("wood_floor", (0.28, 0.17, 0.09), rough=0.5)
    mat("museum_wall", (0.86, 0.83, 0.75), rough=0.9)
    mat("ceiling", (0.92, 0.92, 0.9), rough=0.9)
    mat("light_panel", (1, 1, 1), emit=(1.0, 0.97, 0.9), emit_strength=4)
    mat("trim_dark", (0.12, 0.12, 0.13), rough=0.5)
    mat("rug_navy", (0.08, 0.12, 0.25), rough=1.0)
    mat("frame_gold", (0.75, 0.56, 0.2), metallic=1, rough=0.35)
    mat("pedestal", (0.95, 0.95, 0.95), rough=0.4)
    mat("glass", (0.8, 0.9, 1.0), rough=0.05, alpha=0.2)
    mat("velvet_navy", (0.05, 0.06, 0.2), rough=1.0)
    mat("sapphire", (0.05, 0.2, 0.9), rough=0.05, emit=(0.1, 0.3, 1.0), emit_strength=0.6)
    mat("door_wood", (0.35, 0.2, 0.1), rough=0.6)
    mat("exit_sign", (0.1, 0.8, 0.3), emit=(0.1, 1.0, 0.3), emit_strength=5)
    for i, c in enumerate([(0.55, 0.25, 0.15), (0.2, 0.35, 0.5), (0.35, 0.45, 0.25),
                           (0.6, 0.5, 0.3), (0.3, 0.2, 0.35)]):
        mat(f"canvas{i}", c, rough=0.9)
    # 宮殿
    mat("marble", (0.86, 0.85, 0.82), rough=0.25)
    mat("palace_wall", (0.93, 0.88, 0.76), rough=0.8)
    mat("wainscot", (0.55, 0.12, 0.14), rough=0.7)
    mat("carpet_red", (0.5, 0.04, 0.07), rough=1.0)
    mat("pillar_white", (0.95, 0.94, 0.9), rough=0.4)
    mat("gold", (1.0, 0.75, 0.25), metallic=1, rough=0.25)
    mat("bulb", (1, 1, 1), emit=(1.0, 0.85, 0.6), emit_strength=6)
    mat("velvet_red", (0.4, 0.03, 0.06), rough=1.0)
    mat("wine", (0.35, 0.0, 0.05), rough=0.05)
    # 秘密實驗室
    mat("lab_floor", (0.16, 0.17, 0.19), metallic=0.6, rough=0.45)
    mat("lab_wall", (0.78, 0.8, 0.82), rough=0.6)
    mat("lab_ceiling", (0.55, 0.57, 0.6), rough=0.7)
    mat("lab_trim", (0.1, 0.11, 0.13), metallic=0.8, rough=0.35)
    mat("steel", (0.7, 0.72, 0.75), metallic=1, rough=0.3)
    mat("lab_glass", (0.55, 0.8, 1.0), rough=0.05, alpha=0.25)
    mat("hazard_yellow", (0.95, 0.7, 0.05), rough=0.5)
    mat("light_strip", (1, 1, 1), emit=(0.8, 0.95, 1.0), emit_strength=6)
    mat("reactor_core", (0.1, 0.8, 1.0), emit=(0.1, 0.85, 1.0), emit_strength=12)
    mat("chamber_floor", (0.06, 0.07, 0.09), metallic=0.5, rough=0.5)
    mat("button_glow", (1.0, 0.6, 0.1), emit=(1.0, 0.55, 0.1), emit_strength=6)
    mat("serum", (0.2, 1.0, 0.3), emit=(0.2, 1.0, 0.3), emit_strength=3)

# ---------------------------------------------------------------- 第一關：博物館（直線）
def build_level1():
    sc = new_scene("L1_Museum")
    env, deco, props = sub(sc, "Env"), sub(sc, "Deco"), sub(sc, "Props")
    L0, L1, H = -2.0, 32.0, 3.0
    cy, ln = (L0 + L1) / 2, (L1 - L0)
    W = HALF * 2 + WALL_T * 2

    box("Floor", env, (0, cy, -0.05), (W, ln, 0.1), MATS["wood_floor"])
    box("Ceiling", env, (0, cy, H + 0.05), (W, ln, 0.1), MATS["ceiling"])
    for s in (-1, 1):
        box(f"Wall_{'L' if s < 0 else 'R'}", env, (s * (HALF + WALL_T / 2), cy, H / 2), (WALL_T, ln, H), MATS["museum_wall"])
        box(f"Baseboard_{s}", deco, (s * (HALF - 0.02), cy, 0.06), (0.04, ln, 0.12), MATS["trim_dark"])
        box(f"Molding_{s}", deco, (s * (HALF - 0.02), cy, H - 0.1), (0.04, ln, 0.08), MATS["trim_dark"])
    box("Wall_Back", env, (0, L0 - WALL_T / 2, H / 2), (W, WALL_T, H), MATS["museum_wall"])
    box("Wall_End", env, (0, L1 + WALL_T / 2, H / 2), (W, WALL_T, H), MATS["museum_wall"])
    box("Rug", deco, (0, 15, 0.003), (1.4, 30, 0.006), MATS["rug_navy"])

    for i, y in enumerate(range(1, 32, 6)):
        box(f"CeilingLight_{i}", deco, (0, y, H - 0.01), (1.2, 1.2, 0.02), MATS["light_panel"])

    # 牆上畫作
    for i, y in enumerate([4, 10, 16, 22, 28]):
        for s in (-1, 1):
            k = (i * 2 + (s > 0)) % 5
            fx = s * (HALF - 0.02)
            box(f"Frame_{i}_{s}", deco, (fx, y, 1.65), (0.04, 1.2, 0.9), MATS["frame_gold"])
            box(f"Canvas_{i}_{s}", deco, (fx - s * 0.022, y, 1.65), (0.01, 1.04, 0.74), MATS[f"canvas{k}"])
            box(f"Label_{i}_{s}", deco, (fx, y + 0.75, 1.1), (0.02, 0.16, 0.1), MATS["pedestal"])

    # 起點：藍寶石展示櫃
    px, py = -1.15, 0.5
    box("Pedestal", props, (px, py, 0.5), (0.5, 0.5, 1.0), MATS["pedestal"])
    box("Cushion", props, (px, py, 1.02), (0.2, 0.2, 0.04), MATS["velvet_navy"])
    sapphire(props, (px, py, 1.08), "Display_Sapphire")
    box("GlassCase", props, (px, py, 1.2), (0.4, 0.4, 0.4), MATS["glass"])

    # 終點：出口門
    box("ExitDoor", env, (0, L1 - 0.03, 1.2), (1.6, 0.06, 2.4), MATS["door_wood"])
    box("ExitDoorFrame", deco, (0, L1 - 0.02, 1.25), (1.8, 0.04, 2.5), MATS["trim_dark"])
    box("ExitSign", deco, (0, L1 - 0.05, 2.7), (0.6, 0.04, 0.2), MATS["exit_sign"])
    preview_light(sc)
    return sc

# ---------------------------------------------------------------- 第二關：皇家宮殿（轉彎）
def offset_polyline(pts, d):
    out = []
    n = len(pts)
    for i in range(n):
        p = Vector(pts[i])
        ns = []
        if i > 0:
            t = (p - Vector(pts[i - 1])).normalized(); ns.append(Vector((-t.y, t.x)))
        if i < n - 1:
            t = (Vector(pts[i + 1]) - p).normalized(); ns.append(Vector((-t.y, t.x)))
        if len(ns) == 1:
            out.append(p + ns[0] * d)
        else:
            m = (ns[0] + ns[1]).normalized()
            out.append(p + m * (d / m.dot(ns[0])))
    return out

def strip(name, coll, a, b, width, height, z, material, ext_a=0.0, ext_b=0.0):
    a, b = Vector(a), Vector(b)
    t = (b - a).normalized()
    a2, b2 = a - t * ext_a, b + t * ext_b
    mid = (a2 + b2) / 2
    return box(name, coll, (mid.x, mid.y, z), ((b2 - a2).length, width, height), material,
               rot_z=math.atan2(t.y, t.x))

def build_level2():
    sc = new_scene("L2_Palace")
    env, deco, props = sub(sc, "Env"), sub(sc, "Deco"), sub(sc, "Props")
    H = 4.0
    path = [(0, -2), (0, 13.6), (13.2, 13.6), (13.2, 30)]  # 直走 → 右轉 → 左轉 → 直走
    segs = list(zip(path[:-1], path[1:]))
    W = HALF * 2 + WALL_T * 2
    last = len(segs) - 1

    for i, (a, b) in enumerate(segs):
        e = HALF + WALL_T
        strip(f"Floor_{i}", env, a, b, W, 0.1, -0.05, MATS["marble"], e if i else 0, e if i < last else 0)
        strip(f"Ceiling_{i}", env, a, b, W, 0.1, H + 0.05, MATS["ceiling"], e if i else 0, e if i < last else 0)
        strip(f"Carpet_{i}", deco, a, b, 1.4, 0.006, 0.003 + i * 0.0005, MATS["carpet_red"], 0.7 if i else 0, 0.7 if i < last else 0)

    for s, side in ((1, "L"), (-1, "R")):
        for tag, d, th, hgt, z, m in (
            ("Wall", HALF + WALL_T / 2, WALL_T, H, H / 2, "palace_wall"),
            ("Wainscot", HALF - 0.015, 0.03, 1.0, 0.5, "wainscot"),
            ("GoldBand", HALF - 0.02, 0.04, 0.15, H - 0.35, "gold"),
        ):
            line = offset_polyline(path, s * d)
            for i in range(len(line) - 1):
                strip(f"{tag}_{side}{i}", env if tag == "Wall" else deco, line[i], line[i + 1],
                      th, hgt, z, MATS[m], th / 2, th / 2)

    # 兩端牆
    for nm, p, q in (("Wall_Start", path[0], path[1]), ("Wall_End", path[-1], path[-2])):
        p, q = Vector(p), Vector(q)
        t = (p - q).normalized()
        c = p + t * (WALL_T / 2)
        box(nm, env, (c.x, c.y, H / 2), (W, WALL_T, H), MATS["palace_wall"], rot_z=math.atan2(t.y, t.x) - math.pi / 2)

    # 柱子（半嵌在牆內）
    k = 0
    for (a, b) in segs:
        a, b = Vector(a), Vector(b)
        t = (b - a).normalized(); n = Vector((-t.y, t.x))
        L = (b - a).length
        d = 1.5
        while d < L - 1.5:
            for s in (-1, 1):
                p = a + t * d + n * s * HALF
                cyl(f"Pillar_{k}", deco, (p.x, p.y, H / 2), 0.2, 0.2, H, MATS["pillar_white"], 16)
                box(f"PillarBase_{k}", deco, (p.x, p.y, 0.08), (0.5, 0.5, 0.16), MATS["gold"])
                box(f"PillarCap_{k}", deco, (p.x, p.y, H - 0.08), (0.5, 0.5, 0.16), MATS["gold"])
                k += 1
            d += 3.5

    # 吊燈
    k = 0
    for (a, b) in segs:
        a, b = Vector(a), Vector(b)
        t = (b - a).normalized(); L = (b - a).length
        d = 3.0
        while d < L:
            p = a + t * d
            cyl(f"ChandRod_{k}", deco, (p.x, p.y, H - 0.3), 0.015, 0.015, 0.6, MATS["gold"], 8)
            cyl(f"ChandRing_{k}", deco, (p.x, p.y, H - 0.62), 0.35, 0.3, 0.06, MATS["gold"], 16)
            sphere(f"ChandBulb_{k}", deco, (p.x, p.y, H - 0.72), 0.12, MATS["bulb"])
            k += 1
            d += 5.0

    # 起點：黃金酒杯展示台
    px, py = -1.15, 0.5
    box("Pedestal", props, (px, py, 0.5), (0.5, 0.5, 1.0), MATS["pillar_white"])
    box("PedestalTrim", props, (px, py, 0.98), (0.54, 0.54, 0.04), MATS["gold"])
    box("Cushion", props, (px, py, 1.02), (0.22, 0.22, 0.04), MATS["velvet_red"])
    goblet(props, (px, py, 1.04), "Display_GoldenGoblet")

    # 終點：出口門
    ex, ey = path[-1]
    box("ExitDoor", env, (ex, ey - 0.03, 1.4), (1.8, 0.06, 2.8), MATS["door_wood"])
    box("ExitDoorFrame", deco, (ex, ey - 0.02, 1.45), (2.0, 0.04, 2.9), MATS["gold"])
    box("ExitSign", deco, (ex, ey - 0.05, 3.2), (0.6, 0.04, 0.2), MATS["exit_sign"])
    preview_light(sc)
    return sc

# ---------------------------------------------------------------- 第三關：秘密實驗室（圓環）
L3_R = 7.5                    # 走廊中線半徑（圓心在起點右手邊 R 公尺）
L3_C = Vector((L3_R, 0.0))
L3_H = 3.2
L3_END = math.radians(300)    # 沿圓環走 300° ≈ 39 m 到電梯
L3_START = -2.0 / L3_R        # 起點後方 2 m 的牆（與前兩關一致）

def ring_pos(th, a=0.0, o=0.0):
    """th：沿圓環的進度角；a：沿切線前進；o：往外側（玩家左手）偏移。"""
    u = Vector((-math.cos(th), math.sin(th)))
    t = Vector((math.sin(th), math.cos(th)))
    return L3_C + u * (L3_R + o) + t * a

def ring_rot(th):
    return math.atan2(math.cos(th), math.sin(th))   # 讓 box 的 X 軸沿切線

def ring_box(name, coll, th, size, material, a=0.0, o=0.0, z=0.0):
    p = ring_pos(th, a, o)
    return box(name, coll, (p.x, p.y, z), size, material, rot_z=ring_rot(th))

def arc_band(name, coll, r0, r1, z0, z1, a0, a1, material, seg_deg=4.0):
    full = abs(abs(a1 - a0) - 2 * math.pi) < 1e-6
    n = max(1, math.ceil(abs(a1 - a0) / math.radians(seg_deg)))
    bm = bmesh.new()
    rings = []
    for i in range(n + 1):
        th = a0 + (a1 - a0) * i / n
        u = Vector((-math.cos(th), math.sin(th)))
        ring = []
        for r, z in ((r0, z0), (r1, z0), (r1, z1), (r0, z1)):
            p = L3_C + u * r
            ring.append(bm.verts.new((p.x, p.y, z)))
        rings.append(ring)
    if full:
        rings[-1] = rings[0]
    for i in range(n):
        a, b = rings[i], rings[i + 1]
        if a is b:
            continue
        for k in range(4):
            bm.faces.new((a[k], a[(k + 1) % 4], b[(k + 1) % 4], b[k]))
    if not full:
        bm.faces.new(rings[0][::-1]); bm.faces.new(rings[-1])
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    return _obj(name, coll, bm, material)

def serum_vial(coll, loc, name="Prop_SerumVial"):
    root = bpy.data.objects.new(name, None)
    root.location = loc
    coll.objects.link(root)
    parts = [
        cyl(name + "_CapBottom", coll, (0, 0, 0.008), 0.024, 0.024, 0.016, MATS["steel"], 16),
        cyl(name + "_Liquid", coll, (0, 0, 0.055), 0.016, 0.016, 0.075, MATS["serum"], 16),
        cyl(name + "_Glass", coll, (0, 0, 0.058), 0.02, 0.02, 0.085, MATS["lab_glass"], 16),
        cyl(name + "_CapTop", coll, (0, 0, 0.108), 0.024, 0.024, 0.016, MATS["steel"], 16),
    ]
    for p in parts:
        p.parent = root
    return root

def build_level3():
    sc = new_scene("L3_Lab")
    env, deco, props = sub(sc, "Env"), sub(sc, "Deco"), sub(sc, "Props")
    H, R = L3_H, L3_R
    ri, ro = R - HALF, R + HALF                       # 走廊內／外側牆面
    tau = 2 * math.pi
    play0, play1 = L3_START, L3_END

    # 整圈地板、天花板與內外牆
    arc_band("Floor", env, ri - WALL_T, ro + WALL_T, -0.1, 0.0, 0, tau, MATS["lab_floor"])
    arc_band("Ceiling", env, ri - WALL_T, ro + WALL_T, H, H + 0.1, 0, tau, MATS["lab_ceiling"])
    arc_band("Wall_Outer", env, ro, ro + WALL_T, 0, H, 0, tau, MATS["lab_wall"])
    # 內牆：上下實牆 + 中段觀察窗（看得到中央反應爐），非遊玩區段補成實牆
    arc_band("Wall_Inner_Low", env, ri - WALL_T, ri, 0, 1.0, 0, tau, MATS["lab_wall"])
    arc_band("Wall_Inner_High", env, ri - WALL_T, ri, 2.4, H, 0, tau, MATS["lab_wall"])
    arc_band("Window_Inner", env, ri - 0.12, ri - 0.08, 1.0, 2.4, play0, play1, MATS["lab_glass"])
    arc_band("Wall_Inner_Mid", env, ri - WALL_T, ri, 1.0, 2.4, play1, play0 + tau, MATS["lab_wall"])

    # 起點牆
    ring_box("Wall_Start", env, play0, (WALL_T, 2 * HALF + 2 * WALL_T, H), MATS["lab_wall"],
             a=-WALL_T / 2, z=H / 2)

    # 窗框直櫺、牆面結構肋、天花板橫樑
    k = 0
    th = play0 + math.radians(6)
    while th < play1 - math.radians(3):
        ring_box(f"Mullion_{k}", deco, th, (0.08, 0.24, 1.4), MATS["lab_trim"], o=-HALF - 0.1, z=1.7)
        k += 1
        th += math.radians(10)
    for k, deg in enumerate(range(0, 300, 20)):
        th = math.radians(deg + 10)
        ring_box(f"Rib_Outer_{k}", deco, th, (0.2, 0.12, H), MATS["lab_trim"], o=HALF - 0.06, z=H / 2)
        ring_box(f"Rib_Ceiling_{k}", deco, th, (0.2, 2 * HALF, 0.14), MATS["lab_trim"], z=H - 0.07)
        ring_box(f"Rib_Inner_{k}", deco, th, (0.2, 0.12, H), MATS["lab_trim"], o=-HALF + 0.06, z=H / 2)

    # 天花板燈條（分段）、地面警示線、外牆管線
    for k, deg in enumerate(range(0, 300, 20)):
        a0, a1 = math.radians(deg + 13), math.radians(deg + 27)
        if a1 > play1:
            break
        arc_band(f"LightStrip_{k}", deco, R - 0.15, R + 0.15, H - 0.03, H - 0.01, a0, a1, MATS["light_strip"])
    arc_band("Hazard_Inner", deco, ri + 0.08, ri + 0.2, 0.0, 0.004, play0, play1, MATS["hazard_yellow"])
    arc_band("Hazard_Outer", deco, ro - 0.2, ro - 0.08, 0.0, 0.004, play0, play1, MATS["hazard_yellow"])
    for k, (dz, dr) in enumerate(((2.75, 0.12), (2.95, 0.12), (2.85, 0.3))):
        arc_band(f"Pipe_{k}", deco, ro - dr - 0.08, ro - dr, dz - 0.04, dz + 0.04, play0, play1, MATS["steel"])

    # 外牆實驗櫃與燒杯（櫃深 0.45 m，不擋走道中央）
    for k, deg in enumerate((45, 105, 165, 225)):
        th = math.radians(deg)
        ring_box(f"LabCabinet_{k}", props, th, (1.4, 0.45, 0.9), MATS["steel"], o=HALF - 0.23, z=0.45)
        ring_box(f"LabCabinetTop_{k}", props, th, (1.44, 0.5, 0.04), MATS["lab_trim"], o=HALF - 0.25, z=0.92)
        for j, a in enumerate((-0.4, 0.0, 0.35)):
            p = ring_pos(th, a, HALF - 0.25)
            cyl(f"Beaker_{k}_{j}", props, (p.x, p.y, 1.0), 0.05, 0.04, 0.14, MATS["serum" if j == 1 else "lab_glass"], 12)

    # 中央反應爐艙（透過觀察窗可見）
    cx, cy = L3_C
    cin = ri - WALL_T
    arc_band("Chamber_Floor", env, 0.0, cin, -0.1, 0.0, 0, tau, MATS["chamber_floor"])
    arc_band("Chamber_Ceiling", env, 0.0, cin, H, H + 0.1, 0, tau, MATS["lab_ceiling"])
    cyl("Reactor_Base", deco, (cx, cy, 0.25), 1.8, 1.6, 0.5, MATS["lab_trim"], 32)
    cyl("Reactor_Core", deco, (cx, cy, H / 2), 0.7, 0.7, H, MATS["reactor_core"], 32)
    cyl("Reactor_Glass", deco, (cx, cy, H / 2), 1.0, 1.0, H - 1.0, MATS["lab_glass"], 32, caps=False)
    cyl("Reactor_Cap", deco, (cx, cy, H - 0.25), 1.6, 1.8, 0.5, MATS["lab_trim"], 32)
    for k, z in enumerate((1.0, 1.6, 2.2)):
        arc_band(f"Reactor_Ring_{k}", deco, 1.05, 1.3, z - 0.04, z + 0.04, 0, tau, MATS["steel"])
    for k in range(6):
        ang = k * tau / 6
        d = Vector((math.cos(ang), math.sin(ang)))
        mid = L3_C + d * (1.8 + cin) / 2
        box(f"Reactor_Conduit_{k}", deco, (mid.x, mid.y, H - 0.4), (cin - 1.8, 0.25, 0.25),
            MATS["steel"], rot_z=ang)

    # 起點：血清試管保險箱（與前兩關展示台同位置：左側 1.15 m、前方 0.5 m）
    p = ring_pos(0.0, 0.5, 1.15)
    box("Pedestal", props, (p.x, p.y, 0.5), (0.5, 0.5, 1.0), MATS["steel"], rot_z=ring_rot(0))
    box("PedestalTrim", props, (p.x, p.y, 0.98), (0.54, 0.54, 0.04), MATS["hazard_yellow"], rot_z=ring_rot(0))
    serum_vial(props, (p.x, p.y, 1.0), "Display_SerumVial")
    box("GlassCase", props, (p.x, p.y, 1.2), (0.4, 0.4, 0.4), MATS["lab_glass"], rot_z=ring_rot(0))

    # 終點：電梯（門牆垂直於走廊，車廂在門後）
    te = play1
    W = 2 * HALF + 2 * WALL_T
    dw, dh = 1.4, 2.4                     # 門洞
    side = (W - dw) / 2
    for s, nm in ((1, "L"), (-1, "R")):
        ring_box(f"ElevatorWall_{nm}", env, te, (WALL_T, side, H), MATS["lab_wall"],
                 a=WALL_T / 2, o=s * (dw / 2 + side / 2), z=H / 2)
    ring_box("ElevatorWall_Top", env, te, (WALL_T, dw, H - dh), MATS["lab_wall"], a=WALL_T / 2, z=(H + dh) / 2)
    # 門框、半開的雙開門
    for s, nm in ((1, "L"), (-1, "R")):
        ring_box(f"ElevatorFrame_{nm}", deco, te, (0.06, 0.12, dh + 0.12), MATS["steel"], a=-0.03, o=s * (dw / 2 + 0.06), z=(dh + 0.12) / 2)
        ring_box(f"ElevatorDoor_{nm}", deco, te, (0.04, dw / 2, dh), MATS["steel"], a=WALL_T + 0.04, o=s * (dw / 2), z=dh / 2)
    ring_box("ElevatorFrame_Top", deco, te, (0.06, dw + 0.24, 0.12), MATS["steel"], a=-0.03, z=dh + 0.06)
    # 車廂
    cab_d, cab_w, cab_h = 1.8, dw + 0.6, 2.6
    a0 = WALL_T + 0.08
    ring_box("ElevatorCab_Floor", env, te, (cab_d, cab_w, 0.06), MATS["lab_trim"], a=a0 + cab_d / 2, z=0.03)
    ring_box("ElevatorCab_Ceiling", env, te, (cab_d, cab_w, 0.06), MATS["steel"], a=a0 + cab_d / 2, z=cab_h)
    ring_box("ElevatorCab_Back", env, te, (0.06, cab_w, cab_h), MATS["steel"], a=a0 + cab_d, z=cab_h / 2)
    for s, nm in ((1, "L"), (-1, "R")):
        ring_box(f"ElevatorCab_Side{nm}", env, te, (cab_d, 0.06, cab_h), MATS["steel"], a=a0 + cab_d / 2, o=s * cab_w / 2, z=cab_h / 2)
    ring_box("ElevatorCab_Light", deco, te, (1.0, 1.0, 0.02), MATS["light_panel"], a=a0 + cab_d / 2, z=cab_h - 0.04)
    ring_box("ElevatorCab_Handrail", deco, te, (0.05, cab_w - 0.3, 0.05), MATS["lab_trim"], a=a0 + cab_d - 0.1, z=0.95)
    # 呼叫面板、樓層指示燈、地面警示框、出口燈
    ring_box("ElevatorPanel", deco, te, (0.04, 0.18, 0.4), MATS["lab_trim"], a=-0.02, o=-(dw / 2 + 0.35), z=1.15)
    ring_box("ElevatorButton", deco, te, (0.03, 0.08, 0.08), MATS["button_glow"], a=-0.05, o=-(dw / 2 + 0.35), z=1.2)
    ring_box("ElevatorIndicator", deco, te, (0.04, 0.5, 0.16), MATS["button_glow"], a=-0.04, z=dh + 0.3)
    ring_box("ExitSign", deco, te, (0.04, 0.6, 0.2), MATS["exit_sign"], a=-0.04, z=H - 0.25)
    for s, nm in ((1, "L"), (-1, "R")):
        ring_box(f"ElevatorPad_{nm}", deco, te, (1.6, 0.1, 0.006), MATS["hazard_yellow"], a=-0.85, o=s * 0.85, z=0.004)
    ring_box("ElevatorPad_Front", deco, te, (0.1, 1.8, 0.006), MATS["hazard_yellow"], a=-1.6, z=0.004)
    preview_light(sc)
    return sc

def build_props():
    sc = new_scene("Props")
    c = sub(sc, "Props")
    sapphire(c, (0, 0, 0))
    goblet(c, (0.3, 0, 0))
    serum_vial(c, (0.6, 0, 0))
    preview_light(sc)
    return sc

# ---------------------------------------------------------------- 匯出
def export(sc, filename):
    os.makedirs(FBX_DIR, exist_ok=True)
    path = os.path.join(FBX_DIR, filename)
    with bpy.context.temp_override(scene=sc, view_layer=sc.view_layers[0]):
        bpy.ops.export_scene.fbx(
            filepath=path, use_selection=False, object_types={"MESH", "EMPTY"},
            apply_scale_options="FBX_SCALE_ALL", axis_forward="-Z", axis_up="Y",  # 與 export_to_unity.py 一致
            bake_space_transform=True, mesh_smooth_type="FACE", add_leaf_bones=False)
    return path

def main():
    build_materials()
    scenes = [build_level1(), build_level2(), build_level3(), build_props()]
    out = [export(scenes[0], "Level1_Museum.fbx"),
           export(scenes[1], "Level2_Palace.fbx"),
           export(scenes[2], "Level3_Lab.fbx"),
           export(scenes[3], "Props_Loot.fbx")]
    bpy.ops.wm.save_as_mainfile(filepath=BLEND_PATH)
    return {"fbx": out, "blend": BLEND_PATH,
            "objects": {s.name: len(s.objects) for s in scenes}}

result = main()
