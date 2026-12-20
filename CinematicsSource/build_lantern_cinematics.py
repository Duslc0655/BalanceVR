"""
燈籠森林 — 兩段過場動畫（Blender 5.x，EEVEE）
  場景 CoinPortal   ：硬幣投進招財貓前的錢箱 → 金光爆開、招財貓狂招手 → 光門打開
                       → 衝進千本鳥居光隧道 → 白光 → 抵達黃昏參道（遊戲開始）
  場景 SpiritSummon ：點亮燈台 → 石像眼睛發光 → 靈魂（半透明分身＋殘影）從石像飄出
                       → 繞一圈飛到參道 → 縮成光球 → 爆開變成有顏色的實體神獸、開心跳一下

用法：在 Blender 的 Scripting 視窗開這個檔按 Run，或
  blender -b -P build_lantern_cinematics.py
  只建一段：blender -b -P build_lantern_cinematics.py -- --only CoinPortal
  算成 PNG 序列：再加 --render（輸出到 //render_<場景名>/）
單位公尺、Z 朝上、鏡頭往 +Y 看。風格跟遊戲一致：低多邊形、平面著色、飽和色。
每段 30fps、4 秒（PLAY_FRAMES = 120；時間軸內部用 240 格做，Time Remapping 壓成 4 秒）。
"""
import bpy, math, random, sys
from mathutils import Vector, Euler

FPS = 30
RES = (1280, 720)
# 動畫是用 240 格（8 秒）的時間軸做的，播放時用 Time Remapping 壓成 PLAY_FRAMES 格。
# 120 = 4 秒；想要 3 秒就改 90、2 秒改 60（不用動下面任何時間點）。
PLAY_FRAMES = 120

# ====================================================================== 共用工具
def clear_all():
    for s in list(bpy.data.scenes)[1:]:
        bpy.data.scenes.remove(s)
    for o in list(bpy.data.objects):
        bpy.data.objects.remove(o, do_unlink=True)
    for blk in (bpy.data.meshes, bpy.data.materials, bpy.data.lights, bpy.data.cameras,
                bpy.data.collections, bpy.data.node_groups, bpy.data.worlds, bpy.data.curves):
        for b in list(blk):
            blk.remove(b)

class Builder:
    """在指定場景／集合裡建低多邊形物件。"""
    def __init__(self, scene):
        self.scene = scene
        self.coll = scene.collection
        self.mats = {}

    # ---------- 材質
    def toon(self, name, color, emit=0.0, rough=0.85, metal=0.0):
        key = (name,)
        if key in self.mats: return self.mats[key]
        m = bpy.data.materials.new(name)
        m.use_nodes = True
        b = m.node_tree.nodes["Principled BSDF"]
        c = (*color[:3], 1.0)
        b.inputs["Base Color"].default_value = c
        b.inputs["Roughness"].default_value = rough
        b.inputs["Metallic"].default_value = metal
        if emit > 0:
            b.inputs["Emission Color"].default_value = c
            b.inputs["Emission Strength"].default_value = emit
        m.diffuse_color = c
        self.mats[key] = m
        return m

    def emit(self, name, color, strength=3.0):
        if (name,) in self.mats: return self.mats[(name,)]
        m = bpy.data.materials.new(name)
        m.use_nodes = True
        nt = m.node_tree; nt.nodes.clear()
        e = nt.nodes.new("ShaderNodeEmission")
        e.inputs["Color"].default_value = (*color[:3], 1)
        e.inputs["Strength"].default_value = strength
        o = nt.nodes.new("ShaderNodeOutputMaterial")
        nt.links.new(e.outputs[0], o.inputs[0])
        self.mats[(name,)] = m
        return m

    def ghost(self, name, color, strength=3.0, alpha=1.0, rim=True):
        """半透明發光材質。Mix 節點的 Fac = 不透明度（可做關鍵影格：mat_alpha_key）。"""
        m = bpy.data.materials.new(name)
        m.use_nodes = True
        m.surface_render_method = 'BLENDED'
        m.use_transparency_overlap = False
        nt = m.node_tree; nt.nodes.clear()
        e = nt.nodes.new("ShaderNodeEmission")
        e.inputs["Color"].default_value = (*color[:3], 1)
        e.inputs["Strength"].default_value = strength
        t = nt.nodes.new("ShaderNodeBsdfTransparent")
        mix = nt.nodes.new("ShaderNodeMixShader"); mix.name = "Alpha"
        mix.inputs[0].default_value = alpha
        nt.links.new(t.outputs[0], mix.inputs[1])
        if rim:   # 邊緣比較亮：靈體感
            lw = nt.nodes.new("ShaderNodeLayerWeight"); lw.inputs[0].default_value = 0.35
            mul = nt.nodes.new("ShaderNodeMath"); mul.operation = 'MULTIPLY_ADD'
            mul.inputs[1].default_value = 2.5; mul.inputs[2].default_value = 0.6
            nt.links.new(lw.outputs["Facing"], mul.inputs[0])
            e2 = nt.nodes.new("ShaderNodeMath"); e2.operation = 'MULTIPLY'; e2.name = "Str"
            e2.inputs[1].default_value = strength
            nt.links.new(mul.outputs[0], e2.inputs[0])
            nt.links.new(e2.outputs[0], e.inputs["Strength"])
        nt.links.new(e.outputs[0], mix.inputs[2])
        o = nt.nodes.new("ShaderNodeOutputMaterial")
        nt.links.new(mix.outputs[0], o.inputs[0])
        return m

    # ---------- 網格
    def _obj(self, name, mesh, mat, loc, rot=(0, 0, 0), parent=None):
        o = bpy.data.objects.new(name, mesh)
        self.coll.objects.link(o)
        if mat is not None:
            mesh.materials.append(mat)
        for p in mesh.polygons: p.use_smooth = False
        o.location = loc
        o.rotation_euler = [math.radians(a) for a in rot]
        if parent is not None: o.parent = parent
        return o

    def blob(self, name, mat, loc, size, rot=(0, 0, 0), parent=None, sub=1):
        import bmesh
        me = bpy.data.meshes.new(name)
        bm = bmesh.new()
        bmesh.ops.create_icosphere(bm, subdivisions=sub, radius=0.5)
        bmesh.ops.scale(bm, vec=Vector(size), verts=bm.verts)
        bm.to_mesh(me); bm.free()
        return self._obj(name, me, mat, loc, rot, parent)

    def box(self, name, mat, loc, size, rot=(0, 0, 0), parent=None):
        import bmesh
        me = bpy.data.meshes.new(name)
        bm = bmesh.new()
        bmesh.ops.create_cube(bm, size=1.0)
        bmesh.ops.scale(bm, vec=Vector(size), verts=bm.verts)
        bm.to_mesh(me); bm.free()
        return self._obj(name, me, mat, loc, rot, parent)

    def frustum(self, name, mat, loc, segs, r_bottom, r_top, h, rot=(0, 0, 0), parent=None, centered=False):
        import bmesh
        me = bpy.data.meshes.new(name)
        bm = bmesh.new()
        bmesh.ops.create_cone(bm, cap_ends=True, cap_tris=False, segments=segs,
                              radius1=r_bottom, radius2=max(r_top, 0.0001), depth=h)
        if not centered:
            bmesh.ops.translate(bm, vec=Vector((0, 0, h / 2)), verts=bm.verts)
        bm.to_mesh(me); bm.free()
        return self._obj(name, me, mat, loc, rot, parent)

    def torus(self, name, mat, loc, R, r, segs=32, rsegs=6, rot=(0, 0, 0), parent=None):
        import bmesh
        me = bpy.data.meshes.new(name)
        bm = bmesh.new()
        verts = []
        for i in range(segs):
            a = 2 * math.pi * i / segs
            ring = []
            for j in range(rsegs):
                b = 2 * math.pi * j / rsegs
                x = (R + r * math.cos(b)) * math.cos(a)
                y = (R + r * math.cos(b)) * math.sin(a)
                z = r * math.sin(b)
                ring.append(bm.verts.new((x, y, z)))
            verts.append(ring)
        for i in range(segs):
            for j in range(rsegs):
                a = verts[i][j]; b = verts[(i + 1) % segs][j]
                c = verts[(i + 1) % segs][(j + 1) % rsegs]; d = verts[i][(j + 1) % rsegs]
                bm.faces.new((a, b, c, d))
        bm.to_mesh(me); bm.free()
        return self._obj(name, me, mat, loc, rot, parent)

    def disc(self, name, mat, loc, r, segs=32, rot=(0, 0, 0), parent=None):
        return self.frustum(name, mat, loc, segs, r, r, 0.002, rot, parent, centered=True)

    def empty(self, name, loc=(0, 0, 0), rot=(0, 0, 0), parent=None):
        o = bpy.data.objects.new(name, None)
        self.coll.objects.link(o)
        o.location = loc
        o.rotation_euler = [math.radians(a) for a in rot]
        if parent is not None: o.parent = parent
        return o

    def point_light(self, name, loc, color, energy, radius=0.1):
        ld = bpy.data.lights.new(name, 'POINT')
        ld.color = color[:3]; ld.energy = energy; ld.shadow_soft_size = radius
        o = bpy.data.objects.new(name, ld)
        self.coll.objects.link(o); o.location = loc
        return o

    def sun(self, name, rot, color, strength):
        ld = bpy.data.lights.new(name, 'SUN')
        ld.color = color[:3]; ld.energy = strength; ld.angle = math.radians(3)
        o = bpy.data.objects.new(name, ld)
        self.coll.objects.link(o)
        o.rotation_euler = [math.radians(a) for a in rot]
        return o

    def camera(self, name, lens=24):
        cd = bpy.data.cameras.new(name); cd.lens = lens; cd.clip_start = 0.02; cd.clip_end = 400
        o = bpy.data.objects.new(name, cd)
        self.coll.objects.link(o)
        self.scene.camera = o
        return o


# ---------- 關鍵影格
def key(o, f, loc=None, rot=None, scale=None, interp=None):
    if loc is not None:
        o.location = loc; o.keyframe_insert("location", frame=f)
    if rot is not None:
        o.rotation_euler = [math.radians(a) for a in rot]; o.keyframe_insert("rotation_euler", frame=f)
    if scale is not None:
        s = scale if hasattr(scale, "__len__") else (scale, scale, scale)
        o.scale = s; o.keyframe_insert("scale", frame=f)
    if interp:
        set_interp(o, interp, f)

def set_interp(idblock, interp, frame=None):
    ad = idblock.animation_data
    if not ad or not ad.action: return
    for fc in fcurves_of(ad.action):
        for kp in fc.keyframe_points:
            if frame is None or abs(kp.co[0] - frame) < 0.01:
                kp.interpolation = interp

def fcurves_of(action):
    # Blender 4.4+ 分層動作：fcurves 在 layers/strips/channelbags 底下
    if hasattr(action, "layers") and len(action.layers):
        out = []
        for layer in action.layers:
            for strip in layer.strips:
                for cb in strip.channelbags:
                    out.extend(cb.fcurves)
        return out
    return list(action.fcurves)

def val_key(sock_owner, attr, value, f, interp=None):
    setattr(sock_owner, attr, value)
    sock_owner.keyframe_insert(attr, frame=f)

def mat_val(mat, node, inp, value, f):
    s = mat.node_tree.nodes[node].inputs[inp]
    s.default_value = value
    s.keyframe_insert("default_value", frame=f)

def light_key(lo, f, energy):
    lo.data.energy = energy; lo.data.keyframe_insert("energy", frame=f)

def bake(o, f0, f1, fn, rot=True, scale=True):
    """每格呼叫 fn(f) → (loc, rot_deg, scale)，逐格打關鍵影格（線性）。"""
    for f in range(f0, f1 + 1):
        r = fn(f)
        if r is None: continue
        loc, rt, sc = r
        o.location = loc; o.keyframe_insert("location", frame=f)
        if rot and rt is not None:
            o.rotation_euler = [math.radians(a) for a in rt]; o.keyframe_insert("rotation_euler", frame=f)
        if scale and sc is not None:
            o.scale = sc if hasattr(sc, "__len__") else (sc, sc, sc); o.keyframe_insert("scale", frame=f)
    set_interp(o, 'LINEAR')

def smooth(t):
    t = max(0.0, min(1.0, t)); return t * t * (3 - 2 * t)

def ease_out(t):
    t = max(0.0, min(1.0, t)); return 1 - (1 - t) ** 3

def ease_in(t):
    t = max(0.0, min(1.0, t)); return t ** 3

def lerp(a, b, t):
    if hasattr(a, "__len__"): return tuple(x + (y - x) * t for x, y in zip(a, b))
    return a + (b - a) * t

def look_rot(frm, to, roll=0.0):
    d = Vector(to) - Vector(frm)
    q = d.to_track_quat('-Z', 'Y')
    e = q.to_euler()
    if roll:
        e.rotate_axis('Z', math.radians(roll))
    return [math.degrees(a) for a in e]

def setup_scene(scene, frames, world_color, strength=1.0):
    scene.render.engine = 'BLENDER_EEVEE'
    scene.render.fps = FPS
    scene.frame_start = 1
    scene.render.frame_map_old = frames
    scene.render.frame_map_new = PLAY_FRAMES
    scene.frame_end = PLAY_FRAMES
    scene.render.resolution_x, scene.render.resolution_y = RES
    scene.render.resolution_percentage = 100
    scene.eevee.taa_render_samples = 8
    scene.view_settings.view_transform = 'Standard'
    scene.view_settings.look = 'None'
    scene.render.image_settings.file_format = 'PNG'
    w = bpy.data.worlds.new(scene.name + "_World")
    w.use_nodes = True
    bg = w.node_tree.nodes["Background"]
    bg.inputs[0].default_value = (*world_color, 1)
    bg.inputs[1].default_value = strength
    scene.world = w
    # 合成：Bloom 光暈（遊戲裡也有 bloom）
    ng = bpy.data.node_groups.new(scene.name + "_Comp", 'CompositorNodeTree')
    ng.interface.new_socket("Image", in_out='OUTPUT', socket_type='NodeSocketColor')
    rl = ng.nodes.new('CompositorNodeRLayers')
    gl = ng.nodes.new('CompositorNodeGlare')
    gl.inputs["Type"].default_value = 'Bloom'
    gl.inputs["Quality"].default_value = 'Medium'
    gl.inputs["Threshold"].default_value = 1.0
    gl.inputs["Strength"].default_value = 0.45
    gl.inputs["Size"].default_value = 0.6
    out = ng.nodes.new('NodeGroupOutput')
    ng.links.new(rl.outputs["Image"], gl.inputs["Image"])
    ng.links.new(gl.outputs["Image"], out.inputs[0])
    scene.compositing_node_group = ng
    return w

def world_key(w, f, color, strength=None):
    bg = w.node_tree.nodes["Background"]
    bg.inputs[0].default_value = (*color, 1); bg.inputs[0].keyframe_insert("default_value", frame=f)
    if strength is not None:
        bg.inputs[1].default_value = strength; bg.inputs[1].keyframe_insert("default_value", frame=f)


# ====================================================================== 共用模型
def maneki_neko(B, root, s=1.0):
    """招財貓（跟遊戲 ManekiNeko() 同一套比例，面向 -Y）。回傳招手手臂的支點。"""
    white = B.toon("Cat_White", (0.98, 0.97, 0.94))
    red = B.toon("Cat_Red", (0.86, 0.2, 0.17))
    gold = B.toon("Cat_Gold", (1, 0.8, 0.3), emit=0.4, rough=0.35, metal=0.6)
    ink = B.toon("Cat_Ink", (0.12, 0.1, 0.1))
    pink = B.toon("Cat_Pink", (1, 0.66, 0.72))
    orange = B.toon("Cat_Orange", (0.95, 0.6, 0.25))
    def P(n, m, pos, size, rot=(0, 0, 0), par=root, sub=1):   # 遊戲座標 (x, y上, z前) → Blender (x, -z, y)
        x, y, z = pos
        return B.blob(n, m, (x * s, -z * s, y * s), [a * s for a in (size[0], size[2], size[1])], rot, par, sub)
    P("Body", white, (0, 0.15, 0), (0.26, 0.3, 0.22), sub=2)
    P("Head", white, (0, 0.38, 0.01), (0.28, 0.23, 0.22), sub=2)
    for sx in (-1, 1):
        B.frustum("Ear", white, (sx * 0.08 * s, 0, 0.47 * s), 4, 0.05 * s, 0, 0.08 * s, (0, -sx * 15, 45), root)
        B.frustum("EarIn", red, (sx * 0.08 * s, -0.012 * s, 0.475 * s), 4, 0.03 * s, 0, 0.055 * s, (0, -sx * 15, 45), root)
        P("Eye", ink, (sx * 0.055, 0.39, 0.11), (0.04, 0.012, 0.01), (0, sx * 8, 0))
        P("Cheek", pink, (sx * 0.085, 0.35, 0.1), (0.035, 0.02, 0.01))
        P("Foot", white, (sx * 0.07, 0.02, 0.08), (0.08, 0.05, 0.1))
    P("Nose", pink, (0, 0.365, 0.115), (0.02, 0.014, 0.01))
    P("Spot", orange, (0.07, 0.46, 0.02), (0.09, 0.04, 0.12))
    P("Spot2", ink, (-0.08, 0.2, -0.06), (0.1, 0.1, 0.08))
    B.frustum("Collar", red, (0, 0, 0.255 * s), 10, 0.11 * s, 0.1 * s, 0.03 * s, parent=root)
    P("Bell", gold, (0, 0.25, 0.11), (0.045, 0.045, 0.045))
    P("ArmR", white, (0.09, 0.17, 0.1), (0.07, 0.12, 0.07))
    P("Koban", gold, (0.05, 0.14, 0.13), (0.1, 0.14, 0.02), (0, -15, 0))
    arm = B.empty("BeckonArm", (-0.11 * s, -0.04 * s, 0.28 * s), parent=root)
    P("Arm", white, (0, 0.07, 0.01), (0.07, 0.15, 0.07), par=arm)
    P("Paw", white, (0, 0.15, 0.02), (0.075, 0.07, 0.06), par=arm)
    P("Tail", white, (0.05, 0.05, -0.13), (0.05, 0.05, 0.12), (-20, 0, 30))
    return arm


def torii(B, name, loc, w=2.2, h=2.7, mat_red=None, mat_black=None, parent=None, thick=0.11):
    root = B.empty(name, loc, parent=parent)
    for sx in (-1, 1):
        B.frustum(name + "_Pillar", mat_red, (sx * w / 2, 0, 0), 8, thick * 1.1, thick, h, parent=root)
        B.frustum(name + "_Foot", mat_black, (sx * w / 2, 0, 0), 8, thick * 1.35, thick * 1.3, 0.25, parent=root)
    B.box(name + "_Nuki", mat_red, (0, 0, h * 0.78), (w + 0.5, thick * 1.1, thick * 1.2), parent=root)
    B.box(name + "_Kasagi", mat_red, (0, 0, h + 0.05), (w + 0.9, thick * 1.6, thick * 1.6), parent=root)
    B.box(name + "_Top", mat_black, (0, 0, h + 0.2), (w + 1.1, thick * 1.9, thick * 0.9), parent=root)
    B.box(name + "_Gakuzuka", mat_red, (0, 0, h * 0.89), (0.12, thick, h * 0.2), parent=root)
    return root


def stone_lantern(B, name, loc, stone, light_mat, parent=None):
    r = B.empty(name, loc, parent=parent)
    B.frustum(name + "_Base", stone, (0, 0, 0), 6, 0.28, 0.24, 0.12, parent=r)
    B.frustum(name + "_Post", stone, (0, 0, 0.12), 6, 0.1, 0.09, 0.6, parent=r)
    B.frustum(name + "_Deck", stone, (0, 0, 0.72), 6, 0.22, 0.25, 0.07, parent=r)
    B.box(name + "_Fire", light_mat, (0, 0, 0.92), (0.3, 0.3, 0.3), parent=r)
    B.frustum(name + "_Roof", stone, (0, 0, 1.07), 6, 0.42, 0.06, 0.25, parent=r)
    B.blob(name + "_Knob", stone, (0, 0, 1.35), (0.1, 0.1, 0.12), parent=r)
    return r


def sakura(B, name, loc, scale, bark, pinks, rng, parent=None):
    r = B.empty(name, loc, parent=parent)
    B.frustum(name + "_Trunk", bark, (0, 0, 0), 6, 0.22 * scale, 0.12 * scale, 2.4 * scale, parent=r)
    for i in range(5):
        a = rng.uniform(0, 6.28); d = rng.uniform(0.3, 1.0) * scale
        B.blob(name + "_Crown", pinks[i % len(pinks)],
               (math.cos(a) * d, math.sin(a) * d, (2.6 + rng.uniform(-0.3, 0.6)) * scale),
               [rng.uniform(1.6, 2.4) * scale] * 2 + [rng.uniform(1.2, 1.7) * scale], parent=r)
    return r


def pine(B, name, loc, scale, mat, bark, parent=None):
    r = B.empty(name, loc, parent=parent)
    B.frustum(name + "_T", bark, (0, 0, 0), 5, 0.15 * scale, 0.1 * scale, 1 * scale, parent=r)
    for i, (rb, z) in enumerate(((1.3, 0.8), (1.0, 2.0), (0.7, 3.1))):
        B.frustum(name + "_L", mat, (0, 0, z * scale), 7, rb * scale, 0.02, 1.7 * scale, parent=r)
    return r


# ---------- Q 版狛犬（石像跟精靈共用同一個造型，面向 -Y）
def komainu(B, root, pal, s=1.0, with_bib=True):
    """pal: fur, accent(鬃毛), eye, bib, gold, blush(可 None), highlight(可 None)。回傳 dict 方便做動畫。"""
    parts = {}
    def P(n, m, pos, size, rot=(0, 0, 0), par=root, sub=1):
        o = B.blob(n, m, tuple(a * s for a in pos), tuple(a * s for a in size), rot, par, sub)
        return o
    body = B.empty("Body", (0, 0, 0), parent=root); parts["body"] = body
    P("Torso", pal["fur"], (0, 0.03, 0.22), (0.34, 0.42, 0.36), (-10, 0, 0), body)
    P("Haunch", pal["fur"], (0, 0.12, 0.12), (0.4, 0.34, 0.26), par=body)
    for sx in (-1, 1):
        P("FrontLeg", pal["fur"], (sx * 0.09, -0.12, 0.12), (0.1, 0.1, 0.26), par=body)
        P("FrontPaw", pal["fur"], (sx * 0.09, -0.16, 0.02), (0.12, 0.13, 0.06), par=body)
        P("BackFoot", pal["fur"], (sx * 0.16, 0.0, 0.03), (0.12, 0.18, 0.07), par=body)
    tail = B.empty("Tail", (0, 0.27, 0.22), parent=body); parts["tail"] = tail
    for i, (y, z, r) in enumerate(((0.0, 0.0, 0.14), (0.04, 0.12, 0.16), (-0.02, 0.22, 0.13))):
        P("TailTuft", pal["accent"], (0, y, z), (r, r * 0.8, r), par=tail)
    head = B.empty("Head", (0, -0.06, 0.52), parent=body); parts["head"] = head
    P("Skull", pal["fur"], (0, 0, 0), (0.4, 0.36, 0.34), par=head, sub=2)
    P("Snout", pal["fur"], (0, -0.17, -0.06), (0.2, 0.12, 0.13), par=head)
    P("Nose", pal["eye"], (0, -0.235, -0.03), (0.06, 0.03, 0.035), par=head)
    # 鬃毛：頭的周圍一圈捲毛
    for i in range(9):
        a = math.radians(-100 + i * 25)
        P("Mane", pal["accent"], (math.cos(a) * 0.21, 0.06, math.sin(a) * 0.19 + 0.02), (0.13, 0.11, 0.13), par=head)
    for sx in (-1, 1):
        P("Ear", pal["accent"], (sx * 0.17, 0.0, 0.17), (0.09, 0.05, 0.12), (0, sx * 30, 0), head)
        P("Eye", pal["eye"], (sx * 0.085, -0.155, 0.04), (0.075, 0.03, 0.085), par=head, sub=2)
        if pal.get("highlight") is not None:
            P("Shine", pal["highlight"], (sx * 0.075 + 0.012, -0.175, 0.065), (0.025, 0.01, 0.025), par=head)
        if pal.get("blush") is not None:
            P("Blush", pal["blush"], (sx * 0.14, -0.13, -0.04), (0.07, 0.02, 0.035), par=head)
        P("Brow", pal["accent"], (sx * 0.09, -0.14, 0.13), (0.08, 0.04, 0.035), (0, -sx * 10, 0), head)
    if with_bib:
        B.frustum("Bib", pal["bib"], (0, -0.06 * s, 0.33 * s), 10, 0.17 * s, 0.11 * s, 0.07 * s, (-12, 0, 0), body)
        P("Bell", pal["gold"], (0, -0.2, 0.31), (0.06, 0.06, 0.06), par=body)
    return parts


def all_meshes(o):
    out = [o] if o.type == 'MESH' else []
    for c in o.children_recursive:
        if c.type == 'MESH': out.append(c)
    return out


# ====================================================================== 場景 1：投幣 → 穿越
def build_coin_portal(scene):
    B = Builder(scene)
    world = setup_scene(scene, 240, (0.95, 0.62, 0.42), 0.55)
    rng = random.Random(7)

    # 時間點（格）
    F_COIN_IN, F_SLOT = 1, 34        # 硬幣飛進錢箱
    F_BURST = 36                     # 金光爆開
    F_PORTAL0, F_PORTAL1 = 50, 82    # 光門打開
    F_DIVE0, F_ENTER = 78, 118       # 鏡頭衝進光門 → 切到隧道
    F_TUNNEL_END = 186               # 隧道盡頭的白光
    F_ARRIVE = 196                   # 抵達參道
    F_END = 240

    stone = B.toon("Stone", (0.6, 0.6, 0.58))
    rock_dark = B.toon("RockDark", (0.36, 0.35, 0.36))
    grass = B.toon("Grass", (0.33, 0.45, 0.27))
    path_mat = B.toon("Path", (0.72, 0.62, 0.52))
    wood = B.toon("Wood", (0.42, 0.25, 0.15))
    wood_dark = B.toon("WoodDark", (0.25, 0.14, 0.08))
    gold = B.toon("Gold", (1, 0.78, 0.3), emit=0.3, rough=0.3, metal=0.7)
    vermilion = B.toon("Vermilion", (0.86, 0.2, 0.12), rough=0.6)
    black = B.toon("Black", (0.08, 0.07, 0.07))
    lamp = B.emit("LampGlow", (1, 0.85, 0.6), 4)

    # ------------------------------------------------ 大廳（原點附近）
    B.box("Ground", grass, (0, 0, -0.05), (40, 40, 0.1))
    B.box("Plaza", path_mat, (0, 3, 0.005), (5, 8, 0.02))
    tablet = B.box("Tablet", stone, (0, 6.2, 2.6), (4.2, 0.45, 5.2))
    B.box("TabletBase", rock_dark, (0, 6.2, 0.15), (4.8, 0.8, 0.3))
    B.box("TabletFace", B.toon("TabletFace", (0.7, 0.69, 0.66)), (0, 5.96, 3.2), (3.4, 0.04, 3.2))
    for i in range(6):   # 石板上的字（示意的橫線）
        B.box("TextLine", B.toon("Ink", (0.2, 0.18, 0.17)), (rng.uniform(-0.2, 0.2), 5.93, 4.3 - i * 0.42),
              (rng.uniform(1.6, 2.6), 0.02, 0.1))
    B.box("TextRed", B.toon("InkRed", (0.62, 0.18, 0.12)), (0, 5.93, 1.85), (2.8, 0.02, 0.14))

    cat_base = B.empty("ManekiNeko", (0, 4.5, 0))
    B.box("Pedestal", rock_dark, (0, 0, 0.3), (1.2, 1.0, 0.6), parent=cat_base)
    B.box("Zabuton", B.toon("Zabuton", (0.78, 0.22, 0.2)), (0, 0, 0.64), (1.0, 0.85, 0.08), parent=cat_base)
    cat = B.empty("Cat", (0, 0, 0.68), parent=cat_base)
    arm = maneki_neko(B, cat, 2.6)
    cat_eyes = [c for c in cat.children if c.name.startswith("Eye")]

    # 賽錢箱
    sb = B.empty("SaisenBako", (0, 3.35, 0))
    B.box("BoxBody", wood, (0, 0, 0.3), (1.0, 0.6, 0.6), parent=sb)
    B.box("BoxRim", wood_dark, (0, 0, 0.61), (1.08, 0.68, 0.04), parent=sb)
    for i in range(6):
        B.box("Slat", wood_dark, (0, -0.25 + i * 0.1, 0.65), (0.98, 0.045, 0.05), (0 if i % 2 else 0, 0, 0), sb)
    B.box("Kanji", gold, (0, -0.305, 0.3), (0.5, 0.01, 0.16), parent=sb)
    for sx in (-1, 1):
        B.box("Corner", gold, (sx * 0.5, -0.3, 0.3), (0.04, 0.04, 0.6), parent=sb)
    box_light = B.point_light("BoxLight", (0, 3.35, 0.9), (1, 0.8, 0.4), 0)
    # 從縫隙往上噴的金光
    beam_mat = B.ghost("BeamMat", (1, 0.8, 0.4), 4.0, 0.0, rim=False)
    beams = []
    for i in range(9):   # 細細的光柱從縫裡往上射
        bm = B.box("Beam", beam_mat, (-0.36 + i * 0.09 + rng.uniform(-0.02, 0.02), 3.35 + rng.uniform(-0.2, 0.2), 0.66),
                   (rng.uniform(0.015, 0.035), rng.uniform(0.015, 0.035), 1.0))
        bm.scale = (1, 1, 0.001); beams.append(bm)

    # 硬幣：五円（中間有洞的感覺用兩層）
    coin = B.frustum("Coin", gold, (0, 0, 0), 16, 0.035, 0.035, 0.006, centered=True)
    coin_trail = []
    sparkle_mat = B.emit("Sparkle", (1, 0.9, 0.55), 10)
    for i in range(6):
        t = B.blob("CoinTrail", sparkle_mat, (0, 0, -10), (0.012, 0.012, 0.012), sub=1)
        coin_trail.append(t)

    # 周圍裝飾
    stone_lantern(B, "LobbyLanternL", (-1.9, 3.0, 0), stone, lamp)
    stone_lantern(B, "LobbyLanternR", (1.9, 3.0, 0), stone, lamp)
    pinks = [B.toon("Sakura1", (0.93, 0.62, 0.68)), B.toon("Sakura2", (0.86, 0.5, 0.58)), B.toon("Sakura3", (0.98, 0.74, 0.78))]
    bark = B.toon("Bark", (0.32, 0.2, 0.17))
    pine_mat = B.toon("Pine", (0.18, 0.33, 0.25))
    for i in range(10):
        sx = -1 if i % 2 == 0 else 1
        sakura(B, "LobbyTree", (sx * rng.uniform(4, 9), rng.uniform(1, 12), 0), rng.uniform(0.7, 1.1), bark, pinks, rng)
    for i in range(8):
        pine(B, "LobbyPine", (rng.uniform(-14, 14), rng.uniform(10, 18), 0), rng.uniform(1.4, 2.2), pine_mat, bark)

    B.sun("Sun", (55, 0, -150), (1, 0.85, 0.68), 2.2)
    B.point_light("CatLight", (0, 3.1, 2.4), (1, 0.85, 0.65), 120, 0.5)

    # ------------------------------------------------ 光門（在招財貓後面、石板前面）
    PORTAL = Vector((0, 5.55, 2.35))
    portal = B.empty("Portal", PORTAL)
    ring_mat = B.emit("PortalRing", (1, 0.7, 0.25), 5)
    ring = B.torus("PortalRing", ring_mat, (0, 0, 0), 1.0, 0.05, 48, 6, (90, 0, 0), portal)
    ring2 = B.torus("PortalRing2", B.emit("PortalRing2", (1, 0.4, 0.2), 4), (0, 0, 0), 0.86, 0.025, 48, 5, (90, 0, 0), portal)
    # 光門的面：中心白、外圈金、帶旋渦
    pm = bpy.data.materials.new("PortalFace"); pm.use_nodes = True
    pm.surface_render_method = 'BLENDED'
    nt = pm.node_tree; nt.nodes.clear()
    tc = nt.nodes.new("ShaderNodeTexCoord")
    sep = nt.nodes.new("ShaderNodeVectorMath"); sep.operation = 'LENGTH'
    nt.links.new(tc.outputs["Object"], sep.inputs[0])
    # 旋渦：角度 + 距離 → 正弦條紋
    xyz = nt.nodes.new("ShaderNodeSeparateXYZ"); nt.links.new(tc.outputs["Object"], xyz.inputs[0])
    at = nt.nodes.new("ShaderNodeMath"); at.operation = 'ARCTAN2'
    nt.links.new(xyz.outputs["Y"], at.inputs[0]); nt.links.new(xyz.outputs["X"], at.inputs[1])
    sw = nt.nodes.new("ShaderNodeMath"); sw.operation = 'MULTIPLY_ADD'
    sw.inputs[1].default_value = 9.0
    nt.links.new(sep.outputs["Value"], sw.inputs[0])
    sw2 = nt.nodes.new("ShaderNodeMath"); sw2.operation = 'MULTIPLY'; sw2.inputs[1].default_value = 3.0
    nt.links.new(at.outputs[0], sw2.inputs[0]); nt.links.new(sw2.outputs[0], sw.inputs[2])
    ph = nt.nodes.new("ShaderNodeMath"); ph.operation = 'ADD'; ph.name = "Phase"
    nt.links.new(sw.outputs[0], ph.inputs[0])
    sn = nt.nodes.new("ShaderNodeMath"); sn.operation = 'SINE'; nt.links.new(ph.outputs[0], sn.inputs[0])
    ramp = nt.nodes.new("ShaderNodeValToRGB")
    ramp.color_ramp.elements[0].position = 0.0; ramp.color_ramp.elements[0].color = (1, 1, 0.95, 1)
    ramp.color_ramp.elements[1].position = 1.0; ramp.color_ramp.elements[1].color = (1, 0.42, 0.1, 1)
    nt.links.new(sep.outputs["Value"], ramp.inputs[0])
    mixc = nt.nodes.new("ShaderNodeMix"); mixc.data_type = 'RGBA'; mixc.blend_type = 'ADD'
    mixc.inputs["Factor"].default_value = 0.25
    nt.links.new(ramp.outputs[0], mixc.inputs["A"]); nt.links.new(sn.outputs[0], mixc.inputs["B"])
    em = nt.nodes.new("ShaderNodeEmission"); em.inputs["Strength"].default_value = 1.6
    nt.links.new(mixc.outputs["Result"], em.inputs[0])
    tr = nt.nodes.new("ShaderNodeBsdfTransparent")
    mix = nt.nodes.new("ShaderNodeMixShader"); mix.name = "Alpha"; mix.inputs[0].default_value = 0.9
    nt.links.new(tr.outputs[0], mix.inputs[1]); nt.links.new(em.outputs[0], mix.inputs[2])
    out = nt.nodes.new("ShaderNodeOutputMaterial"); nt.links.new(mix.outputs[0], out.inputs[0])
    face = B.disc("PortalFace", pm, (0, 0, 0), 0.98, 48, (90, 0, 0), portal)
    ph.inputs[1].default_value = 0; ph.inputs[1].keyframe_insert("default_value", frame=F_PORTAL0)
    ph.inputs[1].default_value = -40; ph.inputs[1].keyframe_insert("default_value", frame=F_ENTER)
    portal_light = B.point_light("PortalLight", PORTAL + Vector((0, -0.6, 0)), (1, 0.75, 0.4), 0, 1.0)

    # ------------------------------------------------ 千本鳥居光隧道（x = 100）
    TUN = Vector((100, 0, 0))
    tun_red = B.toon("TunnelRed", (0.95, 0.22, 0.1), emit=1.2, rough=0.5)
    tun_black = B.toon("TunnelBlack", (0.1, 0.06, 0.06))
    N_GATES = 46
    for i in range(N_GATES):
        torii(B, "Senbon%02d" % i, TUN + Vector((0, i * 1.3, 0)), 2.0, 2.6, tun_red, tun_black, thick=0.1)
    B.box("TunnelFloor", B.toon("TunnelFloor", (0.35, 0.18, 0.2)), TUN + Vector((0, 30, -0.05)), (2.6, 70, 0.1))
    streak_mat = B.emit("Streak", (1, 0.82, 0.45), 8)
    streak_mat2 = B.emit("Streak2", (0.6, 0.75, 1.0), 6)
    for i in range(70):   # 速度線
        a = rng.uniform(0, 6.28); r = rng.uniform(1.4, 2.6)
        B.box("Streak", streak_mat if i % 3 else streak_mat2,
              TUN + Vector((math.cos(a) * r, rng.uniform(0, 60), 1.4 + math.sin(a) * r * 0.9)),
              (0.012, rng.uniform(1.5, 4.0), 0.012))
    petal_mat = B.toon("Petal", (1, 0.72, 0.8), emit=1.5)
    petals = []
    for i in range(90):
        p = B.blob("Petal", petal_mat, TUN + Vector((rng.uniform(-0.9, 0.9), rng.uniform(2, 60), rng.uniform(0.3, 2.4))),
                   (0.05, 0.035, 0.008), (rng.uniform(0, 360), rng.uniform(0, 360), 0))
        petals.append(p)
    for p in petals:   # 花瓣一邊轉一邊往後飄
        p.keyframe_insert("rotation_euler", frame=F_ENTER)
        r0 = p.rotation_euler.copy()
        p.rotation_euler = (r0.x + rng.uniform(4, 9), r0.y + rng.uniform(4, 9), r0.z)
        p.keyframe_insert("rotation_euler", frame=F_TUNNEL_END)
        set_interp(p, 'LINEAR')
    hall_end = B.disc("TunnelEndLight", B.emit("EndLight", (1, 0.97, 0.9), 30), TUN + Vector((0, N_GATES * 1.3 + 4, 1.4)), 6, 32, (90, 0, 0))
    for i in range(6):   # 隧道裡的燈
        B.point_light("TunLight", TUN + Vector((0, 4 + i * 10, 2.2)), (1, 0.6, 0.35), 150, 0.5)

    # ------------------------------------------------ 抵達：黃昏參道（x = 200）
    ARR = Vector((200, 0, 0))
    B.box("ArrGround", grass, ARR + Vector((0, 20, -0.05)), (60, 80, 0.1))
    for i in range(30):
        B.box("Step", path_mat, ARR + Vector((0, i * 1.0, 0.03)), (2.2, 0.82, 0.06))
        B.box("Edge", stone, ARR + Vector((0, i * 1.0, 0.04)), (2.6, 0.96, 0.03))
    torii(B, "ArrTorii", ARR + Vector((0, 1.2, 0)), 3.0, 3.6, vermilion, black, thick=0.17)
    torii(B, "ArrTorii2", ARR + Vector((0, 14, 0)), 2.6, 3.2, vermilion, black, thick=0.15)
    shrine = B.empty("Shrine", ARR + Vector((0, 26, 0)))
    B.box("ShrineBase", stone, (0, 0, 0.2), (4, 3, 0.4), parent=shrine)
    B.box("ShrineHall", B.toon("ShrineWall", (0.92, 0.86, 0.74)), (0, 0, 1.3), (3, 2.2, 1.8), parent=shrine)
    B.frustum("ShrineRoof", B.toon("Roof", (0.22, 0.24, 0.3)), (0, 0, 2.2), 4, 3.0, 0.3, 1.3, (0, 0, 45), shrine)
    for i in range(6):
        for sx in (-1, 1):
            stone_lantern(B, "ArrLantern", ARR + Vector((sx * 1.6, 3 + i * 3.6, 0)), stone, lamp)
    for i in range(18):
        sx = -1 if i % 2 == 0 else 1
        sakura(B, "ArrTree", ARR + Vector((sx * rng.uniform(3.2, 9), rng.uniform(-1, 30), 0)), rng.uniform(0.8, 1.2), bark, pinks, rng)
    for i in range(16):
        pine(B, "ArrPine", ARR + Vector((rng.uniform(-20, 20), rng.uniform(25, 40), 0)), rng.uniform(1.6, 2.6), pine_mat, bark)
    B.blob("SunDisk", B.emit("SunDisk", (1, 0.85, 0.5), 8), ARR + Vector((6, 70, 6)), (7, 1, 7))
    arr_petals = []
    for i in range(40):
        p = B.blob("ArrPetal", petal_mat, ARR + Vector((rng.uniform(-2, 2), rng.uniform(1, 8), rng.uniform(0.5, 3))),
                   (0.045, 0.03, 0.008), (rng.uniform(0, 360), rng.uniform(0, 360), 0))
        arr_petals.append(p)

    # ------------------------------------------------ 鏡頭前的白幕（淡入淡出用）
    cam = B.camera("Cam", 24)
    fader_mat = B.ghost("FaderMat", (1, 0.97, 0.9), 6, 0.0, rim=False)
    fader = B.box("Fader", fader_mat, (0, 0, -0.1), (1, 1, 0.001), parent=cam)

    # ================================================ 動畫
    # 硬幣：從右下（玩家手）拋物線飛進縫裡，翻滾
    start = Vector((0.28, 1.35, 1.1)); slot = Vector((0, 3.35, 0.66))
    def coin_fn(f):
        if f < F_COIN_IN: f = F_COIN_IN
        if f <= F_SLOT:
            t = (f - F_COIN_IN) / (F_SLOT - F_COIN_IN)
            p = start.lerp(slot, t) + Vector((0, 0, math.sin(t * math.pi) * 0.45))
            return (p, (90 + t * 720, t * 200, 20), 1.0)
        t = min(1, (f - F_SLOT) / 4)
        return (slot + Vector((0, 0, -0.12 * t)), (90, 0, 0), 1.0 if t < 1 else 0.0)
    bake(coin, 1, F_SLOT + 6, coin_fn)
    for k, tr in enumerate(coin_trail):
        d = (k + 1) * 2
        def fn(f, d=d, k=k):
            if f - d < F_COIN_IN or f > F_SLOT + 1:
                return (Vector((0, 0, -10)), None, 0.0)
            loc, _, _ = coin_fn(f - d)
            return (loc, None, 1.0 - k * 0.13)
        bake(tr, 1, F_SLOT + 3, fn, rot=False)

    # 金光爆發
    light_key(box_light, F_BURST - 1, 0); light_key(box_light, F_BURST + 2, 150); light_key(box_light, F_BURST + 40, 80)
    for i, bm in enumerate(beams):
        d = i % 4
        key(bm, F_BURST - 1 + d, scale=(1, 1, 0.001))
        key(bm, F_BURST + 6 + d, scale=(1, 1, 0.8 + (i * 7 % 5) * 0.25))
        key(bm, F_BURST + 40, scale=(1, 1, 1.6))
        key(bm, F_DIVE0 + 20, scale=(1, 1, 0.6))
        bm.location.z = 0.66 + 0.5
        bm.data.transform(__import__("mathutils").Matrix.Translation((0, 0, 0.5)))
        bm.location.z = 0.66
    mat_val(beam_mat, "Alpha", 0, 0.0, F_BURST - 1)
    mat_val(beam_mat, "Alpha", 0, 0.8, F_BURST + 4)
    mat_val(beam_mat, "Alpha", 0, 0.5, F_BURST + 40)

    # 爆開的金粉
    burst = []
    for i in range(60):
        sp = B.blob("Burst", sparkle_mat, (0, 3.35, 0.7), (0.025, 0.025, 0.025))
        a = rng.uniform(0, 6.28); up = rng.uniform(1.2, 3.2); out = rng.uniform(0.3, 1.4)
        life = rng.randint(30, 60); delay = rng.randint(0, 8)
        def fn(f, a=a, up=up, out=out, life=life, delay=delay):
            t = (f - F_BURST - delay) / life
            if t < 0: return (Vector((0, 3.35, 0.5)), None, 0.0)
            if t > 1: return (Vector((0, 3.35, 0.5)), None, 0.0)
            e = ease_out(t)
            p = Vector((math.cos(a) * out * e, math.sin(a) * out * e * 0.6, up * e - 0.6 * t * t))
            return (Vector((0, 3.35, 0.7)) + p, None, (1 - t) * 1.2)
        bake(sp, F_BURST - 1, min(F_ENTER, F_BURST + 70), fn, rot=False)

    # 招財貓招手：慢 → 投幣後很快
    def beckon_fn(f):
        if f < F_BURST:
            a = math.sin(f / FPS * 2 * math.pi * 0.8) * 25
        else:
            ph = (F_BURST / FPS * 0.8) + (f - F_BURST) / FPS * 2.6
            a = math.sin(ph * 2 * math.pi) * 38
        return (arm.location.copy(), (a, 0, 0), None)
    bake(arm, 1, F_ENTER, beckon_fn, scale=False)
    # 貓開心地上下跳一下
    def cat_fn(f):
        t = (f - F_BURST) / 14
        hop = math.sin(min(max(t, 0), 1) * math.pi) * 0.12 if 0 <= t <= 1 else 0
        sq = 1 + (0.08 * math.sin(min(max(t, 0), 1) * math.pi * 2) if 0 <= t <= 1 else 0)
        return (Vector((0, 0, 0.68 + hop)), None, (1 / sq ** 0.5, 1 / sq ** 0.5, sq))
    bake(cat, 1, F_BURST + 20, cat_fn, rot=False)
    cat_eye_mat = B.toon("CatEyeGlow", (0.12, 0.1, 0.1))
    for e in cat_eyes:
        e.data.materials[0] = cat_eye_mat
    eb = cat_eye_mat.node_tree.nodes["Principled BSDF"]
    eb.inputs["Emission Color"].default_value = (1, 0.75, 0.25, 1)
    for f, v in ((F_BURST - 1, 0.0), (F_BURST + 4, 8.0), (F_ENTER, 4.0)):
        eb.inputs["Emission Strength"].default_value = v
        eb.inputs["Emission Strength"].keyframe_insert("default_value", frame=f)

    # 光門打開
    key(portal, 1, scale=0.001)
    key(portal, F_PORTAL0, scale=0.001)
    key(portal, F_PORTAL0 + 14, scale=1.25)
    key(portal, F_PORTAL1, scale=1.05)
    key(portal, F_ENTER, scale=1.1)
    for f, r in ((F_PORTAL0, 0), (F_ENTER, 540)):
        ring2.rotation_euler = (math.radians(90), math.radians(r), 0); ring2.keyframe_insert("rotation_euler", frame=f)
    set_interp(ring2, 'LINEAR')
    light_key(portal_light, F_PORTAL0, 0); light_key(portal_light, F_PORTAL0 + 12, 300); light_key(portal_light, F_ENTER, 600)
    world_key(world, F_PORTAL0, (0.95, 0.62, 0.42), 0.55)
    world_key(world, F_ENTER - 2, (0.7, 0.45, 0.35), 0.6)
    world_key(world, F_ENTER, (0.07, 0.03, 0.08), 1.0)
    world_key(world, F_TUNNEL_END, (0.2, 0.08, 0.1), 1.0)
    world_key(world, F_ARRIVE, (0.98, 0.6, 0.38), 0.6)
    for f in (F_ENTER, F_ARRIVE):
        set_interp(world.node_tree, 'CONSTANT', f)

    # 鏡頭
    look_box = Vector((0, 3.9, 1.15))
    cam_start = Vector((0.05, 0.7, 1.55))
    def cam_fn(f):
        if f < F_DIVE0:
            # 一開始看錢箱跟招財貓，爆光時微微往上看
            t = smooth((f - F_BURST) / 30)
            tgt = look_box.lerp(Vector((0, 4.8, 1.75)), t)
            shake = Vector((0, 0, 0))
            if F_BURST <= f < F_BURST + 10:
                k = (F_BURST + 10 - f) / 10 * 0.012
                shake = Vector((math.sin(f * 7.1) * k, 0, math.cos(f * 5.3) * k))
            p = cam_start + Vector((0, 0.25 * smooth(f / F_BURST), 0)) + shake
            return (p, look_rot(p, tgt), None)
        if f < F_ENTER:
            t = ease_in((f - F_DIVE0) / (F_ENTER - F_DIVE0))
            p0 = cam_start + Vector((0, 0.25, 0))
            p = p0.lerp(PORTAL + Vector((0, 0.05, 0)), t)
            p.z += math.sin(t * math.pi) * 0.35
            tgt = Vector((0, 4.8, 1.75)).lerp(PORTAL + Vector((0, 2, 0)), smooth(t * 1.5))
            return (p, look_rot(p, tgt), None)   # 不旋轉：鳥居保持正的
        if f < F_ARRIVE:
            t = (f - F_ENTER) / (F_TUNNEL_END - F_ENTER)
            dist = 2 + 56 * (t ** 1.4) if t <= 1 else 58 + (f - F_TUNNEL_END) * 0.3
            p = TUN + Vector((math.sin(f * 0.09) * 0.12, -1.5 + dist, 1.35 + math.sin(f * 0.13) * 0.06))
            return (p, look_rot(p, p + Vector((0, 10, 0))), None)   # 不旋轉：鳥居保持正的
        t = ease_out((f - F_ARRIVE) / (F_END - F_ARRIVE))
        p = ARR + Vector((0, -2.6 + 1.6 * t, 1.55 + 0.25 * (1 - t)))
        tgt = ARR + Vector((0, 12, 1.4 + 1.2 * (1 - t)))
        return (p, look_rot(p, tgt), None)
    bake(cam, 1, F_END, cam_fn, scale=False)

    def lens_fn(f):
        if f < F_DIVE0: return 24
        if f < F_ENTER: return 24 - 8 * ease_in((f - F_DIVE0) / (F_ENTER - F_DIVE0))
        if f < F_ARRIVE: return 14 + 3 * math.sin((f - F_ENTER) / 20)
        return 22
    for f in range(1, F_END + 1):
        cam.data.lens = lens_fn(f); cam.data.keyframe_insert("lens", frame=f)

    # 白幕：進光門時全白 → 隧道 → 盡頭全白 → 抵達參道
    for f, a in ((1, 0), (F_ENTER - 6, 0), (F_ENTER - 1, 1), (F_ENTER + 6, 0),
                 (F_TUNNEL_END - 14, 0), (F_TUNNEL_END, 1), (F_ARRIVE + 2, 1), (F_ARRIVE + 26, 0)):
        mat_val(fader_mat, "Alpha", 0, a, f)

    # 參道上飄的花瓣
    for p in arr_petals:
        p0 = p.location.copy(); r0 = p.rotation_euler.copy()
        dx = rng.uniform(-1, 1); spd = rng.uniform(0.6, 1.2)
        def fn(f, p0=p0, r0=r0, dx=dx, spd=spd):
            t = (f - F_ARRIVE) / FPS
            return (p0 + Vector((dx * t * 0.4 + math.sin(t * 2 + dx) * 0.2, -t * 0.3, -spd * t * 0.5)),
                    (math.degrees(r0.x) + t * 200, math.degrees(r0.y) + t * 150, 0), None)
        bake(p, F_ARRIVE, F_END, fn, scale=False)

    # 抵達時的燈
    B.point_light("ArrFill", ARR + Vector((0, -1, 2.5)), (1, 0.8, 0.6), 200, 1.0)
    return scene


# ====================================================================== 場景 2：靈魂出竅 → 實體化
def build_spirit_summon(scene):
    B = Builder(scene)
    world = setup_scene(scene, 240, (0.05, 0.06, 0.14), 1.0)
    rng = random.Random(3)

    F_IGNITE = 18          # 燈台點火
    F_EYES = 34            # 石像眼睛亮
    F_SOUL0 = 52           # 靈魂開始從石像浮出
    F_SOUL_OUT = 92        # 完全離開石像
    F_LAND = 150           # 飛到參道上方
    F_ORB = 164            # 縮成光球
    F_POP = 170            # 爆開，實體出現
    F_END = 240

    stone = B.toon("StatueStone", (0.62, 0.63, 0.62))
    stone_dark = B.toon("StatueStoneDark", (0.46, 0.47, 0.48))
    moss = B.toon("Moss", (0.42, 0.56, 0.34))
    grass = B.toon("NightGrass", (0.16, 0.24, 0.18))
    path_mat = B.toon("NightPath", (0.45, 0.43, 0.48))
    wood = B.toon("StandWood", (0.5, 0.34, 0.24))
    brass = B.toon("Brass", (0.86, 0.66, 0.32), rough=0.35, metal=0.6)
    wax = B.toon("Wax", (0.97, 0.93, 0.86))
    lamp = B.emit("LampGlow", (1, 0.85, 0.6), 3)

    # ---- 場地：參道（沿 X 方向）在石像前面
    B.box("Ground", grass, (0, 0, -0.05), (40, 40, 0.1))
    for i in range(-8, 9):
        B.box("Step", path_mat, (i * 1.0, 0.6, 0.03), (0.82, 2.2, 0.06))
    # 石像（底座＋石頭狛犬），面向 -Y（參道）
    st_root = B.empty("Statue", (0, 2.6, 0))
    B.frustum("Pedestal", stone, (0, 0, 0), 4, 0.42, 0.36, 0.55, (0, 0, 45), st_root)
    B.frustum("PedestalTop", stone_dark, (0, 0, 0.55), 4, 0.4, 0.4, 0.06, (0, 0, 45), st_root)
    B.blob("Moss", moss, (0.16, 0.18, 0.61), (0.24, 0.2, 0.06), parent=st_root)
    stone_eye = B.toon("StatueEye", (0.2, 0.2, 0.22))
    statue_anim = B.empty("StatueBeast", (0, 0, 0.61), parent=st_root)
    pal_stone = dict(fur=stone, accent=stone_dark, eye=stone_eye, bib=B.toon("BibRedStone", (0.86, 0.27, 0.2)), gold=stone_dark)
    komainu(B, statue_anim, pal_stone, 1.5)

    # 燈台（右前方）
    stand = B.empty("LampStand", (0.85, 1.75, 0))
    B.frustum("Base", wood, (0, 0, 0), 6, 0.16, 0.12, 0.06, parent=stand)
    B.frustum("Post", wood, (0, 0, 0.06), 6, 0.035, 0.03, 0.98, parent=stand)
    B.frustum("Dish", brass, (0, 0, 1.04), 8, 0.05, 0.08, 0.025, parent=stand)
    B.frustum("Stub", wax, (0, 0, 1.065), 8, 0.022, 0.021, 0.05, parent=stand)
    flame_mat = B.emit("Flame", (1, 0.6, 0.2), 12)
    flame = B.blob("Flame", flame_mat, (0, 0, 1.16), (0.03, 0.03, 0.065), parent=stand)
    flame_core = B.blob("FlameCore", B.emit("FlameCore", (1, 0.95, 0.75), 20), (0, 0, 1.15), (0.015, 0.015, 0.035), parent=stand)
    flame_light = B.point_light("FlameLight", (0.85, 1.6, 1.25), (1, 0.7, 0.4), 0, 0.05)
    marker_mat = B.ghost("MarkerBlue", (0.45, 0.65, 0.95), 1.5, 0.7, rim=False)
    marker = B.disc("Marker", marker_mat, (0.7, 1.05, 0.07), 0.5, 32)

    # 周圍：石燈籠、櫻花、松
    stone_lantern(B, "LanternA", (-2.2, 1.9, 0), stone, lamp)
    stone_lantern(B, "LanternB", (2.6, 1.9, 0), stone, lamp)
    stone_lantern(B, "LanternC", (-2.2, -0.9, 0), stone, lamp)
    pinks = [B.toon("NSakura1", (0.62, 0.42, 0.58)), B.toon("NSakura2", (0.52, 0.36, 0.52)), B.toon("NSakura3", (0.72, 0.5, 0.64))]
    bark = B.toon("Bark", (0.25, 0.17, 0.16))
    for x, y in ((-3.5, 4.5), (3.2, 5.0), (-5.5, 1.0), (5.0, 2.5), (0.8, 7.5), (-2, 9)):
        sakura(B, "Tree", (x, y, 0), rng.uniform(0.8, 1.15), bark, pinks, rng)
    pine_mat = B.toon("Pine", (0.1, 0.2, 0.18))
    for i in range(12):
        pine(B, "Pine", (rng.uniform(-14, 14), rng.uniform(9, 18), 0), rng.uniform(1.5, 2.5), pine_mat, bark)
    star_mat = B.emit("Star", (1, 1, 1), 6)
    for i in range(80):
        a = rng.uniform(math.radians(30), math.radians(150)); e = rng.uniform(0.15, 0.7)
        d = 60
        B.blob("Star", star_mat, (math.cos(a) * d * math.cos(e), math.sin(a) * d * math.cos(e), math.sin(e) * d), (0.12, 0.12, 0.12))
    moon = B.sun("Moon", (60, 0, 200), (0.6, 0.7, 1.0), 0.8)
    B.point_light("Fill", (-1.5, -1.5, 2.5), (0.5, 0.6, 1.0), 40, 1.0)

    # ---- 靈魂（半透明分身＋3 個殘影），以及實體神獸
    ghost_parts = []
    ghosts = []
    ghost_mats = []
    for k in range(4):
        gm = B.ghost("SoulMat%d" % k, (0.55, 0.85, 1.0), 3.0 if k == 0 else 2.0, 0.0)
        ge = B.ghost("SoulEye%d" % k, (0.15, 0.35, 0.75), 1.5, 0.0, rim=False)
        ghost_mats.append((gm, ge))
        g = B.empty("Soul%d" % k if k else "Soul", (0, 2.6, 0.61))
        parts = komainu(B, g, dict(fur=gm, accent=gm, eye=ge, bib=gm, gold=gm), 1.5, with_bib=False)
        ghosts.append(g); ghost_parts.append(parts)

    look_spirit = dict(
        fur=B.toon("SpiritFur", (1, 0.95, 0.84), emit=0.35),
        accent=B.toon("SpiritAccent", (0.95, 0.45, 0.24), emit=0.25),
        eye=B.toon("SpiritEye", (0.13, 0.09, 0.12)),
        bib=B.toon("SpiritBib", (0.88, 0.25, 0.22), emit=0.2),
        gold=B.toon("SpiritGold", (1, 0.82, 0.35), emit=0.6, rough=0.3, metal=0.5),
        blush=B.toon("SpiritBlush", (1, 0.6, 0.66), emit=0.3),
        highlight=B.emit("SpiritShine", (1, 1, 1), 4),
    )
    LAND = Vector((0.15, 0.55, 0.06))
    spirit = B.empty("Spirit", LAND)
    sp_parts = komainu(B, spirit, look_spirit, 1.0)
    halo = B.disc("SpiritHalo", B.ghost("HaloMat", (1, 0.92, 0.78), 2.0, 0.0, rim=False), (0, 0, 0.005), 0.55, 32, parent=spirit)
    spirit_light = B.point_light("SpiritGlow", LAND + Vector((0, -0.2, 0.6)), (1, 0.92, 0.8), 0, 0.3)

    orb_mat = B.ghost("OrbMat", (0.8, 0.95, 1.0), 4.0, 0.0)
    orb = B.blob("Orb", orb_mat, (0, 0, 0), (0.3, 0.3, 0.3), sub=2)
    ring_mat = B.ghost("ShockMat", (0.7, 0.9, 1.0), 6.0, 0.0, rim=False)
    shock = B.torus("Shockwave", ring_mat, LAND + Vector((0, 0, 0.08)), 1.0, 0.03, 48, 5)
    soul_light = B.point_light("SoulLight", (0, 2.6, 1.2), (0.6, 0.85, 1.0), 0, 0.3)

    cam = B.camera("Cam", 28)

    # ================================================ 動畫
    # 點火
    key(flame, 1, scale=0.001); key(flame, F_IGNITE, scale=0.001)
    key(flame_core, 1, scale=0.001); key(flame_core, F_IGNITE, scale=0.001)
    def flicker(o, base, f0):
        def fn(f):
            if f < f0: return (o.location.copy(), None, 0.001)
            t = min(1, (f - f0) / 8)
            k = ease_out(t) * (1 + 0.08 * math.sin(f * 1.7) + 0.05 * math.sin(f * 3.1))
            return (o.location.copy(), None, (k, k, k * (1 + 0.1 * math.sin(f * 2.3))))
        bake(o, f0, F_END, fn, rot=False)
    flicker(flame, 1, F_IGNITE); flicker(flame_core, 1, F_IGNITE)
    light_key(flame_light, F_IGNITE, 0); light_key(flame_light, F_IGNITE + 6, 60)
    for f in range(F_IGNITE + 8, F_END, 4):
        light_key(flame_light, f, 50 + rng.uniform(-8, 8))
    mat_val(marker_mat, "Alpha", 0, 0.7, F_IGNITE)
    mat_val(marker_mat, "Alpha", 0, 0.0, F_IGNITE + 8)

    # 石像眼睛發光 + 抖動
    eye_b = stone_eye.node_tree.nodes["Principled BSDF"]
    eye_b.inputs["Emission Color"].default_value = (1, 0.8, 0.5, 1)
    for f, v in ((F_EYES, 0), (F_EYES + 8, 10), (F_SOUL_OUT, 5), (F_END, 4)):
        eye_b.inputs["Emission Strength"].default_value = v
        eye_b.inputs["Emission Strength"].keyframe_insert("default_value", frame=f)
    def tremble(f):
        if F_EYES + 6 <= f < F_SOUL_OUT:
            k = math.sin((f - F_EYES - 6) / (F_SOUL_OUT - F_EYES - 6) * math.pi) * 1.6
            return (Vector((0, 0, 0.61)), (math.sin(f * 2.9) * k, math.sin(f * 3.7) * k, 0), None)
        return (Vector((0, 0, 0.61)), (0, 0, 0), None)
    bake(statue_anim, F_EYES, F_SOUL_OUT + 2, tremble, scale=False)

    # 靈魂的路徑：從石像裡往上浮出（伸長），飄起來在空中繞一圈，再慢慢落到參道上方
    STATUE = Vector((0, 2.6, 0.61))
    def soul_path(f):
        """回傳 (位置, 旋轉(度), 縮放, 不透明度)"""
        if f < F_SOUL0:
            return STATUE.copy(), (0, 0, 0), (1, 1, 1), 0.0
        if f < F_SOUL_OUT:
            t = (f - F_SOUL0) / (F_SOUL_OUT - F_SOUL0)
            e = smooth(t)
            stretch = 1 + 0.45 * math.sin(t * math.pi)       # 被拉出來時拉長
            p = STATUE + Vector((0, 0, 0.95 * e))
            wob = math.sin(t * 9) * 4 * (1 - t)
            return p, (-8 * math.sin(t * math.pi), wob, 0), (1 / stretch ** 0.5, 1 / stretch ** 0.5, stretch), 0.15 + 0.65 * smooth(t * 2)
        if f < F_LAND:
            t = (f - F_SOUL_OUT) / (F_LAND - F_SOUL_OUT)
            top = STATUE + Vector((0, 0, 0.95))
            dest = LAND + Vector((0, 0, 0.55))
            # 繞一圈的螺旋：往右前方飛出、轉回來
            ang = t * 2 * math.pi
            base = top.lerp(dest, smooth(t))
            loop = Vector((math.sin(ang) * 0.9, -math.sin(ang * 0.5) * 0.6, math.sin(ang) * 0.25)) * (1 - t * 0.3)
            p = base + loop + Vector((0, 0, math.sin(f * 0.25) * 0.04))
            # 面向移動方向
            nxt = soul_path_pos(f + 1)
            d = nxt - p
            yaw = math.degrees(math.atan2(d.x, -d.y)) if d.length > 1e-4 else 0
            yaw = yaw * (1 - smooth((t - 0.75) / 0.25))      # 最後轉回來面向鏡頭
            bank = -math.sin(ang) * 25
            return p, (0, bank, yaw), (1, 1, 1), 0.8
        if f < F_ORB:
            t = (f - F_LAND) / (F_ORB - F_LAND)
            p = LAND + Vector((0, 0, 0.55 + 0.1 * smooth(t)))
            s = 1 - 0.9 * ease_in(t)
            return p, (0, 0, t * 360), (s, s, s), 0.8 + 0.2 * t
        return LAND + Vector((0, 0, 0.65)), (0, 0, 0), (0.001, 0.001, 0.001), 0.0

    def soul_path_pos(f):
        t = (f - F_SOUL_OUT) / (F_LAND - F_SOUL_OUT)
        t = max(0, min(1, t))
        top = STATUE + Vector((0, 0, 0.95)); dest = LAND + Vector((0, 0, 0.55))
        ang = t * 2 * math.pi
        base = top.lerp(dest, smooth(t))
        loop = Vector((math.sin(ang) * 0.9, -math.sin(ang * 0.5) * 0.6, math.sin(ang) * 0.25)) * (1 - t * 0.3)
        return base + loop + Vector((0, 0, math.sin(f * 0.25) * 0.04))

    for k, g in enumerate(ghosts):
        lag = k * 3
        fade = (1.0, 0.45, 0.28, 0.16)[k]
        def fn(f, lag=lag):
            p, r, s, a = soul_path(f - lag)
            return (p, r, s)
        bake(g, 1, F_POP + 2, fn)
        gm, ge = ghost_mats[k]
        for f in range(F_SOUL0 - 1, F_POP + 2, 2):
            _, _, _, a = soul_path(f - lag)
            if f >= F_ORB and k > 0: a = 0
            mat_val(gm, "Alpha", 0, a * fade, f)
            mat_val(ge, "Alpha", 0, a * fade, f)
        # 靈魂的腿在空中輕輕划、尾巴擺
        tail = ghost_parts[k]["tail"]
        def tail_fn(f, tail=tail, lag=lag):
            return (tail.location.copy(), (math.sin((f - lag) * 0.35) * 25, 0, math.sin((f - lag) * 0.2) * 20), None)
        bake(tail, F_SOUL0, F_ORB, tail_fn, scale=False)

    # 光球：靈魂縮小時出現
    def orb_fn(f):
        if f < F_LAND + 4: return (LAND + Vector((0, 0, 0.6)), None, 0.001)
        if f <= F_POP:
            t = (f - F_LAND - 4) / (F_POP - F_LAND - 4)
            s = 0.15 + 0.35 * ease_in(t) + 0.03 * math.sin(f * 1.5)
            return (LAND + Vector((0, 0, 0.62 - 0.1 * t)), None, s)
        t = (f - F_POP) / 6
        return (LAND + Vector((0, 0, 0.5)), None, max(0.001, 0.5 + 1.2 * t) if t < 1 else 0.001)
    bake(orb, 1, F_POP + 7, orb_fn, rot=False)
    for f, a in ((F_LAND + 3, 0), (F_LAND + 10, 0.9), (F_POP, 1.0), (F_POP + 6, 0.0)):
        mat_val(orb_mat, "Alpha", 0, a, f)
    light_key(soul_light, F_SOUL0, 0); light_key(soul_light, F_SOUL0 + 15, 60)
    def soul_light_fn(f):
        p, _, _, _ = soul_path(f)
        return (p + Vector((0, -0.3, 0.3)), None, None)
    bake(soul_light, F_SOUL0, F_POP, soul_light_fn, rot=False, scale=False)
    light_key(soul_light, F_POP - 4, 70); light_key(soul_light, F_POP + 4, 0)

    # 地上的衝擊波光圈
    key(shock, F_POP - 1, scale=0.01); key(shock, F_POP + 18, scale=(1.6, 1.6, 1))
    for f, a in ((F_POP - 1, 0), (F_POP, 1), (F_POP + 18, 0)):
        mat_val(ring_mat, "Alpha", 0, a, f)

    # 爆開的光點
    burst_mat = B.emit("BurstSpark", (0.85, 0.95, 1.0), 12)
    gold_spark = B.emit("GoldSpark", (1, 0.85, 0.5), 12)
    C = LAND + Vector((0, 0, 0.5))
    for i in range(70):
        sp = B.blob("Spark", burst_mat if i % 3 else gold_spark, C, (0.022, 0.022, 0.022))
        d = Vector((rng.uniform(-1, 1), rng.uniform(-1, 1), rng.uniform(-0.3, 1.0))).normalized() * rng.uniform(0.6, 1.4)
        life = rng.randint(22, 50)
        def fn(f, d=d, life=life):
            t = (f - F_POP) / life
            if t < 0 or t > 1: return (C.copy(), None, 0.0)
            p = C + d * ease_out(t) + Vector((0, 0, -0.35 * t * t))
            return (p, None, 1.0 - t)
        bake(sp, F_POP - 1, F_POP + 52, fn, rot=False)
    # 一路飄的小光點（靈魂的尾巴）
    for i in range(36):
        sp = B.blob("Mote", burst_mat, (0, 0, -5), (0.015, 0.015, 0.015))
        born = F_SOUL0 + i * 3; life = 26
        jitter = Vector((rng.uniform(-0.1, 0.1), rng.uniform(-0.1, 0.1), rng.uniform(-0.05, 0.1)))
        def fn(f, born=born, life=life, jitter=jitter):
            t = (f - born) / life
            if born > F_ORB or t < 0 or t > 1: return (Vector((0, 0, -5)), None, 0.0)
            p, _, _, _ = soul_path(born)
            return (p + Vector((0, 0, 0.3)) + jitter * (1 + t * 3) + Vector((0, 0, 0.15 * t)), None, (1 - t) * 1.1)
        bake(sp, F_SOUL0 - 1, min(F_END, F_ORB + 30), fn, rot=False)

    # 實體神獸：彈出來（擠壓伸展），然後開心跳一下、搖尾巴、歪頭
    def spirit_fn(f):
        if f < F_POP: return (LAND.copy(), (0, 0, 0), 0.001)
        t = f - F_POP
        if t < 16:
            k = t / 16
            s = ease_out(k) * (1 + 0.25 * math.sin(k * math.pi * 2.0) * (1 - k))
            sq = 1 + 0.25 * math.sin(k * math.pi * 3) * (1 - k)
            return (LAND.copy(), (0, 0, 0), (s / sq ** 0.5, s / sq ** 0.5, s * sq))
        # 開心跳兩下
        hop = 0
        for h0 in (34, 50):
            u = (t - h0) / 12
            if 0 <= u <= 1: hop = math.sin(u * math.pi) * 0.18
        sq = 1.0
        for h0 in (34, 50):
            u = (t - h0)
            if -4 <= u < 0: sq = 1 - 0.12 * math.sin((u + 4) / 4 * math.pi)
            if 12 <= u < 16: sq = 1 - 0.1 * math.sin((u - 12) / 4 * math.pi)
        return (LAND + Vector((0, 0, hop)), (0, 0, 0), (1 / sq ** 0.5, 1 / sq ** 0.5, sq))
    bake(spirit, 1, F_END, spirit_fn)
    def tail_wag(f):
        return (sp_parts["tail"].location.copy(), (0, 0, math.sin(f * 0.7) * 28 if f > F_POP else 0), None)
    bake(sp_parts["tail"], F_POP, F_END, tail_wag, scale=False)
    def head_tilt(f):
        t = f - F_POP
        tilt = 14 * smooth((t - 18) / 8) * (1 - smooth((t - 32) / 6)) + 10 * smooth((t - 64) / 8)
        return (sp_parts["head"].location.copy(), (0, tilt, 0), None)
    bake(sp_parts["head"], F_POP, F_END, head_tilt, scale=False)
    light_key(spirit_light, F_POP - 1, 0); light_key(spirit_light, F_POP + 2, 120); light_key(spirit_light, F_POP + 30, 30)
    hm = halo.data.materials[0]
    for f, a in ((F_POP - 1, 0), (F_POP + 3, 0.35), (F_POP + 40, 0.1)):
        mat_val(hm, "Alpha", 0, a, f)
    world_key(world, F_POP - 1, (0.05, 0.06, 0.14), 1.0)
    world_key(world, F_POP + 1, (0.15, 0.18, 0.3), 1.0)
    world_key(world, F_POP + 14, (0.05, 0.06, 0.14), 1.0)

    # 鏡頭：從玩家角度看石像（略低頭），靈魂出來時跟著往上，最後推近看實體神獸
    def cam_fn(f):
        p_a = Vector((1.05, -1.1, 1.45)); t_a = Vector((0.2, 2.4, 1.0))
        p_b = Vector((0.9, -1.3, 1.55)); t_b = Vector((0.1, 1.6, 1.5))
        p_c = Vector((0.55, -0.85, 1.15)); t_c = LAND + Vector((0, 0, 0.45))
        if f < F_SOUL0:
            k = f / F_SOUL0
            p = p_a + Vector((0, 0.15 * k, 0)); tgt = t_a
        elif f < F_LAND:
            k = smooth((f - F_SOUL0) / (F_SOUL_OUT - F_SOUL0))
            p = (p_a + Vector((0, 0.15, 0))).lerp(p_b, k)
            sp_pos, _, _, _ = soul_path(f)
            tgt = t_a.lerp(sp_pos.lerp(t_b, 0.45), k)
        else:
            k = smooth((f - F_LAND) / (F_POP + 20 - F_LAND))
            p = p_b.lerp(p_c, k)
            prev = soul_path(F_LAND - 1)[0].lerp(t_b, 0.45)
            tgt = prev.lerp(t_c, smooth((f - F_LAND) / 14))
            if F_POP <= f < F_POP + 8:
                s = (F_POP + 8 - f) / 8 * 0.01
                p = p + Vector((math.sin(f * 7) * s, 0, math.cos(f * 6) * s))
            if f > F_POP + 20:
                p = p + Vector((0, 0.12 * smooth((f - F_POP - 20) / 50), 0))
        return (p, look_rot(p, tgt), None)
    bake(cam, 1, F_END, cam_fn, scale=False)
    return scene


# ====================================================================== 主程式
def main():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    only = argv[argv.index("--only") + 1] if "--only" in argv else None
    clear_all()
    builders = (("CoinPortal", build_coin_portal), ("SpiritSummon", build_spirit_summon))
    if only:
        builders = [b for b in builders if b[0] == only]
    scenes = []
    for i, (name, fn) in enumerate(builders):
        s = bpy.context.scene if i == 0 else bpy.data.scenes.new(name)
        s.name = name
        fn(s)
        scenes.append(s)

    if "--render" in argv:
        # 背景算圖只會算「目前場景」，所以一次只算一段：加 --only <場景名>
        s = bpy.context.scene
        s.render.filepath = "//render_%s/f_" % s.name
        bpy.ops.render.render(animation=True)

if __name__ == "__main__":
    main()
