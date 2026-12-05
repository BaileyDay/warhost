shader_type spatial;
render_mode diffuse_lambert;

// Batched soldier & gib shader for MultiMeshInstance3D.
//   COLOR.rgb           = mesh vertex colour (linear, from glTF)
//   UV.x                = natural-material mask (0.0 = team-tinted cloth, 1.0 = natural skin/straw/wood/iron)
//                         (a painted model keeps both in a picture instead: see `painted`)
//   INSTANCE_CUSTOM.rgb = team colour (sRGB, picked by eye)
//   INSTANCE_CUSTOM.a   = bit-packed integer:
//                         shadeQ (0..63) + atkQ (0..63) * 64 + flags * 4096
//                         flags = selected (1) + moving (2) + hit_flash (4) + atk_id * 8  (atk_id: 0=none, 1=Atk1, 2=Atk2)
//                                 + hit_level * 32  (0 = a full hit reaction, 1..7 = that many sevenths of one, fading)
//                                 + run_blend * 256 (0..7: how far a soldier with real animation is from his idle to his run)
//                         The whole number must stay under 2^23: the shader reads it with floor(x + 0.5), and above that a float has no halves.
//
//   idle_style: 0 = static (fallen bodies & gibs), 1 = Human peasant, 2 = Orc brute, 3 = Elf blade-dancer,
//               4 = Human archer, 5 = Orc spear-thrower, 6 = Elf archer,
//               7 = Human militia rider, 8 = Orc warg rider, 9 = Elf griffin rider,
//               10 = Goblin raider, 11 = Goblin shaman

uniform int idle_style = 0;
// Set on the material for the fallen. Their INSTANCE_CUSTOM.a reuses the attack fields:
// atkQ is how limp the body has gone (0 = still stiff, 63 = fully slack) and atk_id is a
// pose number (0..255) that picks how this one body's limbs end up.
uniform bool ragdoll = false;
// Also set on the fallen's materials, one per model: the idle_style of the unit they were
// (their own idle_style is 0). 0, the default, treats every body as a 1.5 m human on foot.
uniform int ragdoll_style = 0;
// Set on the soldiers' materials (living and fallen), not on gibs. The instance colour then
// carries more than the side's colour: each channel is  whole + 0.25 + 0.5 * colour, where
// the whole part of r is how much red blood the soldier wears (0..15), of g how much orc
// green, and of b a number that picks its own splatter pattern.
uniform bool blood_coded = false;
// Game time for the living's idles and runs, set every frame by SoldierLayer: it stops
// while the game is paused and speeds up with it. Below 0 (the default, as in the review
// harness) the shader's own TIME is used.
uniform float anim_time = -1.0;
// A painted model (so far the human farmer, made from a textured model by
// tools/unit_convert): its colours come from a picture instead of its corners. The
// picture's alpha is the natural-material mask, so UV is free to be a real UV, and the
// corners carry the mask again in COLOR.r for vertex() (COLOR.g is which piece of the
// body the corner belongs to, for the ragdolls: nothing here reads it).
uniform bool painted = false;
uniform sampler2D paint_map : source_color, filter_linear_mipmap_anisotropic, repeat_disable;
// A model with real animation (so far the orc brute; tools/unit_convert bakes it with
// --anim): its corners carry the bones that move them (BONE_INDICES, BONE_WEIGHTS) and
// bone_map holds what every bone does in every frame of the unit's clips. Set on the
// living only (SoldierLayer.Animate): the fallen and the ragdolls stay as the model
// stands. Layout of bone_map, in whole dots: column 0 is where each bone's joint is as he
// stands; then a column a frame, with on row 2 * bone the bone's turn (a quaternion's
// x, y, z: w is never negative) and on the row after how far its joint has moved; the
// last row lists the clips, one a column: first column, frames, frames a second.
// Clip 0 is the idle, 1 the run, 2 and 3 the two attacks.
uniform bool skinned = false;
uniform sampler2D bone_map : filter_nearest, repeat_disable;

#include "res://view/shaders/look_light.gdshaderinc"

// (flat: its fourth part is one number packed with bits up to 2^23, the same at every
// corner of a soldier. Interpolated across a triangle, a number that size comes out a
// little off, and its low bits are the shade.)
varying flat vec4 v_custom;
varying float v_local_y;
varying vec3 v_model;       // where on the body, before any animation: blood stays put on it

float hash13(vec3 p) {
	p = fract(p * 0.1031);
	p += dot(p, p.zyx + 31.32);
	return fract((p.x + p.y) * p.z);
}

// Smooth blotchy noise over the body, 0..1: where it is high, blood shows first.
float splat_noise(vec3 p) {
	vec3 i = floor(p);
	vec3 f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	float a = mix(mix(hash13(i), hash13(i + vec3(1.0, 0.0, 0.0)), f.x),
			mix(hash13(i + vec3(0.0, 1.0, 0.0)), hash13(i + vec3(1.0, 1.0, 0.0)), f.x), f.y);
	float b = mix(mix(hash13(i + vec3(0.0, 0.0, 1.0)), hash13(i + vec3(1.0, 0.0, 1.0)), f.x),
			mix(hash13(i + vec3(0.0, 1.0, 1.0)), hash13(i + vec3(1.0, 1.0, 1.0)), f.x), f.y);
	return mix(a, b, f.z);
}

// One bone at one frame: its turn, and where it puts a point given from its joint.
vec4 bone_turn(int bone, int column) {
	vec3 q = texelFetch(bone_map, ivec2(column, bone * 2), 0).rgb;
	return vec4(q, sqrt(max(0.0, 1.0 - dot(q, q))));
}

vec3 turned(vec4 q, vec3 v) {
	return v + 2.0 * cross(q.xyz, cross(q.xyz, v) + q.w * v);
}

// What one bone does at a place in a clip (two columns of bone_map and how far between
// them): its turn, and how far its joint has moved.
void bone_pose(int bone, ivec2 cols, float between, out vec4 turn, out vec3 moved) {
	vec4 qa = bone_turn(bone, cols.x);
	vec4 qb = bone_turn(bone, cols.y);
	if (dot(qa, qb) < 0.0) {
		qb = -qb;
	}
	turn = normalize(mix(qa, qb, between));
	moved = mix(texelFetch(bone_map, ivec2(cols.x, bone * 2 + 1), 0).rgb, texelFetch(bone_map, ivec2(cols.y, bone * 2 + 1), 0).rgb, between);
}

// A bone's pose taken part of the way to another.
void pose_toward(inout vec4 turn, inout vec3 moved, vec4 turn_to, vec3 moved_to, float amount) {
	if (dot(turn, turn_to) < 0.0) {
		turn_to = -turn_to;
	}
	turn = normalize(mix(turn, turn_to, amount));
	moved = mix(moved, moved_to, amount);
}

// Where a looping clip is at a time: its two columns in bone_map and how far between them.
// `listed` is the clip's entry in the last row (first column, frames, frames a second);
// `spot` (0..1) is the soldier's own place in the loop.
void loop_at(vec3 listed, float time, float spot, out ivec2 cols, out float between) {
	int first = int(listed.x + 0.5);
	int frames = max(int(listed.y + 0.5), 1);
	float frame = mod(time * listed.z + spot * float(frames), float(frames));
	cols = ivec2(first + int(floor(frame)) % frames, first + (int(floor(frame)) + 1) % frames);
	between = fract(frame);
}

float hash12(vec2 p) {
	vec3 p3 = fract(vec3(p.xyx) * 0.1031);
	p3 += dot(p3, p3.yzx + 33.33);
	return fract((p3.x + p3.y) * p3.z);
}

void vertex() {
	v_custom = INSTANCE_CUSTOM;
	v_local_y = VERTEX.y;
	v_model = VERTEX;
	// A painted model is one skin and names the piece of the body each corner belongs to
	// (RagdollRig's numbers: 2 head, 3 and 4 the arms, 7 the weapon), so where it matters
	// its joints are cut by piece and not by a band of heights. -1: not such a model.
	int piece = painted ? int(floor(COLOR.g * 255.0 / 16.0)) : -1;

	if (ragdoll) {
		// ==================== THE FALLEN: A BODY WITH NO STRENGTH IN IT ====================
		// The models have no skeleton, so the joints are bands of the mesh: knees, hips,
		// waist, neck and the weapon arm each turn about a pivot by an amount picked per
		// body, growing as the body goes down. (Model space: x forward, y up, z across.)
		// The bands are placed for a 1.5 m human. ragdoll_style says which model this is,
		// so a goblin is scaled up to that human first, and a mount gets joints of its own.
		float p = floor(INSTANCE_CUSTOM.a + 0.5);
		float limp = mod(floor(p / 64.0), 64.0) / 63.0;
		float pose = floor(p / 32768.0);
		float r_arm = hash12(vec2(pose, 1.0));
		float r_head = hash12(vec2(pose, 2.0));
		float r_bend = hash12(vec2(pose, 3.0));
		float r_twist = hash12(vec2(pose, 4.0));
		float r_leg_a = hash12(vec2(pose, 5.0));
		float r_leg_b = hash12(vec2(pose, 6.0));
		float r_knee_a = hash12(vec2(pose, 7.0));
		float r_knee_b = hash12(vec2(pose, 8.0));
		int rs = clamp(ragdoll_style, 0, 11);
		// How tall the model's body is next to that human; how high its chin is (anything
		// in front of the face above it is the face, not the weapon); and whether the weapon
		// is carried upright (a bow, a staff), which is laid down beside the body instead
		// of being swung, and on which side.
		float size = rs == 10 ? 0.77 : (rs == 11 ? 0.85 : 1.0);
		float chin = rs == 2 || rs == 5 || rs == 11 ? 1.13 : (rs == 10 ? 1.04 : 1.07);
		bool upright = rs == 4 || rs == 6 || rs == 11;
		float grip_z = rs == 11 ? 0.33 : 0.0;
		vec3 v = VERTEX / size;
		vec3 o = v;     // where the point is on the standing body: every band is read from this

		// Which way is down, in the body's own space (the rows of the model matrix are its
		// axes seen from the world). A body on its back and one on its face go slack in
		// different directions, so that nothing ends up raised into the air or pushed
		// into the ground.
		vec3 down = -vec3(MODEL_MATRIX[0].y, MODEL_MATRIX[1].y, MODEL_MATRIX[2].y);
		float on_back = clamp(-down.x * 1.4, 0.0, 1.0);
		float on_face = clamp(down.x * 1.4, 0.0, 1.0);
		// Going over, before it is flat, the knees and the waist give; on the ground they straighten.
		float buckle = 2.0 * limp * (1.0 - clamp(abs(down.x) + abs(down.z), 0.0, 1.0));

		if (rs < 7 || rs > 9) {
			// The weapon arm drops. A weapon held out in front swings a quarter turn or more,
			// down along the body for most and up past the head for some, and further toward
			// the ground when he is on his back; anything less leaves it standing up out of
			// the body. One carried upright is laid down beside him. The band leaves out the
			// face (an orc's or a goblin's sticks out as far as the hands).
			float staff_side = grip_z > 0.0 ? smoothstep(0.02, 0.10, o.z) : 1.0;
			float held = upright ? smoothstep(0.24, 0.34, o.x) * staff_side : 0.0;
			if (grip_z > 0.0) {
				held *= 1.0 - smoothstep(chin - 0.06, chin + 0.04, o.y) * (1.0 - smoothstep(0.38, 0.42, o.x))
						* (1.0 - smoothstep(0.17, 0.22, abs(o.z)));
			}
			float swung = smoothstep(0.16, 0.42, o.x) * smoothstep(0.25, 0.80, o.y)
					* (1.0 - smoothstep(chin - 0.06, chin + 0.04, o.y) * (1.0 - smoothstep(0.46, 0.60, o.x)))
					* (upright ? 1.0 - staff_side : 1.0);
			// Bands for the legs and the waist: a block soldier's, or the farmer's own
			// (his hips are at 0.71 and his knees at 0.41, under a tunic to mid thigh).
			float knee_y = 0.27;
			float hip_y = 0.56;
			float waist_y = 0.58;
			vec2 knee_band = vec2(0.20, 0.32);
			vec2 hip_band = vec2(0.40, 0.58);
			vec2 waist_band = vec2(0.50, 0.72);
			vec2 arm_at = vec2(0.10, 1.00);      // what the weapon arm swings about
			if (piece >= 0) {
				// The farmer's arms both hold the fork, so all three go together, whole, about
				// the shoulders. An archer's bow and arrow are laid down beside him (upright)
				// and his arms drop without them.
				bool weapon = piece == 7 || piece == 8;
				held = upright && weapon ? 1.0 : 0.0;
				swung = piece == 3 || piece == 4 || (weapon && !upright) ? 1.0 : 0.0;
				arm_at = vec2(0.0, 1.09);
				knee_y = 0.41;
				hip_y = 0.71;
				waist_y = 0.80;
				knee_band = vec2(0.34, 0.48);
				hip_band = vec2(0.60, 0.78);
				waist_band = vec2(0.70, 0.92);
			}
			float arm = max(held, swung);
			float lay = (mix(1.3, 1.5, r_arm) + 0.8 * on_back - 0.15 * on_face) * limp * held;
			vec2 a = vec2(v.x - 0.10, v.z - grip_z);
			v.x = 0.10 + a.x * cos(lay) - a.y * sin(lay);
			v.z = grip_z + a.x * sin(lay) + a.y * cos(lay);
			float arm_angle = (r_arm < 0.3 ? mix(1.35, 1.65, r_arm / 0.3) + 0.35 * on_back - 0.2 * on_face
					: -mix(1.5, 1.7, r_arm) - 0.1 * on_back + 0.1 * on_face) * limp * swung;
			a = vec2(v.x - arm_at.x, v.y - arm_at.y);
			v.x = arm_at.x + a.x * cos(arm_angle) - a.y * sin(arm_angle);
			v.y = arm_at.y + a.x * sin(arm_angle) + a.y * cos(arm_angle);

			// The head lolls to one side, or is not there at all: GoreLayer has thrown it off
			// (the moving flag, which means nothing to the fallen, marks such a body).
			float neck = smoothstep(1.12, 1.26, o.y) * (1.0 - arm);
			float headless = mod(floor(p / 8192.0), 2.0);
			float gone = smoothstep(1.08, 1.16, o.y) * (1.0 - arm);
			if (piece >= 0) {
				// His collar and shoulders stand higher than his chin: only the head is the head.
				neck = piece == 2 ? smoothstep(1.14, 1.24, o.y) : 0.0;
				gone = piece == 2 ? 1.0 : 0.0;
			}
			v = mix(v, vec3(0.03, 1.12, 0.0), headless * gone);
			float head_angle = mix(-0.7, 0.7, r_head) * limp * neck;
			vec2 h = vec2(v.y - 1.15, v.z);
			v.y = 1.15 + h.x * cos(head_angle) - h.y * sin(head_angle);
			v.z = h.x * sin(head_angle) + h.y * cos(head_angle);

			// The back folds to one side at the waist (on the ground, not up off it), the
			// shoulders twist round, and while going over it doubles up a little.
			float above = smoothstep(waist_band.x, waist_band.y, o.y);
			float lean = mix(-0.35, 0.35, r_bend) * limp * above;
			vec2 w = vec2(v.y - waist_y, v.z);
			v.y = waist_y + w.x * cos(lean) - w.y * sin(lean);
			v.z = w.x * sin(lean) + w.y * cos(lean);
			float bend = -mix(0.2, 0.5, r_bend) * buckle * above;
			vec2 f = vec2(v.x, v.y - waist_y);
			v.x = f.x * cos(bend) - f.y * sin(bend);
			v.y = waist_y + f.x * sin(bend) + f.y * cos(bend);
			float twist = mix(-0.4, 0.4, r_twist) * limp * above;
			vec2 t = vec2(v.x, v.z);
			v.x = t.x * cos(twist) - t.y * sin(twist);
			v.z = t.x * sin(twist) + t.y * cos(twist);

			// Each leg on its own: the knee gives while he goes over, the feet fall apart,
			// and lying on his back one knee may stay up with the foot flat on the ground.
			float side = o.z < 0.0 ? -1.0 : 1.0;
			float r_leg = side < 0.0 ? r_leg_a : r_leg_b;
			float r_knee = side < 0.0 ? r_knee_a : r_knee_b;
			float knee_up = smoothstep(0.6, 0.8, r_knee) * on_back * limp;
			float hip = (mix(0.35, 0.65, r_leg) * knee_up + 0.4 * buckle) * (1.0 - smoothstep(hip_band.x, hip_band.y, o.y)) * (1.0 - arm);
			float knee = -(2.1 * mix(0.35, 0.65, r_leg) * knee_up + mix(0.3, 1.0, r_knee) * buckle)
					* (1.0 - smoothstep(knee_band.x, knee_band.y, o.y)) * (1.0 - arm);
			vec2 k = vec2(v.x, v.y - knee_y);
			v.x = k.x * cos(knee) - k.y * sin(knee);
			v.y = knee_y + k.x * sin(knee) + k.y * cos(knee);
			vec2 l = vec2(v.x, v.y - hip_y);
			v.x = l.x * cos(hip) - l.y * sin(hip);
			v.y = hip_y + l.x * sin(hip) + l.y * cos(hip);
			float splay = -side * mix(0.0, 0.4, r_leg_a + r_leg_b - 2.0 * r_leg_a * r_leg_b) * limp
					* (1.0 - smoothstep(hip_band.x, hip_band.y, o.y)) * (1.0 - arm);
			vec2 sp = vec2(v.y - hip_y, v.z);
			v.y = hip_y + sp.x * cos(splay) - sp.y * sin(splay);
			v.z = sp.x * sin(splay) + sp.y * cos(splay);
		} else {
			// A mount goes down on its flank (SoldierLayer drops these sideways, not over the
			// tail). On its side the ground is the x-y plane, so the legs and the neck swing
			// in that plane; the legs on top drop onto the ones below; whatever was above
			// its back (the rider, his weapon, the head, a griffin's wings) slumps down to
			// the ground on the side it went over to.
			float fell = down.z < 0.0 ? -1.0 : 1.0;
			float flank = clamp(abs(down.z) * 1.3, 0.0, 1.0) * limp;

			float legs = (1.0 - smoothstep(0.55, 0.80, o.y)) * smoothstep(0.10, 0.20, abs(o.x));
			float fore = o.x < 0.0 ? -1.0 : 1.0;
			float r_leg = hash12(vec2(pose, 10.0 + fore + (o.z < 0.0 ? 0.0 : 4.0)));
			float swing = fore * mix(-0.3, 0.8, r_leg) * limp * legs;
			vec2 g = vec2(v.x - fore * 0.55, v.y - 0.85);
			v.x = fore * 0.55 + g.x * cos(swing) - g.y * sin(swing);
			v.y = 0.85 + g.x * sin(swing) + g.y * cos(swing);
			float drop = -fell * 0.5 * flank * legs * (1.0 - smoothstep(-0.05, 0.05, o.z * fell));
			vec2 d = vec2(v.y - 0.85, v.z);
			v.y = 0.85 + d.x * cos(drop) - d.y * sin(drop);
			v.z = d.x * sin(drop) + d.y * cos(drop);

			// The neck is thrown back or falls forward (weapons held beside it stay out of it).
			float neck = smoothstep(0.38, 0.62, o.x) * smoothstep(0.80, 1.05, o.y) * (1.0 - smoothstep(0.19, 0.23, abs(o.z)));
			float nod = mix(-0.5, 0.9, r_head) * limp * neck;
			vec2 n = vec2(v.x - 0.45, v.y - 1.05);
			v.x = 0.45 + n.x * cos(nod) - n.y * sin(nod);
			v.y = 1.05 + n.x * sin(nod) + n.y * cos(nod);

			// A griffin's wing on the upper side folds over onto the body.
			if (rs == 9) {
				float wing = smoothstep(0.38, 0.50, abs(o.z)) * smoothstep(1.10, 1.30, o.y) * (1.0 - smoothstep(-0.05, 0.05, o.z * fell));
				float fold = fell * 1.3 * flank * wing;
				vec2 q = vec2(v.y - 1.25, v.z + fell * 0.3);
				v.y = 1.25 + q.x * cos(fold) - q.y * sin(fold);
				v.z = -fell * 0.3 + q.x * sin(fold) + q.y * cos(fold);
			}

			v += down * 0.3 * flank * smoothstep(1.0, 1.4, o.y);
		}

		v *= size;
		// Nothing goes below the ground: a part that would is laid flat on it instead.
		float height = MODEL_MATRIX[3].y - dot(down, v);
		v += down * min(height - 0.01, 0.0);
		VERTEX = v;
	}

	if (idle_style > 0) {
		// The soldier's own number, for its phases and gestures. INSTANCE_ID is only its place
		// in this frame's batch, which shifts for everyone after a soldier who dies or a
		// recruit who joins, so SoldierLayer puts the sim row (plus 16) in the whole part of
		// the blue channel; below 16 that is only a splatter pattern and INSTANCE_ID is used.
		float id = float(INSTANCE_ID);
		if (blood_coded && INSTANCE_CUSTOM.b >= 16.0) {
			id = floor(INSTANCE_CUSTOM.b) - 16.0;
		}
		float phase = id * 1.6180339;
		// The clock for idles, runs and gestures (see anim_time): everything below reads
		// this, never TIME, so a paused game stands still and a fast one keeps its feet.
		float clock = anim_time >= 0.0 ? anim_time : TIME;

		float p = floor(INSTANCE_CUSTOM.a + 0.5);
		float atk_t = mod(floor(p / 64.0), 64.0) / 63.0;
		float flags = floor(p / 4096.0);
		float moving = mod(floor(flags / 2.0), 2.0);
		float hit_flash = mod(floor(flags / 4.0), 2.0);
		float atk_id = mod(floor(flags / 8.0), 4.0);
		// How strong the hit reaction still is, 1/7 to 7/7, in flags 32 to 224 (0 there: full).
		float hit_level = mod(floor(flags / 32.0), 8.0);
		float hit_amount = hit_flash * (hit_level > 0.5 ? hit_level / 7.0 : 1.0);
		// How far he is from standing to running, eased by SoldierLayer over a fifth of a
		// second when he starts or stops (only the real animation reads it).
		float run_blend = mod(floor(flags / 256.0), 8.0) / 7.0;

		float upper = smoothstep(0.25, 0.95, VERTEX.y);
		float torso_up = smoothstep(0.50, 0.72, VERTEX.y);
		float weapon_mask = smoothstep(0.20, 0.70, VERTEX.x) * upper;
		float saddle_up = smoothstep(1.05, 1.40, VERTEX.y);

		// Which of a model's clips this soldier is in, if it has clips, and that clip's
		// place in bone_map. A model may have none for a state (the archer has no attack
		// clips): then listed.y, its frames, is 0 and the bands below do that state.
		int clip = atk_id > 1.5 ? 3 : (atk_id > 0.5 ? 2 : (moving > 0.5 ? 1 : 0));
		vec3 listed = vec3(0.0);
		if (skinned) {
			listed = texelFetch(bone_map, ivec2(clip, textureSize(bone_map, 0).y - 1), 0).rgb;
		}
		if (listed.y > 0.5) {
			// ==================== REAL ANIMATION: THE UNIT'S CLIPS, BY ITS BONES ====================
			// Under everything he stands or runs: the idle and the run loop on the game's
			// clock, each soldier at his own place in them, and he goes from one to the
			// other by run_blend. An attack plays once through in the attack's own time on
			// top of that, coming in over its first tenth and going out over its last. So
			// nothing jumps: at progress 0, where SoldierLayer holds a fighter between
			// blows, he is simply standing (and still breathing). A bone is only looked up
			// in the clips that count at the moment: one, except during a change.
			int last_row = textureSize(bone_map, 0).y - 1;
			vec3 idle_listed = texelFetch(bone_map, ivec2(0, last_row), 0).rgb;
			vec3 run_listed = texelFetch(bone_map, ivec2(1, last_row), 0).rgb;
			float spot = fract(id * 0.6180339);
			ivec2 idle_cols;
			ivec2 run_cols;
			ivec2 atk_cols = ivec2(0);
			float idle_between;
			float run_between;
			float atk_between = 0.0;
			loop_at(idle_listed, clock, spot, idle_cols, idle_between);
			loop_at(run_listed, clock, spot, run_cols, run_between);
			float running = run_listed.y > 0.5 ? smoothstep(0.0, 1.0, run_blend) : 0.0;
			float striking = 0.0;
			if (clip >= 2) {
				int first = int(listed.x + 0.5);
				int frames = int(listed.y + 0.5);
				float frame = atk_t * float(frames - 1);
				atk_cols = ivec2(first + min(int(floor(frame)), frames - 1), first + min(int(floor(frame)) + 1, frames - 1));
				atk_between = fract(frame);
				striking = smoothstep(0.0, 0.10, atk_t) * (1.0 - smoothstep(0.90, 1.0, atk_t));
			}
			vec3 at = vec3(0.0);
			vec3 nrm = vec3(0.0);
			for (int i = 0; i < 4; i++) {
				float weight = BONE_WEIGHTS[i];
				if (weight > 0.0) {
					int bone = int(BONE_INDICES[i]);
					vec4 turn = vec4(0.0, 0.0, 0.0, 1.0);
					vec3 moved = vec3(0.0);
					vec4 turn_to;
					vec3 moved_to;
					if (striking < 1.0) {
						if (running < 1.0) {
							bone_pose(bone, idle_cols, idle_between, turn, moved);
						}
						if (running > 0.0) {
							bone_pose(bone, run_cols, run_between, turn_to, moved_to);
							pose_toward(turn, moved, turn_to, moved_to, running);
						}
					}
					if (striking > 0.0) {
						bone_pose(bone, atk_cols, atk_between, turn_to, moved_to);
						pose_toward(turn, moved, turn_to, moved_to, striking);
					}
					vec3 joint = texelFetch(bone_map, ivec2(0, bone * 2), 0).rgb;
					at += (turned(turn, VERTEX - joint) + joint + moved) * weight;
					nrm += turned(turn, NORMAL) * weight;
				}
			}
			VERTEX = at;
			NORMAL = normalize(nrm);
		} else if (atk_id > 0.5) {
			// ==================== FACTION ATTACK ANIMATIONS (2 EACH) ====================
			float wind = smoothstep(0.0, 0.22, atk_t) * (1.0 - smoothstep(0.22, 0.34, atk_t));
			float strike = smoothstep(0.20, 0.36, atk_t) * (1.0 - smoothstep(0.42, 1.0, atk_t));
			float snap = strike - wind * 0.45;

			if (idle_style == 1) {
				if (atk_id < 1.5) {
					// Human Attack 1: Forward Lunge & Pitchfork Thrust
					// The fork is long enough to reach an enemy at contact range from where it
					// is held, so the body only leans in; a deeper lunge puts the head into his.
					VERTEX.x += snap * 0.20 * torso_up + strike * 0.14 * weapon_mask;
					VERTEX.y -= strike * 0.05 * torso_up;
					float pitch = -snap * 0.18 * torso_up;
					float cp = cos(pitch);
					float sp = sin(pitch);
					float px = VERTEX.x;
					float py = VERTEX.y - 0.55;
					VERTEX.x = px * cp - py * sp;
					VERTEX.y = 0.55 + px * sp + py * cp;
				} else {
					// Human Attack 2: Overhead Pitchfork Slam
					// Brought down onto the enemy's head and shoulders, not into the ground at
					// his feet: a deeper bow also drives the peasant's own head into him.
					float pitch = (wind * 0.60 - strike * 0.32) * torso_up;
					float cp = cos(pitch);
					float sp = sin(pitch);
					float px = VERTEX.x;
					float py = VERTEX.y - 0.58;
					VERTEX.x = px * cp - py * sp;
					VERTEX.y = 0.58 + px * sp + py * cp;
					VERTEX.x += strike * 0.08 * torso_up;
					VERTEX.y += wind * 0.09 * upper;
				}
			} else if (idle_style == 2) {
				if (atk_id < 1.5) {
					// Orc Attack 1: Brutal Overhead Cleave
					// The blade lands at an enemy's chest at contact range. The rise in the
					// wind-up is the upper body's alone: the feet stay on the ground.
					float pitch = (wind * 0.75 - strike * 0.45) * torso_up;
					float cp = cos(pitch);
					float sp = sin(pitch);
					float px = VERTEX.x;
					float py = VERTEX.y - 0.62;
					VERTEX.x = px * cp - py * sp;
					VERTEX.y = 0.62 + px * sp + py * cp;
					VERTEX.x += strike * 0.12 * torso_up;
					VERTEX.y += (wind * 0.10 - strike * 0.05) * upper;
				} else {
					// Orc Attack 2: Savage Horizontal Cleaver Sweep
					float yaw = (-wind * 0.70 + strike * 0.88) * torso_up;
					float cy = cos(yaw);
					float sy = sin(yaw);
					float tx = VERTEX.x;
					float tz = VERTEX.z;
					VERTEX.x = tx * cy - tz * sy;
					VERTEX.z = tx * sy + tz * cy;
					VERTEX.x += strike * 0.12 * torso_up;
					float roll = strike * 0.24 * torso_up;
					float cr = cos(roll);
					float sr = sin(roll);
					float rz = VERTEX.z;
					float ry = VERTEX.y - 0.60;
					VERTEX.z = rz * cr - ry * sr;
					VERTEX.y = 0.60 + rz * sr + ry * cr;
				}
			} else if (idle_style == 3) {
				// The elf's waist is its belt at about 0.68, higher than the shared torso band,
				// and its cape is a separate panel hanging behind from 0.39 to 0.74. The cape
				// turns with the shoulders it hangs from (its hem a little behind them, so it
				// trails) instead of being stretched between a turning top and a still hem.
				float e_cape = smoothstep(-0.20, -0.25, VERTEX.x) * smoothstep(0.30, 0.40, VERTEX.y);
				float e_hem = e_cape * (1.0 - smoothstep(0.45, 0.74, VERTEX.y));
				float e_body = max(smoothstep(0.60, 0.74, VERTEX.y), e_cape * (1.0 - 0.4 * e_hem));
				float e_waist = 0.68;
				if (piece >= 0) {
					// The painted dancer has no cape and his belt is higher (his hips are at
					// 0.74): he turns above it, so his tunic's skirt stays with his legs.
					e_body = smoothstep(0.74, 0.90, VERTEX.y);
					e_waist = 0.82;
				}
				// The elf strikes every 0.25 s, so it is always in one of these two. They are
				// a forehand and a backhand cut that mirror each other: in a fight the twin
				// blades flash back and forth across the body.
				float yaw;
				if (atk_id < 1.5) {
					// Elf Attack 1: Lightning Twin Cross-Slash, forehand
					yaw = (-wind * 0.55 + strike * 0.80) * e_body;
					VERTEX.y += strike * 0.06 * weapon_mask;
				} else {
					// Elf Attack 2: Backhand Return Cut, blades raised and drawn down across
					yaw = (wind * 0.55 - strike * 0.85) * e_body;
					VERTEX.y += (wind * 0.10 - strike * 0.05) * weapon_mask;
				}
				float lean = -strike * 0.14 * e_body;
				float cl = cos(lean);
				float sl = sin(lean);
				float lx = VERTEX.x;
				float ly = VERTEX.y - e_waist;
				VERTEX.x = lx * cl - ly * sl;
				VERTEX.y = e_waist + lx * sl + ly * cl;
				float cy = cos(yaw);
				float sy = sin(yaw);
				float tx = VERTEX.x;
				float tz = VERTEX.z;
				VERTEX.x = tx * cy - tz * sy;
				VERTEX.z = tx * sy + tz * cy;
				VERTEX.x += strike * 0.10 * e_body;
			} else if (idle_style == 4 || (idle_style == 6 && piece >= 0)) {
				// Human Archer, and the painted elf archer, who is stood and armed the same
				// way: loose, reach for the quiver, nock and draw again.
				// The model stands at full draw with an arrow on the string, and the game's
				// arrow leaves at the first frame of the attack, so the attack starts with the
				// release: the string snaps straight, the nocked arrow goes, the string hand
				// flies back, fetches an arrow from the quiver, sets it on the string at the bow
				// and draws back to the rest pose. Parts are picked by place and colour (the
				// vertex colours are flat per part): the nocked arrow is the only bluish,
				// white or near black thing in front of the chest at arrow height, the draw arm is the
				// dark sleeve and the skin on the right side at shoulder height.
				vec3 v0 = VERTEX;
				vec3 col = COLOR.rgb;
				float t = atk_t;
				float k_loose = smoothstep(0.0, 0.06, t);
				float k_reach = smoothstep(0.08, 0.38, t);
				float k_nock = smoothstep(0.42, 0.66, t);
				float k_draw = smoothstep(0.70, 1.0, t);
				// Where the string hand is, as an offset from its rest place at (0.14, 0.97, 0.09).
				vec3 hand = mix(vec3(0.0), vec3(-0.07, 0.02, 0.06), k_loose);
				hand = mix(hand, vec3(-0.30, 0.23, 0.08), k_reach);
				hand = mix(hand, vec3(0.20, 0.0, -0.03), k_nock);
				hand = mix(hand, vec3(0.0), k_draw);

				bool in_arrow_box = v0.x > 0.12 && v0.y > 0.93 && v0.y < 1.06 && v0.z > -0.045 && v0.z < 0.06;
				float arrow_m = (in_arrow_box && (max(col.r, max(col.g, col.b)) < 0.012 || col.b > col.r + 0.03 || min(col.r, min(col.g, col.b)) > 0.8)) ? 1.0 : 0.0;
				float apex_m = (v0.x > 0.12 && v0.x < 0.16 && v0.y > 0.95 && v0.y < 0.99 && v0.z > -0.085 && v0.z < 0.022) ? 1.0 - arrow_m : 0.0;
				bool sleeve = col.r < 0.05 && col.r > 2.5 * col.g;
				bool skin = col.r > 0.5 && col.g < 0.3;
				float arm_m = (v0.z > 0.045 && v0.y > 0.9 && v0.y < 1.035 && v0.x > -0.115 && (sleeve || skin)) ? smoothstep(-0.10, 0.12, v0.x) : 0.0;
				float bow_m = (v0.z < 0.03) ? smoothstep(0.24, 0.42, v0.x) * (1.0 - arrow_m) * (1.0 - apex_m) : 0.0;
				vec3 nock = vec3(0.14, 0.97, 0.01);
				vec2 bow_at = vec2(0.50, 0.97);     // what the bow rolls about: its grip
				if (piece >= 0) {
					// The painted archer says what his parts are: the arrow on the string is
					// piece 8, the bow and its string piece 7 (the blue of a corner is how far
					// it goes with the string hand: the middle of the string), the string arm
					// piece 4, the bow arm piece 3. He holds his arrow higher and further out.
					// tools/unit_convert makes him to these numbers (NOCK, GRIP_AHEAD), and
					// ArrowLayer.LaunchPoint is the middle of the same arrow.
					arrow_m = piece == 8 ? 1.0 : 0.0;
					apex_m = COLOR.b;
					arm_m = piece == 4 ? smoothstep(-0.10, 0.12, v0.x) : 0.0;
					bow_m = (piece == 7 ? 1.0 : (piece == 3 ? smoothstep(0.34, 0.52, v0.x) : 0.0)) * (1.0 - apex_m);
					// (The elf is a little taller, and holds everything that much higher: ELF_ARCHER_LIFT.)
					float lift = idle_style == 6 ? 0.045 : 0.0;
					nock = vec3(0.20, 1.14 + lift, 0.06);
					bow_at = vec2(0.60, 1.14 + lift);
				}

				// The arm bends from the shoulder; the hand carries the arrow once it is nocked.
				VERTEX += hand * arm_m;
				// The string runs straight between the bow's tips while no hand holds it.
				float straight = k_loose * (1.0 - smoothstep(0.60, 0.68, t));
				VERTEX += mix(hand, vec3(0.235, 0.0, 0.0), straight) * apex_m;
				// The nocked arrow is gone from the release until the hand brings the next one,
				// folded away into the nock end at the hand.
				float gone = k_loose * (1.0 - smoothstep(0.58, 0.64, t));
				VERTEX = mix(VERTEX, mix(v0, nock, gone) + hand, arrow_m);

				// The bow rolls forward in the bow hand as the string lets go, then comes back.
				float kick = k_loose * (1.0 - smoothstep(0.06, 0.45, t));
				float roll = -0.20 * kick * bow_m;
				float cr = cos(roll);
				float sr = sin(roll);
				vec2 g = vec2(VERTEX.x - bow_at.x, VERTEX.y - bow_at.y);
				VERTEX.x = bow_at.x + g.x * cr - g.y * sr;
				VERTEX.y = bow_at.y + g.x * sr + g.y * cr;
				VERTEX.y -= kick * 0.03 * bow_m;

				// The body gives a little at the release and leans back as the hand goes to the quiver;
				// the bow goes with it whole, below the waist too, so it does not bend.
				float pitch = (kick * 0.06 + sin(k_reach * 3.1415926) * (1.0 - k_nock) * 0.04) * max(torso_up, bow_m);
				float cp = cos(pitch);
				float sp = sin(pitch);
				float px = VERTEX.x;
				float py = VERTEX.y - 0.56;
				VERTEX.x = px * cp - py * sp;
				VERTEX.y = 0.56 + px * sp + py * cp;
			} else if (idle_style == 5) {
				// Orc Spear-Thrower: hurl, then draw the next javelin from the bundle on the back.
				// The model stands with a javelin cocked over the right shoulder, and the game's
				// javelin leaves at the first frame of the attack, so the attack starts with the
				// throw itself: the body whips forward and round, the throwing hand follows
				// through, and the held javelin is gone (folded into the hand) until the hand has
				// been back over the shoulder to the bundle and brings the next one forward.
				// The held javelin is everything on the right side at its height that is not
				// within the hand's reach of the shoulder; the throwing arm is the green skin
				// there outside the chest, bent from the elbow up.
				vec3 v0 = VERTEX;
				vec3 col = COLOR.rgb;
				float t = atk_t;
				float k_throw = smoothstep(0.0, 0.10, t);
				float k_back = smoothstep(0.16, 0.44, t);
				float k_home = smoothstep(0.50, 0.86, t);
				// Where the throwing hand is, as an offset from its grip at (0.12, 1.24, 0.35).
				vec3 hand = mix(vec3(0.0), vec3(0.22, -0.20, -0.16), k_throw);
				hand = mix(hand, vec3(-0.34, 0.20, -0.08), k_back);
				hand = mix(hand, vec3(0.0), k_home);

				float spear_m = (v0.z > 0.26 && v0.z < 0.42 && v0.y > 1.09 && v0.y < 1.33 && (v0.x < -0.2 || v0.x > 0.24)) ? 1.0 : 0.0;
				float arm_m = (v0.z > 0.30 && v0.x > -0.1 && v0.x < 0.2 && v0.y > 1.06 && v0.y < 1.30 && col.g > col.r && col.g > col.b) ? smoothstep(1.06, 1.16, v0.y) : 0.0;
				vec3 grip = vec3(0.12, 1.24, 0.35);
				if (piece >= 0) {
					// The painted spear-thrower says what his parts are: the javelin in his
					// fist is piece 8 and his throwing arm piece 4, which goes with the hand
					// more the further it is from his shoulder. tools/unit_convert stands him
					// to these numbers (T_GRIP, and the shoulder it prints), and
					// ArrowLayer.LaunchPoint is the middle of the same javelin.
					spear_m = piece == 8 ? 1.0 : 0.0;
					arm_m = piece == 4 ? smoothstep(0.04, 0.28, distance(v0, vec3(-0.09, 1.08, 0.15))) : 0.0;
					grip = vec3(0.04, 1.32, 0.28);
				}
				VERTEX += hand * arm_m;
				float gone = k_throw * (1.0 - smoothstep(0.44, 0.52, t));
				VERTEX = mix(VERTEX, mix(v0, grip, gone) + hand, spear_m);
				// The bundle of javelins on the back (shafts and heads behind the body) turns with
				// the body as one piece instead of bending at the waist.
				float bundle_m = (v0.x < -0.17 && v0.y > 0.40 && ((col.r > 0.03 && col.r < 0.08 && col.g < col.r) || col.b > col.r + 0.05)) ? 1.0 : 0.0;
				if (piece >= 0) {
					bundle_m = 0.0;     // (his javelins in the quiver are part of his back, all above his waist)
				}
				float body_w = max(torso_up, bundle_m);

				// The body whips forward and turns the throwing shoulder through, then comes
				// back up while the hand is behind it.
				float body = k_throw * (1.0 - smoothstep(0.14, 0.56, t));
				float pitch = -0.24 * body * body_w;
				float cp = cos(pitch);
				float sp = sin(pitch);
				float px = VERTEX.x;
				float py = VERTEX.y - 0.60;
				VERTEX.x = px * cp - py * sp;
				VERTEX.y = 0.60 + px * sp + py * cp;
				float yaw = (-0.36 * body + sin(k_back * 3.1415926) * (1.0 - k_home) * 0.12) * body_w;
				float cy = cos(yaw);
				float sy = sin(yaw);
				float tx = VERTEX.x;
				float tz = VERTEX.z;
				VERTEX.x = tx * cy - tz * sy;
				VERTEX.z = tx * sy + tz * cy;
				VERTEX.x += body * 0.08 * body_w;
			} else if (idle_style == 6) {
				// Elf Archer: the same loose, reach, nock and draw as the human archer (see there for
				// how the parts are picked), on the elf's longer bow and higher arms, with the hem of
				// the cloak flicking at the release. The quiver is left alone: it is not cloth.
				vec3 v0 = VERTEX;
				vec3 col = COLOR.rgb;
				float t = atk_t;
				float k_loose = smoothstep(0.0, 0.06, t);
				float k_reach = smoothstep(0.08, 0.38, t);
				float k_nock = smoothstep(0.42, 0.66, t);
				float k_draw = smoothstep(0.70, 1.0, t);
				// Where the string hand is, as an offset from its rest place at (0.14, 1.02, 0.08).
				vec3 hand = mix(vec3(0.0), vec3(-0.06, 0.02, 0.06), k_loose);
				hand = mix(hand, vec3(-0.29, 0.22, 0.10), k_reach);
				hand = mix(hand, vec3(0.26, 0.0, -0.03), k_nock);
				hand = mix(hand, vec3(0.0), k_draw);

				bool in_arrow_box = v0.x > 0.10 && v0.y > 0.98 && v0.y < 1.06 && v0.z > -0.03 && v0.z < 0.06;
				float arrow_m = (in_arrow_box && ((max(col.r, max(col.g, col.b)) < 0.012 && v0.z > -0.014) || col.b > col.r + 0.03 || min(col.r, min(col.g, col.b)) > 0.8)) ? 1.0 : 0.0;
				float apex_m = (v0.x > 0.09 && v0.x < 0.13 && v0.y > 1.0 && v0.y < 1.04 && v0.z > -0.08 && v0.z < 0.03) ? 1.0 - arrow_m : 0.0;
				bool sleeve = col.r < 0.05 && col.r > 1.5 * col.g;
				bool skin = col.r > 0.5 && col.g < 0.5 && col.b < 0.3;
				float arm_m = (v0.z > 0.045 && v0.y > 0.96 && v0.y < 1.06 && v0.x > -0.115 && (sleeve || skin)) ? smoothstep(-0.10, 0.12, v0.x) : 0.0;

				// The arm bends from the shoulder; the hand carries the arrow once it is nocked.
				VERTEX += hand * arm_m;
				// The string runs straight between the bow's tips while no hand holds it.
				float straight = k_loose * (1.0 - smoothstep(0.60, 0.68, t));
				VERTEX += mix(hand, vec3(0.314, 0.0, 0.0), straight) * apex_m;
				// The nocked arrow is gone from the release until the hand brings the next one,
				// folded away into the nock end at the hand.
				float gone = k_loose * (1.0 - smoothstep(0.58, 0.64, t));
				vec3 nock = vec3(0.11, 1.02, 0.02);
				VERTEX = mix(VERTEX, mix(v0, nock, gone) + hand, arrow_m);

				// The bow rolls forward in the bow hand as the string lets go, then comes back.
				float kick = k_loose * (1.0 - smoothstep(0.06, 0.45, t));
				float bow_m = (v0.z < 0.035) ? smoothstep(0.26, 0.44, v0.x) * (1.0 - arrow_m) * (1.0 - apex_m) : 0.0;
				float roll = -0.20 * kick * bow_m;
				float cr = cos(roll);
				float sr = sin(roll);
				vec2 g = vec2(VERTEX.x - 0.53, VERTEX.y - 1.02);
				VERTEX.x = 0.53 + g.x * cr - g.y * sr;
				VERTEX.y = 1.02 + g.x * sr + g.y * cr;
				VERTEX.y -= kick * 0.03 * bow_m;

				// The body gives a little at the release and leans back as the hand goes to the quiver;
				// the bow goes with it whole, below the waist too, so it does not bend.
				float pitch = (kick * 0.06 + sin(k_reach * 3.1415926) * (1.0 - k_nock) * 0.04) * max(torso_up, bow_m);
				float cp = cos(pitch);
				float sp = sin(pitch);
				float px = VERTEX.x;
				float py = VERTEX.y - 0.58;
				VERTEX.x = px * cp - py * sp;
				VERTEX.y = 0.58 + px * sp + py * cp;
				// The hem of the cloak (the team cloth at the back) flicks back with the release.
				float hem = (min(col.r, min(col.g, col.b)) > 0.8 && v0.x < -0.03) ? 1.0 - smoothstep(0.45, 1.05, v0.y) : 0.0;
				VERTEX.x -= kick * 0.06 * hem;
				VERTEX.z += sin(k_reach * 3.1415926) * 0.03 * hem;
			} else if (idle_style == 7) {
				// Human Militia Rider: Couched Lance Charge Thrust. The horse gathers, then surges
				// at the enemy with its hooves planted and its head dipping, while the rider braces
				// forward over the lance and drives it home. Measured on the model: the horse's neck
				// and head start at x = 0.40 and stay inside z = 0.19, the lance, its pennant and the
				// lance hand ride outside z = 0.19, so the rider band keeps the horse's head out and
				// the lance whole; the lance slides as one piece and only the forearm stretches.
				vec3 rest = VERTEX;
				float lance = smoothstep(0.188, 0.20, rest.z) * smoothstep(1.20, 1.26, rest.y) * smoothstep(0.88, 0.92, rest.x);
				float rider = max(smoothstep(1.30, 1.42, rest.y) * max(1.0 - smoothstep(0.36, 0.40, rest.x), smoothstep(0.19, 0.205, rest.z)), lance);
				float head = smoothstep(0.38, 0.46, rest.x) * smoothstep(0.98, 1.10, rest.y) * (1.0 - smoothstep(0.19, 0.205, rest.z)) * (1.0 - lance);
				float thrust = max(lance, smoothstep(0.195, 0.205, rest.z) * smoothstep(1.36, 1.40, rest.y) * (1.0 - smoothstep(1.60, 1.64, rest.y))
						* max(smoothstep(0.05, 0.14, rest.x), 1.0 - smoothstep(-0.40, -0.30, rest.x)));
				VERTEX.x += (strike * 0.22 - wind * 0.08) * thrust;

				float lean = (wind * 0.10 - strike * 0.17) * rider;
				float cl = cos(lean);
				float sl = sin(lean);
				float lx = VERTEX.x + 0.08;
				float ly = VERTEX.y - 1.30;
				VERTEX.x = -0.08 + lx * cl - ly * sl;
				VERTEX.y = 1.30 + lx * sl + ly * cl;

				float nod = (wind * 0.12 - strike * 0.18) * head;
				float cn = cos(nod);
				float sn = sin(nod);
				float nx = VERTEX.x - 0.42;
				float ny = VERTEX.y - 1.12;
				VERTEX.x = 0.42 + nx * cn - ny * sn;
				VERTEX.y = 1.12 + nx * sn + ny * cn;

				VERTEX.x += (strike * 0.24 - wind * 0.06) * clamp(rest.y / 0.85, 0.0, 1.0);
			} else if (idle_style == 8) {
				// Orc Warg Rider: Warg Snap + Overhead War-Cleaver Slash. The warg crouches and
				// bares its teeth, then lunges with its paws planted and snaps its jaw shut while
				// the orc rears back and chops the cleaver down in front of him. Measured on the
				// model: the warg's head is low (y 0.81 to 1.36, from x = 0.70), its lower jaw is
				// below y = 0.97 forward of x = 1.04, and the cleaver arm is the only thing outside
				// z = 0.30 above y = 1.42, so each part gets its own band and the warg's head no
				// longer moves with the rider.
				vec3 rest = VERTEX;
				float rider = smoothstep(1.16, 1.28, rest.y) * max(1.0 - smoothstep(0.34, 0.42, rest.x),
						smoothstep(0.30, 0.33, abs(rest.z)) * smoothstep(1.36, 1.42, rest.y));
				float arm = smoothstep(0.29, 0.32, rest.z) * smoothstep(1.40, 1.48, rest.y);
				float head = smoothstep(0.66, 0.80, rest.x) * smoothstep(0.70, 0.78, rest.y) * (1.0 - smoothstep(1.40, 1.48, rest.y));
				float jaw = smoothstep(1.00, 1.04, rest.x) * (1.0 - smoothstep(0.955, 0.975, rest.y)) * (1.0 - smoothstep(0.12, 0.14, abs(rest.z)));

				// Cleaver arm about the shoulder: raised high behind, then chopped down forward.
				float chop = (wind * 0.70 - strike * 0.50) * arm;
				float cc = cos(chop);
				float sc = sin(chop);
				float ax = VERTEX.x - 0.10;
				float ay = VERTEX.y - 1.60;
				VERTEX.x = 0.10 + ax * cc - ay * sc;
				VERTEX.y = 1.60 + ax * sc + ay * cc;

				// The orc rears back on the wind-up and throws his weight into the blow.
				float lean = (wind * 0.20 - strike * 0.15) * rider;
				float cl = cos(lean);
				float sl = sin(lean);
				float lx = VERTEX.x;
				float ly = VERTEX.y - 1.17;
				VERTEX.x = lx * cl - ly * sl;
				VERTEX.y = 1.17 + lx * sl + ly * cl;

				// Jaw opens in the snarl and snaps shut on the strike.
				float gape = -wind * 0.42 * jaw;
				float cg = cos(gape);
				float sg = sin(gape);
				float jx = VERTEX.x - 1.06;
				float jy = VERTEX.y - 0.98;
				VERTEX.x = 1.06 + jx * cg - jy * sg;
				VERTEX.y = 0.98 + jx * sg + jy * cg;

				// Head pulls back and up in the snarl, then darts forward and down.
				float nod = (wind * 0.10 - strike * 0.10) * head;
				float cn = cos(nod);
				float sn = sin(nod);
				float nx = VERTEX.x - 0.70;
				float ny = VERTEX.y - 0.95;
				VERTEX.x = 0.70 + nx * cn - ny * sn;
				VERTEX.y = 0.95 + nx * sn + ny * cn;
				VERTEX.x += (strike * 0.14 - wind * 0.05) * head;

				// The warg crouches, then lunges with its paws planted.
				float body_h = clamp(rest.y / 0.70, 0.0, 1.0);
				VERTEX.x += (strike * 0.18 - wind * 0.06) * body_h;
				VERTEX.y -= wind * 0.06 * body_h;
			} else if (idle_style == 9) {
				// Elf Griffin Rider: Wing-Flare Swoop + Silver Glaive Strike. The griffin rears on
				// its hind legs with its wings flared while the elf lifts the glaive out to the side,
				// then drops forward with a wing down-stroke and a peck as the glaive sweeps down
				// and across. Measured on the model: the wings start outside |z| = 0.29 and hinge
				// at |z| = 0.22, y = 1.25; the glaive and its hand ride outside z = 0.19 (0.13
				// beyond the beak); the griffin's neck and head start at x = 0.38 inside |z| = 0.19.
				vec3 rest = VERTEX;
				float wing = smoothstep(0.29, 0.33, abs(rest.z)) * smoothstep(1.12, 1.20, rest.y);
				float gz = rest.x > 1.05 ? 0.13 : 0.19;
				float glaive = smoothstep(gz, gz + 0.012, rest.z) * smoothstep(1.34, 1.38, rest.y) * (1.0 - smoothstep(1.66, 1.70, rest.y))
						* (1.0 - wing) * (1.0 - smoothstep(-0.30, -0.26, rest.x) * (1.0 - smoothstep(0.05, 0.09, rest.x)) * smoothstep(1.49, 1.52, rest.y));
				float rider = max(smoothstep(1.34, 1.44, rest.y) * (1.0 - smoothstep(0.34, 0.38, rest.x)) * (1.0 - wing), glaive);
				float head = smoothstep(0.38, 0.46, rest.x) * smoothstep(1.00, 1.10, rest.y) * (1.0 - glaive) * (1.0 - wing);

				// Wings flare up on the rear, beat down on the strike. They turn first, while every
				// vertex still sits on its own side of z = 0.
				float flap = (wind * 0.40 - strike * 0.55) * wing;
				float wz = abs(VERTEX.z) - 0.22;
				float wy = VERTEX.y - 1.25;
				VERTEX.z = sign(rest.z) * (0.22 + wz * cos(flap) - wy * sin(flap));
				VERTEX.y = 1.25 + wz * sin(flap) + wy * cos(flap);

				// Glaive about the shoulder: lifted and swung out, then swept down and across.
				float g_pitch = (wind * 0.45 - strike * 0.35) * glaive;
				float cg = cos(g_pitch);
				float sg = sin(g_pitch);
				float gx = VERTEX.x + 0.02;
				float gy = VERTEX.y - 1.56;
				VERTEX.x = -0.02 + gx * cg - gy * sg;
				VERTEX.y = 1.56 + gx * sg + gy * cg;
				float g_yaw = (wind * 0.25 - strike * 0.20) * glaive;
				float cw = cos(g_yaw);
				float sw = sin(g_yaw);
				gx = VERTEX.x + 0.02;
				float gzz = VERTEX.z - 0.22;
				VERTEX.x = -0.02 + gx * cw - gzz * sw;
				VERTEX.z = 0.22 + gx * sw + gzz * cw;

				float lean = (wind * 0.10 - strike * 0.20) * rider;
				float cl = cos(lean);
				float sl = sin(lean);
				float lx = VERTEX.x + 0.08;
				float ly = VERTEX.y - 1.38;
				VERTEX.x = -0.08 + lx * cl - ly * sl;
				VERTEX.y = 1.38 + lx * sl + ly * cl;

				// The griffin's head draws back, then pecks forward and down.
				float nod = (wind * 0.15 - strike * 0.12) * head;
				float cn = cos(nod);
				float sn = sin(nod);
				float nx = VERTEX.x - 0.50;
				float ny = VERTEX.y - 1.15;
				VERTEX.x = 0.50 + nx * cn - ny * sn + strike * 0.10 * head;
				VERTEX.y = 1.15 + nx * sn + ny * cn;

				// Rear up about the hind feet, then drop and surge with the feet planted.
				float rear = wind * 0.10;
				float cr = cos(rear);
				float sr = sin(rear);
				float rx = VERTEX.x + 0.60;
				float ry = VERTEX.y;
				VERTEX.x = -0.60 + rx * cr - ry * sr;
				VERTEX.y = rx * sr + ry * cr;
				VERTEX.x += strike * 0.16 * clamp(rest.y / 0.85, 0.0, 1.0);
			} else if (idle_style == 10) {
				// Goblin Raider: Frantic Low Stabber
				// The goblin is 1.16 tall with its belt at 0.46, so the shared bands (made for a
				// 1.5 human) bend it in the middle of the chest and through the shield. These
				// are its own: the body above the belt, the spear arm (right, +z) and the
				// shield arm (left, -z). Above 0.80 only what is in front of the face (x past
				// 0.325) belongs to an arm, so the head never comes along with the spear.
				float g_body = smoothstep(0.40, 0.52, VERTEX.y);
				float g_reach = 1.0 - step(0.80, VERTEX.y) * (1.0 - step(0.325, VERTEX.x));
				float g_spear = smoothstep(0.20, 0.42, VERTEX.x) * step(0.06, VERTEX.z) * smoothstep(0.55, 0.62, VERTEX.y) * g_reach;
				float g_shield = smoothstep(0.20, 0.33, VERTEX.x) * step(VERTEX.z, -0.06) * smoothstep(0.45, 0.50, VERTEX.y) * g_reach;
				float lean;
				float yaw;
				if (atk_id < 1.5) {
					// One hard jab: cock the spear back, then drive it in low with the right
					// shoulder turned forward, shield held up in front.
					lean = (wind * 0.10 - strike * 0.22) * g_body;
					yaw = (wind * 0.12 - strike * 0.20) * g_body;
					VERTEX.x += snap * 0.30 * g_spear + strike * 0.04 * g_shield;
				} else {
					// Two quick jabs, the shield shoved out with the first.
					float j1 = smoothstep(0.08, 0.24, atk_t) * (1.0 - smoothstep(0.30, 0.44, atk_t));
					float j2 = smoothstep(0.44, 0.58, atk_t) * (1.0 - smoothstep(0.66, 0.95, atk_t));
					float cock = smoothstep(0.0, 0.10, atk_t) * (1.0 - smoothstep(0.80, 1.0, atk_t));
					lean = -(j1 + j2) * 0.14 * g_body;
					yaw = (j1 * 0.10 - j2 * 0.22) * g_body;
					VERTEX.x += (j1 * 0.24 + j2 * 0.30 - cock * 0.10) * g_spear + j1 * 0.12 * g_shield;
				}
				float cl = cos(lean);
				float sl = sin(lean);
				float lx = VERTEX.x;
				float ly = VERTEX.y - 0.46;
				VERTEX.x = lx * cl - ly * sl;
				VERTEX.y = 0.46 + lx * sl + ly * cl;
				float cy = cos(yaw);
				float sy = sin(yaw);
				float tx = VERTEX.x;
				float tz = VERTEX.z;
				VERTEX.x = tx * cy - tz * sy;
				VERTEX.z = tx * sy + tz * cy;
			} else if (idle_style == 11) {
				// Goblin Shaman: thrust the orb at the enemy and level the staff at him.
				// The game's bolt leaves at the first frame of the attack, so the cast is at
				// its height straight away and the rest is the recovery. The staff (1.9 m, far
				// above the bands the body uses) is turned whole about the hand that holds it,
				// so it never bends or stretches; the orb hand pushes forward from the shoulder.
				vec3 v0 = VERTEX;
				vec3 col = COLOR.rgb;
				float t = atk_t;
				float cast = smoothstep(0.0, 0.08, t) * (1.0 - smoothstep(0.22, 0.80, t));
				float staff_m = (v0.x > 0.30 && v0.z > 0.08 && (v0.y > 1.5 || col.g <= col.r)) ? 1.0 : 0.0;
				float staff_arm = (v0.z > 0.2 && v0.y > 0.78 && v0.y < 1.0 && v0.x > 0.19 && v0.x < 0.40 && col.g > col.r) ? smoothstep(0.20, 0.36, v0.x) : 0.0;
				float orb_m = (v0.z < -0.1 && v0.y > 0.75 && v0.y < 1.03 && v0.x > 0.2 && col.g > col.r) ? (col.g > 0.6 ? 1.0 : smoothstep(0.30, 0.43, v0.x)) : 0.0;

				// The staff tips its head toward the enemy, turning in the hand at (0.36, 0.90),
				// and the hand pushes it forward a little.
				float lev = -0.36 * cast * staff_m;
				float cl = cos(lev);
				float sl = sin(lev);
				vec2 s = vec2(VERTEX.x - 0.36, VERTEX.y - 0.90);
				VERTEX.x = 0.36 + s.x * cl - s.y * sl;
				VERTEX.y = 0.90 + s.x * sl + s.y * cl;
				VERTEX.x += cast * 0.07 * max(staff_m, staff_arm);
				// The orb is pushed out at the enemy and up a little.
				VERTEX.x += cast * 0.20 * orb_m;
				VERTEX.y += cast * 0.07 * orb_m;
				// The body leans into the cast; the staff goes with it as one piece.
				float pitch = -0.12 * cast * max(torso_up, staff_m);
				float cp = cos(pitch);
				float sp = sin(pitch);
				float px = VERTEX.x;
				float py = VERTEX.y - 0.50;
				VERTEX.x = px * cp - py * sp;
				VERTEX.y = 0.50 + px * sp + py * cp;
			}
		} else if (moving > 0.5) {
			// ==================== FACTION RUNNING / GALLOPING ANIMATIONS ====================
			if (idle_style >= 7 && idle_style <= 9) {
				// Mounted gallop. Bands measured on the three models: the mount's legs hang below
				// its hips (y 0.87 horse, 0.72 warg, 0.85 griffin) at |z| of 0.09 or more (0.12 on
				// the warg) and |x| of 0.25 or more; the tail sits nearer the middle and the rider's
				// boots hang near x = 0, so both are kept out of the leg band. Each leg swings from
				// its own hip on its own beat (horse and warg: a four-beat gallop; griffin: a bound
				// with fore and hind pairs together, helped by its wings), the lower leg tucks up
				// while it swings forward, and only what is above the hips pitches and bobs, so the
				// hooves stay on the ground.
				float g_rate = idle_style == 9 ? 12.0 : idle_style == 8 ? 11.2 : 11.8;
				float t = clock * g_rate + phase;
				vec3 rest = VERTEX;
				float hip_y = idle_style == 8 ? 0.72 : (idle_style == 9 ? 0.85 : 0.87);
				float knee_y = idle_style == 8 ? 0.42 : (idle_style == 9 ? 0.47 : 0.50);
				float mid_z = idle_style == 8 ? 0.10 : 0.075;
				float fore = rest.x > 0.0 ? 1.0 : 0.0;
				float right = rest.z > 0.0 ? 1.0 : 0.0;
				float leg = (1.0 - smoothstep(hip_y - 0.06, hip_y + 0.06, rest.y))
						* smoothstep(mid_z, mid_z + 0.012, abs(rest.z))
						* max(1.0 - smoothstep(0.50, 0.54, rest.y), smoothstep(0.19, 0.25, abs(rest.x)));
				float lp = t - (idle_style == 9 ? fore * 3.1416 + right * 0.3 : fore * 2.6 + right * 0.7);

				// The lower leg lifts while the leg swings forward: fore hoof tucked back, hind hoof under.
				float shin = (1.0 - smoothstep(knee_y - 0.10, knee_y + 0.02, rest.y)) * leg;
				float tuck = max(0.0, cos(lp)) * shin;
				VERTEX.y += tuck * 0.13;
				VERTEX.x += tuck * (fore > 0.5 ? -0.10 : 0.06);

				// The whole leg turns about its hip.
				float swing = (idle_style == 8 ? 0.46 : 0.40) * sin(lp) * leg;
				float hip_x = fore > 0.5 ? 0.47 : -0.54;
				float cs = cos(swing);
				float sn = sin(swing);
				float lx = VERTEX.x - hip_x;
				float ly = VERTEX.y - hip_y;
				VERTEX.x = hip_x + lx * cs - ly * sn;
				VERTEX.y = hip_y + lx * sn + ly * cs;

				// The tail streams up behind and bounces.
				float tail_x = idle_style == 8 ? -0.88 : (idle_style == 9 ? -0.82 : -0.80);
				float tail_y = idle_style == 8 ? 0.80 : (idle_style == 9 ? 0.88 : 1.02);
				float tail = smoothstep(tail_x - 0.06, tail_x - 0.15, rest.x) * (1.0 - smoothstep(mid_z, mid_z + 0.012, abs(rest.z)));
				float lift = -(0.30 + 0.12 * sin(t * 2.0 + 1.0)) * tail;
				float tx = VERTEX.x - tail_x;
				float ty = VERTEX.y - tail_y;
				VERTEX.x = tail_x + tx * cos(lift) - ty * sin(lift);
				VERTEX.y = tail_y + tx * sin(lift) + ty * cos(lift);

				if (idle_style == 9) {
					// Wings hinge at the shoulders (|z| = 0.22, y = 1.25) and beat once a bound,
					// the down-stroke as the hind legs push off. The rider's arms and glaive stay
					// inside |z| = 0.29, so the band starts just outside them.
					float wing = smoothstep(0.29, 0.33, abs(rest.z)) * smoothstep(1.12, 1.20, rest.y);
					float flap = (0.50 * sin(t + 1.4) - 0.12) * wing;
					float wz = abs(VERTEX.z) - 0.22;
					float wy = VERTEX.y - 1.25;
					VERTEX.z = sign(rest.z) * (0.22 + wz * cos(flap) - wy * sin(flap));
					VERTEX.y = 1.25 + wz * sin(flap) + wy * cos(flap);
				}

				// Body and rider rock nose-up and nose-down once a stride and rise once a stride.
				float body = 1.0 - leg;
				float pitch = (idle_style == 9 ? 0.07 : 0.05) * sin(t + 0.6) * body;
				float cp = cos(pitch);
				float sp = sin(pitch);
				float px = VERTEX.x;
				float py = VERTEX.y - (hip_y + 0.2);
				VERTEX.x = px * cp - py * sp;
				VERTEX.y = hip_y + 0.2 + px * sp + py * cp;
				VERTEX.y += (idle_style == 9 ? 0.09 : 0.05) * (0.5 + 0.5 * sin(t - 0.4)) * body;
			} else {
			int move_style = ((idle_style - 1) % 3) + 1;
			bool gob = idle_style == 10;
			// Cloth over the legs (UV.x 0: skirts, a goblin's loincloth, the shaman's robe)
			// follows them only partly, or it is torn into a twisted wedge. Nothing well in
			// front of the hips (the shaman's staff, which reaches the ground) is a leg.
			float cloth = 1.0 - (painted ? COLOR.r : UV.x);
			float not_leg = smoothstep(0.27, 0.31, VERTEX.x);
			float legs_only = (1.0 - smoothstep(0.32, 0.48, VERTEX.y)) * (1.0 - not_leg);
			float leg_mask = legs_only * (1.0 - 0.75 * cloth);
			float foot_lift = (1.0 - smoothstep(0.10, 0.34, VERTEX.y)) * (1.0 - not_leg) * (1.0 - 0.75 * cloth);
			float side_sign = clamp(VERTEX.z * 24.0, -1.0, 1.0);
			// Every model stands with its +z foot about 0.1 behind the other (the goblin
			// more). The run swings both about a point under the hips, or each long stride
			// is followed by a short one, like a limp. The cloth already hangs straight.
			VERTEX.x += side_sign * (gob ? 0.12 : 0.09) * legs_only * (1.0 - cloth);

			if (move_style == 1) {
				float t = clock * 11.5 + phase;
				float stride = sin(t);
				float bounce = abs(stride);
				// The goblin bends at its own belt (0.46), not through its chest and shield.
				float body = gob ? smoothstep(0.40, 0.52, VERTEX.y) : torso_up;
				float hip = gob ? 0.46 : 0.52;

				// A foot is lifted while it swings forward (cos(t) is its speed) and comes
				// down at the front of its stride, so the planted foot stays planted.
				float leg_swing = stride * side_sign;
				VERTEX.x += leg_swing * 0.17 * leg_mask;
				VERTEX.y += max(0.0, cos(t) * side_sign) * 0.09 * foot_lift;

				float lean = -0.15 * body;
				float cl = cos(lean);
				float sl = sin(lean);
				float lx = VERTEX.x;
				float ly = VERTEX.y - hip;
				VERTEX.x = lx * cl - ly * sl;
				VERTEX.y = hip + lx * sl + ly * cl;

				float twist = -stride * 0.14 * body;
				float ct = cos(twist);
				float st = sin(twist);
				float tx = VERTEX.x;
				float tz = VERTEX.z;
				VERTEX.x = tx * ct - tz * st;
				VERTEX.z = tx * st + tz * ct;
				VERTEX.z += stride * 0.045 * upper;

				VERTEX.y += bounce * 0.085 + sin(t * 2.0 - 0.5) * 0.03 * weapon_mask;
			} else if (move_style == 2) {
				float t = clock * 8.8 + phase;
				float stride = sin(t);
				float stomp = abs(stride);
				// A pole held upright beside the body down to the ground (the shaman's staff,
				// in front at +z) leans with the body as one piece instead of bending where
				// the torso band starts.
				float body = max(torso_up, smoothstep(0.28, 0.31, VERTEX.x) * smoothstep(0.22, 0.25, VERTEX.z));

				float leg_swing = stride * side_sign;
				VERTEX.x += leg_swing * 0.20 * leg_mask;
				VERTEX.y += max(0.0, cos(t) * side_sign) * 0.11 * foot_lift;

				float lean = (-0.22 - stomp * 0.06) * body;
				float cl = cos(lean);
				float sl = sin(lean);
				float lx = VERTEX.x;
				float ly = VERTEX.y - 0.58;
				VERTEX.x = lx * cl - ly * sl;
				VERTEX.y = 0.58 + lx * sl + ly * cl;

				float roll = stride * 0.14 * body;
				float cr = cos(roll);
				float sr = sin(roll);
				float rz = VERTEX.z;
				float ry = VERTEX.y - 0.58;
				VERTEX.z = rz * cr - ry * sr;
				VERTEX.y = 0.58 + rz * sr + ry * cr;

				float twist = -stride * 0.18 * body;
				float ct = cos(twist);
				float st = sin(twist);
				float tx = VERTEX.x;
				float tz = VERTEX.z;
				VERTEX.x = tx * ct - tz * st;
				VERTEX.z = tx * st + tz * ct;

				VERTEX.y += stomp * 0.11 + sin(t * 2.0 - 0.7) * 0.05 * weapon_mask;
			} else if (move_style == 3) {
				float t = clock * 14.5 + phase;
				float stride = sin(t);
				float glide = abs(stride);
				// The cape streams out behind by swinging about where it hangs from the
				// shoulders (0.78), so it stays attached instead of sliding back off the body
				// as a loose panel. The hood and hair above are left alone.
				float hem = smoothstep(-0.17, -0.24, VERTEX.x) * smoothstep(0.30, 0.40, VERTEX.y) * (1.0 - smoothstep(0.76, 0.84, VERTEX.y));
				float flap = -(0.50 + 0.10 * sin(t * 1.4)) * hem;
				float fc = cos(flap);
				float fs = sin(flap);
				float fx = VERTEX.x + 0.24;
				float fy = VERTEX.y - 0.78;
				VERTEX.x = -0.24 + fx * fc - fy * fs;
				VERTEX.y = 0.78 + fx * fs + fy * fc;
				VERTEX.z += sin(t * 1.1 + VERTEX.y * 2.5) * 0.05 * hem;

				float leg_swing = stride * side_sign;
				VERTEX.x += leg_swing * 0.22 * leg_mask;
				VERTEX.y += max(0.0, cos(t) * side_sign) * 0.10 * foot_lift;

				float lean = -0.22 * torso_up;
				float cl = cos(lean);
				float sl = sin(lean);
				float lx = VERTEX.x;
				float ly = VERTEX.y - 0.58;
				VERTEX.x = lx * cl - ly * sl;
				VERTEX.y = 0.58 + lx * sl + ly * cl;

				float twist = -stride * 0.16 * torso_up;
				float ct = cos(twist);
				float st = sin(twist);
				float tx = VERTEX.x;
				float tz = VERTEX.z;
				VERTEX.x = tx * ct - tz * st;
				VERTEX.z = tx * st + tz * ct;

				VERTEX.y += glide * 0.055;
			}
			}
		} else {
			// ==================== FACTION IDLE ANIMATIONS ====================
			int move_style = ((idle_style - 1) % 3) + 1;
			if (idle_style >= 7 && idle_style <= 9) {
				// Mounted cavalry idle: the mount breathes, swishes its tail and carries its head a
				// little restlessly, and now and then (one 5.5-second slot at a time, picked per
				// rider) does one thing more: the horse tosses its head or lowers it, the warg
				// sniffs the ground or snarls, the griffin rouses its wings or turns its head and
				// looks round. The warg pants all the time. Head, tail, jaw and wing bands are the ones
				// measured for the attacks and the gallop.
				vec3 rest = VERTEX;
				float breath = sin(clock * 1.9 + phase);
				float mount_up = smoothstep(0.65, 1.35, rest.y);

				float slot_len = 5.5;
				float st = clock + fract(id * 0.437) * slot_len * 3.0;
				float slot = floor(st / slot_len);
				float u = fract(st / slot_len);
				float env = smoothstep(0.0, 0.15, u) * (1.0 - smoothstep(0.78, 1.0, u));
				float roll = hash12(vec2(id * 0.193, slot));

				if (idle_style == 9) {
					// Wings settle and shift; a rouse lifts and shakes them. They turn before the tail
					// and head do, while every vertex still sits on its own side of z = 0.
					float wing = smoothstep(0.29, 0.33, abs(rest.z)) * smoothstep(1.12, 1.20, rest.y);
					float rouse = roll >= 0.25 && roll < 0.45 ? (0.24 + 0.06 * sin(u * 3.1415926 * 16.0)) * env : 0.0;
					float flap = (0.04 * sin(clock * 1.1 + phase) + rouse) * wing;
					float wz = abs(VERTEX.z) - 0.22;
					float wy = VERTEX.y - 1.25;
					VERTEX.z = sign(rest.z) * (0.22 + wz * cos(flap) - wy * sin(flap));
					VERTEX.y = 1.25 + wz * sin(flap) + wy * cos(flap);
				}

				// Tail: a slow swish to and fro about its root.
				float mid_z = idle_style == 8 ? 0.10 : 0.075;
				float tail_x = idle_style == 8 ? -0.88 : (idle_style == 9 ? -0.82 : -0.80);
				float tail = smoothstep(tail_x - 0.06, tail_x - 0.15, rest.x) * (1.0 - smoothstep(mid_z, mid_z + 0.012, abs(rest.z)));
				float swish = (0.22 * sin(clock * 1.3 + phase * 2.3) + 0.25 * sin(u * 3.1415926 * 6.0) * env * step(0.75, roll)) * tail;
				float tx = VERTEX.x - tail_x;
				float tz = VERTEX.z;
				VERTEX.x = tail_x + tx * cos(swish) - tz * sin(swish);
				VERTEX.z = tx * sin(swish) + tz * cos(swish);

				// Head and neck turn about the base of the neck.
				float head;
				vec2 neck;
				if (idle_style == 7) {
					head = smoothstep(0.38, 0.46, rest.x) * smoothstep(0.98, 1.10, rest.y) * (1.0 - smoothstep(0.19, 0.205, rest.z));
					neck = vec2(0.42, 1.12);
				} else if (idle_style == 8) {
					head = smoothstep(0.66, 0.80, rest.x) * smoothstep(0.70, 0.78, rest.y) * (1.0 - smoothstep(1.40, 1.48, rest.y));
					neck = vec2(0.70, 0.95);
				} else {
					float gz = rest.x > 1.05 ? 0.13 : 0.19;
					head = smoothstep(0.38, 0.46, rest.x) * smoothstep(1.00, 1.10, rest.y) * (1.0 - smoothstep(gz, gz + 0.012, rest.z));
					neck = vec2(0.50, 1.15);
				}
				float nod = sin(clock * 0.9 + phase * 1.7) * 0.05;
				float turn = sin(clock * 0.6 + phase * 2.9) * 0.10;
				if (idle_style == 7) {
					if (roll < 0.22) {
						nod += abs(sin(u * 3.1415926 * 4.0)) * 0.22 * env;
					} else if (roll < 0.42) {
						nod -= 0.32 * env;
					}
				} else if (idle_style == 8) {
					if (roll < 0.25) {
						nod -= (0.30 + 0.05 * sin(u * 3.1415926 * 14.0)) * env;
					} else if (roll < 0.40) {
						nod += 0.10 * env;
					}
				} else if (roll < 0.25) {
					turn += sin(u * 3.1415926 * 2.0) * 0.35 * env;
				}

				float cn = cos(nod * head);
				float sn = sin(nod * head);
				float nx = VERTEX.x - neck.x;
				float ny = VERTEX.y - neck.y;
				VERTEX.x = neck.x + nx * cn - ny * sn;
				VERTEX.y = neck.y + nx * sn + ny * cn;
				float ct = cos(turn * head);
				float stn = sin(turn * head);
				nx = VERTEX.x - neck.x;
				float nz = VERTEX.z;
				VERTEX.x = neck.x + nx * ct - nz * stn;
				VERTEX.z = nx * stn + nz * ct;

				if (idle_style == 8) {
					// Panting, wider in a snarl.
					float jaw = smoothstep(1.00, 1.04, rest.x) * (1.0 - smoothstep(0.955, 0.975, rest.y)) * (1.0 - smoothstep(0.12, 0.14, abs(rest.z)));
					float gape = -(0.10 + 0.06 * sin(clock * 9.0 + phase) + 0.30 * env * step(0.25, roll) * (1.0 - step(0.40, roll)));
					float jx = rest.x - 1.06;
					float jy = rest.y - 0.98;
					vec2 j = vec2(1.06 + jx * cos(gape) - jy * sin(gape), 0.98 + jx * sin(gape) + jy * cos(gape));
					VERTEX.xy += (j - rest.xy) * jaw;
				}

				VERTEX.y += breath * 0.028 * mount_up;
			} else if (move_style == 1) {
				// The head turns as one piece. A band over the head itself (as before) holds its
				// chin still while its crown turns, twisting the box. Here the band sits on
				// the neck, and what shares those heights but is not head is kept out: the
				// collar's wide corners, the pitchfork's tines and an archer's bowstring in
				// front, an archer's quiver behind. The goblin's head sits lower and further
				// forward, so its band is its own (the human one caught only its hood).
				bool gob = idle_style == 10;
				bool archer = idle_style == 4;
				float hb = archer ? 1.08 : 1.00;
				float head_mask = smoothstep(hb, hb + 0.06, VERTEX.y)
						* (1.0 - smoothstep(archer ? 0.20 : 0.40, archer ? 0.26 : 0.60, VERTEX.x))
						* (1.0 - smoothstep(0.16, 0.22, abs(VERTEX.z)) * (1.0 - step(hb + 0.10, VERTEX.y)))
						* (1.0 - (archer ? smoothstep(-0.10, -0.14, VERTEX.x) * (1.0 - step(1.28, VERTEX.y)) : 0.0));
				if (piece >= 0) {
					// The farmer's collar and shoulders are higher than his chin, so his
					// head is told from them by piece.
					head_mask = piece == 2 ? smoothstep(1.14, 1.22, VERTEX.y) : 0.0;
				}
				float neck_x = 0.04;
				// The goblin bends at its belt (0.46) and points with its spear arm.
				float body = torso_up;
				float hip = 0.58;
				float jab_mask = torso_up;
				if (gob) {
					head_mask = smoothstep(0.86, 0.92, VERTEX.y) * (1.0 - smoothstep(0.15, 0.18, abs(VERTEX.z)) * (1.0 - step(0.92, VERTEX.y)));
					neck_x = 0.20;
					body = smoothstep(0.40, 0.52, VERTEX.y);
					hip = 0.46;
					float g_reach = 1.0 - step(0.80, VERTEX.y) * (1.0 - step(0.325, VERTEX.x));
					jab_mask = smoothstep(0.20, 0.42, VERTEX.x) * step(0.06, VERTEX.z) * smoothstep(0.55, 0.62, VERTEX.y) * g_reach;
				}

				float breath = sin(clock * 2.1 + phase);
				VERTEX.y += breath * 0.024 * upper;
				VERTEX.z += sin(clock * 1.15 + phase * 1.73) * 0.032 * upper;
				VERTEX.y += sin(clock * 2.1 + phase - 0.55) * 0.030 * weapon_mask;
				float look = sin(clock * 0.85 + phase * 2.31) * 0.16 * head_mask;

				float slot_len = 5.2;
				float st = clock + fract(id * 0.381966) * slot_len * 3.0;
				float slot = floor(st / slot_len);
				float u = fract(st / slot_len);
				float env = smoothstep(0.0, 0.16, u) * (1.0 - smoothstep(0.80, 1.0, u));
				float roll = hash12(vec2(id * 0.137, slot));
				// Ranged soldiers stand at full draw and shoot from this pose every few seconds,
				// so they keep to the small gestures: no cheer, no thrust.
				if (idle_style >= 4 && idle_style != 10) roll = 0.32 + roll * 0.68;

				if (roll < 0.18) {
					// A cheer, weapon pumped at the sky. Kept to a lean and a rise onto the
					// toes: at half a radian back with the whole body hopping 0.14 it held a
					// sharp kink at the waist for four seconds and lifted the feet off the ground.
					float pump = 0.55 + 0.45 * abs(sin(u * 3.1415926 * 3.0));
					float pitch = env * pump * 0.30 * body;
					float cp = cos(pitch);
					float sp = sin(pitch);
					float px = VERTEX.x;
					float py = VERTEX.y - hip;
					VERTEX.x = px * cp - py * sp;
					VERTEX.y = hip + px * sp + py * cp;
					VERTEX.y += abs(sin(u * 3.1415926 * 3.0)) * env * 0.05 * upper;
				} else if (roll < 0.32) {
					float thrust = max(0.0, sin(u * 3.1415926 * 2.0)) * env;
					VERTEX.x += thrust * 0.18 * jab_mask;
					VERTEX.y -= thrust * 0.04 * jab_mask;
				} else if (roll < 0.50) {
					look += sin(u * 3.1415926 * 2.0) * 0.42 * env * head_mask;
				}

				float c = cos(look);
				float s = sin(look);
				float hx = VERTEX.x - neck_x;
				float hz = VERTEX.z;
				VERTEX.x = neck_x + hx * c - hz * s;
				VERTEX.z = hx * s + hz * c;
			} else if (move_style == 2) {
				// A pole held upright down to the ground (the shaman's staff) moves with the
				// body as one piece instead of bending at the torso band, and neither it nor
				// the blade of a weapon held up beside the head turns with the head.
				float pole = smoothstep(0.28, 0.31, VERTEX.x) * smoothstep(0.22, 0.25, VERTEX.z);
				float body = max(torso_up, pole);
				float held = idle_style == 11 ? max(step(0.30, VERTEX.x) * step(0.22, VERTEX.z), step(0.335, VERTEX.x) * step(0.05, VERTEX.z))
						: smoothstep(0.42, 0.50, VERTEX.x) * smoothstep(0.09, 0.12, VERTEX.z);
				float head_mask = smoothstep(1.14, 1.32, VERTEX.y) * smoothstep(0.05, 0.20, VERTEX.x) * (1.0 - held);
				float neck_x = 0.22;
				if (piece >= 0) {
					// The painted brute stands upright with his head over his shoulders, and
					// his shoulder plate and the head of his axe are as high as his face: his
					// head is told from them by piece (as the farmer's is).
					head_mask = piece == 2 ? smoothstep(1.17, 1.25, VERTEX.y) : 0.0;
					neck_x = 0.03;
				}

				float breath = sin(clock * 1.55 + phase);
				VERTEX.y += breath * 0.036 * upper;
				VERTEX.z += sin(clock * 0.95 + phase * 1.41) * 0.044 * upper;
				VERTEX.y += sin(clock * 1.55 + phase - 0.4) * 0.038 * weapon_mask;
				float look = sin(clock * 0.75 + phase * 1.9) * 0.14 * head_mask;

				float slot_len = 5.6;
				float st = clock + fract(id * 0.618034) * slot_len * 3.0;
				float slot = floor(st / slot_len);
				float u = fract(st / slot_len);
				float env = smoothstep(0.0, 0.14, u) * (1.0 - smoothstep(0.82, 1.0, u));
				float roll = hash12(vec2(id * 0.271, slot));
				// Ranged soldiers keep to the small gestures (see the human idle): no shake, no chop.
				if (idle_style >= 4 && idle_style != 10) roll = 0.38 + roll * 0.62;

				if (roll < 0.22) {
					float shake = 0.75 + 0.25 * sin(u * 3.1415926 * 7.0);
					// Brandishing the weapon with a roar: leaning back a third of a radian reads
					// at a distance without folding the body over at the waist.
					float pitch = env * shake * 0.34 * body;
					float cp = cos(pitch);
					float sp = sin(pitch);
					float px = VERTEX.x;
					float py = VERTEX.y - 0.62;
					VERTEX.x = px * cp - py * sp;
					VERTEX.y = 0.62 + px * sp + py * cp;
					VERTEX.z += sin(u * 3.1415926 * 10.0) * env * 0.025 * body;
				} else if (roll < 0.38) {
					float chop = sin(u * 3.1415926 * 2.0) * env;
					float pitch = -chop * 0.28 * body;
					float cp = cos(pitch);
					float sp = sin(pitch);
					float px = VERTEX.x;
					float py = VERTEX.y - 0.62;
					VERTEX.x = px * cp - py * sp;
					VERTEX.y = 0.62 + px * sp + py * cp;
				} else if (roll < 0.54) {
					float twist = sin(u * 3.1415926 * 2.0) * 0.22 * env * body;
					float ct = cos(twist);
					float stw = sin(twist);
					float tx = VERTEX.x;
					float tz = VERTEX.z;
					VERTEX.x = tx * ct - tz * stw;
					VERTEX.z = tx * stw + tz * ct;
				}

				float c = cos(look);
				float s = sin(look);
				float hx = VERTEX.x - neck_x;
				float hz = VERTEX.z;
				VERTEX.x = neck_x + hx * c - hz * s;
				VERTEX.z = hx * s + hz * c;
			} else if (move_style == 3) {
				// The head turns as one piece from the neck up (see the human idle), keeping
				// out the collar's corners, the swords and bowstring in front and the elf
				// archer's quiver behind. The twist turns the cape with the shoulders it hangs
				// from, as in the elf's attacks, instead of stretching it.
				float hb = idle_style == 6 ? 1.12 : 1.16;
				float head_mask = smoothstep(hb, hb + 0.05, VERTEX.y)
						* (1.0 - smoothstep(0.16, 0.20, abs(VERTEX.z)) * (1.0 - step(hb + 0.06, VERTEX.y)))
						* (1.0 - smoothstep(0.22, 0.28, VERTEX.x))
						* (1.0 - smoothstep(-0.10, -0.13, VERTEX.x) * smoothstep(0.08, 0.11, VERTEX.z) * (1.0 - step(1.33, VERTEX.y)));
				float e_cape = smoothstep(-0.17, -0.24, VERTEX.x) * smoothstep(0.30, 0.40, VERTEX.y);
				float wb = idle_style == 6 ? 0.52 : 0.60;
				float e_body = max(smoothstep(wb, wb + 0.14, VERTEX.y), e_cape);
				if (piece >= 0) {
					// The painted dancer: his head by piece (his long hair and the points of
					// his swords are as high as his face), his turn above his belt.
					head_mask = piece == 2 ? smoothstep(1.17, 1.24, VERTEX.y) : 0.0;
					e_body = smoothstep(0.74, 0.90, VERTEX.y);
				}
				float cape_mask = smoothstep(-0.08, -0.35, VERTEX.x) * smoothstep(0.35, 0.70, VERTEX.y);

				float breath = sin(clock * 2.3 + phase);
				VERTEX.y += breath * 0.016 * upper;
				VERTEX.z += sin(clock * 1.4 + phase * 1.6) * 0.014 * upper;
				float wind = sin(clock * 3.2 + phase + VERTEX.y * 2.5);
				VERTEX.z += wind * 0.042 * cape_mask;
				VERTEX.y += cos(clock * 2.7 + phase) * 0.018 * cape_mask;

				float look = sin(clock * 1.0 + phase * 2.1) * 0.14 * head_mask;

				float slot_len = 5.0;
				float st = clock + fract(id * 0.754877) * slot_len * 3.0;
				float slot = floor(st / slot_len);
				float u = fract(st / slot_len);
				float env = smoothstep(0.0, 0.18, u) * (1.0 - smoothstep(0.80, 1.0, u));
				float roll = hash12(vec2(id * 0.319, slot));
				// Ranged soldiers keep to the small gestures (see the human idle): no twist.
				if (idle_style >= 4 && idle_style != 10) roll = 0.20 + roll * 0.80;

				if (roll < 0.20) {
					float twist = sin(u * 3.1415926 * 2.0) * 0.34 * env * e_body;
					float ct = cos(twist);
					float stw = sin(twist);
					float tx = VERTEX.x;
					float tz = VERTEX.z;
					VERTEX.x = tx * ct - tz * stw;
					VERTEX.z = tx * stw + tz * ct;
					VERTEX.y += sin(u * 3.1415926) * env * 0.10 * weapon_mask;
				} else if (roll < 0.42) {
					look += sin(u * 3.1415926 * 2.0) * 0.48 * env * head_mask;
				} else if (roll < 0.56) {
					float dip = sin(u * 3.1415926 * 2.0) * env;
					VERTEX.y -= abs(dip) * 0.065 * upper;
					VERTEX.x += abs(dip) * 0.06 * torso_up;
				}

				float c = cos(look);
				float s = sin(look);
				float hx = VERTEX.x - 0.04;
				float hz = VERTEX.z;
				VERTEX.x = 0.04 + hx * c - hz * s;
				VERTEX.z = hx * s + hz * c;
			}
		}

		// A blow rocks the upper body back about the waist (a rider about the saddle, so the
		// mount stays put) and it comes back as the flash fades, instead of jumping out and in.
		if (hit_amount > 0.0) {
			bool mounted = idle_style >= 7 && idle_style <= 9;
			float pivot = mounted ? 1.12 : 0.55;
			float band = mounted ? saddle_up : torso_up;
			float recoil = hit_amount * hit_amount * (mounted ? 0.16 : 0.24) * band;
			float rc = cos(recoil);
			float rs = sin(recoil);
			float fx = VERTEX.x;
			float fy = VERTEX.y - pivot;
			VERTEX.x = fx * rc - fy * rs;
			VERTEX.y = pivot + fx * rs + fy * rc;
		}
	}
}

void fragment() {
	float p = floor(v_custom.a + 0.5);
	float shade = mod(p, 64.0) / 63.0;
	float flags = floor(p / 4096.0);
	float selected = mod(flags, 2.0);
	float hit_flash = mod(floor(flags / 4.0), 2.0);
	float hit_level = mod(floor(flags / 32.0), 8.0);
	float hit_amount = hit_flash * (hit_level > 0.5 ? hit_level / 7.0 : 1.0);
	// Orcs, their archers and warg riders, and goblins bleed green: the flash and the
	// grime follow the blood.
	bool green_blood = idle_style == 2 || idle_style == 5 || idle_style == 8 || idle_style >= 10;

	vec3 team_srgb = v_custom.rgb;
	float blood_red = 0.0;
	float blood_green = 0.0;
	float pattern = 0.0;
	if (blood_coded) {
		blood_red = floor(v_custom.r) / 15.0;
		blood_green = floor(v_custom.g) / 15.0;
		// The blue whole part may also carry the soldier's number (see vertex()): the
		// splatter only ever used sixteen patterns, so keep it to those.
		pattern = mod(floor(v_custom.b), 16.0);
		team_srgb = (fract(v_custom.rgb) - 0.25) * 2.0;
	}
	vec3 team_linear = pow(max(team_srgb, vec3(0.0)), vec3(2.2));
	// What the surface is painted, and how much of it is its own colour (1) and not the side's (0).
	vec3 pigment = COLOR.rgb;
	float natural = UV.x;
	if (painted) {
		vec4 texel = texture(paint_map, UV);
		pigment = texel.rgb;
		natural = texel.a;
	}
	vec3 base = mix(pigment * team_linear, pigment, natural);

	// Blood from the fighting: splatter that spreads over the body as more lands on it,
	// thickest on the front, the upper body and the weapon. Each soldier has its own pattern.
	float wet = 0.0;
	if (blood_red + blood_green > 0.0) {
		vec3 at = v_model + vec3(pattern * 3.7, pattern * 1.3, pattern * 5.1);
		float where_it_lands = 0.10 * smoothstep(-0.10, 0.30, v_model.x) + 0.08 * smoothstep(0.30, 1.00, v_model.y) - 0.08;
		float n_red = 0.65 * splat_noise(at * 7.0) + 0.35 * splat_noise(at * 17.0) + where_it_lands;
		float n_green = 0.65 * splat_noise(at * 7.0 + 41.0) + 0.35 * splat_noise(at * 17.0 + 23.0) + where_it_lands;
		// Even a soldier wearing all the blood he can is about half covered, so the
		// side's colour still shows and a melee does not turn into one red mass.
		float red_edge = 1.0 - blood_red * 0.52;
		float green_edge = 1.0 - blood_green * 0.52;
		float red = blood_red > 0.0 ? smoothstep(red_edge - 0.03, red_edge + 0.05, n_red) : 0.0;
		float green = blood_green > 0.0 ? smoothstep(green_edge - 0.03, green_edge + 0.05, n_green) : 0.0;
		base = mix(base, vec3(0.17, 0.004, 0.007), red * 0.92);
		base = mix(base, vec3(0.02, 0.10, 0.015), green * 0.92);
		wet = max(red, green);
	}

	// Progressive blood-soaked grime on wounded soldiers (crimson, or green-black for the
	// green-blooded), over the body from the knees to the neck. The band is at the height
	// of each kind's own body: a rider's from the mount's back to his shoulders, a goblin
	// raider's lower down (the shaman stands about as tall as a man).
	if (idle_style > 0 && shade < 0.90) {
		float wound = clamp((0.90 - shade) * 1.4, 0.0, 0.55);
		float lo = 0.25;
		float hi = 1.05;
		if (idle_style >= 7 && idle_style <= 9) {
			lo = 0.80;
			hi = 1.62;
		} else if (idle_style == 10) {
			lo = 0.20;
			hi = 0.78;
		}
		float torso_band = smoothstep(lo, lo + 0.40, v_local_y) * (1.0 - smoothstep(hi, hi + 0.25, v_local_y));
		vec3 grime = green_blood ? vec3(0.02, 0.07, 0.01) : vec3(0.18, 0.006, 0.008);
		base = mix(base, grime, wound * torso_band);
	}

	// Picked soldiers glow a warm pale gold: selection is by the soldier now, so each
	// one has to show it clearly by itself.
	vec3 shaded = base * shade;
	// The look in use may darken the living toward the ground, which sits a figure on
	// the field instead of on top of it. (The fallen lie flat: there is no "toward the
	// ground" along their bodies.)
	if (idle_style > 0) {
		shaded *= mix(1.0 - look_unit_style.w, 1.0, smoothstep(0.0, 0.62, v_local_y));
	}
	vec3 lit = mix(shaded, vec3(1.0, 0.93, 0.62), selected * 0.34);

	// A landed blow flashes the soldier in his blood's colour so it shows at battle zoom.
	// It fades out over the flash (SoldierLayer sends how much is left), so a soldier
	// hit several times a second pulses instead of strobing on and off.
	if (hit_amount > 0.0) {
		vec3 flash_col = green_blood ? vec3(0.35, 0.85, 0.25) : vec3(0.95, 0.28, 0.22);
		lit = mix(lit, flash_col, 0.62 * hit_amount);
	}

	// Bare iron (spearheads, helmets, blades) shines and glints if the look says so;
	// blood on it dulls it again.
	float iron = look_iron(pigment, natural) * (1.0 - wet);
	ALBEDO = lit;
	ROUGHNESS = mix(mix(0.78, 0.32, wet), 0.34, iron);
	METALLIC = iron * 0.9;
}
