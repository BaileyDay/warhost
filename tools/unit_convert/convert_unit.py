# Turns a Meshy soldier (rigged, textured, one fused skin) into a Warhost soldier model:
# a still model in the game's stance, cut into the ragdoll's pieces, with its paint in one
# picture. See README.md beside this file, and run it through build.sh.
#
#   blender -b --factory-startup --python convert_unit.py -- SOURCE.glb OUT_DIR --unit=farmer|archer [options]
#     --tris=N        triangles to keep (3000)          --smooth=DEG   edges sharper than this stay hard (32)
#     --name=NAME     file name to write                --far          the light copy: own unwrap, own small picture
#     --legs=LO,HI    the shader's leg band (0.32,0.48) --roll=DEG     farmer: the fork's roll in the fist, instead of the one worked out
#     --stage=pose    stop after posing and save pictures of the stance to OUT_DIR (farmer, slide: after moving the fork in the fist)
#
# What is one unit's own is under "if UNIT == ...": how its weapon is found or made, its
# stance, and what its height is measured to. Everything else is shared.
import bpy, bmesh, sys, os, math, json, struct, zlib
import numpy as np
from mathutils import Vector, Matrix, Quaternion

argv = sys.argv[sys.argv.index('--') + 1:]
SRC, OUT = argv[0], argv[1]
UNIT = next((a.split('=')[1] for a in argv if a.startswith('--unit=')), 'farmer')
assert UNIT in ('farmer', 'archer')
NAME = next((a.split('=')[1] for a in argv if a.startswith('--name=')), {'farmer': 'human_farmer', 'archer': 'human_bowman'}[UNIT])
NODE = {'farmer': 'HumanFarmer', 'archer': 'HumanBowman'}[UNIT]
FAR = '--far' in argv           # the lighter copy for distant soldiers and the fallen: its own small picture, few seams
FAR_TEX = 512
STAGE = next((a.split('=')[1] for a in argv if a.startswith('--stage=')), 'all')

SMOOTH = float(next((a.split('=')[1] for a in argv if a.startswith('--smooth=')), 32))                    # degrees: edges sharper than this stay hard, as he was drawn
LEG_LO, LEG_HI = [float(x) for x in next((a.split('=')[1] for a in argv if a.startswith('--legs=')), '0.32,0.48').split(',')]   # the shader's leg band
HEIGHT = 1.5                   # metres in the game, hat and all (the farmer; the archer is made the same build)
TRIS = int(next((a.split('=')[1] for a in argv if a.startswith('--tris=')), 3000))

# ---- the farmer's stance, in game space (x forward, y up, z to his right), game metres
FORK_SLIDE = 0.62              # metres (source scale) the fork is pushed up through the fist
FORK_ELEV = math.radians(13)   # the fork rises toward the tines
FORK_AZ = math.radians(-15)    # and points a little across the body, to his left
R_HAND = Vector((0.00, 0.80, 0.27))      # where the rear (right) fist sits, beside the hip
L_GRIP = 0.29                  # how far up the shaft the front hand holds it
L_PALM = (0.0, 1.0, 0.0)       # the front hand is under the shaft, palm up
L_CLAV = math.radians(20)      # the left collar bone comes forward with the reach
SPINE_TWIST = math.radians(28) # left shoulder forward

# ---- the archer's: he stands at full draw. These are also the numbers the game shoots by:
# the shader's human archer (soldier.gdshader, idle_style 4, "painted") and
# ArrowLayer.LaunchPoint know NOCK and the arrow's middle. Change them together.
NOCK = Vector((0.20, 1.14, 0.06))        # where the string is held and the arrow's tail sits: under the chin, right of the jaw
DRAW = 0.235                   # how far the string is pulled back from straight
GRIP_AHEAD = 0.40              # the bow hand, ahead of the nock
BOW_SPAN = 1.14                # tip to tip
BOW_Z = NOCK.z - 0.022         # the bow stands just left of the arrow
ARROW_LEN = 0.76
A_TWIST = math.radians(50)     # he stands half side-on, left shoulder to the enemy
A_CLAV = math.radians(22)
CURL = math.radians(105)       # the fingers, closed round the bow and hooked on the string
FARMER_HEAD_Y = 1.192          # how high the farmer's head bone is in the game: the archer is scaled to match

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.gltf(filepath=SRC, merge_vertices=True)     # one skin: texture seams are seams, not cuts
for o in list(bpy.data.objects):
    if o.name.startswith('Icosphere'): bpy.data.objects.remove(o)
ob = next(o for o in bpy.data.objects if o.type == 'MESH')
arm = next(o for o in bpy.data.objects if o.type == 'ARMATURE')
sc = bpy.context.scene
me = ob.data
# The file stores a corner once for every texture seam and every hard edge it sits on.
# Joined back into one skin here, or the triangle reduction pulls it apart along all of them.
bm = bmesh.new(); bm.from_mesh(me)
bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=0.0005)
bm.to_mesh(me); bm.free()
bpy.context.view_layer.objects.active = ob
bpy.ops.mesh.customdata_custom_splitnormals_clear()
me.use_auto_smooth = True; me.auto_smooth_angle = math.radians(SMOOTH)
print('one skin: %d corners, %d triangles' % (len(me.vertices), len(me.polygons)))
if UNIT == 'farmer':
    SCALE = HEIGHT / max((ob.matrix_world @ v.co).z for v in me.vertices if (ob.matrix_world @ v.co).x > -0.3)    # to the top of the hat; the tines stand higher
else:
    # The same build as the farmer, by the height of the head bone (his feather stands higher than a hat).
    SCALE = FARMER_HEAD_Y / (arm.matrix_world @ arm.data.bones['mixamorig:Head'].head_local).z
print('scale', round(SCALE, 4))

def g2b(v):
    """Game space (scaled) to Blender world space (source metres)."""
    return Vector((-v[2], -v[0], v[1])) / SCALE

# ---------------------------------------------------------------- texture, colour per vertex
img = next(i for i in bpy.data.images if i.name == 'Image_0')
TW, TH = img.size
tex = np.array(img.pixels[:], dtype=np.float32).reshape(TH, TW, 4)[..., :3]
uvl = me.uv_layers[0].data
vcol = np.zeros((len(me.vertices), 3)); vn = np.zeros(len(me.vertices))
for l in me.loops:
    u, v = uvl[l.index].uv
    vcol[l.vertex_index] += tex[min(TH - 1, int(v * TH)), min(TW - 1, int(u * TW))]; vn[l.vertex_index] += 1
vcol /= np.maximum(vn, 1)[:, None]
def is_blue(c):
    mx = c.max(-1); mn = c.min(-1)
    return (c[..., 2] > c[..., 0] * 1.25) & (c[..., 2] > c[..., 1] * 1.1) & ((mx - mn) / np.maximum(mx, 1e-4) > 0.3)
def is_skin(c):
    return (c[..., 0] > 0.75) & (c[..., 1] > 0.45) & (c[..., 0] > c[..., 2] * 1.15)
v_blue = is_blue(vcol); v_skin = is_skin(vcol)

SRC_UV = np.array([[uvl[l].uv[:] for l in p_.loop_indices] for p_ in me.polygons])
SRC_POS = [(ob.matrix_world @ v.co).copy() for v in me.vertices]
SRC_TRI = [tuple(p_.vertices) for p_ in me.polygons]

# ---------------------------------------------------------------- the pitchfork (the farmer's)
W = ob.matrix_world
fork_ids = []
fork = np.zeros(len(me.vertices), bool)
if UNIT == 'farmer':
    # One fused shell: the fork is found by where it is (a straight shaft through the right
    # fist, tines above the hat brim) and by not being skin or cloth.
    co = np.array([(W @ v.co)[:] for v in me.vertices])
    A0 = Vector((-0.495, -0.057, 0.0)); A1 = Vector((-0.505, -0.170, 1.25))
    AX = (A1 - A0).normalized()
    rel = co - np.array(A0)
    s_along = rel @ np.array(AX)
    radial = np.linalg.norm(rel - np.outer(s_along, np.array(AX)), axis=1)
    straw = (vcol[:, 0] > vcol[:, 2] * 1.3) & (vcol[:, 0] > 0.45) & ~v_skin
    zone = ((radial < 0.045) & (co[:, 2] < 1.24) & ~v_skin & ~v_blue) | ((co[:, 2] >= 1.22) & (co[:, 0] < -0.33) & (radial < 0.20) & ~v_blue & ~v_skin)
    fork = zone.copy()      # (no growing over edges: the file's vertices are split along every texture seam)
    hand_lo = s_along[v_skin & (co[:, 0] < -0.40) & (radial < 0.12)].min()
    hand_hi = s_along[v_skin & (co[:, 0] < -0.40) & (radial < 0.12)].max()
    print('fork verts', int(fork.sum()), 'fist along shaft %.3f..%.3f' % (hand_lo, hand_hi), 'fork along %.3f..%.3f' % (s_along[fork].min(), s_along[fork].max()))

    # All of it follows the right hand and nothing else (the auto-rig had hung it on the
    # legs, the spine and the head, which is why the clips that came with it bend it like rope).
    gi = {g.name: g.index for g in ob.vertex_groups}
    fork_ids = [int(i) for i in np.nonzero(fork)[0]]
    for g in ob.vertex_groups: g.remove(fork_ids)
    ob.vertex_groups['mixamorig:RightHand'].add(fork_ids, 1.0, 'REPLACE')

    ob.vertex_groups.new(name='fork').add(fork_ids, 1.0, 'REPLACE')


# ---------------------------------------------------------------- fewer triangles
ad = arm.animation_data
if ad:
    for t in ad.nla_tracks: t.mute = True
    ad.action = None
for pb in arm.pose.bones:
    pb.rotation_mode = 'QUATERNION'; pb.rotation_quaternion = (1, 0, 0, 0); pb.location = (0, 0, 0); pb.scale = (1, 1, 1)
bpy.context.view_layer.objects.active = ob
ob.select_set(True)
if TRIS < len(me.polygons):
    keep = ob.vertex_groups.new(name='keep')        # tines and face keep more of their shape
    co2 = np.array([(W @ v.co)[:] for v in me.vertices])
    face = [int(i) for i in range(len(co2)) if co2[i][2] > 1.33 and co2[i][2] < 1.58 and co2[i][1] < -0.02 and abs(co2[i][0]) < 0.14 and not fork[i]]
    keep.add(list(range(len(co2))), 1.0, 'REPLACE')
    keep.add(face, 0.45, 'REPLACE')
    if UNIT == 'farmer':
        tines = [int(i) for i in fork_ids if s_along[i] >= 1.18]
        keep.add([int(i) for i in fork_ids], 0.35, 'REPLACE')
        keep.add(tines, 0.2, 'REPLACE')
    else:           # the hands are bent into fists further down: they need their corners
        hg = {ob.vertex_groups['mixamorig:LeftHand'].index, ob.vertex_groups['mixamorig:RightHand'].index}
        keep.add([v.index for v in me.vertices if any(g.group in hg and g.weight > 0.5 for g in v.groups)], 0.4, 'REPLACE')
    dm = ob.modifiers.new('dec', 'DECIMATE')
    dm.ratio = TRIS / len(me.polygons)
    dm.vertex_group = 'keep'; dm.vertex_group_factor = 1.0
    if not FAR: dm.delimit = {'UV'}
    while ob.modifiers[0].name != 'dec':
        bpy.ops.object.modifier_move_up(modifier='dec')
    bpy.ops.object.modifier_apply(modifier='dec')
    me = ob.data
    print('after decimate: tris', len(me.polygons), 'verts', len(me.vertices))
# ---------------------------------------------------------------- which bone each triangle is
# The ragdoll's nine pieces (view/RagdollRig.cs): 0 pelvis, 1 torso, 2 head, 3 arm z-,
# 4 arm z+, 5 leg z-, 6 leg z+, 7 weapon. His right is z+.
BONE_OF = {'Hips': 0, 'Spine': 1, 'Spine1': 1, 'Spine2': 1, 'Neck': 2, 'Head': 2, 'HeadTop_End': 2,
           'LeftShoulder': 1, 'LeftArm': 3, 'LeftForeArm': 3, 'LeftHand': 3,
           'RightShoulder': 1, 'RightArm': 4, 'RightForeArm': 4, 'RightHand': 4,
           'LeftUpLeg': 5, 'LeftLeg': 5, 'LeftFoot': 5, 'LeftToeBase': 5,
           'RightUpLeg': 6, 'RightLeg': 6, 'RightFoot': 6, 'RightToeBase': 6}
def pieces_of(mesh):
    gname = {g.index: g.name for g in ob.vertex_groups}
    tris_ = np.array([p_.vertices[:] for p_ in mesh.polygons], dtype=np.int64)
    vbone = np.zeros(len(mesh.vertices), dtype=np.int64)
    for v in mesh.vertices:
        w = np.zeros(9)
        for g in v.groups:
            n = gname[g.group]
            if n == 'fork':
                if g.weight > 0.5: w[7] += 100
            elif n.startswith('mixamorig:') and n[10:] in BONE_OF:
                w[BONE_OF[n[10:]]] += g.weight
        vbone[v.index] = int(np.argmax(w))
    fb = np.zeros(len(tris_), dtype=np.int64)
    for f in range(len(tris_)):
        b = vbone[tris_[f]]
        fb[f] = 7 if (b == 7).all() else np.bincount(np.where(b == 7, 4, b), minlength=9).argmax()
    # Stray patches (a few triangles the skin weights left on the wrong side of a joint)
    # go to whatever surrounds them, or every one would be a loose flake on a ragdoll.
    edge_faces = {}
    for f in range(len(tris_)):
        for k in range(3):
            e = (min(tris_[f, k], tris_[f, (k + 1) % 3]), max(tris_[f, k], tris_[f, (k + 1) % 3]))
            edge_faces.setdefault(e, []).append(f)
    nbr = [[] for _ in range(len(tris_))]
    for fs_ in edge_faces.values():
        for a_ in fs_:
            for b_ in fs_:
                if a_ != b_: nbr[a_].append(b_)
    for _ in range(6):
        seen = np.full(len(tris_), -1); comps = []
        for f0 in range(len(tris_)):
            if seen[f0] >= 0: continue
            comp = [f0]; seen[f0] = len(comps); st = [f0]
            while st:
                f = st.pop()
                for g_ in nbr[f]:
                    if seen[g_] < 0 and fb[g_] == fb[f]:
                        seen[g_] = len(comps); comp.append(g_); st.append(g_)
            comps.append(comp)
        biggest = {}
        for c_ in comps: biggest[fb[c_[0]]] = max(biggest.get(fb[c_[0]], 0), len(c_))
        moved = 0
        for c_ in comps:
            b = fb[c_[0]]
            if len(c_) == biggest[b]: continue
            around = [fb[g_] for f in c_ for g_ in nbr[f] if fb[g_] != b]
            if around:
                fb[c_] = np.bincount(around).argmax(); moved += len(c_)
        if not moved: break
    print('triangles per bone', np.bincount(fb, minlength=9).tolist(), 'pieces', len(comps))
    return fb, tris_, nbr
FB, TRI0, NBR0 = pieces_of(me)

if FAR:
    # The source's picture is cut into hundreds of scraps, and a corner on a seam between
    # two scraps has to be stored twice. At this few triangles nearly every corner is on
    # one. So the light copy is unwrapped afresh: each piece of the body is looked at
    # along its thinnest direction and laid flat as a front and a back, about twenty scraps
    # in all, and its picture is copied across from the source further down.
    R0 = np.array([(ob.matrix_world @ v.co)[:] for v in me.vertices])
    fn0 = np.cross(R0[TRI0[:, 1]] - R0[TRI0[:, 0]], R0[TRI0[:, 2]] - R0[TRI0[:, 0]])
    fn0 /= np.maximum(np.linalg.norm(fn0, axis=1), 1e-12)[:, None]
    islands = []                     # (faces, 2D corners per face)
    for bone in range(9):
        fs_ = np.nonzero(FB == bone)[0]
        if not len(fs_): continue
        pts = R0[np.unique(TRI0[fs_])]
        ev_, evec_ = np.linalg.eigh(np.cov((pts - pts.mean(0)).T))
        thin, e1, e0 = evec_[:, 0], evec_[:, 1], evec_[:, 2]
        # The head and hat are as deep as they are wide, with a brim lying flat across:
        # they are laid out from six sides. Everything else from two.
        frames = [(thin, e0, e1)] if bone != 2 else [(thin, e0, e1), (e1, e0, thin), (e0, e1, thin)]
        side = {}
        for f in fs_:
            d_ = [fn0[f] @ fr[0] for fr in frames]
            best_ = int(np.argmax(np.abs(d_)))
            side[int(f)] = (best_, 1 if d_[best_] >= 0 else -1)
        for _ in range(3):           # no lone triangles facing another way
            for f in fs_:
                votes = [side[g_] for g_ in NBR0[f] if g_ in side]
                if len(votes) >= 2 and all(v_ != side[int(f)] for v_ in votes): side[int(f)] = votes[0]
        for key in sorted(set(side.values())):
            ff = [f for f in fs_ if side[int(f)] == key]
            _, u_, v_ax = frames[key[0]]
            flat = np.array([[[R0[v_] @ u_, (R0[v_] @ v_ax) * key[1]] for v_ in TRI0[f]] for f in ff])
            flat -= flat.reshape(-1, 2).min(0)
            islands.append((ff, flat))
    pad = 4.0 / FAR_TEX
    scale = math.sqrt(0.8 / sum(np.prod(fl.reshape(-1, 2).max(0)) for _, fl in islands))
    while True:                      # shelves, tallest first, shrinking until everything is in
        order = sorted(range(len(islands)), key=lambda i: -islands[i][1].reshape(-1, 2).max(0)[1])
        x_ = pad; y_ = pad; shelf = 0.0; place = {}; ok = True
        for i in order:
            w_, h_ = islands[i][1].reshape(-1, 2).max(0) * scale
            if x_ + w_ + pad > 1.0:
                x_ = pad; y_ += shelf + pad; shelf = 0.0
            if y_ + h_ + pad > 1.0 or w_ + 2 * pad > 1.0: ok = False; break
            place[i] = (x_, y_); x_ += w_ + pad; shelf = max(shelf, h_)
        if ok: break
        scale *= 0.96
    uvd = me.uv_layers[0].data
    for i, (ff, flat) in enumerate(islands):
        for j, f in enumerate(ff):
            for k, l in enumerate(me.polygons[int(f)].loop_indices):
                uvd[l].uv = (place[i][0] + flat[j, k, 0] * scale, place[i][1] + flat[j, k, 1] * scale)
    print('light copy unwrapped into %d scraps' % len(islands))
    FAR_REST = [(ob.matrix_world @ v.co).copy() for v in me.vertices]

if UNIT == 'farmer':
    # Slide the fork up through the fist so the fist is near the butt: the plain shaft above
    # the fist stretches, the plain shaft below it shrinks, tines and butt keep their shape.
    # (After the decimation: a shaft stretched first is so cheap to remove that it vanished.)
    fg = ob.vertex_groups['fork'].index
    W = ob.matrix_world; Winv = W.inverted()
    fork_ids = [v.index for v in me.vertices if any(g.group == fg and g.weight > 0.5 for g in v.groups)]
    butt = min((W @ me.vertices[i].co - A0).dot(AX) for i in fork_ids); tine_base = 1.20
    ss = np.array([(W @ me.vertices[i].co - A0).dot(AX) for i in fork_ids])
    print('fork before slide: n', len(ss), 'hist', np.histogram(ss, bins=np.arange(0, 2.5, 0.1))[0].tolist(), 'butt', butt)
    for i in fork_ids:
        p0 = W @ me.vertices[i].co
        s = (p0 - A0).dot(AX)
        if s >= tine_base: ns = s + FORK_SLIDE
        elif s >= hand_hi: ns = hand_hi + (s - hand_hi) * (tine_base + FORK_SLIDE - hand_hi) / (tine_base - hand_hi)
        elif s <= butt + 0.04: ns = s + FORK_SLIDE
        elif s <= hand_lo: ns = hand_lo - (hand_lo - s) * (hand_lo - butt - 0.04 - FORK_SLIDE) / (hand_lo - butt - 0.04)
        else: ns = s
        me.vertices[i].co = Winv @ (p0 + AX * (ns - s))
    ss = np.array([(W @ me.vertices[i].co - A0).dot(AX) for i in fork_ids])
    print('fork after slide: n', len(ss), 'hist', np.histogram(ss, bins=np.arange(0, 2.5, 0.1))[0].tolist())
    fs = set(fork_ids)
    print('faces all-fork', sum(1 for p_ in me.polygons if all(v in fs for v in p_.vertices)), 'mixed', sum(1 for p_ in me.polygons if any(v in fs for v in p_.vertices) and not all(v in fs for v in p_.vertices)))
    GRIP_S = (hand_lo + hand_hi) * 0.5
    GRIP0 = A0 + AX * GRIP_S                 # the middle of the fist on the shaft, rest pose, world


# ---------------------------------------------------------------- pictures of the pose
def render_views(tag, close=None):
    sc.render.engine = 'BLENDER_EEVEE'; sc.render.resolution_x = 640; sc.render.resolution_y = 560
    sc.view_settings.view_transform = 'Standard'
    w = bpy.data.worlds.new('w'); sc.world = w; w.use_nodes = True
    bg = next(n for n in w.node_tree.nodes if n.type == 'BACKGROUND'); bg.inputs[0].default_value = (0.55, 0.57, 0.6, 1); bg.inputs[1].default_value = 0.9
    sun = bpy.data.objects.new('sun', bpy.data.lights.new('sun', 'SUN')); sc.collection.objects.link(sun); sun.data.energy = 3.0
    cam = bpy.data.objects.new('cam', bpy.data.cameras.new('cam')); sc.collection.objects.link(cam); sc.camera = cam
    cam.data.type = 'ORTHO'; cam.data.ortho_scale = 2.3
    files = []
    for name, az, el in (('side', 90, 5), ('front', 0, 5), ('q', 45, 15), ('left', 270, 5), ('top', 0, 89), ('game', 60, 50)):
        t = Vector((0, -0.45, 0.85)); a = math.radians(az); e = math.radians(el)
        d = Vector((math.sin(a) * math.cos(e), -math.cos(a) * math.cos(e), math.sin(e)))
        cam.location = t + d * 8; cam.rotation_euler = (t - cam.location).to_track_quat('-Z', 'Y').to_euler()
        sun.rotation_euler = (math.radians(50), 0, a + math.radians(30))
        sc.render.filepath = os.path.join(OUT, '%s_%s.png' % (tag, name)); bpy.ops.render.render(write_still=True); files.append(sc.render.filepath)
    for ci, t in enumerate(close or []):      # close looks at places, from four sides
        cam.data.ortho_scale = 0.55
        for az in (20, 110, 200, 290):
            a = math.radians(az); e = math.radians(20)
            d = Vector((math.sin(a) * math.cos(e), -math.cos(a) * math.cos(e), math.sin(e)))
            cam.location = t + d * 8; cam.rotation_euler = (t - cam.location).to_track_quat('-Z', 'Y').to_euler()
            sun.rotation_euler = (math.radians(50), 0, a + math.radians(30))
            sc.render.filepath = os.path.join(OUT, '%s_close%d_%d.png' % (tag, ci, az)); bpy.ops.render.render(write_still=True)
    return files
if STAGE == 'slide':
    render_views('slide')
    sys.exit(0)

# ---------------------------------------------------------------- the stance
bpy.context.view_layer.objects.active = arm
def pb(n): return arm.pose.bones['mixamorig:' + n]
def world_rot(bone, q_world):
    """Turn a pose bone by a world-space rotation about its own head."""
    bpy.context.view_layer.update()
    m = arm.matrix_world @ bone.matrix
    r = q_world.to_matrix().to_4x4()
    t = Matrix.Translation(m.translation)
    bone.matrix = arm.matrix_world.inverted() @ (t @ r @ t.inverted() @ m)
    bpy.context.view_layer.update()
UP = Vector((0, 0, 1))
def head(bone):
    bpy.context.view_layer.update()
    return (arm.matrix_world @ bone.matrix).translation.copy()
def b2g(p): return [round(x, 3) for x in (Vector((-p.y, p.z, -p.x)) * SCALE)]
def reach(upper, fore, hand, target, pole_g, name):
    """Two bones to a point: the elbow goes to the side of the line that the pole names."""
    S0, E0, W0 = head(upper), head(fore), head(hand)
    l1, l2 = (E0 - S0).length, (W0 - E0).length
    to = target - S0
    d = min(to.length, (l1 + l2) * 0.985)
    if to.length > d: print('  %s arm cannot reach: wants %.3f, has %.3f (source metres)' % (name, to.length, l1 + l2))
    n = to.normalized()
    along = (l1 * l1 - l2 * l2 + d * d) / (2 * d)
    out = math.sqrt(max(l1 * l1 - along * along, 0.0))
    pole = g2b(pole_g).normalized()
    perp = (pole - n * pole.dot(n)).normalized()
    E = S0 + n * along + perp * out
    world_rot(upper, (E0 - S0).rotation_difference(E - S0))
    E1, W1 = head(fore), head(hand)
    world_rot(fore, (W1 - E1).rotation_difference(S0 + n * d - E1))
    print('  %s: shoulder %s elbow %s wrist %s (game)' % (name, b2g(S0), b2g(head(fore)), b2g(head(hand))))
def set_world_rot(bone, m3):
    """Give a pose bone a world orientation outright, leaving its head where it is."""
    bone.matrix = arm.matrix_world.inverted() @ (Matrix.Translation(head(bone)) @ m3.to_4x4())
    bpy.context.view_layer.update()


if UNIT == 'farmer':
    lhb = pb('LeftHand')
    lhand_rest = (arm.matrix_world @ lhb.matrix).copy()
    LWRIST0 = lhand_rest.translation.copy()
    Wm = ob.matrix_world
    lv = np.array([(Wm @ v.co)[:] for v in me.vertices if (Wm @ v.co).x > 0.47 and (Wm @ v.co).z < 0.98])
    LPALM0 = Vector(lv.mean(0))
    ev, evec = np.linalg.eigh(np.cov((lv - lv.mean(0)).T))
    LN0 = Vector(evec[:, 0]).normalized()                   # the flat of the hand
    if LN0.dot(Vector((0, 0, 0.8)) - LPALM0) < 0: LN0 = -LN0   # palm side: the side toward the body
    LF0 = (LPALM0 - LWRIST0); LF0 = (LF0 - LN0 * LF0.dot(LN0)).normalized()
    print('left hand at rest: %d verts, palm centre %s, flat spread %s' % (len(lv), [round(x, 3) for x in LPALM0], np.round(np.sqrt(ev), 3)))
    # The right hand as it is at rest, before anything turns: the fork was measured there.
    rh = pb('RightHand'); rf = pb('RightForeArm')
    bpy.context.view_layer.update()
    hand_rest = (arm.matrix_world @ rh.matrix).copy()
    elbow_rest = (arm.matrix_world @ rf.matrix).translation.copy()
    wrist_rest = hand_rest.translation.copy()
    fore_rest = (wrist_rest - elbow_rest).normalized()
    world_rot(pb('Spine'), Quaternion(UP, -SPINE_TWIST * 0.5))      # about +z in Blender: his left shoulder comes forward
    world_rot(pb('Spine2'), Quaternion(UP, -SPINE_TWIST * 0.5))
    world_rot(pb('Neck'), Quaternion(UP, SPINE_TWIST * 0.8))        # and he keeps looking ahead

    fork_dir_g = Vector((math.cos(FORK_ELEV) * math.cos(FORK_AZ), math.sin(FORK_ELEV), math.cos(FORK_ELEV) * math.sin(FORK_AZ)))
    fork_dir = g2b(fork_dir_g).normalized()
    r_target = g2b(R_HAND)

    # Right hand: the fork is rigid in it, so the hand's turn is the fork's turn. What is
    # left free is the roll about the shaft; take the roll that asks least of the wrist,
    # which is the one where the forearm it implies points back to where the elbow can be.
    base = AX.rotation_difference(fork_dir)
    ROLL = next((float(a.split('=')[1]) for a in argv if a.startswith('--roll=')), None)
    R_POLE = Vector((-1.0, 0.1, 0.55))
    want_fore = (g2b(Vector((0.25, -0.20, -0.06)))).normalized()      # elbow behind, above and outside the fist
    best = None
    for k in range(72):
        th = math.radians(k * 5)
        q = Quaternion(fork_dir, th) @ base
        score = (q @ fore_rest).dot(want_fore)
        if best is None or score > best[0]: best = (score, th, q)
    if ROLL is not None:
        best = (0, math.radians(ROLL), Quaternion(fork_dir, math.radians(ROLL)) @ base)
    print('right hand roll %.0f deg, wrist agreement %.2f' % (math.degrees(best[1]), best[0]))
    q_hand = best[2]
    grip_off = GRIP0 - wrist_rest
    wrist_target = r_target - q_hand @ grip_off
    reach(pb('RightArm'), rf, rh, wrist_target, R_POLE, 'right')
    set_world_rot(rh, q_hand.to_matrix() @ hand_rest.to_3x3())
    grip_now = (arm.matrix_world @ rh.matrix) @ (hand_rest.inverted() @ GRIP0)
    print('grip at (game)', b2g(grip_now), 'wanted', [round(x, 3) for x in R_HAND])

    # Left hand: open, under the shaft further up, palm to the wood and fingers across it.
    lh = pb('LeftHand'); lf = pb('LeftForeArm')
    shaft_point = grip_now + fork_dir * (L_GRIP / SCALE)
    palm_n = g2b(Vector(L_PALM)).normalized()                  # the way the palm faces
    palm_n = (palm_n - fork_dir * palm_n.dot(fork_dir)).normalized()
    fingers = fork_dir.cross(palm_n).normalized()
    if fingers.dot(g2b(Vector((0, 0, 1)))) < 0: fingers = -fingers       # toward his right, across the shaft
    q_l = Matrix((fingers, palm_n, fingers.cross(palm_n))).transposed() @ Matrix((LF0, LN0, LF0.cross(LN0)))
    palm_target = shaft_point - palm_n * 0.035
    l_wrist_target = palm_target - q_l @ (LPALM0 - LWRIST0)
    world_rot(pb('LeftShoulder'), Quaternion(UP, -L_CLAV))
    reach(pb('LeftArm'), lf, lh, l_wrist_target, Vector((-0.2, -1.0, -0.7)), 'left')
    set_world_rot(lh, q_l @ lhand_rest.to_3x3())

else:
    # ------------------------------------------------------------ the archer: at full draw
    # He comes with open hands in a T and no bow. The hands are closed into fists first
    # (the model has no finger bones, so the finger half of each hand is bent round, in the
    # skin itself), then he is turned half side-on with the bow arm out straight and the
    # string hand under his chin. The bow, string and arrow are made further down, to the
    # same numbers.
    Wm = ob.matrix_world; Wi = Wm.inverted()
    HIPS0 = head(pb('Hips'))
    def gpoint(v):
        """A place in the finished model (game space) as a place in Blender's world."""
        return Vector((-v[2] / SCALE + HIPS0.x, -v[0] / SCALE + HIPS0.y, v[1] / SCALE))
    hands = {}
    for side_ in ('Left', 'Right'):
        hb_ = pb(side_ + 'Hand'); rest_ = (arm.matrix_world @ hb_.matrix).copy(); wrist_ = rest_.translation.copy()
        gi_ = ob.vertex_groups['mixamorig:' + side_ + 'Hand'].index
        ids_ = [v.index for v in me.vertices if v.groups and max(v.groups, key=lambda g: g.weight).group == gi_]
        pts_ = np.array([(Wm @ me.vertices[i].co)[:] for i in ids_])
        ev_, evec_ = np.linalg.eigh(np.cov((pts_ - pts_.mean(0)).T))
        n_ = Vector(evec_[:, 0]).normalized()
        if n_.z > 0: n_ = -n_                           # in the T the palms face the ground
        f_ = Vector(pts_.mean(0)) - wrist_; f_ = (f_ - n_ * f_.dot(n_)).normalized()
        along_ = np.array([(Vector(p_) - wrist_).dot(f_) for p_ in pts_])
        length_ = float(along_.max()); knuckle_ = 0.36 * length_
        axis_ = f_.cross(n_).normalized()               # turning about this bends the fingers toward the palm
        pivot_ = wrist_ + f_ * knuckle_ + n_ * 0.012
        for i, u_ in zip(ids_, along_):
            if u_ <= knuckle_: continue
            ang_ = CURL * min((u_ - knuckle_) / max(length_ - knuckle_, 1e-6) * 2.4, 1.0)
            p_ = Wm @ me.vertices[i].co
            me.vertices[i].co = Wi @ (pivot_ + Quaternion(axis_, ang_) @ (p_ - pivot_))
        hands[side_] = dict(bone=hb_, rest=rest_, wrist=wrist_, n=n_, f=f_, grip=wrist_ + f_ * (knuckle_ + 0.012) + n_ * 0.022)
        print('%s hand: %d corners, %.3f long, flat of the hand %s' % (side_, len(ids_), length_, [round(x, 2) for x in n_]))

    for b_ in ('Spine', 'Spine1', 'Spine2'): world_rot(pb(b_), Quaternion(UP, -A_TWIST / 3))
    world_rot(pb('Neck'), Quaternion(UP, A_TWIST * 0.5))
    world_rot(pb('Head'), Quaternion(UP, A_TWIST * 0.5))            # and he looks down the arrow
    world_rot(pb('LeftShoulder'), Quaternion(UP, -A_CLAV))

    def hold(side_, grip_game, palm_game, pole_game):
        """Put a fist's grip at a place, knuckles forward, palm facing the way given."""
        h_ = hands[side_]
        F = g2b(Vector((1, 0, 0))).normalized(); N = g2b(Vector(palm_game)).normalized()
        turn = Matrix((F, N, F.cross(N))).transposed() @ Matrix((h_['f'], h_['n'], h_['f'].cross(h_['n'])))
        wrist_to = gpoint(grip_game) - turn @ (h_['grip'] - h_['wrist'])
        reach(pb(side_ + 'Arm'), pb(side_ + 'ForeArm'), h_['bone'], wrist_to, Vector(pole_game), side_.lower())
        set_world_rot(h_['bone'], turn @ h_['rest'].to_3x3())
        now = (arm.matrix_world @ h_['bone'].matrix) @ (h_['rest'].inverted() @ h_['grip'])
        got = Vector((-(now.y - HIPS0.y), now.z, -(now.x - HIPS0.x))) * SCALE
        print('  %s grip at %s, wanted %s, off by %.3f' % (side_.lower(), [round(x, 3) for x in got], [round(x, 3) for x in grip_game], (got - Vector(grip_game)).length))
    BOW_GRIP = Vector((NOCK.x + GRIP_AHEAD, NOCK.y, BOW_Z))
    hold('Left', BOW_GRIP, (0, 0, 1), (-0.2, -1.0, -0.5))            # palm to the bow from his left, elbow down and out
    hold('Right', NOCK, (0, 0, -1), (-1.0, 0.35, 0.8))               # palm to his neck, elbow high and behind

sc.frame_set(0)
bpy.context.view_layer.update()

if STAGE == 'pose':
    render_views('pose', [gpoint(BOW_GRIP), gpoint(NOCK)] if UNIT == 'archer' else None)
    sys.exit(0)

# ================================================================ out of Blender, into the game
# Game space: x forward, y up, z to his right, feet on the ground, 1.5 m to the top of the hat.
dg = bpy.context.evaluated_depsgraph_get()
evo = ob.evaluated_get(dg); em = evo.to_mesh()
MW = ob.matrix_world
hips = head(pb('Hips'))
def to_game(p): return ((-(p.y - hips.y)) * SCALE, p.z * SCALE, (-(p.x - hips.x)) * SCALE)
P = np.array([to_game(MW @ v.co) for v in em.vertices], dtype=np.float64)
P[:, 1] -= P[:, 1].min()
# The stance. Every soldier model stands with its right (z+) foot behind the left, and
# the run in view/shaders/soldier.gdshader undoes exactly that before it swings the legs
# ("VERTEX.x += side_sign * 0.09 * legs_only"). So he is given the same lean of the legs
# here, by the same bands: change one and change the other.
def smoothstep(a, b, x):
    t = np.clip((x - a) / (b - a), 0, 1); return t * t * (3 - 2 * t)
legs_only = (1 - smoothstep(LEG_LO, LEG_HI, P[:, 1])) * (1 - smoothstep(0.27, 0.31, P[:, 0]))
P[:, 0] -= np.clip(P[:, 2] * 24, -1, 1) * 0.09 * legs_only
rest = np.array([v.co[:] for v in me.vertices])
nv = len(P)
tri = np.array([p_.vertices[:] for p_ in em.polygons], dtype=np.int64)
assert tri.shape[1] == 3
tri = tri[:, [0, 2, 1]]                              # the axis change is a mirror-free turn, but glTF wants counter-clockwise seen from outside: checked below
uv_l = em.uv_layers[0].data
UVc = np.array([[uv_l[l].uv[:] for l in p_.loop_indices] for p_ in em.polygons])[:, [0, 2, 1]]
# Corners in the same place at rest are one corner (the file splits them along texture seams).
weld = {}; wid = np.zeros(nv, dtype=np.int64)
for i in range(nv):
    wid[i] = weld.setdefault(tuple(np.round(rest[i], 3)), len(weld))
assert len(rest) == nv
wt = wid[tri]
fn = np.cross(P[tri[:, 1]] - P[tri[:, 0]], P[tri[:, 2]] - P[tri[:, 0]])
area = np.linalg.norm(fn, axis=1); fnu = fn / np.maximum(area, 1e-12)[:, None]
cen = P[tri].mean(1)
if np.sum(fnu * (cen - P.mean(0)), axis=1).mean() < 0:
    tri = tri[:, [0, 2, 1]]; UVc = UVc[:, [0, 2, 1]]; wt = wid[tri]; fn = -fn; fnu = -fnu
print('triangles', len(tri), 'corners welded to', len(weld), 'bounds', np.round(P.min(0), 3), np.round(P.max(0), 3))

fb = FB.copy()

# ---------------------------------------------------------------- smooth normals, with the hard edges kept
# Round each corner the triangles fall into groups: neighbours across an edge softer than
# SMOOTH share one normal, so they share one stored corner; a harder edge parts them.
edge_faces = {}
for f in range(len(tri)):
    for k in range(3):
        e = (min(wt[f, k], wt[f, (k + 1) % 3]), max(wt[f, k], wt[f, (k + 1) % 3]))
        edge_faces.setdefault(e, []).append(f)
corner_faces = {}
for f in range(len(tri)):
    for k in range(3): corner_faces.setdefault(wt[f, k], []).append((f, k))
N = np.zeros((len(tri), 3, 3))
COS = math.cos(math.radians(SMOOTH))
for w_, fk in corner_faces.items():
    parent = {f: f for f, _ in fk}
    def find(a_):
        while parent[a_] != a_:
            parent[a_] = parent[parent[a_]]; a_ = parent[a_]
        return a_
    for f, k in fk:
        for o_ in (wt[f, (k + 1) % 3], wt[f, (k + 2) % 3]):
            for g_ in edge_faces[(min(w_, o_), max(w_, o_))]:
                if g_ != f and g_ in parent and fnu[f] @ fnu[g_] > COS: parent[find(f)] = find(g_)
    total = {}
    for f, _ in fk: total[find(f)] = total.get(find(f), 0) + fn[f]
    for f, k in fk:
        n = total[find(f)]; N[f, k] = n / max(np.linalg.norm(n), 1e-12)

# ---------------------------------------------------------------- the paint
# One picture: rgb is the paint and alpha says whose it is, 1 for his own colours (skin,
# straw, leather, wood, iron) and 0 for cloth that takes the side's colour. Cloth is
# stored as a grey: how bright the blue was, so the folds stay when another side wears it.
TEX = 1024
full = np.array(img.pixels[:], dtype=np.float32).reshape(TH, TW, 4)[..., :3]
def lin(c): return np.where(c <= 0.04045, c / 12.92, ((c + 0.055) / 1.055) ** 2.4)
def enc(c): return np.where(c <= 0.0031308, c * 12.92, 1.055 * np.maximum(c, 0) ** (1 / 2.4) - 0.055)
cloth = is_blue(full)
team = lin(np.array([0.22, 0.48, 1.00]))            # TeamColors.Body[0], the blue he was painted in
shade = np.clip((lin(full) @ team) / (team @ team), 0, 1)
grey = enc(shade)
rgb = np.where(cloth[..., None], grey[..., None], full)
k = TW // TEX
def down(a): return a.reshape(TEX, k, TEX, k, -1).mean(axis=(1, 3))
rgb = down(rgb); alpha = down((~cloth).astype(np.float32)[..., None])[..., 0]
# What the model's triangles cover (the rest of the picture is black, and would leak in
# along every seam once the picture is shrunk for distance): spread the edges outward.
cover = np.zeros((TEX, TEX), bool)
for t in SRC_UV:
    x = t[:, 0] * TEX; y = t[:, 1] * TEX
    x0, x1 = int(max(math.floor(x.min()) - 1, 0)), int(min(math.ceil(x.max()) + 1, TEX - 1))
    y0, y1 = int(max(math.floor(y.min()) - 1, 0)), int(min(math.ceil(y.max()) + 1, TEX - 1))
    if x1 < x0 or y1 < y0: continue
    gx, gy = np.meshgrid(np.arange(x0, x1 + 1) + 0.5, np.arange(y0, y1 + 1) + 0.5)
    d = (y[1] - y[2]) * (x[0] - x[2]) + (x[2] - x[1]) * (y[0] - y[2])
    if abs(d) < 1e-12: continue
    a_ = ((y[1] - y[2]) * (gx - x[2]) + (x[2] - x[1]) * (gy - y[2])) / d
    b_ = ((y[2] - y[0]) * (gx - x[2]) + (x[0] - x[2]) * (gy - y[2])) / d
    c_ = 1 - a_ - b_
    m = 0.6 / max(math.sqrt(abs(d)), 1e-6)          # take in pixels that the triangle only touches
    cover[y0:y1 + 1, x0:x1 + 1] |= (a_ >= -m) & (b_ >= -m) & (c_ >= -m)
print('picture covered: %.0f%%' % (cover.mean() * 100))
rgba = np.dstack([rgb, alpha])
rgba[~cover] = 0
have = cover.copy()
for _ in range(24):
    acc = np.zeros_like(rgba); cnt = np.zeros((TEX, TEX))
    for dy, dx in ((0, 1), (0, -1), (1, 0), (-1, 0), (1, 1), (1, -1), (-1, 1), (-1, -1)):
        sh = np.roll(np.roll(rgba * have[..., None], dy, 0), dx, 1); hs = np.roll(np.roll(have, dy, 0), dx, 1)
        acc += sh; cnt += hs
    new = ~have & (cnt > 0)
    rgba[new] = acc[new] / cnt[new][:, None]
    have |= new
rgba[~have] = rgba[have].mean(0)

def write_png(path, a):
    """a: rows top to bottom, uint8 RGBA."""
    h, w, _ = a.shape
    raw = b''.join(b'\x00' + a[y].tobytes() for y in range(h))
    def chunk(t, d): return struct.pack('>I', len(d)) + t + d + struct.pack('>I', zlib.crc32(t + d) & 0xffffffff)
    open(path, 'wb').write(b'\x89PNG\r\n\x1a\n' + chunk(b'IHDR', struct.pack('>IIBBBBB', w, h, 8, 6, 0, 0, 0)) + chunk(b'IDAT', zlib.compress(raw, 9)) + chunk(b'IEND', b''))
png = (np.clip(rgba, 0, 1) * 255 + 0.5).astype(np.uint8)[::-1]      # Blender keeps the bottom row first
if FAR:
    # The light copy's own picture: every dot of it is looked up on the source. Where the
    # dot is on the light model at rest, the nearest point of the source model is found,
    # and that point's colour in the big picture is taken.
    from mathutils.bvhtree import BVHTree
    from mathutils.geometry import barycentric_transform
    tree = BVHTree.FromPolygons(SRC_POS, SRC_TRI)
    far = np.zeros((FAR_TEX, FAR_TEX, 4)); got = np.zeros((FAR_TEX, FAR_TEX), bool)
    U0, U1, U2 = Vector((0, 0, 0)), Vector((1, 0, 0)), Vector((0, 1, 0))
    for f in range(len(tri)):
        pts = [FAR_REST[i] for i in tri[f]]; t = UVc[f]
        x = t[:, 0] * FAR_TEX; y = t[:, 1] * FAR_TEX
        d = (y[1] - y[2]) * (x[0] - x[2]) + (x[2] - x[1]) * (y[0] - y[2])
        if abs(d) < 1e-12: continue
        m = 0.8 / max(math.sqrt(abs(d)), 1e-6)
        for py in range(int(max(math.floor(y.min()) - 1, 0)), int(min(math.ceil(y.max()) + 1, FAR_TEX - 1)) + 1):
            for px_ in range(int(max(math.floor(x.min()) - 1, 0)), int(min(math.ceil(x.max()) + 1, FAR_TEX - 1)) + 1):
                gx, gy = px_ + 0.5, py + 0.5
                a_ = ((y[1] - y[2]) * (gx - x[2]) + (x[2] - x[1]) * (gy - y[2])) / d
                b_ = ((y[2] - y[0]) * (gx - x[2]) + (x[0] - x[2]) * (gy - y[2])) / d
                c_ = 1 - a_ - b_
                if a_ < -m or b_ < -m or c_ < -m: continue
                inside = a_ >= 0 and b_ >= 0 and c_ >= 0
                if got[py, px_] and not inside: continue
                a2, b2, c2 = max(a_, 0), max(b_, 0), max(c_, 0); n_ = a2 + b2 + c2
                where = (pts[0] * a2 + pts[1] * b2 + pts[2] * c2) / n_
                loc, _, fi, _ = tree.find_nearest(where)
                if fi is None: continue
                st = SRC_TRI[fi]; su = SRC_UV[fi]
                w_ = barycentric_transform(loc, SRC_POS[st[0]], SRC_POS[st[1]], SRC_POS[st[2]], U0, U1, U2)
                wa, wb = min(max(w_.x, 0), 1), min(max(w_.y, 0), 1); wc = max(1 - wa - wb, 0)
                suv = su[0] * wc + su[1] * wa + su[2] * wb
                far[py, px_] = rgba[min(TEX - 1, max(0, int(suv[1] * TEX))), min(TEX - 1, max(0, int(suv[0] * TEX)))]
                got[py, px_] = True
    print('light picture covered: %.0f%%' % (got.mean() * 100))
    have = got.copy()
    for _ in range(16):
        acc = np.zeros_like(far); cnt = np.zeros((FAR_TEX, FAR_TEX))
        for dy, dx in ((0, 1), (0, -1), (1, 0), (-1, 0), (1, 1), (1, -1), (-1, 1), (-1, -1)):
            acc += np.roll(np.roll(far * have[..., None], dy, 0), dx, 1); cnt += np.roll(np.roll(have, dy, 0), dx, 1)
        new = ~have & (cnt > 0)
        far[new] = acc[new] / cnt[new][:, None]; have |= new
    far[~have] = far[have].mean(0)
    rgba = far; TEX = FAR_TEX
    png = (np.clip(rgba, 0, 1) * 255 + 0.5).astype(np.uint8)[::-1]
SWATCH = {}
if UNIT == 'archer':
    # The bow, string and arrow are made further down and have no paint of their own: each
    # gets a small square of one colour in a gap of the picture, and all its corners point
    # at the middle of it. (rgb as stored, alpha 1 natural, 0 the side's cloth.)
    wanted = {'wood': (0.40, 0.24, 0.12, 1.0), 'string': (0.86, 0.83, 0.74, 1.0), 'shaft': (0.30, 0.22, 0.14, 1.0),
              'iron': (0.47, 0.48, 0.50, 1.0), 'fletch': (0.86, 0.86, 0.86, 0.0)}
    taken = (got if FAR else cover).copy()
    B = 28 * TEX // 1024; m = max(2, B // 6)
    while len(SWATCH) < len(wanted) and B >= 4:
        for y in range(m, TEX - B - m, max(B // 2, 1)):
            for x in range(m, TEX - B - m, max(B // 2, 1)):
                if len(SWATCH) == len(wanted): break
                if taken[y - m:y + B + m, x - m:x + B + m].any(): continue
                name_ = [n for n in wanted if n not in SWATCH][0]
                rgba[y - m:y + B + m, x - m:x + B + m] = wanted[name_]
                taken[y - m:y + B + m, x - m:x + B + m] = True
                SWATCH[name_] = ((x + B / 2) / TEX, (y + B / 2) / TEX)
        if len(SWATCH) < len(wanted): B //= 2; m = max(2, B // 6)
    assert len(SWATCH) == len(wanted), 'no room in the picture for the bow\'s colours'
    print('colour squares of %d dots for %s' % (B, ', '.join(SWATCH)))
png = (np.clip(rgba, 0, 1) * 255 + 0.5).astype(np.uint8)[::-1]
write_png(os.path.join(OUT, NAME + '.png'), np.ascontiguousarray(png))

def natural_at(uv):
    x = min(TEX - 1, max(0, int(uv[0] * TEX))); y = min(TEX - 1, max(0, int(uv[1] * TEX)))
    return float(rgba[y, x, 3])

# ---------------------------------------------------------------- pieces, with their cut ends closed
# Each bone's triangles are a piece of their own, and where a piece was cut from its
# neighbour the hole is closed with a flat cap (drawn both ways round, so it is never
# seen through). Standing, the caps are inside him. On a ragdoll they are the ends of the limbs.
verts = {}; out_pos = []; out_nrm = []; out_uv = []; out_col = []; out_idx = []
def emit(p_, n_, uv_, nat, bone, pull=0.0):
    """One stored corner. Its colour is not a colour: red is the natural mask, green the
    ragdoll piece, blue how far it goes with the string hand (the middle of a bowstring: 1)."""
    key = (tuple(np.round(p_, 5)), tuple(np.round(n_, 3)), tuple(np.round(uv_, 5)), bone, pull)
    i = verts.get(key)
    if i is None:
        i = len(out_pos); verts[key] = i
        out_pos.append(p_); out_nrm.append(n_); out_uv.append((uv_[0], 1.0 - uv_[1])); out_col.append((nat, (bone * 16 + 8) / 255.0, pull, 1.0))
    return i
for f in range(len(tri)):
    for k in range(3):
        out_idx.append(emit(P[tri[f, k]], N[f, k], UVc[f, k], natural_at(UVc[f, k]), int(fb[f])))
if True:       # how many stored corners each cause of doubling accounts for: what a soldier costs to draw
    kp = set(); ku = set(); kn = set(); kb = set()
    for f in range(len(tri)):
        for k in range(3):
            w_ = int(wt[f, k]); kp.add(w_); ku.add((w_, tuple(np.round(UVc[f, k], 5)))); kn.add((w_, tuple(np.round(N[f, k], 3)))); kb.add((w_, int(fb[f])))
    print('corners: places %d, by picture seam %d, by hard edge %d, by piece %d, all %d' % (len(kp), len(ku), len(kn), len(kb), len(out_pos)))
caps = 0
Wpos = {}; Wuv = {}
for f in range(len(tri)):
    for k in range(3):
        Wpos[wt[f, k]] = P[tri[f, k]]; Wuv.setdefault((wt[f, k], int(fb[f])), UVc[f, k])
for bone in range(9):
    fs_ = np.nonzero(fb == bone)[0]
    if not len(fs_): continue
    count = {}
    for f in fs_:
        for k in range(3):
            a_, b_ = wt[f, k], wt[f, (k + 1) % 3]
            count[(a_, b_)] = count.get((a_, b_), 0) + 1
    nxt = {}
    for (a_, b_) in count:
        if (b_, a_) not in count: nxt.setdefault(a_, []).append(b_)      # an open edge, the way its triangle runs
    print('  bone', bone, 'triangles', len(fs_), 'cut edges', sum(len(v_) for v_ in nxt.values()))
    while nxt:
        start = next(iter(nxt)); loop = [start]; cur = start
        while True:
            outs = nxt.get(cur)
            if not outs: break
            to = outs.pop()
            if not outs: del nxt[cur]
            if to == start: break
            loop.append(to); cur = to
        if len(loop) < 3: continue
        pts = np.array([Wpos[w_] for w_ in loop]); mid = pts.mean(0)
        nrm = np.zeros(3)
        for i in range(len(loop)): nrm += np.cross(pts[i] - mid, pts[(i + 1) % len(loop)] - mid)
        nrm /= max(np.linalg.norm(nrm), 1e-12)
        uv0 = Wuv[(loop[0], bone)]; nat = natural_at(uv0)
        # One set of corners, used both ways round. Its normal points out of the cut end
        # (against the way the open edges run), which is the side a ragdoll shows.
        c_ = emit(mid, -nrm, uv0, nat, bone)
        ring = [emit(Wpos[w_], -nrm, Wuv[(w_, bone)], natural_at(Wuv[(w_, bone)]), bone) for w_ in loop]
        for i in range(len(loop)):
            a_, b_ = ring[i], ring[(i + 1) % len(loop)]
            out_idx.extend((c_, b_, a_)); out_idx.extend((c_, a_, b_)); caps += 2
made = 0
if UNIT == 'archer':
    # ------------------------------------------------------------ his bow, string and arrow
    # Made here, in the finished model's own space, to the numbers his hands were posed to:
    # the bow is piece 7 with its string, the arrow on the string piece 8. The shader
    # looses and nocks the arrow and straightens the string by piece and by the blue of
    # the string's corners.
    def tube(line, radii, sides, piece, colour, pulls=None, flat=1.0):
        """A rod along a line of points lying in a plane of constant z, closed at both ends."""
        global made
        uv_ = SWATCH[colour]; nat = natural_at(uv_)
        line = [np.array(p_, dtype=float) for p_ in line]; bz = np.array([0.0, 0.0, 1.0])
        rings = []
        for i, c_ in enumerate(line):
            t_ = line[min(i + 1, len(line) - 1)] - line[max(i - 1, 0)]; t_ /= np.linalg.norm(t_)
            nr = np.cross(bz, t_); nr /= np.linalg.norm(nr); bb = np.cross(t_, nr)
            ring = []
            for k in range(sides):
                a_ = 2 * math.pi * (k + 0.5) / sides
                d_ = math.cos(a_) * nr + math.sin(a_) * bb * flat
                n_ = math.cos(a_) * nr + math.sin(a_) * bb / flat
                ring.append(emit(c_ + radii[i] * d_, n_ / np.linalg.norm(n_), uv_, nat, piece, pulls[i] if pulls else 0.0))
            rings.append((ring, c_, t_))
        def face(a_, b_, c_, out_):
            n_ = np.cross(np.array(out_pos[b_]) - np.array(out_pos[a_]), np.array(out_pos[c_]) - np.array(out_pos[a_]))
            out_idx.extend((a_, b_, c_) if n_ @ out_ >= 0 else (a_, c_, b_))
        for i in range(len(rings) - 1):
            (r0, c0, _), (r1, c1, _) = rings[i], rings[i + 1]
            for k in range(sides):
                k1 = (k + 1) % sides
                mid_ = (np.array(out_pos[r0[k]]) + np.array(out_pos[r0[k1]]) + np.array(out_pos[r1[k]]) + np.array(out_pos[r1[k1]])) / 4 - (c0 + c1) / 2
                face(r0[k], r0[k1], r1[k], mid_); face(r0[k1], r1[k1], r1[k], mid_); made += 2
        for (ring, c_, t_), sgn in ((rings[0], -1.0), (rings[-1], 1.0)):
            e_ = [emit(np.array(out_pos[v_]), t_ * sgn, uv_, nat, piece, pulls[0 if sgn < 0 else -1] if pulls else 0.0) for v_ in ring]
            for k in range(1, sides - 1): face(e_[0], e_[k], e_[k + 1], t_ * sgn); made += 1
    half = BOW_SPAN / 2; x_tip = NOCK.x + DRAW; x_grip = NOCK.x + GRIP_AHEAD
    stave = [(x_tip + (x_grip - x_tip) * (1 - abs(s_) ** 2.0), NOCK.y + s_ * half, BOW_Z) for s_ in np.linspace(-1, 1, 13)]
    tube(stave, [0.017 - 0.009 * abs(s_) for s_ in np.linspace(-1, 1, 13)], 4, 7, 'wood', flat=0.75)
    tube([stave[-1], tuple(NOCK), stave[0]], [0.0045] * 3, 3, 7, 'string', pulls=[0.0, 1.0, 0.0])
    shaft_end = NOCK.x + ARROW_LEN - 0.10
    tube([tuple(NOCK), (shaft_end, NOCK.y, NOCK.z)], [0.006, 0.006], 4, 8, 'shaft')
    tube([(shaft_end, NOCK.y, NOCK.z), (shaft_end + 0.012, NOCK.y, NOCK.z), (NOCK.x + ARROW_LEN, NOCK.y, NOCK.z)], [0.006, 0.021, 0.001], 4, 8, 'iron')
    uv_ = SWATCH['fletch']; nat = natural_at(uv_)
    for a_ in (90, 210, 330):            # three feathers
        d_ = np.array([0.0, math.cos(math.radians(a_)), math.sin(math.radians(a_))]); n_ = np.cross(np.array([1.0, 0.0, 0.0]), d_)
        base = np.array(NOCK)
        q = [emit(base + np.array([x_, 0, 0]) + d_ * r_, n_, uv_, nat, 8) for x_, r_ in ((0.025, 0.006), (0.135, 0.006), (0.115, 0.034), (0.035, 0.034))]
        out_idx.extend((q[0], q[1], q[2], q[0], q[2], q[3], q[0], q[2], q[1], q[0], q[3], q[2])); made += 4
    print('bow, string and arrow: %d triangles' % made)
print('output: %d vertices, %d triangles (%d of them caps)' % (len(out_pos), len(out_idx) // 3, caps))

# ---------------------------------------------------------------- the .glb
pos = np.array(out_pos, dtype=np.float32); nrm = np.array(out_nrm, dtype=np.float32)
uv = np.array(out_uv, dtype=np.float32); col = np.array(out_col, dtype=np.float32)
idx = np.array(out_idx, dtype=np.uint32 if len(out_pos) > 65535 else np.uint16)
blobs = [pos.tobytes(), nrm.tobytes(), uv.tobytes(), col.tobytes(), idx.tobytes()]
views = []; off = 0; binary = b''
for i, b_ in enumerate(blobs):
    pad = (4 - len(b_) % 4) % 4
    views.append({'buffer': 0, 'byteOffset': off, 'byteLength': len(b_), 'target': 34963 if i == 4 else 34962})
    binary += b_ + b'\x00' * pad; off += len(b_) + pad
gltf = {
    'asset': {'version': '2.0', 'generator': 'Warhost tools/unit_convert'},
    'scene': 0, 'scenes': [{'nodes': [0]}], 'nodes': [{'mesh': 0, 'name': NODE}],
    'meshes': [{'name': NODE + 'Mesh', 'primitives': [{'attributes': {'POSITION': 0, 'NORMAL': 1, 'TEXCOORD_0': 2, 'COLOR_0': 3}, 'indices': 4, 'material': 0}]}],
    'materials': [{'name': NODE + 'Mat', 'pbrMetallicRoughness': {'metallicFactor': 0, 'roughnessFactor': 0.78}}],
    'accessors': [
        {'bufferView': 0, 'componentType': 5126, 'count': len(pos), 'type': 'VEC3', 'min': pos.min(0).tolist(), 'max': pos.max(0).tolist()},
        {'bufferView': 1, 'componentType': 5126, 'count': len(nrm), 'type': 'VEC3'},
        {'bufferView': 2, 'componentType': 5126, 'count': len(uv), 'type': 'VEC2'},
        {'bufferView': 3, 'componentType': 5126, 'count': len(col), 'type': 'VEC4'},
        {'bufferView': 4, 'componentType': 5125 if idx.dtype == np.uint32 else 5123, 'count': len(idx), 'type': 'SCALAR'}],
    'bufferViews': views, 'buffers': [{'byteLength': len(binary)}],
}
js = json.dumps(gltf, separators=(',', ':')).encode(); js += b' ' * ((4 - len(js) % 4) % 4)
with open(os.path.join(OUT, NAME + '.glb'), 'wb') as f_:
    f_.write(struct.pack('<4sII', b'glTF', 2, 12 + 8 + len(js) + 8 + len(binary)))
    f_.write(struct.pack('<I4s', len(js), b'JSON') + js)
    f_.write(struct.pack('<I4s', len(binary), b'BIN\x00') + binary)

# ---------------------------------------------------------------- numbers the game wants
def gp(bone):
    p_ = head(pb(bone)); g_ = to_game(p_); return [round(g_[0], 3), round(g_[1] - 0.0, 3), round(g_[2], 3)]
info = {
    'bounds_min': np.round(pos.min(0), 3).tolist(), 'bounds_max': np.round(pos.max(0), 3).tolist(),
    'triangles': len(idx) // 3, 'vertices': len(pos),
    'joints': {'spine': gp('Spine'), 'neck': gp('Neck'), 'shoulder_z-': gp('LeftArm'), 'shoulder_z+': gp('RightArm'), 'hip_z-': gp('LeftUpLeg'), 'hip_z+': gp('RightUpLeg')},
    'landmarks': {'knee_z-': gp('LeftLeg'), 'knee_z+': gp('RightLeg'), 'ankle_z-': gp('LeftFoot'), 'head': gp('Head'), 'hand_z+': gp('RightHand'), 'hand_z-': gp('LeftHand'), 'elbow_z-': gp('LeftForeArm'), 'elbow_z+': gp('RightForeArm'), 'hips': gp('Hips')},
    'bones': {},
}
for bone in range(9):
    m_ = (col[:, 1] * 255 / 16).astype(int) == bone
    if m_.any(): info['bones'][bone] = {'min': np.round(pos[m_].min(0), 3).tolist(), 'max': np.round(pos[m_].max(0), 3).tolist()}
body = (col[:, 1] * 255 / 16).astype(int) < 7
info['core_min'] = np.round(pos[body].min(0), 3).tolist(); info['core_max'] = np.round(pos[body].max(0), 3).tolist()
if UNIT == 'archer':
    info['nock'] = [round(x, 3) for x in NOCK]; info['bow_grip'] = [round(NOCK.x + GRIP_AHEAD, 3), round(NOCK.y, 3), round(BOW_Z, 3)]
    info['string_straight'] = DRAW; info['launch_point'] = [round(NOCK.x + ARROW_LEN / 2, 3), round(NOCK.y, 3), round(NOCK.z, 3)]
json.dump(info, open(os.path.join(OUT, NAME + '.json'), 'w'), indent=1)
print(json.dumps(info, indent=1))
