# Turns a Meshy soldier (rigged, textured, one fused skin) into a Warhost soldier model:
# a still model in the game's stance, cut into the ragdoll's pieces, with its paint in one
# picture. See README.md beside this file, and run it through build.sh.
#
#   blender -b --factory-startup --python convert_unit.py -- SOURCE.glb OUT_DIR --unit=farmer|archer|brute|elf|elf_archer|thrower [options]
#     --tris=N        triangles to keep (3000)          --smooth=DEG   edges sharper than this stay hard (32)
#     --name=NAME     file name to write                --far          the light copy: own unwrap, own small picture
#     --legs=LO,HI    the shader's leg band (0.32,0.48) --roll=DEG     farmer: the fork's roll in the fist, instead of the one worked out
#     --anim=LIB.glb  also bake the unit's clips (ANIMS below) from an animation library, and keep the skin's bones on the model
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
assert UNIT in ('farmer', 'archer', 'brute', 'elf', 'elf_archer', 'thrower', 'guard', 'ogre', 'warden')
BOWMAN = UNIT in ('archer', 'elf_archer')      # the two archers are stood, armed and shot the same way
NAME = next((a.split('=')[1] for a in argv if a.startswith('--name=')), {'farmer': 'human_farmer', 'archer': 'human_bowman', 'brute': 'orc_brute', 'elf': 'elf_dancer', 'elf_archer': 'elf_bowman', 'thrower': 'orc_thrower', 'guard': 'human_guard', 'ogre': 'orc_ogre', 'warden': 'elf_warden'}[UNIT])
NODE = {'farmer': 'HumanFarmer', 'archer': 'HumanBowman', 'brute': 'OrcBrute', 'elf': 'ElfDancer', 'elf_archer': 'ElfBowman', 'thrower': 'OrcThrower', 'guard': 'HumanGuard', 'ogre': 'OrcOgre', 'warden': 'ElfWarden'}[UNIT]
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
# The elf archer is made the blade-dancer's build (his head bone at the same height), which
# is a little taller than the human's: so his draw is the human archer's, raised by this.
# The shader (the painted archer's attack: `lift`) and ArrowLayer.LaunchPoint know it too.
ELF_HEAD_Y = 1.237
ELF_ARCHER_LIFT = ELF_HEAD_Y - FARMER_HEAD_Y
if UNIT == 'elf_archer': NOCK = Vector((NOCK.x, NOCK.y + ELF_ARCHER_LIFT, NOCK.z))

# ---- the orc brute's: he comes in a T with open hands and no weapon, and is stood with a
# two-handed axe made further down, held across his body: right fist low by the hip, left
# fist further up the haft, the head of the axe out in front at the height of his face.
ORC_HEIGHT = 1.6               # to the tips of his horns, as tall as the block orc he replaces
AXE_REAR = Vector((0.05, 0.88, 0.21))    # the right fist on the haft
AXE_ELEV = math.radians(31)    # the haft rises toward the head of the axe
AXE_AZ = math.radians(-17)     # and points a little across the body, to his left
AXE_FRONT = 0.29               # how far up the haft the left fist is
AXE_BUTT = 0.11                # haft behind the right fist
AXE_TOP = 0.95                 # haft ahead of it
AXE_DIR = Vector((math.cos(AXE_ELEV) * math.cos(AXE_AZ), math.sin(AXE_ELEV), math.cos(AXE_ELEV) * math.sin(AXE_AZ)))
B_TWIST = math.radians(26)     # left shoulder forward
B_HUNCH = math.radians(10)     # and he stoops
B_CLAV = math.radians(16)
B_CURL = math.radians(100)     # the fingers, closed round the haft
# The orc came painted dark and dull (his skin about 0.29 bright and a third saturated,
# his red half as bright as the farmer's blue), and in the game he was a dark shape. So
# his picture is graded: LIFT brightens (1 leaves it; darks gain most, white stays white),
# SAT is how much colour is added to what already has some (greys, so iron, stay grey),
# CLOTH brightens the cloth that takes the side's colour, the way LIFT does. None: as painted.
GRADE = {'lift': 1.8, 'sat': 0.7, 'cloth': 1.7} if UNIT == 'brute' else None

# ---- the elf blade-dancer's: he comes with his arms hanging out from his sides (an A),
# open hands and no swords. He is stood on guard with a curved sword in each fist, both
# out in front of him, made further down: the right (z+) is piece 7, the left piece 8.
ELF_HEIGHT = 1.5               # to the top of his tied-up hair: a farmer's height to the hat, and slighter
E_GRIP = {'Right': Vector((0.36, 0.98, 0.20)), 'Left': Vector((0.30, 0.93, -0.21))}      # the fists
E_ARM = {'Right': (math.radians(-12), math.radians(8)), 'Left': (math.radians(-12), math.radians(-12))}   # how the knuckles point: up, and to his right
E_TILT = math.radians(50)      # a sword leans forward out of the fist by this, from square across it
E_BLADE = 0.66                 # blade, from the guard to the point
E_TWIST = math.radians(10)     # left shoulder a little forward
def e_frame(side_):
    """A fist on a sword hilt, in game space: the way the knuckles point, the way the palm faces (inward), the way the blade runs."""
    el, az = E_ARM[side_]
    f_ = Vector((math.cos(el) * math.cos(az), math.sin(el), math.cos(el) * math.sin(az)))
    n_ = Vector((0, 0, -1 if side_ == 'Right' else 1)); n_ = (n_ - f_ * n_.dot(f_)).normalized()
    up_ = f_.cross(n_); up_ = up_ if up_.y > 0 else -up_
    return f_, n_, (up_ * math.cos(E_TILT) + f_ * math.sin(E_TILT)).normalized()
if UNIT in ('elf', 'elf_archer'):
    # His tunic and leaf cape take the side's colour and are brightened as the orc's red
    # is. His sleeves and hose came a plain mid grey, which the game's looks take for iron
    # and make shine (look_iron), so plain greys are warmed toward a grey-brown ('ungrey').
    GRADE = {'lift': 1.0, 'sat': 0.0, 'cloth': 1.7, 'ungrey': (1.06, 0.96, 0.80)}

# ---- the orc spear-thrower's: he comes with his arms hanging (an A), open hands, a long
# empty quiver across his back and no javelins. He is stood side-on with a javelin cocked
# over his right shoulder and his left fist out toward the enemy; the javelin in his hand
# (piece 8) and the three in the quiver are made further down. ArrowLayer.LaunchPoint is
# the middle of the held javelin, and the shader's spear-thrower attack (painted) knows
# T_GRIP and where his throwing shoulder is: the script prints both.
T_HEAD_Y = 1.19                # how high his head bone is: a little under the brute's (1.22), and he is much lighter
T_GRIP = Vector((0.04, 1.32, 0.28))      # the throwing fist, beside his head
T_ELEV = math.radians(7)       # the javelin points at the enemy and a little up
T_DIR = Vector((math.cos(T_ELEV), math.sin(T_ELEV), 0.0))
T_BEHIND = 0.50                # javelin behind the fist
T_LEN = 1.25                   # all of it: the length of the one the game throws
T_LEFT = Vector((0.40, 1.10, -0.14))     # the left fist
T_TWIST = math.radians(30)     # left shoulder to the enemy
# He came a pale lime green and the brute a deeper emerald, and side by side they did not
# look one people. So his green is found in his picture (what is green and not cloth) and
# all of it is moved by what takes its middle to the brute's skin as the brute is built:
# hue, saturation, brightness, measured from orc_brute.png. None: as painted.
SKIN_LIKE = (0.363, 0.55, 0.47) if UNIT in ('thrower', 'ogre') else None

# ---- the human guardsman (T2 heavy footsoldier): A-pose with empty hands, kettle helm,
# chainmail and blue surcoat. Right fist holds an arming sword (piece 7), left fist holds
# a medieval heater shield (piece 8) angled across his front.
GUARD_HEIGHT = 1.55            # slightly taller and bulkier than the farmer (1.50), under the orc brute (1.60)
G_SWORD_GRIP = Vector((0.33, 0.96, 0.24))
G_SHIELD_GRIP = Vector((0.36, 0.98, -0.22))
G_BLADE = 0.68

# ---- the orc ogre (T2 heavy bruiser): towering emerald-green warrior (2.05m tall) on Mixamo
# bones with red sash/loincloth and iron pauldron. Holds a huge iron-banded spiked war-club
# in both fists (piece 7). Skin tone is matched to orc_brute via SKIN_LIKE.
OGRE_HEIGHT = 2.05
OGRE_REAR = Vector((0.09, 1.11, 0.31))
OGRE_FRONT = 0.38
OGRE_BUTT = 0.16
OGRE_TOP = 1.28

# ---- the elf warden (T2 armor-piercing elite): tall silver-armoured high elf (1.62m to tip
# of his pointed helm) on Mixamo bones with green tunic. Holds a long curved silver elven
# glaive in both hands (piece 7).
WARDEN_HEIGHT = 1.62
W_REAR = Vector((0.06, 0.90, 0.22))
W_FRONT = 0.30
W_BUTT = 0.24
W_TOP = 0.80
W_BLADE = 0.62

# The skeletons are not named alike. The farmer's and the archer's are Mixamo's
# ("mixamorig:Spine"); the orc's has its own names, and counts its spine the other way up.
RIG = {'Spine': 'Spine02', 'Spine1': 'Spine01', 'Spine2': 'Spine', 'Neck': 'neck', 'HeadTop_End': 'head_end'} if UNIT in ('brute', 'elf', 'elf_archer', 'thrower', 'guard') else None
def rig(n):
    """A bone's name in this model's skeleton, from its Mixamo name."""
    return RIG.get(n, n) if RIG is not None else 'mixamorig:' + n
def canon(n):
    """A bone's Mixamo name from its name in this model's skeleton (None: not a bone)."""
    if n == 'headfront': return 'Head'
    if RIG is None: return n[10:] if n.startswith('mixamorig:') else None
    back = {v: k for k, v in RIG.items()}
    return back.get(n, None if n in RIG else n)

# ---- real animation (--anim): the clips each unit plays, taken from Quaternius's Universal
# Animation Library (CC0, source/UAL1.glb) and fitted to the unit's own skeleton. The
# game's soldier shader plays them from a picture of bone turns (NAME_anim.exr): slot 0 is
# the idle, 1 the run, 2 and 3 the two attacks. A slot is either
#   'lower': legs and hips from a clip, the rest as he stands (weapon and both arms as
#            posed above), with 'add' giving his back and head that clip's own movement
#            ('gain' times), or
#   'full':  a clip for the whole body.
# With no 'range' a slot is the whole clip, looping. With one it is the clip between those
# two frames, played once, eased in from the idle's first pose and back out to it: so a
# fighter held at the start of a blow stands exactly as he idles. 'mirror' swaps the
# clip's left and right. 'fps' is how fast a loop plays (the library is 24 a second);
# attacks play in the unit's own attack time whatever their length. A unit with no slot
# for its attacks keeps the shader's own (the archer: his draw and loose are there).
# What each has: the orc lets go with his left hand and swings his axe in his right; the
# elf cuts with his right sword, then with his left; the farmer keeps both hands on his
# fork and lunges with his whole body; the archer only stands and runs.
ANIMS = {
    'brute': [{'name': 'idle', 'lower': 'Sword_Idle', 'add': 'Sword_Idle', 'fps': 24},
              {'name': 'run', 'lower': 'Jog_Fwd_Loop', 'add': 'Jog_Fwd_Loop', 'gain': 0.6, 'fps': 30},
              {'name': 'atk1', 'full': 'Sword_Attack', 'range': (2, 27)},
              {'name': 'atk2', 'full': 'Sword_Attack_Standing', 'range': (2, 27)}],
    'elf': [{'name': 'idle', 'lower': 'Sword_Idle', 'add': 'Sword_Idle', 'fps': 24},
            {'name': 'run', 'lower': 'Sprint_Loop', 'add': 'Sprint_Loop', 'gain': 0.5, 'fps': 36},
            {'name': 'atk1', 'full': 'Sword_Attack_Standing', 'range': (5, 19)},
            {'name': 'atk2', 'full': 'Sword_Attack_Standing', 'range': (5, 19), 'mirror': True}],
    'farmer': [{'name': 'idle', 'lower': 'Idle_Loop', 'add': 'Idle_Loop', 'fps': 24},
               {'name': 'run', 'lower': 'Jog_Fwd_Loop', 'add': 'Jog_Fwd_Loop', 'gain': 0.6, 'fps': 40},
               {'name': 'atk1', 'lower': 'Push_Enter', 'add': 'Push_Enter', 'range': (0, 16)},          # a lunge: the library's push
               {'name': 'atk2', 'lower': 'Punch_Cross', 'add': 'Punch_Cross', 'range': (3, 19), 'gain': 0.7}],  # a jab with a step: its punch
               # (its sword cuts turn the body half round, which swings one arm across and points a fork held in both behind him)
    'archer': [{'name': 'idle', 'lower': 'Idle_Loop', 'add': 'Idle_Loop', 'fps': 24},
               {'name': 'run', 'lower': 'Jog_Fwd_Loop', 'add': 'Jog_Fwd_Loop', 'gain': 0.5, 'fps': 40}],
    'thrower': [{'name': 'idle', 'lower': 'Idle_Loop', 'add': 'Idle_Loop', 'fps': 24},      # (upright, as his throw starts: the sword stance tips his javelin at the sky)
                {'name': 'run', 'lower': 'Jog_Fwd_Loop', 'add': 'Jog_Fwd_Loop', 'gain': 0.5, 'fps': 30}],
    'elf_archer': [{'name': 'idle', 'lower': 'Idle_Loop', 'add': 'Idle_Loop', 'fps': 24},
                   {'name': 'run', 'lower': 'Jog_Fwd_Loop', 'add': 'Jog_Fwd_Loop', 'gain': 0.5, 'fps': 46}],
    'guard': [{'name': 'idle', 'lower': 'Sword_Idle', 'add': 'Sword_Idle', 'fps': 24},
              {'name': 'run', 'lower': 'Jog_Fwd_Loop', 'add': 'Jog_Fwd_Loop', 'gain': 0.6, 'fps': 30},
              {'name': 'atk1', 'full': 'Sword_Attack', 'range': (2, 27)},
              {'name': 'atk2', 'full': 'Sword_Attack_Standing', 'range': (2, 27)}],
    'ogre': [{'name': 'idle', 'lower': 'Sword_Idle', 'add': 'Sword_Idle', 'fps': 20},
             {'name': 'run', 'lower': 'Jog_Fwd_Loop', 'add': 'Jog_Fwd_Loop', 'gain': 0.6, 'fps': 24},
             {'name': 'atk1', 'full': 'Sword_Attack', 'range': (2, 27)},
             {'name': 'atk2', 'full': 'Sword_Attack_Standing', 'range': (2, 27)}],
    'warden': [{'name': 'idle', 'lower': 'Sword_Idle', 'add': 'Sword_Idle', 'fps': 24},
               {'name': 'run', 'lower': 'Sprint_Loop', 'add': 'Sprint_Loop', 'gain': 0.5, 'fps': 34},
               {'name': 'atk1', 'full': 'Sword_Attack', 'range': (2, 27)},
               {'name': 'atk2', 'full': 'Sword_Attack_Standing', 'range': (2, 27)}],
}
ANIM = next((a.split('=', 1)[1] for a in argv if a.startswith('--anim=')), None)
if UNIT not in ANIMS: ANIM = None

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
elif UNIT == 'brute':
    SCALE = ORC_HEIGHT / max((ob.matrix_world @ v.co).z for v in me.vertices)       # to the tips of his horns
elif UNIT == 'elf':
    SCALE = ELF_HEIGHT / max((ob.matrix_world @ v.co).z for v in me.vertices)       # to the top of his hair
elif UNIT == 'guard':
    SCALE = GUARD_HEIGHT / max((ob.matrix_world @ v.co).z for v in me.vertices)     # to the top of his kettle helm
elif UNIT == 'ogre':
    SCALE = OGRE_HEIGHT / max((ob.matrix_world @ v.co).z for v in me.vertices)      # towering ogre height
elif UNIT == 'warden':
    SCALE = WARDEN_HEIGHT / max((ob.matrix_world @ v.co).z for v in me.vertices)    # to the tip of his pointed helm
elif UNIT == 'thrower':
    SCALE = T_HEAD_Y / (arm.matrix_world @ arm.data.bones['Head'].head_local).z
elif UNIT == 'elf_archer':
    SCALE = ELF_HEAD_Y / (arm.matrix_world @ arm.data.bones['Head'].head_local).z   # the blade-dancer's build
else:
    # The same build as the farmer, by the height of the head bone (his feather stands higher than a hat).
    SCALE = FARMER_HEAD_Y / (arm.matrix_world @ arm.data.bones['mixamorig:Head'].head_local).z
print('scale', round(SCALE, 4))

def g2b(v):
    """Game space (scaled) to Blender world space (source metres)."""
    return Vector((-v[2], -v[0], v[1])) / SCALE

# ---------------------------------------------------------------- texture, colour per vertex
# (his paint: the picture his material's colour comes from. The downloads do not all name it alike.)
img = next(n.inputs['Base Color'].links[0].from_node.image for n in me.materials[0].node_tree.nodes if n.type == 'BSDF_PRINCIPLED')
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
def is_red(c):
    mx = c.max(-1); mn = c.min(-1)
    return (c[..., 0] > c[..., 1] * 1.6) & (c[..., 0] > c[..., 2] * 1.4) & ((mx - mn) / np.maximum(mx, 1e-4) > 0.45) & (mx > 0.08)
v_blue = is_blue(vcol); v_skin = is_skin(vcol)
# What takes the side's colour: the humans came painted in blue cloth, the orc in red
# (his shoulder plate, headband and loincloth). TEAM is the colour each was painted in.
def is_green(c):
    mx = c.max(-1); mn = c.min(-1)
    return (c[..., 1] > c[..., 0] * 1.12) & (c[..., 1] > c[..., 2] * 1.05) & ((mx - mn) / np.maximum(mx, 1e-4) > 0.18) & (mx > 0.08)
def is_scarlet(c):      # the spear-thrower's red, and not the red-brown leather of his quiver, which is_red takes too
    mx = c.max(-1); mn = c.min(-1)
    return (c[..., 0] > c[..., 1] * 2.4) & (c[..., 0] > c[..., 2] * 2.0) & ((mx - mn) / np.maximum(mx, 1e-4) > 0.55) & (mx > 0.10)
is_cloth = {'brute': is_red, 'thrower': is_scarlet, 'ogre': is_scarlet, 'elf': is_green, 'elf_archer': is_green, 'warden': is_green}.get(UNIT, is_blue)
TEAM = {'brute': (1.00, 0.27, 0.22), 'thrower': (1.00, 0.27, 0.22), 'ogre': (1.00, 0.27, 0.22), 'elf': (0.10, 0.95, 0.60), 'elf_archer': (0.10, 0.95, 0.60), 'warden': (0.10, 0.95, 0.60)}.get(UNIT, (0.22, 0.48, 1.00))       # TeamColors.Body[1], [2], [0]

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
    if UNIT == 'thrower': face = [int(i) for i in range(len(co2)) if 1.32 < co2[i][2] < 1.56 and co2[i][1] < -0.08 and abs(co2[i][0]) < 0.12]
    elif UNIT == 'elf_archer': face = [int(i) for i in range(len(co2)) if 1.47 < co2[i][2] < 1.67 and co2[i][1] < -0.08 and abs(co2[i][0]) < 0.10]
    elif UNIT == 'elf': face = [int(i) for i in range(len(co2)) if 1.40 < co2[i][2] < 1.60 and co2[i][1] < -0.07 and abs(co2[i][0]) < 0.10]
    elif UNIT == 'brute': face = [int(i) for i in range(len(co2)) if 1.27 < co2[i][2] < 1.52 and co2[i][1] < -0.07 and abs(co2[i][0]) < 0.17]
    elif UNIT == 'guard': face = [int(i) for i in range(len(co2)) if 1.32 < co2[i][2] < 1.58 and co2[i][1] < -0.07 and abs(co2[i][0]) < 0.12]
    elif UNIT == 'ogre': face = [int(i) for i in range(len(co2)) if 1.34 < co2[i][2] < 1.65 and co2[i][1] < -0.08 and abs(co2[i][0]) < 0.20]
    elif UNIT == 'warden': face = [int(i) for i in range(len(co2)) if 1.32 < co2[i][2] < 1.62 and co2[i][1] < -0.07 and abs(co2[i][0]) < 0.11]
    else: face = [int(i) for i in range(len(co2)) if co2[i][2] > 1.33 and co2[i][2] < 1.58 and co2[i][1] < -0.02 and abs(co2[i][0]) < 0.14 and not fork[i]]
    keep.add(list(range(len(co2))), 1.0, 'REPLACE')
    keep.add(face, 0.45, 'REPLACE')
    if UNIT == 'farmer':
        tines = [int(i) for i in fork_ids if s_along[i] >= 1.18]
        keep.add([int(i) for i in fork_ids], 0.35, 'REPLACE')
        keep.add(tines, 0.2, 'REPLACE')
    else:           # the hands are bent into fists further down: they need their corners
        hg = {ob.vertex_groups[rig('LeftHand')].index, ob.vertex_groups[rig('RightHand')].index}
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
            elif canon(n) in BONE_OF:
                w[BONE_OF[canon(n)]] += g.weight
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
def pb(n): return arm.pose.bones[rig(n)]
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
    # ------------------------------------------------------------ the archer: at full draw; the orc: axe in both fists
    # The archer comes with open hands in a T and no bow (the orc the same, and no axe). The hands are closed into fists first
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
        gi_ = ob.vertex_groups[rig(side_ + 'Hand')].index
        ids_ = [v.index for v in me.vertices if v.groups and max(v.groups, key=lambda g: g.weight).group == gi_]
        pts_ = np.array([(Wm @ me.vertices[i].co)[:] for i in ids_])
        ev_, evec_ = np.linalg.eigh(np.cov((pts_ - pts_.mean(0)).T))
        n_ = Vector(evec_[:, 0]).normalized()
        if abs(n_.z) > 0.5:
            if n_.z > 0: n_ = -n_                       # in the T the palms face the ground
        elif n_.x * (wrist_.x - HIPS0.x) > 0: n_ = -n_  # with the arms hanging (an A) they face the body
        f_ = Vector(pts_.mean(0)) - wrist_; f_ = (f_ - n_ * f_.dot(n_)).normalized()
        along_ = np.array([(Vector(p_) - wrist_).dot(f_) for p_ in pts_])
        length_ = float(along_.max()); knuckle_ = 0.36 * length_
        axis_ = f_.cross(n_).normalized()               # turning about this bends the fingers toward the palm
        pivot_ = wrist_ + f_ * knuckle_ + n_ * 0.012
        for i, u_ in zip(ids_, along_):
            if u_ <= knuckle_: continue
            ang_ = (B_CURL if UNIT == 'brute' else CURL) * min((u_ - knuckle_) / max(length_ - knuckle_, 1e-6) * 2.4, 1.0)
            p_ = Wm @ me.vertices[i].co
            me.vertices[i].co = Wi @ (pivot_ + Quaternion(axis_, ang_) @ (p_ - pivot_))
        hands[side_] = dict(bone=hb_, rest=rest_, wrist=wrist_, n=n_, f=f_, grip=wrist_ + f_ * (knuckle_ + 0.012) + n_ * 0.022)
        print('%s hand: %d corners, %.3f long, flat of the hand %s' % (side_, len(ids_), length_, [round(x, 2) for x in n_]))

    if BOWMAN:
        for b_ in ('Spine', 'Spine1', 'Spine2'): world_rot(pb(b_), Quaternion(UP, -A_TWIST / 3))
        world_rot(pb('Neck'), Quaternion(UP, A_TWIST * 0.5))
        world_rot(pb('Head'), Quaternion(UP, A_TWIST * 0.5))            # and he looks down the arrow
        world_rot(pb('LeftShoulder'), Quaternion(UP, -A_CLAV))
    elif UNIT == 'thrower':
        for b_ in ('Spine', 'Spine1', 'Spine2'): world_rot(pb(b_), Quaternion(UP, -T_TWIST / 3))
        world_rot(pb('Neck'), Quaternion(UP, T_TWIST * 0.45))
        world_rot(pb('Head'), Quaternion(UP, T_TWIST * 0.45))           # and he looks where he will throw
    elif UNIT in ('elf', 'guard'):
        for b_ in ('Spine', 'Spine2'): world_rot(pb(b_), Quaternion(UP, -E_TWIST / 2))
        world_rot(pb('Neck'), Quaternion(UP, E_TWIST * 0.8))
    else:
        ACROSS = Vector((1, 0, 0))                                      # about this (Blender's x) he bends forward
        for b_ in ('Spine', 'Spine2'):
            world_rot(pb(b_), Quaternion(UP, -B_TWIST / 2)); world_rot(pb(b_), Quaternion(ACROSS, B_HUNCH / 2))
        world_rot(pb('Neck'), Quaternion(ACROSS, -B_HUNCH * 0.8))       # and keeps his eyes on the enemy
        world_rot(pb('Neck'), Quaternion(UP, B_TWIST * 0.8))
        world_rot(pb('LeftShoulder'), Quaternion(UP, -B_CLAV))

    def hold(side_, grip_game, palm_game, pole_game, fingers_game=(1, 0, 0)):
        """Put a fist's grip at a place, knuckles forward (or the way given), palm facing the way given."""
        h_ = hands[side_]
        F = g2b(Vector(fingers_game)).normalized(); N = g2b(Vector(palm_game)).normalized()
        turn = Matrix((F, N, F.cross(N))).transposed() @ Matrix((h_['f'], h_['n'], h_['f'].cross(h_['n'])))
        wrist_to = gpoint(grip_game) - turn @ (h_['grip'] - h_['wrist'])
        reach(pb(side_ + 'Arm'), pb(side_ + 'ForeArm'), h_['bone'], wrist_to, Vector(pole_game), side_.lower())
        set_world_rot(h_['bone'], turn @ h_['rest'].to_3x3())
        now = (arm.matrix_world @ h_['bone'].matrix) @ (h_['rest'].inverted() @ h_['grip'])
        got = Vector((-(now.y - HIPS0.y), now.z, -(now.x - HIPS0.x))) * SCALE
        print('  %s grip at %s, wanted %s, off by %.3f' % (side_.lower(), [round(x, 3) for x in got], [round(x, 3) for x in grip_game], (got - Vector(grip_game)).length))
    if BOWMAN:
        BOW_GRIP = Vector((NOCK.x + GRIP_AHEAD, NOCK.y, BOW_Z))
        hold('Left', BOW_GRIP, (0, 0, 1), (-0.2, -1.0, -0.5))            # palm to the bow from his left, elbow down and out
        hold('Right', NOCK, (0, 0, -1), (-1.0, 0.35, 0.8))               # palm to his neck, elbow high and behind
    elif UNIT == 'thrower':
        # The javelin lies across his right palm, palm up beside his head, fingers toward it; elbow out and down.
        n_ = Vector((0, 1, 0)); n_ = (n_ - T_DIR * n_.dot(T_DIR)).normalized()
        f_ = n_.cross(T_DIR).normalized()
        if f_.z > 0: f_ = -f_
        hold('Right', T_GRIP, n_, (-0.3, -0.7, 1.0), f_)
        hold('Left', T_LEFT, (0, -1, 0), (-0.2, -1.0, -0.5))             # the left fist out in front, knuckles forward
    elif UNIT == 'elf':
        for side_ in ('Right', 'Left'):
            f_, n_, _ = e_frame(side_)
            hold(side_, E_GRIP[side_], n_, (-0.3, -1.0, 0.5 if side_ == 'Right' else -0.5), f_)       # elbows down and out
    elif UNIT == 'guard':
        f_, n_, _ = e_frame('Right')
        hold('Right', G_SWORD_GRIP, n_, (-0.3, -1.0, 0.5), f_)
        hold('Left', G_SHIELD_GRIP, (0, 0, 1), (-0.2, -1.0, -0.5), (1, 0, 0))
    else:
        # A fist closes round whatever lies across the palm, so the haft fixes the hand but
        # for its turn about the haft: the palm faces the way asked for, as near as the haft allows.
        def round_haft(palm_hint, fingers_hint):
            n_ = Vector(palm_hint); n_ = (n_ - AXE_DIR * n_.dot(AXE_DIR)).normalized()
            f_ = n_.cross(AXE_DIR).normalized()
            if f_.dot(Vector(fingers_hint)) < 0: f_ = -f_
            return n_, f_
        rear_ = OGRE_REAR if UNIT == 'ogre' else W_REAR if UNIT == 'warden' else AXE_REAR
        front_ = OGRE_FRONT if UNIT == 'ogre' else W_FRONT if UNIT == 'warden' else AXE_FRONT
        AXE_LEFT = rear_ + AXE_DIR * front_
        n_, f_ = round_haft((0, 0, -1), (0.4, -1, 0))                    # right fist: over the haft from his right, palm inward
        hold('Right', rear_, n_, (-1.0, 0.3, 0.9), f_)                   # elbow behind and out
        n_, f_ = round_haft((0, 1, 0), (0, 0, 1))                        # left fist: under the haft, palm up, fingers across it
        hold('Left', AXE_LEFT, n_, (-0.3, -1.0, -0.6), f_)               # elbow down and out

sc.frame_set(0)
bpy.context.view_layer.update()

if STAGE == 'pose':
    if UNIT == 'brute':         # a plain rod where the haft will be, to see the fists on it
        a_, b_ = gpoint(AXE_REAR - AXE_DIR * AXE_BUTT), gpoint(AXE_REAR + AXE_DIR * AXE_TOP)
        bpy.ops.mesh.primitive_cylinder_add(vertices=8, radius=0.021 / SCALE, depth=(b_ - a_).length, location=(a_ + b_) / 2)
        bpy.context.object.rotation_euler = (b_ - a_).to_track_quat('Z', 'Y').to_euler()
    if UNIT == 'thrower':       # and where the javelin will be
        a_, b_ = gpoint(T_GRIP - T_DIR * T_BEHIND), gpoint(T_GRIP + T_DIR * (T_LEN - T_BEHIND))
        bpy.ops.mesh.primitive_cylinder_add(vertices=8, radius=0.016 / SCALE, depth=(b_ - a_).length, location=(a_ + b_) / 2)
        bpy.context.object.rotation_euler = (b_ - a_).to_track_quat('Z', 'Y').to_euler()
    if UNIT == 'elf':           # and where the swords will be
        for side_ in ('Right', 'Left'):
            a_, b_ = gpoint(E_GRIP[side_] - e_frame(side_)[2] * 0.09), gpoint(E_GRIP[side_] + e_frame(side_)[2] * (0.09 + E_BLADE))
            bpy.ops.mesh.primitive_cylinder_add(vertices=8, radius=0.012 / SCALE, depth=(b_ - a_).length, location=(a_ + b_) / 2)
            bpy.context.object.rotation_euler = (b_ - a_).to_track_quat('Z', 'Y').to_euler()
    render_views('pose', [gpoint(BOW_GRIP), gpoint(NOCK)] if BOWMAN else [gpoint(AXE_REAR), gpoint(AXE_LEFT)] if UNIT == 'brute' else [gpoint(E_GRIP['Right']), gpoint(E_GRIP['Left'])] if UNIT == 'elf' else [gpoint(T_GRIP), gpoint(T_LEFT)] if UNIT == 'thrower' else None)
    sys.exit(0)

# ================================================================ out of Blender, into the game
# Game space: x forward, y up, z to his right, feet on the ground, 1.5 m to the top of the hat.
dg = bpy.context.evaluated_depsgraph_get()
evo = ob.evaluated_get(dg); em = evo.to_mesh()
MW = ob.matrix_world
hips = head(pb('Hips'))
def to_game(p): return ((-(p.y - hips.y)) * SCALE, p.z * SCALE, (-(p.x - hips.x)) * SCALE)
P = np.array([to_game(MW @ v.co) for v in em.vertices], dtype=np.float64)
FLOOR = P[:, 1].min()
P[:, 1] -= FLOOR
# With real animation every corner keeps the bones that move it (four at most), as the skin had them.
BONES = [b.name for b in arm.data.bones]; BIDX = {n: i for i, n in enumerate(BONES)}
SK = None
if ANIM:
    gn_ = {g.index: g.name for g in ob.vertex_groups}; SK = []
    for v in em.vertices:
        ws = sorted(((g.weight, BIDX[gn_[g.group]]) for g in v.groups if gn_[g.group] in BIDX and g.weight > 0), reverse=True)[:4]
        tot = sum(w_ for w_, _ in ws)
        assert tot > 0, 'a corner no bone moves'
        SK.append(tuple((b_, w_ / tot) for w_, b_ in ws) + ((0, 0.0),) * (4 - len(ws)))
WEAPON_BONE = {7: 'LeftHand', 8: 'RightHand'} if BOWMAN else {7: 'RightHand', 8: 'RightHand'} if UNIT == 'thrower' else {7: 'RightHand', 8: 'LeftHand'}
MADE_SKIN = None        # set while something is made that goes with other bones than a hand's (the javelins in the quiver)      # what a made weapon is held in
# The stance. Every soldier model stands with its right (z+) foot behind the left, and
# the run in view/shaders/soldier.gdshader undoes exactly that before it swings the legs
# ("VERTEX.x += side_sign * 0.09 * legs_only"). So he is given the same lean of the legs
# here, by the same bands: change one and change the other.
def smoothstep(a, b, x):
    t = np.clip((x - a) / (b - a), 0, 1); return t * t * (3 - 2 * t)
legs_only = (1 - smoothstep(LEG_LO, LEG_HI, P[:, 1])) * (1 - smoothstep(0.27, 0.31, P[:, 0]))
if not ANIM:        # (a unit with real animation has its legs moved by its bones: it stands as it was rigged)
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
cloth = is_cloth(full)
team = lin(np.array(TEAM))                          # the side's colour he was painted in
shade = np.clip((lin(full) @ team) / (team @ team), 0, 1)
grey = enc(shade)
own = full
if GRADE:
    grey = 1 - (1 - np.clip(grey, 0, 1)) ** GRADE['cloth']
    v_ = full.max(-1); s_ = (v_ - full.min(-1)) / np.maximum(v_, 1e-4)
    v2 = 1 - (1 - np.clip(v_, 0, 1)) ** GRADE['lift']
    more = np.minimum(1 + GRADE['sat'] * np.clip((s_ - 0.10) / 0.20, 0, 1) ** 2 * (3 - 2 * np.clip((s_ - 0.10) / 0.20, 0, 1)), 1 / np.maximum(s_, 1e-4))
    own = (v2 / np.maximum(v_, 1e-4))[..., None] * (v_[..., None] - (v_[..., None] - full) * more[..., None])
    if 'ungrey' in GRADE:
        plain = (1 - np.clip((s_ - 0.12) / 0.08, 0, 1)) * np.clip((v_ - 0.20) / 0.10, 0, 1) * (1 - np.clip((v_ - 0.70) / 0.10, 0, 1))
        own = own * (1 + plain[..., None] * (np.array(GRADE['ungrey']) - 1))
    own = np.clip(own, 0, 1).astype(np.float32)
if SKIN_LIKE:
    kv = own.max(-1); kd = kv - own.min(-1); ks = kd / np.maximum(kv, 1e-4); kq = np.maximum(kd, 1e-6)
    kh = np.where(kv == own[..., 0], ((own[..., 1] - own[..., 2]) / kq) % 6,
         np.where(kv == own[..., 1], (own[..., 2] - own[..., 0]) / kq + 2, (own[..., 0] - own[..., 1]) / kq + 4)) / 6
    green = ~cloth & (own[..., 1] > own[..., 0] * 1.08) & (own[..., 1] > own[..., 2] * 1.15) & (ks > 0.2) & (kv > 0.15)
    mh, ms, mv = np.median(kh[green]), np.median(ks[green]), np.median(kv[green])
    # How much of a pixel is his skin: its hue near the middle of his green, and some colour in it.
    km = (1 - smoothstep(0.08, 0.14, np.abs((kh - mh + 0.5) % 1 - 0.5))) * smoothstep(0.10, 0.22, ks)
    kh = (kh + km * (SKIN_LIKE[0] - mh)) % 1
    ks = np.clip(ks * (1 + km * (SKIN_LIKE[1] / ms - 1)), 0, 1)
    kv = np.clip(kv * (1 + km * (SKIN_LIKE[2] / mv - 1)), 0, 1)
    ki = np.floor(kh * 6).astype(int) % 6; kf = kh * 6 - np.floor(kh * 6)
    k0 = kv * (1 - ks); k1 = kv * (1 - ks * kf); k2 = kv * (1 - ks * (1 - kf))
    own = np.stack([np.choose(ki, [kv, k1, k0, k0, k2, kv]), np.choose(ki, [k2, kv, kv, k1, k0, k0]), np.choose(ki, [k0, k0, k2, kv, kv, k1])], -1).astype(np.float32)
    print('skin: hue %.3f, saturation %.2f, brightness %.2f moved to %.3f, %.2f, %.2f' % ((mh, ms, mv) + SKIN_LIKE))
rgb = np.where(cloth[..., None], grey[..., None], own)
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
if UNIT in ('archer', 'brute', 'elf', 'elf_archer', 'thrower', 'guard', 'ogre', 'warden'):
    # The bow, string and arrow (the orc's axe, the elf's swords) are made further down and have no paint of
    # their own: each gets a small square of one colour in a gap of the picture, and all its
    # corners point at the middle of it. (rgb as stored, alpha 1 natural, 0 the side's cloth.)
    wanted = {'wood': (0.40, 0.24, 0.12, 1.0), 'string': (0.86, 0.83, 0.74, 1.0), 'shaft': (0.30, 0.22, 0.14, 1.0),
              'iron': (0.47, 0.48, 0.50, 1.0), 'fletch': (0.86, 0.86, 0.86, 0.0)}
    if UNIT == 'thrower':    # (the band is cloth: it takes the side's colour)
        wanted = {'wood': (0.36, 0.24, 0.14, 1.0), 'iron': (0.47, 0.48, 0.50, 1.0), 'band': (0.85, 0.85, 0.85, 0.0)}
    if UNIT in ('elf', 'warden'):
        wanted = {'steel': (0.68, 0.70, 0.73, 1.0), 'hilt': (0.22, 0.15, 0.10, 1.0), 'gold': (0.74, 0.56, 0.24, 1.0)}
    if UNIT == 'guard':
        wanted = {'steel': (0.64, 0.66, 0.69, 1.0), 'hilt': (0.22, 0.15, 0.10, 1.0), 'gold': (0.72, 0.54, 0.22, 1.0),
                  'shield': (0.86, 0.86, 0.86, 0.0), 'wood': (0.32, 0.22, 0.14, 1.0)}
    if UNIT in ('brute', 'ogre'):      # iron is a mid grey: the game's looks make such a grey shine (look_iron)
        wanted = {'wood': (0.34, 0.21, 0.12, 1.0), 'iron': (0.47, 0.48, 0.50, 1.0), 'black': (0.17, 0.17, 0.19, 1.0), 'wrap': (0.30, 0.21, 0.15, 1.0)}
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
    assert len(SWATCH) == len(wanted), 'no room in the picture for the weapon\'s colours'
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
verts = {}; out_pos = []; out_nrm = []; out_uv = []; out_col = []; out_idx = []; out_skin = []
def emit(p_, n_, uv_, nat, bone, pull=0.0, skin=None):
    """One stored corner. Its colour is not a colour: red is the natural mask, green the
    ragdoll piece, blue how far it goes with the string hand (the middle of a bowstring: 1)."""
    key = (tuple(np.round(p_, 5)), tuple(np.round(n_, 3)), tuple(np.round(uv_, 5)), bone, pull)
    i = verts.get(key)
    if i is None:
        i = len(out_pos); verts[key] = i
        out_pos.append(p_); out_nrm.append(n_); out_uv.append((uv_[0], 1.0 - uv_[1])); out_col.append((nat, (bone * 16 + 8) / 255.0, pull, 1.0))
        if ANIM:        # a made weapon goes with the hand that holds it, all of it
            out_skin.append(skin if skin is not None else MADE_SKIN if MADE_SKIN is not None else ((BIDX[rig(WEAPON_BONE[bone])], 1.0),) + ((0, 0.0),) * 3)
    return i
for f in range(len(tri)):
    for k in range(3):
        out_idx.append(emit(P[tri[f, k]], N[f, k], UVc[f, k], natural_at(UVc[f, k]), int(fb[f]), skin=SK[tri[f, k]] if ANIM else None))
if True:       # how many stored corners each cause of doubling accounts for: what a soldier costs to draw
    kp = set(); ku = set(); kn = set(); kb = set()
    for f in range(len(tri)):
        for k in range(3):
            w_ = int(wt[f, k]); kp.add(w_); ku.add((w_, tuple(np.round(UVc[f, k], 5)))); kn.add((w_, tuple(np.round(N[f, k], 3)))); kb.add((w_, int(fb[f])))
    print('corners: places %d, by picture seam %d, by hard edge %d, by piece %d, all %d' % (len(kp), len(ku), len(kn), len(kb), len(out_pos)))
caps = 0
Wpos = {}; Wuv = {}; Wsk = {}
for f in range(len(tri)):
    for k in range(3):
        Wpos[wt[f, k]] = P[tri[f, k]]; Wuv.setdefault((wt[f, k], int(fb[f])), UVc[f, k]); Wsk[wt[f, k]] = SK[tri[f, k]] if ANIM else None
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
        c_ = emit(mid, -nrm, uv0, nat, bone, skin=Wsk[loop[0]])
        ring = [emit(Wpos[w_], -nrm, Wuv[(w_, bone)], natural_at(Wuv[(w_, bone)]), bone, skin=Wsk[w_]) for w_ in loop]
        for i in range(len(loop)):
            a_, b_ = ring[i], ring[(i + 1) % len(loop)]
            out_idx.extend((c_, b_, a_)); out_idx.extend((c_, a_, b_)); caps += 2
made = 0
if UNIT in ('archer', 'brute', 'elf', 'elf_archer', 'thrower', 'guard', 'ogre', 'warden'):
    # ------------------------------------------------------------ the archer's bow, string and arrow; the orc's axe
    # Made here, in the finished model's own space, to the numbers the hands were posed to:
    # the bow is piece 7 with its string, the arrow on the string piece 8. The shader
    # looses and nocks the arrow and straightens the string by piece and by the blue of
    # the string's corners. The axe is piece 7, all of it.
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
    def flat(pts, out_, colour, piece=7):
        """A flat face (a fan round its first corner), turned to face the way given."""
        global made
        uv_ = SWATCH[colour]; nat = natural_at(uv_)
        n_ = np.cross(pts[1] - pts[0], pts[2] - pts[0]); n_ /= np.linalg.norm(n_)
        if n_ @ out_ < 0: n_ = -n_; pts = pts[::-1]
        ids = [emit(p_, n_, uv_, nat, piece) for p_ in pts]
        for k in range(1, len(ids) - 1): out_idx.extend((ids[0], ids[k], ids[k + 1])); made += 1
    if BOWMAN:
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
    elif UNIT == 'thrower':
        # His javelins, each the length and build of the one the game throws: a shaft, an
        # iron head and a band of his side's colour behind it. One in his fist (piece 8),
        # and three standing out of the quiver on his back, which go with his back.
        def javelin(butt, way, length, piece, sides):
            butt = np.array(butt, dtype=float); way = np.array(way, dtype=float); way /= np.linalg.norm(way)
            neck = length - 0.20
            tube([butt, butt + way * neck], [0.015, 0.015], sides, piece, 'wood')
            tube([butt + way * (neck - 0.10), butt + way * (neck - 0.02)], [0.021, 0.021], sides, piece, 'band')
            tube([butt + way * neck, butt + way * (neck + 0.035), butt + way * length], [0.015, 0.046, 0.001], 4, piece, 'iron')
        javelin(T_GRIP - T_DIR * T_BEHIND, T_DIR, T_LEN, 8, 4 if FAR else 6)
        # The quiver is found on him: the red-brown leather behind his back. Its long way is its axis, its upper end its mouth.
        # (Its colour is read from the picture just made, which is the light copy's own when this is the light copy.)
        uv_e = em.uv_layers[0].data; qc = np.zeros((nv, 4)); qn = np.zeros(nv)
        for l in em.loops:
            u_, v_ = uv_e[l.index].uv
            qc[l.vertex_index] += rgba[min(TEX - 1, max(0, int(v_ * TEX))), min(TEX - 1, max(0, int(u_ * TEX)))]; qn[l.vertex_index] += 1
        qc /= np.maximum(qn, 1)[:, None]
        leather = (qc[:, 0] > qc[:, 1] * 1.35) & (qc[:, 0] > 0.22) & (qc[:, 0] < 0.70) & (qc[:, 1] < 0.42) & (qc[:, 3] > 0.5)
        behind = np.array([(MW @ v.co).y for v in me.vertices]) > 0.11          # (as he was rigged: his back is at about 0.17)
        quiver = np.nonzero(leather & behind & (P[:, 1] > 0.55))[0]
        assert len(quiver) >= 4, 'no quiver found on his back'      # (the light copy keeps a dozen of its corners)
        pts = P[quiver]; ev_, evec_ = np.linalg.eigh(np.cov((pts - pts.mean(0)).T)); axis = evec_[:, 2] * (1 if evec_[1, 2] > 0 else -1)
        along = (pts - pts.mean(0)) @ axis; top = pts[along > np.percentile(along, 92)].mean(0)
        side1 = np.cross(axis, [1.0, 0.0, 0.0]); side1 /= np.linalg.norm(side1); side2 = np.cross(axis, side1)
        MADE_SKIN = SK[int(quiver[np.argmax(along)])] if ANIM else None
        for a_, b_, more in ((0.030, 0.012, 0.04), (-0.030, 0.008, 0.0), (0.0, -0.026, 0.08)) if not FAR else ((0.0, 0.0, 0.05),):
            javelin(top - axis * 0.20 + side1 * a_ + side2 * b_, axis, 0.56 + more, 1, 4)
        MADE_SKIN = None
        print('javelins: %d triangles; quiver of %d corners, mouth at %s' % (made, len(quiver), np.round(top, 3)))
    elif UNIT == 'elf':
        # His swords: a hilt through each fist with a pommel and a short guard, and a slender
        # single-edged blade that curves back toward its point. b runs up the blade, e from
        # its back to its edge (away from him), t across it.
        for side_, piece in (('Right', 7), ('Left', 8)):
            f_, n_, b_ = e_frame(side_)
            G = np.array(E_GRIP[side_]); b = np.array(b_); e = np.array(f_) - b * (np.array(f_) @ b); e /= np.linalg.norm(e); t = np.cross(b, e)
            tube([G - b * 0.085, G + b * 0.08], [0.013, 0.013], 4, piece, 'hilt')
            if not FAR:
                tube([G - b * 0.105, G - b * 0.08], [0.019, 0.019], 4, piece, 'gold')
                tube([G + b * 0.085 - e * 0.05, G + b * 0.085 + e * 0.05], [0.012, 0.012], 4, piece, 'gold')
            rows = []
            for u in ((0.0, 0.5, 0.85, 1.0) if FAR else (0.0, 0.22, 0.45, 0.66, 0.84, 0.95, 1.0)):
                c_ = G + b * (0.09 + E_BLADE * u) - e * 0.075 * u * u          # the curve
                w_ = 0.052 * (1 - 0.2 * u) * (1.0 if u < 0.8 else max((1 - u) / 0.2, 0.06))
                h_ = 0.007 * (1 - 0.75 * u)
                rows.append((c_ - e * w_ / 2, c_ + e * w_ / 2, h_))
            for (s0, g0, h0), (s1, g1, h1) in zip(rows[:-1], rows[1:]):
                flat([s0 + t * h0, s1 + t * h1, g1, g0], t + e * 0.2, 'steel', piece)
                flat([s0 - t * h0, s1 - t * h1, g1, g0], -t + e * 0.2, 'steel', piece)
                flat([s0 + t * h0, s0 - t * h0, s1 - t * h1, s1 + t * h1], -e, 'steel', piece)
            flat([rows[0][0] + t * rows[0][2], rows[0][0] - t * rows[0][2], rows[0][1]], -b, 'steel', piece)
        print('swords: %d triangles' % made)
    elif UNIT == 'guard':
        # Right hand (piece 7): straight medieval arming sword (hilt, pommel, crossguard, double-edged blade).
        f_, n_, b_ = e_frame('Right')
        G = np.array(G_SWORD_GRIP); b = np.array(b_); e = np.array(f_) - b * (np.array(f_) @ b); e /= np.linalg.norm(e); t = np.cross(b, e)
        tube([G - b * 0.09, G + b * 0.08], [0.015, 0.015], 4, 7, 'hilt')
        if not FAR:
            tube([G - b * 0.115, G - b * 0.085], [0.022, 0.022], 6, 7, 'gold')
        tube([G + b * 0.085 - e * 0.085, G + b * 0.085 + e * 0.085], [0.013, 0.013], 4, 7, 'steel')
        rows = []
        for u in ((0.0, 0.6, 0.88, 1.0) if FAR else (0.0, 0.25, 0.55, 0.82, 0.94, 1.0)):
            c_ = G + b * (0.095 + G_BLADE * u)
            w_ = 0.056 * (1.0 - 0.25 * u) * (1.0 if u < 0.82 else max((1.0 - u) / 0.18, 0.04))
            h_ = 0.009 * (1.0 - 0.7 * u)
            rows.append((c_, w_ / 2, h_))
        for (c0, w0, h0), (c1, w1, h1) in zip(rows[:-1], rows[1:]):
            flat([c0 + t * h0, c1 + t * h1, c1 + e * w1, c0 + e * w0], t + e * 0.4, 'steel', 7)
            flat([c0 + t * h0, c0 - e * w0, c1 - e * w1, c1 + t * h1], t - e * 0.4, 'steel', 7)
            flat([c0 - t * h0, c0 + e * w0, c1 + e * w1, c1 - t * h1], -t + e * 0.4, 'steel', 7)
            flat([c0 - t * h0, c1 - t * h1, c1 - e * w1, c0 - e * w0], -t - e * 0.4, 'steel', 7)
        # Left hand (piece 8): medieval heater shield mounted on the outer side of the left fist,
        # angled slightly forward and outward. Face takes the team's colour with a steel boss/rim.
        S = np.array(G_SHIELD_GRIP) + np.array([0.04, 0.02, -0.06])
        sn = np.array([0.55, 0.0, -0.835]); sn /= np.linalg.norm(sn)
        su = np.array([0.0, 1.0, 0.0])
        sr = np.cross(su, sn); sr /= np.linalg.norm(sr)
        outline = [(-0.19, 0.26), (0.19, 0.26), (0.20, 0.06), (0.14, -0.14), (0.0, -0.32), (-0.14, -0.14), (-0.20, 0.06)]
        thick = 0.024
        front = [S + sr * rx + su * ry + sn * (thick * 0.5) for rx, ry in outline]
        back  = [S + sr * rx + su * ry - sn * (thick * 0.5) for rx, ry in outline]
        flat(front, sn, 'shield', 8)
        flat(list(reversed(back)), -sn, 'wood', 8)
        for k in range(len(outline)):
            kn = (k + 1) % len(outline)
            edge_n = np.cross(front[kn] - front[k], sn)
            if np.linalg.norm(edge_n) > 1e-6: edge_n /= np.linalg.norm(edge_n)
            flat([front[k], back[k], back[kn], front[kn]], edge_n, 'steel', 8)
        if not FAR:
            boss_r = 0.045
            bpts = [S + sr * (math.cos(a_) * boss_r) + su * (math.sin(a_) * boss_r) + sn * (thick * 0.5 + 0.002) for a_ in np.linspace(0, 2 * math.pi, 7)[:-1]]
            btop = S + sn * (thick * 0.5 + 0.028)
            for k in range(len(bpts)):
                kn = (k + 1) % len(bpts)
                flat([bpts[k], bpts[kn], btop], sn, 'steel', 8)
        print('sword & shield: %d triangles' % made)
    elif UNIT == 'ogre':
        # Massive iron-banded spiked war-club held in both fists (piece 7).
        R = np.array(OGRE_REAR); D = np.array(AXE_DIR)
        B = np.array((math.sin(AXE_ELEV) * math.cos(AXE_AZ), -math.cos(AXE_ELEV), math.sin(AXE_ELEV) * math.sin(AXE_AZ)))
        T = np.cross(D, B)
        def oat(a_, b_=0.0, t_=0.0): return R + D * a_ + B * b_ + T * t_
        SIDES = 6 if FAR else 8
        # Thick wooden shaft flaring into a massive club head.
        tube([oat(-OGRE_BUTT), oat(0.35), oat(0.65), oat(0.95), oat(OGRE_TOP)],
             [0.030, 0.032, 0.055, 0.095, 0.075], SIDES, 7, 'wood')
        # Leather wrap + iron bands around the heavy head.
        tube([oat(0.02), oat(0.38)], [0.036, 0.036], SIDES, 7, 'wrap')
        tube([oat(0.72), oat(0.80)], [0.072, 0.082], SIDES, 7, 'black')
        tube([oat(0.92), oat(1.02)], [0.098, 0.094], SIDES, 7, 'black')
        if not FAR:
            # Heavy iron spikes jutting out around the club head.
            for along, base_r in ((0.76, 0.074), (0.97, 0.092)):
                for k in range(6):
                    ang = k * math.pi / 3.0 + (0.5 if along > 0.85 else 0.0)
                    dir_ = B * math.cos(ang) + T * math.sin(ang)
                    p0 = oat(along) + dir_ * (base_r - 0.01)
                    p1 = oat(along) + dir_ * (base_r + 0.065)
                    tube([p0, p1], [0.018, 0.002], 4, 7, 'iron')
        print('war-club: %d triangles' % made)
    elif UNIT == 'warden':
        # Two-handed silver elven glaive (piece 7): slender dark-wood polearm with gold bands
        # and a long curved single-edged silver glaive blade.
        R = np.array(W_REAR); D = np.array(AXE_DIR)
        B = np.array((math.sin(AXE_ELEV) * math.cos(AXE_AZ), -math.cos(AXE_ELEV), math.sin(AXE_ELEV) * math.sin(AXE_AZ)))
        T = np.cross(D, B)
        def wat(a_, b_=0.0, t_=0.0): return R + D * a_ + B * b_ + T * t_
        SIDES = 4 if FAR else 6
        tube([wat(-W_BUTT), wat(W_TOP)], [0.014, 0.015], SIDES, 7, 'hilt')
        if not FAR:
            tube([wat(-W_BUTT - 0.02), wat(-W_BUTT + 0.03)], [0.018, 0.018], SIDES, 7, 'gold')
        tube([wat(W_TOP - 0.05), wat(W_TOP + 0.04)], [0.020, 0.022], SIDES, 7, 'gold')
        rows = []
        for u in ((0.0, 0.45, 0.82, 1.0) if FAR else (0.0, 0.22, 0.45, 0.68, 0.85, 0.95, 1.0)):
            c_ = wat(W_TOP + 0.03 + W_BLADE * u, -0.055 * u * u)
            w_ = 0.068 * (0.75 + 0.35 * math.sin(u * math.pi)) * (1.0 if u < 0.80 else max((1.0 - u) / 0.20, 0.05))
            h_ = 0.008 * (1.0 - 0.72 * u)
            rows.append((c_ - B * w_ * 0.4, c_ + B * w_ * 0.6, h_))
        for (s0, g0, h0), (s1, g1, h1) in zip(rows[:-1], rows[1:]):
            flat([s0 + T * h0, s1 + T * h1, g1, g0], T + B * 0.25, 'steel', 7)
            flat([s0 - T * h0, s1 - T * h1, g1, g0], -T + B * 0.25, 'steel', 7)
            flat([s0 + T * h0, s0 - T * h0, s1 - T * h1, s1 + T * h1], -B, 'steel', 7)
        print('glaive: %d triangles' % made)
    else:
        # The axe: a haft through both fists, and on the end of it a broad blade with its
        # edge forward and down (the way the overhead blow brings it), a spike behind the
        # blade and an iron collar holding both. D runs up the haft, B from the haft to the
        # edge, T across the blade.
        R = np.array(AXE_REAR); D = np.array(AXE_DIR)
        B = np.array((math.sin(AXE_ELEV) * math.cos(AXE_AZ), -math.cos(AXE_ELEV), math.sin(AXE_ELEV) * math.sin(AXE_AZ)))
        T = np.cross(D, B)
        def at(a_, b_, t_=0.0): return R + D * a_ + B * b_ + T * t_
        SIDES = 4 if FAR else 6
        tube([at(-AXE_BUTT, 0), at(AXE_TOP, 0)], [0.021, 0.019], SIDES, 7, 'wood')
        if not FAR:
            tube([at(-AXE_BUTT - 0.012, 0), at(-AXE_BUTT + 0.03, 0)], [0.027, 0.027], 6, 7, 'black')     # a cap on the butt
            tube([at(0.36, 0), at(0.52, 0)], [0.024, 0.024], 6, 7, 'wrap')                                 # leather wound above the hands
        tube([at(0.68, 0), at(0.90, 0)], [0.031, 0.031], SIDES, 7, 'black')                               # the collar
        tube([at(AXE_TOP - 0.01, 0), at(AXE_TOP + 0.04, 0), at(AXE_TOP + 0.13, 0)], [0.022, 0.020, 0.001], 4, 7, 'iron')   # a spike on top
        # The blade: thick where it leaves the collar, a flat cheek, then ground down to the
        # edge, which is longer than its root (bearded). Three rows of corners: root, where the grind starts, edge.
        root = [(0.70, 0.02), (0.75, 0.03), (0.79, 0.03), (0.83, 0.03), (0.88, 0.02)]
        grind = [(0.655, 0.185), (0.715, 0.215), (0.79, 0.225), (0.865, 0.215), (0.925, 0.185)]
        edge = [(0.615, 0.25), (0.695, 0.29), (0.79, 0.305), (0.885, 0.29), (0.965, 0.245)]
        HALF = 0.024; MID = 0.017
        for k in range(len(root) - 1):
            for sgn in (1.0, -1.0):
                flat([at(*root[k], sgn * HALF), at(*root[k + 1], sgn * HALF), at(*grind[k + 1], sgn * MID), at(*grind[k], sgn * MID)], T * sgn, 'iron')
                flat([at(*grind[k], sgn * MID), at(*grind[k + 1], sgn * MID), at(*edge[k + 1]), at(*edge[k])], T * sgn + B * 0.3, 'iron')
        for row, way in ((0, -D), (-1, D)):
            flat([at(*root[row], HALF), at(*root[row], -HALF), at(*grind[row], -MID), at(*grind[row], MID)], way, 'iron')
            flat([at(*grind[row], MID), at(*grind[row], -MID), at(*edge[row])], way, 'iron')
        # The spike behind it.
        base = [at(0.75, -0.02, 0.022), at(0.84, -0.02, 0.022), at(0.84, -0.02, -0.022), at(0.75, -0.02, -0.022)]; tip = at(0.795, -0.17)
        for k in range(4):
            flat([base[k], base[(k + 1) % 4], tip], (base[k] + base[(k + 1) % 4]) / 2 - at(0.795, -0.02), 'iron')
        print('axe: %d triangles' % made)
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
if ANIM:
    # The bones, for the game's shader to move him by: each corner's four bones and how much
    # of it each moves, and the skeleton as he stands (the game never uses the skeleton
    # itself, but a skin without one is not a skin).
    bpy.context.view_layer.update()
    def gpos(n_):
        g_ = to_game((arm.matrix_world @ arm.pose.bones[n_].matrix).translation); return np.array([g_[0], g_[1] - FLOOR, g_[2]])
    BHEAD = [gpos(n_) for n_ in BONES]
    BPAR = [BIDX[b.parent.name] if b.parent else -1 for b in arm.data.bones]
    jn = np.array([[b_ for b_, _ in sk_] for sk_ in out_skin], dtype=np.uint8); wg = np.array([[w_ for _, w_ in sk_] for sk_ in out_skin], dtype=np.float32)
    ibm = np.array([np.array([[1, 0, 0, 0], [0, 1, 0, 0], [0, 0, 1, 0], [-h_[0], -h_[1], -h_[2], 1]], dtype=np.float32) for h_ in BHEAD])
    for b_ in (jn.tobytes(), wg.tobytes(), ibm.tobytes()):
        pad = (4 - len(b_) % 4) % 4
        views.append({'buffer': 0, 'byteOffset': off, 'byteLength': len(b_)}); binary += b_ + b'\x00' * pad; off += len(b_) + pad
    views[5]['target'] = 34962; views[6]['target'] = 34962
    gltf['accessors'] += [{'bufferView': 5, 'componentType': 5121, 'count': len(jn), 'type': 'VEC4'},
                          {'bufferView': 6, 'componentType': 5126, 'count': len(wg), 'type': 'VEC4'},
                          {'bufferView': 7, 'componentType': 5126, 'count': len(ibm), 'type': 'MAT4'}]
    gltf['meshes'][0]['primitives'][0]['attributes'].update({'JOINTS_0': 5, 'WEIGHTS_0': 6})
    gltf['nodes'][0]['skin'] = 0
    for i_, n_ in enumerate(BONES):
        at_ = BHEAD[i_] - (BHEAD[BPAR[i_]] if BPAR[i_] >= 0 else 0)
        node = {'name': n_, 'translation': [float(x) for x in at_]}
        kids = [2 + j_ for j_ in range(len(BONES)) if BPAR[j_] == i_]
        if kids: node['children'] = kids
        gltf['nodes'].append(node)
    gltf['nodes'].insert(1, {'name': NODE + 'Rig', 'children': [2 + j_ for j_ in range(len(BONES)) if BPAR[j_] < 0]})
    gltf['skins'] = [{'joints': [2 + j_ for j_ in range(len(BONES))], 'inverseBindMatrices': 7, 'skeleton': 1}]
    gltf['scenes'][0]['nodes'] = [0, 1]
    gltf['buffers'][0]['byteLength'] = len(binary)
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
if UNIT == 'thrower':
    info['javelin'] = {'grip': [round(x, 3) for x in T_GRIP], 'launch_point': [round(x, 3) for x in T_GRIP + T_DIR * (T_LEN / 2 - T_BEHIND)]}
if UNIT == 'elf':
    info['swords'] = {side_: {'fist': [round(x, 3) for x in E_GRIP[side_]], 'point': [round(x, 3) for x in E_GRIP[side_] + e_frame(side_)[2] * (0.09 + E_BLADE)]} for side_ in ('Right', 'Left')}
if UNIT == 'brute':
    info['axe'] = {'rear_fist': [round(x, 3) for x in AXE_REAR], 'left_fist': [round(x, 3) for x in AXE_REAR + AXE_DIR * AXE_FRONT], 'top': [round(x, 3) for x in AXE_REAR + AXE_DIR * AXE_TOP]}
if BOWMAN:
    info['nock'] = [round(x, 3) for x in NOCK]; info['bow_grip'] = [round(NOCK.x + GRIP_AHEAD, 3), round(NOCK.y, 3), round(BOW_Z, 3)]
    info['string_straight'] = DRAW; info['launch_point'] = [round(NOCK.x + ARROW_LEN / 2, 3), round(NOCK.y, 3), round(NOCK.z, 3)]
json.dump(info, open(os.path.join(OUT, NAME + '.json'), 'w'), indent=1)
print(json.dumps(info, indent=1))

# ================================================================ real animation: the clips, baked
# Only with --anim, and only from the full model's run (the light copy has the same bones).
if ANIM and not FAR:
    def write_exr(path, a):
        """a: rows top to bottom, float32 RGB. A plain OpenEXR file: scanlines, no compression."""
        h, w, _ = a.shape
        def attr(name, kind, data): return name.encode() + b'\0' + kind.encode() + b'\0' + struct.pack('<i', len(data)) + data
        chans = b''.join(c.encode() + b'\0' + struct.pack('<iBBBBii', 2, 0, 0, 0, 0, 1, 1) for c in 'BGR') + b'\0'
        box = struct.pack('<iiii', 0, 0, w - 1, h - 1)
        head = (struct.pack('<ii', 20000630, 2) + attr('channels', 'chlist', chans) + attr('compression', 'compression', b'\0')
                + attr('dataWindow', 'box2i', box) + attr('displayWindow', 'box2i', box) + attr('lineOrder', 'lineOrder', b'\0')
                + attr('pixelAspectRatio', 'float', struct.pack('<f', 1.0)) + attr('screenWindowCenter', 'v2f', struct.pack('<ff', 0.0, 0.0))
                + attr('screenWindowWidth', 'float', struct.pack('<f', 1.0)) + b'\0')
        line = 8 + w * 12
        table = b''.join(struct.pack('<Q', len(head) + h * 8 + y * line) for y in range(h))
        rows = b''.join(struct.pack('<ii', y, w * 12) + a[y, :, 2].tobytes() + a[y, :, 1].tobytes() + a[y, :, 0].tobytes() for y in range(h))
        open(path, 'wb').write(head + table + rows)

    AW = arm.matrix_world
    nb = len(BONES); PAR = [BIDX[b.parent.name] if b.parent else -1 for b in arm.data.bones]
    assert all(PAR[i] < i for i in range(nb)), 'bones out of order'
    bpy.context.view_layer.update()
    def quat(m): return m.to_3x3().normalized().to_quaternion()
    Rr = [quat(AW @ b.matrix_local) for b in arm.data.bones]; pr = [(AW @ b.matrix_local).translation.copy() for b in arm.data.bones]      # as rigged
    Rs = [quat(AW @ arm.pose.bones[n].matrix) for n in BONES]; ps = [(AW @ arm.pose.bones[n].matrix).translation.copy() for n in BONES]  # as he stands
    def locals_of(W): return [W[i] if PAR[i] < 0 else W[PAR[i]].inverted() @ W[i] for i in range(nb)]
    Ls = locals_of(Rs)
    def forward(L, hip):
        """Bones' turns and places in the world from each one's turn against its parent."""
        R = [None] * nb; p = [None] * nb
        for i in range(nb):
            if PAR[i] < 0: R[i] = L[i]; p[i] = hip.copy()
            else:
                R[i] = R[PAR[i]] @ L[i]
                p[i] = p[PAR[i]] + R[PAR[i]] @ (Rr[PAR[i]].inverted() @ (pr[i] - pr[PAR[i]]))
        return R, p

    # The library's skeleton (Unreal's names) against ours (Mixamo's, through rig()).
    PAIRS = {'Hips': 'pelvis', 'Spine': 'spine_01', 'Spine1': 'spine_02', 'Spine2': 'spine_03', 'Neck': 'neck_01', 'Head': 'Head'}
    for side_, s_ in (('Left', 'l'), ('Right', 'r')):
        PAIRS.update({side_ + 'Shoulder': 'clavicle_' + s_, side_ + 'Arm': 'upperarm_' + s_, side_ + 'ForeArm': 'lowerarm_' + s_, side_ + 'Hand': 'hand_' + s_,
                      side_ + 'UpLeg': 'thigh_' + s_, side_ + 'Leg': 'calf_' + s_, side_ + 'Foot': 'foot_' + s_, side_ + 'ToeBase': 'ball_' + s_})
    had = set(bpy.data.objects)
    bpy.ops.import_scene.gltf(filepath=ANIM)
    src = next(o for o in bpy.data.objects if o not in had and o.type == 'ARMATURE')
    SW = src.matrix_world
    s_rest = {c: quat(SW @ src.data.bones[n].matrix_local) for c, n in PAIRS.items()}
    s_head = {c: (SW @ src.data.bones[n].matrix_local).translation.copy() for c, n in PAIRS.items()}
    # The two are not rigged in the same pose (arms straight out against arms hanging, legs
    # a little apart), so each limb bone is first turned to point the way the library's does.
    ALIGN = {}
    for side_ in ('Left', 'Right'):
        for a_, b_ in ((side_ + 'Arm', side_ + 'ForeArm'), (side_ + 'ForeArm', side_ + 'Hand'), (side_ + 'UpLeg', side_ + 'Leg'), (side_ + 'Leg', side_ + 'Foot')):
            ALIGN[a_] = (pr[BIDX[rig(b_)]] - pr[BIDX[rig(a_)]]).rotation_difference(s_head[b_] - s_head[a_])
        ALIGN[side_ + 'Hand'] = ALIGN[side_ + 'ForeArm']
    TOP = Quaternion()
    HIP = BIDX[rig('Hips')]; tall = pr[HIP].z / s_head['Hips'].z
    for t_ in src.animation_data.nla_tracks: t_.mute = True
    CLIPS = {}
    def other(c): return 'Right' + c[4:] if c.startswith('Left') else 'Left' + c[5:] if c.startswith('Right') else c
    def clip(name, loop, mirror=False):
        """A library clip on our skeleton: for each frame, every bone's turn against its parent, and where the hips are."""
        if (name, loop, mirror) in CLIPS: return CLIPS[(name, loop, mirror)]
        act = next(a for a in bpy.data.actions if a.name.split('.')[0] == name + '_Armature'); src.animation_data.action = act
        f0, f1 = act.frame_range; n = max(1, int(round(f1 - f0)))
        frames = []
        for i in range(n if loop else n + 1):       # a loop's last frame is its first again: left out
            t_ = f0 + (f1 - f0) * i / n
            sc.frame_set(int(math.floor(t_)), subframe=t_ - math.floor(t_)); bpy.context.view_layer.update()
            W = [None] * nb
            for c in PAIRS:
                c2 = other(c) if mirror else c             # mirrored: each bone does what its twin does, seen in a mirror
                d_ = quat(SW @ src.pose.bones[PAIRS[c2]].matrix) @ s_rest[c2].inverted()
                if mirror: d_ = Quaternion((d_.w, d_.x, -d_.y, -d_.z))
                W[BIDX[rig(c)]] = d_ @ ALIGN.get(c, TOP) @ Rr[BIDX[rig(c)]]
            for i_ in range(nb):                     # a bone the library has no like of goes with its parent
                if W[i_] is None: W[i_] = W[PAR[i_]] @ (Rr[PAR[i_]].inverted() @ Rr[i_])
            off_ = ((SW @ src.pose.bones['pelvis'].matrix).translation - s_head['Hips']) * tall
            if mirror: off_.x = -off_.x
            frames.append((locals_of(W), pr[HIP] + off_))
        CLIPS[(name, loop, mirror)] = frames
        return frames

    LOWER = [BIDX[rig(n)] for n in ['Hips'] + [s_ + n for s_ in ('Left', 'Right') for n in ('UpLeg', 'Leg', 'Foot', 'ToeBase')]]
    BACK = [BIDX[rig(n)] for n in ('Spine', 'Spine1', 'Spine2', 'Neck', 'Head')]
    def standing(lower, add=None, add0=None, gain=1.0):
        """As he stands, on a clip's legs and hips; his back and head may take a clip's movement (measured from its first frame)."""
        L = list(Ls)
        for b_ in LOWER: L[b_] = lower[0][b_]
        if add is not None:
            for b_ in BACK: L[b_] = Ls[b_] @ TOP.slerp(add0[0][b_].inverted() @ add[0][b_], gain)
        return L, lower[1]
    def ease(a, b, x):
        t_ = min(max((x - a) / (b - a), 0.0), 1.0); return t_ * t_ * (3 - 2 * t_)
    slots = []; first = None
    for spec in ANIMS[UNIT]:
        once = 'range' in spec; name_ = spec.get('lower') or spec['full']
        frames = clip(name_, not once, spec.get('mirror', False))
        ad = clip(spec['add'], not once, spec.get('mirror', False)) if 'add' in spec else None
        a_, b_ = spec['range'] if once else (0, len(frames) - 1)
        poses = []
        for i in range(a_, b_ + 1):
            pose = standing(frames[i], ad[i] if ad else None, ad[a_] if ad else None, spec.get('gain', 1.0)) if 'lower' in spec else frames[i]
            if once:
                w_ = ease(0.0, 0.18, (i - a_) / (b_ - a_)) * (1 - ease(0.80, 1.0, (i - a_) / (b_ - a_)))
                pose = ([first[0][k].slerp(pose[0][k], w_) for k in range(nb)], first[1].lerp(pose[1], w_))
            poses.append(pose)
        if first is None: first = poses[0]
        slots.append((spec, poses))

    Cq = Matrix(((0, -1, 0), (0, 0, 1), (-1, 0, 0))).to_quaternion()      # Blender's world to the game's
    total = sum(len(p_) for _, p_ in slots)
    tex = np.zeros((nb * 2 + 1, max(1 + total, 4), 3), dtype=np.float32)
    # Column 0: where each bone's joint is as he stands. Then a column a frame: on a bone's
    # first row its turn (a quaternion's x, y, z; w is not stored and is never negative),
    # on its second how far its joint has moved. The last row lists the slots: first
    # column, frames, frames a second.
    for b_ in range(nb):
        g_ = to_game(ps[b_]); tex[b_ * 2, 0] = (g_[0], g_[1] - FLOOR, g_[2])
    col = 1; listing = {}
    for k, (spec, poses) in enumerate(slots):
        tex[nb * 2, k] = (col, len(poses), spec.get('fps', 24)); listing[spec['name']] = {'slot': k, 'first_column': col, 'frames': len(poses), 'fps': spec.get('fps', 24)}
        for L, hip in poses:
            R, p_ = forward(L, hip)
            for b_ in range(nb):
                q = Cq @ (R[b_] @ Rs[b_].inverted()) @ Cq.inverted()
                if q.w < 0: q = -q
                d_ = (Cq @ (p_[b_] - ps[b_])) * SCALE
                tex[b_ * 2, col] = (q.x, q.y, q.z); tex[b_ * 2 + 1, col] = d_[:]
            col += 1
    write_exr(os.path.join(OUT, NAME + '_anim.exr'), tex)
    json.dump({'bones': BONES, 'slots': listing, 'size': [tex.shape[1], tex.shape[0]]}, open(os.path.join(OUT, NAME + '_anim.json'), 'w'), indent=1)
    print('animation: %d bones, %d frames in %d slots (%s), picture %d x %d' % (nb, total, len(slots), ', '.join('%s %d' % (s_['name'], len(p_)) for s_, p_ in slots), tex.shape[1], tex.shape[0]))
