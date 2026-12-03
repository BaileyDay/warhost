shader_type spatial;
render_mode diffuse_lambert;

// Batched soldier & gib shader for MultiMeshInstance3D.
//   COLOR.rgb           = mesh vertex colour (linear, from glTF)
//   UV.x                = natural-material mask (0.0 = team-tinted cloth, 1.0 = natural skin/straw/wood/iron)
//   INSTANCE_CUSTOM.rgb = team colour (sRGB, picked by eye)
//   INSTANCE_CUSTOM.a   = bit-packed integer:
//                         shadeQ (0..63) + atkQ (0..63) * 64 + flags * 4096
//                         flags = selected (1) + moving (2) + hit_flash (4) + atk_id * 8  (atk_id: 0=none, 1=Atk1, 2=Atk2)
//
//   idle_style: 0 = static (fallen bodies & gibs), 1 = Human peasant, 2 = Orc brute, 3 = Elf blade-dancer

uniform int idle_style = 0;
// Set on the material for the fallen. Their INSTANCE_CUSTOM.a reuses the attack fields:
// atkQ is how limp the body has gone (0 = still stiff, 63 = fully slack) and atk_id is a
// pose number (0..255) that picks how this one body's limbs end up.
uniform bool ragdoll = false;
// Set on the soldiers' materials (living and fallen), not on gibs. The instance colour then
// carries more than the side's colour: each channel is  whole + 0.25 + 0.5 * colour, where
// the whole part of r is how much red blood the soldier wears (0..15), of g how much orc
// green, and of b a number that picks its own splatter pattern.
uniform bool blood_coded = false;

varying vec4 v_custom;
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

float hash12(vec2 p) {
	vec3 p3 = fract(vec3(p.xyx) * 0.1031);
	p3 += dot(p3, p3.yzx + 33.33);
	return fract((p3.x + p3.y) * p3.z);
}

void vertex() {
	v_custom = INSTANCE_CUSTOM;
	v_local_y = VERTEX.y;
	v_model = VERTEX;

	if (ragdoll) {
		// ==================== THE FALLEN: A BODY WITH NO STRENGTH IN IT ====================
		// The models have no skeleton, so the joints are bands of the mesh: knees, hips,
		// waist, neck and the weapon arm each turn about a pivot by an amount picked per
		// body, growing as the body goes down. (Model space: x forward, y up, z across.)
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
		vec3 v = VERTEX;

		// The weapon arm drops: down along the body for most, flung up past the head for some.
		// (A full quarter turn or close to it: anything less leaves a pitchfork standing
		// up out of a body that is lying on its back.)
		float arm = smoothstep(0.16, 0.42, v.x) * smoothstep(0.25, 0.80, v.y);
		float arm_angle = (r_arm < 0.3 ? mix(1.35, 1.65, r_arm / 0.3) : -mix(1.35, 1.7, r_arm)) * limp * arm;
		vec2 a = vec2(v.x - 0.10, v.y - 1.00);
		v.x = 0.10 + a.x * cos(arm_angle) - a.y * sin(arm_angle);
		v.y = 1.00 + a.x * sin(arm_angle) + a.y * cos(arm_angle);

		// The head lolls to one side.
		float neck = smoothstep(1.12, 1.26, v.y);
		float head_angle = mix(-0.7, 0.7, r_head) * limp * neck;
		vec2 h = vec2(v.y - 1.15, v.z);
		v.y = 1.15 + h.x * cos(head_angle) - h.y * sin(head_angle);
		v.z = h.x * sin(head_angle) + h.y * cos(head_angle);

		// The back folds at the waist and the shoulders twist round.
		float above = smoothstep(0.50, 0.72, v.y);
		float bend = mix(-0.30, 0.55, r_bend) * limp * above;
		vec2 w = vec2(v.x, v.y - 0.58);
		v.x = w.x * cos(bend) - w.y * sin(bend);
		v.y = 0.58 + w.x * sin(bend) + w.y * cos(bend);
		float twist = mix(-0.6, 0.6, r_twist) * limp * above;
		vec2 t = vec2(v.x, v.z);
		v.x = t.x * cos(twist) - t.y * sin(twist);
		v.z = t.x * sin(twist) + t.y * cos(twist);

		// Each leg on its own: the knee gives, the hip swings, the feet fall apart.
		float side = v.z < 0.0 ? -1.0 : 1.0;
		float r_leg = side < 0.0 ? r_leg_a : r_leg_b;
		float r_knee = side < 0.0 ? r_knee_a : r_knee_b;
		float shin = 1.0 - smoothstep(0.20, 0.32, v.y);
		float knee = -mix(0.0, 1.1, r_knee) * limp * shin;
		vec2 k = vec2(v.x, v.y - 0.27);
		v.x = k.x * cos(knee) - k.y * sin(knee);
		v.y = 0.27 + k.x * sin(knee) + k.y * cos(knee);
		float leg = 1.0 - smoothstep(0.40, 0.58, v.y);
		float hip = mix(-0.35, 0.8, r_leg) * limp * leg;
		vec2 l = vec2(v.x, v.y - 0.56);
		v.x = l.x * cos(hip) - l.y * sin(hip);
		v.y = 0.56 + l.x * sin(hip) + l.y * cos(hip);
		float splay = -side * mix(0.0, 0.4, r_leg_a + r_leg_b - 2.0 * r_leg_a * r_leg_b) * limp * leg;
		vec2 sp = vec2(v.y - 0.56, v.z);
		v.y = 0.56 + sp.x * cos(splay) - sp.y * sin(splay);
		v.z = sp.x * sin(splay) + sp.y * cos(splay);

		VERTEX = v;
	}

	if (idle_style > 0) {
		float id = float(INSTANCE_ID);
		float phase = id * 1.6180339;

		float p = floor(INSTANCE_CUSTOM.a + 0.5);
		float atk_t = mod(floor(p / 64.0), 64.0) / 63.0;
		float flags = floor(p / 4096.0);
		float moving = mod(floor(flags / 2.0), 2.0);
		float hit_flash = mod(floor(flags / 4.0), 2.0);
		float atk_id = floor(flags / 8.0);

		float upper = smoothstep(0.25, 0.95, VERTEX.y);
		float torso_up = smoothstep(0.50, 0.72, VERTEX.y);
		float weapon_mask = smoothstep(0.20, 0.70, VERTEX.x) * upper;

		if (atk_id > 0.5) {
			// ==================== FACTION ATTACK ANIMATIONS (2 EACH) ====================
			float wind = smoothstep(0.0, 0.22, atk_t) * (1.0 - smoothstep(0.22, 0.34, atk_t));
			float strike = smoothstep(0.20, 0.36, atk_t) * (1.0 - smoothstep(0.42, 1.0, atk_t));
			float snap = strike - wind * 0.45;

			if (idle_style == 1) {
				if (atk_id < 1.5) {
					// Human Attack 1: Forward Lunge & Pitchfork Thrust
					VERTEX.x += snap * 0.38 * torso_up + strike * 0.15 * weapon_mask;
					VERTEX.y -= strike * 0.06 * torso_up;
					float pitch = -snap * 0.20 * torso_up;
					float cp = cos(pitch);
					float sp = sin(pitch);
					float px = VERTEX.x;
					float py = VERTEX.y - 0.55;
					VERTEX.x = px * cp - py * sp;
					VERTEX.y = 0.55 + px * sp + py * cp;
				} else {
					// Human Attack 2: Overhead Pitchfork Slam
					float pitch = (wind * 0.60 - strike * 0.48) * torso_up;
					float cp = cos(pitch);
					float sp = sin(pitch);
					float px = VERTEX.x;
					float py = VERTEX.y - 0.58;
					VERTEX.x = px * cp - py * sp;
					VERTEX.y = 0.58 + px * sp + py * cp;
					VERTEX.x += strike * 0.24 * torso_up;
					VERTEX.y += wind * 0.09 * upper;
				}
			} else if (idle_style == 2) {
				if (atk_id < 1.5) {
					// Orc Attack 1: Brutal Overhead Cleave
					float pitch = (wind * 0.75 - strike * 0.62) * torso_up;
					float cp = cos(pitch);
					float sp = sin(pitch);
					float px = VERTEX.x;
					float py = VERTEX.y - 0.62;
					VERTEX.x = px * cp - py * sp;
					VERTEX.y = 0.62 + px * sp + py * cp;
					VERTEX.x += strike * 0.28 * torso_up;
					VERTEX.y += wind * 0.14 - strike * 0.07 * upper;
				} else {
					// Orc Attack 2: Savage Horizontal Cleaver Sweep
					float yaw = (-wind * 0.70 + strike * 0.88) * torso_up;
					float cy = cos(yaw);
					float sy = sin(yaw);
					float tx = VERTEX.x;
					float tz = VERTEX.z;
					VERTEX.x = tx * cy - tz * sy;
					VERTEX.z = tx * sy + tz * cy;
					VERTEX.x += strike * 0.22 * torso_up;
					float roll = strike * 0.24 * torso_up;
					float cr = cos(roll);
					float sr = sin(roll);
					float rz = VERTEX.z;
					float ry = VERTEX.y - 0.60;
					VERTEX.z = rz * cr - ry * sr;
					VERTEX.y = 0.60 + rz * sr + ry * cr;
				}
			} else if (idle_style == 3) {
				float cape_mask = smoothstep(-0.08, -0.35, VERTEX.x) * smoothstep(0.35, 0.70, VERTEX.y);
				if (atk_id < 1.5) {
					// Elf Attack 1: Lightning Twin Cross-Slash
					float yaw = (-wind * 0.55 + strike * 0.82) * torso_up;
					float cy = cos(yaw);
					float sy = sin(yaw);
					float tx = VERTEX.x;
					float tz = VERTEX.z;
					VERTEX.x = tx * cy - tz * sy;
					VERTEX.z = tx * sy + tz * cy;
					VERTEX.x += strike * 0.28 * torso_up;
					VERTEX.y += strike * 0.06 * weapon_mask;
					VERTEX.z -= strike * 0.15 * cape_mask;
				} else {
					// Elf Attack 2: Razor-Fast 360° Whirlwind Blade Spin
					float spin_u = smoothstep(0.0, 0.88, atk_t);
					float angle = spin_u * 6.2831853 * torso_up;
					float cs = cos(angle);
					float sn = sin(angle);
					float tx = VERTEX.x;
					float tz = VERTEX.z;
					VERTEX.x = tx * cs - tz * sn;
					VERTEX.z = tx * sn + tz * cs;
					float dart = sin(atk_t * 3.1415926);
					VERTEX.x += dart * 0.22 * upper;
					VERTEX.y += dart * 0.13;
				}
			}
		} else if (moving > 0.5) {
			// ==================== FACTION RUNNING ANIMATIONS ====================
			float leg_mask = 1.0 - smoothstep(0.32, 0.48, VERTEX.y);
			float foot_lift = 1.0 - smoothstep(0.10, 0.34, VERTEX.y);
			float side_sign = clamp(VERTEX.z * 24.0, -1.0, 1.0);

			if (idle_style == 1) {
				float t = TIME * 11.5 + phase;
				float stride = sin(t);
				float bounce = abs(stride);

				float leg_swing = stride * side_sign;
				VERTEX.x += leg_swing * 0.17 * leg_mask;
				VERTEX.y += max(0.0, leg_swing) * 0.09 * foot_lift;

				float lean = -0.15 * torso_up;
				float cl = cos(lean);
				float sl = sin(lean);
				float lx = VERTEX.x;
				float ly = VERTEX.y - 0.52;
				VERTEX.x = lx * cl - ly * sl;
				VERTEX.y = 0.52 + lx * sl + ly * cl;

				float twist = -stride * 0.14 * torso_up;
				float ct = cos(twist);
				float st = sin(twist);
				float tx = VERTEX.x;
				float tz = VERTEX.z;
				VERTEX.x = tx * ct - tz * st;
				VERTEX.z = tx * st + tz * ct;
				VERTEX.z += stride * 0.045 * upper;

				VERTEX.y += bounce * 0.085 + sin(t * 2.0 - 0.5) * 0.03 * weapon_mask;
			} else if (idle_style == 2) {
				float t = TIME * 8.8 + phase;
				float stride = sin(t);
				float stomp = abs(stride);

				float leg_swing = stride * side_sign;
				VERTEX.x += leg_swing * 0.20 * leg_mask;
				VERTEX.y += max(0.0, leg_swing) * 0.11 * foot_lift;

				float lean = (-0.22 - stomp * 0.06) * torso_up;
				float cl = cos(lean);
				float sl = sin(lean);
				float lx = VERTEX.x;
				float ly = VERTEX.y - 0.58;
				VERTEX.x = lx * cl - ly * sl;
				VERTEX.y = 0.58 + lx * sl + ly * cl;

				float roll = stride * 0.14 * torso_up;
				float cr = cos(roll);
				float sr = sin(roll);
				float rz = VERTEX.z;
				float ry = VERTEX.y - 0.58;
				VERTEX.z = rz * cr - ry * sr;
				VERTEX.y = 0.58 + rz * sr + ry * cr;

				float twist = -stride * 0.18 * torso_up;
				float ct = cos(twist);
				float st = sin(twist);
				float tx = VERTEX.x;
				float tz = VERTEX.z;
				VERTEX.x = tx * ct - tz * st;
				VERTEX.z = tx * st + tz * ct;

				VERTEX.y += stomp * 0.11 + sin(t * 2.0 - 0.7) * 0.05 * weapon_mask;
			} else if (idle_style == 3) {
				float t = TIME * 14.5 + phase;
				float stride = sin(t);
				float glide = abs(stride);
				float cape_mask = smoothstep(-0.08, -0.35, VERTEX.x) * smoothstep(0.35, 0.70, VERTEX.y);

				float leg_swing = stride * side_sign;
				VERTEX.x += leg_swing * 0.22 * leg_mask;
				VERTEX.y += max(0.0, leg_swing) * 0.10 * foot_lift;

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

				VERTEX.x -= 0.14 * cape_mask;
				VERTEX.y += (0.08 + sin(t * 1.4 + VERTEX.y * 3.0) * 0.04) * cape_mask;
				VERTEX.z += sin(t * 1.1 + VERTEX.y * 2.5) * 0.07 * cape_mask;

				VERTEX.y += glide * 0.055;
			}
		} else {
			// ==================== FACTION IDLE ANIMATIONS ====================
			if (idle_style == 1) {
				float head_mask = smoothstep(1.05, 1.22, VERTEX.y);

				float breath = sin(TIME * 2.1 + phase);
				VERTEX.y += breath * 0.024 * upper;
				VERTEX.z += sin(TIME * 1.15 + phase * 1.73) * 0.032 * upper;
				VERTEX.y += sin(TIME * 2.1 + phase - 0.55) * 0.030 * weapon_mask;
				float look = sin(TIME * 0.85 + phase * 2.31) * 0.16 * head_mask;

				float slot_len = 5.2;
				float st = TIME + fract(id * 0.381966) * slot_len * 3.0;
				float slot = floor(st / slot_len);
				float u = fract(st / slot_len);
				float env = smoothstep(0.0, 0.16, u) * (1.0 - smoothstep(0.80, 1.0, u));
				float roll = hash12(vec2(id * 0.137, slot));

				if (roll < 0.18) {
					float pump = 0.55 + 0.45 * abs(sin(u * 3.1415926 * 3.0));
					float pitch = env * pump * 0.52 * torso_up;
					float cp = cos(pitch);
					float sp = sin(pitch);
					float px = VERTEX.x;
					float py = VERTEX.y - 0.58;
					VERTEX.x = px * cp - py * sp;
					VERTEX.y = 0.58 + px * sp + py * cp;
					VERTEX.y += abs(sin(u * 3.1415926 * 3.0)) * env * 0.14;
				} else if (roll < 0.32) {
					float thrust = max(0.0, sin(u * 3.1415926 * 2.0)) * env;
					VERTEX.x += thrust * 0.18 * torso_up;
					VERTEX.y -= thrust * 0.04 * torso_up;
				} else if (roll < 0.50) {
					look += sin(u * 3.1415926 * 2.0) * 0.42 * env * head_mask;
				}

				float c = cos(look);
				float s = sin(look);
				float hx = VERTEX.x - 0.04;
				float hz = VERTEX.z;
				VERTEX.x = 0.04 + hx * c - hz * s;
				VERTEX.z = hx * s + hz * c;
			} else if (idle_style == 2) {
				float head_mask = smoothstep(1.14, 1.32, VERTEX.y) * smoothstep(0.05, 0.20, VERTEX.x);

				float breath = sin(TIME * 1.55 + phase);
				VERTEX.y += breath * 0.036 * upper;
				VERTEX.z += sin(TIME * 0.95 + phase * 1.41) * 0.044 * upper;
				VERTEX.y += sin(TIME * 1.55 + phase - 0.4) * 0.038 * weapon_mask;
				float look = sin(TIME * 0.75 + phase * 1.9) * 0.14 * head_mask;

				float slot_len = 5.6;
				float st = TIME + fract(id * 0.618034) * slot_len * 3.0;
				float slot = floor(st / slot_len);
				float u = fract(st / slot_len);
				float env = smoothstep(0.0, 0.14, u) * (1.0 - smoothstep(0.82, 1.0, u));
				float roll = hash12(vec2(id * 0.271, slot));

				if (roll < 0.22) {
					float shake = 0.75 + 0.25 * sin(u * 3.1415926 * 7.0);
					float pitch = env * shake * 0.48 * torso_up;
					float cp = cos(pitch);
					float sp = sin(pitch);
					float px = VERTEX.x;
					float py = VERTEX.y - 0.62;
					VERTEX.x = px * cp - py * sp;
					VERTEX.y = 0.62 + px * sp + py * cp;
					VERTEX.z += sin(u * 3.1415926 * 10.0) * env * 0.025 * torso_up;
				} else if (roll < 0.38) {
					float chop = sin(u * 3.1415926 * 2.0) * env;
					float pitch = -chop * 0.28 * torso_up;
					float cp = cos(pitch);
					float sp = sin(pitch);
					float px = VERTEX.x;
					float py = VERTEX.y - 0.62;
					VERTEX.x = px * cp - py * sp;
					VERTEX.y = 0.62 + px * sp + py * cp;
				} else if (roll < 0.54) {
					float twist = sin(u * 3.1415926 * 2.0) * 0.22 * env * torso_up;
					float ct = cos(twist);
					float stw = sin(twist);
					float tx = VERTEX.x;
					float tz = VERTEX.z;
					VERTEX.x = tx * ct - tz * stw;
					VERTEX.z = tx * stw + tz * ct;
				}

				float c = cos(look);
				float s = sin(look);
				float hx = VERTEX.x - 0.22;
				float hz = VERTEX.z;
				VERTEX.x = 0.22 + hx * c - hz * s;
				VERTEX.z = hx * s + hz * c;
			} else if (idle_style == 3) {
				float head_mask = smoothstep(1.20, 1.36, VERTEX.y);
				float cape_mask = smoothstep(-0.08, -0.35, VERTEX.x) * smoothstep(0.35, 0.70, VERTEX.y);

				float breath = sin(TIME * 2.3 + phase);
				VERTEX.y += breath * 0.016 * upper;
				VERTEX.z += sin(TIME * 1.4 + phase * 1.6) * 0.014 * upper;
				float wind = sin(TIME * 3.2 + phase + VERTEX.y * 2.5);
				VERTEX.z += wind * 0.042 * cape_mask;
				VERTEX.y += cos(TIME * 2.7 + phase) * 0.018 * cape_mask;

				float look = sin(TIME * 1.0 + phase * 2.1) * 0.14 * head_mask;

				float slot_len = 5.0;
				float st = TIME + fract(id * 0.754877) * slot_len * 3.0;
				float slot = floor(st / slot_len);
				float u = fract(st / slot_len);
				float env = smoothstep(0.0, 0.18, u) * (1.0 - smoothstep(0.80, 1.0, u));
				float roll = hash12(vec2(id * 0.319, slot));

				if (roll < 0.20) {
					float twist = sin(u * 3.1415926 * 2.0) * 0.34 * env * torso_up;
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

		// Hit recoil flinch: snaps upper body sharply backward on impact!
		if (hit_flash > 0.5) {
			VERTEX.x -= 0.16 * torso_up;
			VERTEX.y += 0.05 * upper;
		}
	}
}

void fragment() {
	float p = floor(v_custom.a + 0.5);
	float shade = mod(p, 64.0) / 63.0;
	float flags = floor(p / 4096.0);
	float selected = mod(flags, 2.0);
	float hit_flash = mod(floor(flags / 4.0), 2.0);

	vec3 team_srgb = v_custom.rgb;
	float blood_red = 0.0;
	float blood_green = 0.0;
	float pattern = 0.0;
	if (blood_coded) {
		blood_red = floor(v_custom.r) / 15.0;
		blood_green = floor(v_custom.g) / 15.0;
		pattern = floor(v_custom.b);
		team_srgb = (fract(v_custom.rgb) - 0.25) * 2.0;
	}
	vec3 team_linear = pow(max(team_srgb, vec3(0.0)), vec3(2.2));
	vec3 base = mix(COLOR.rgb * team_linear, COLOR.rgb, UV.x);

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

	// Progressive blood-soaked grime on wounded soldiers (crimson for Humans/Elves, green-black for Orcs).
	if (idle_style > 0 && shade < 0.90) {
		float wound = clamp((0.90 - shade) * 1.4, 0.0, 0.55);
		float torso_band = smoothstep(0.25, 0.65, v_local_y) * (1.0 - smoothstep(1.05, 1.30, v_local_y));
		vec3 grime = (idle_style == 2) ? vec3(0.02, 0.07, 0.01) : vec3(0.18, 0.006, 0.008);
		base = mix(base, grime, wound * torso_band);
	}

	vec3 lit = base * shade + vec3(selected * 0.14);

	// Bright impact hit-flash so every landed blow pops even at battle zoom!
	if (hit_flash > 0.5) {
		vec3 flash_col = (idle_style == 2) ? vec3(0.35, 0.85, 0.25) : vec3(0.95, 0.28, 0.22);
		lit = mix(lit, flash_col, 0.62);
	}

	ALBEDO = lit;
	ROUGHNESS = mix(0.78, 0.32, wet);
}
