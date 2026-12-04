shader_type spatial;
render_mode diffuse_lambert;

// The battlefield floor. Colour comes from layered noise in world space (so it never
// tiles or stretches), darkened to bare earth under woods and to scree around rock.

// Red = woodland, green = rock. One texel per map cell.
uniform sampler2D terrain_kinds : filter_linear, repeat_disable, hint_default_black;
// How much each spot is town ground, and whose: red = humans, green = orcs, blue = elves,
// 0 in open country rising smoothly to 1 beside a building. One texel per map cell.
uniform sampler2D town_ground : filter_linear, repeat_disable, hint_default_black;
uniform vec2 map_size = vec2(512.0, 512.0);

uniform vec3 grass_light : source_color = vec3(0.40, 0.60, 0.17);
uniform vec3 grass_dark : source_color = vec3(0.24, 0.45, 0.13);
uniform vec3 dry_grass : source_color = vec3(0.55, 0.60, 0.20);
uniform vec3 earth : source_color = vec3(0.42, 0.34, 0.22);
uniform vec3 forest_floor : source_color = vec3(0.24, 0.27, 0.13);
uniform vec3 scree : source_color = vec3(0.45, 0.43, 0.38);

// ---- what the look in use adds (view/Looks.cs). All zero is the plain classic ground. ----
// Fine grain in the colour: tufts, strokes and pebbles, from a tiling noise picture.
uniform float detail = 0.0;
// How much the same grain catches the light as bumps.
uniform float relief = 0.0;
// Bands of brighter grass sweeping across the field with the wind.
uniform float sheen = 0.0;
// Which way the wind blows over the ground, and how fast, in metres a second.
// (Slow on purpose, under a metre a second. These bands are what the eye takes for cloud
// shadows racing over the field: at 3 m a second, with the ripples half as fast again,
// the owner still called them "way too fast".)
uniform vec2 wind = vec2(0.77, 0.46);
// Grey noise that tiles, and the same noise as a bump map. Mipmapped, so the grain melts
// away by itself with distance instead of sparkling.
uniform sampler2D grain : filter_linear_mipmap_anisotropic, repeat_enable, hint_default_white;
uniform sampler2D grain_bumps : filter_linear_mipmap_anisotropic, repeat_enable, hint_normal;

varying vec3 world_position;

// Colours written in the shader are taken as they are, not as the eye-picked colours the
// uniforms above are. This turns an eye-picked colour into what the shader works in.
vec3 picked(float r, float g, float b) {
	return pow(vec3(r, g, b), vec3(2.2));
}

float hash(vec2 p) {
	vec3 q = fract(vec3(p.xyx) * 0.1031);
	q += dot(q, q.yzx + 33.33);
	return fract((q.x + q.y) * q.z);
}

vec2 gradient(vec2 cell) {
	float angle = hash(cell) * 6.2831853;
	return vec2(cos(angle), sin(angle));
}

// Gradient noise in 0..1. Unlike blending one random value per grid square, this has
// no flat squares in it, so the patches it makes do not look like tiles.
float smooth_noise(vec2 p) {
	vec2 i = floor(p);
	vec2 f = fract(p);
	vec2 u = f * f * f * (f * (f * 6.0 - 15.0) + 10.0);
	float a = dot(gradient(i), f);
	float b = dot(gradient(i + vec2(1.0, 0.0)), f - vec2(1.0, 0.0));
	float c = dot(gradient(i + vec2(0.0, 1.0)), f - vec2(0.0, 1.0));
	float d = dot(gradient(i + vec2(1.0, 1.0)), f - vec2(1.0, 1.0));
	return mix(mix(a, b, u.x), mix(c, d, u.x), u.y) * 0.7 + 0.5;
}

float layered_noise(vec2 p) {
	// Each layer is turned as well as shrunk, so the layers never line up.
	const mat2 turn = mat2(vec2(0.8, 0.6), vec2(-0.6, 0.8));
	float total = 0.0;
	float size = 0.5;
	for (int i = 0; i < 4; i++) {
		total += smooth_noise(p) * size;
		p = turn * p * 2.03 + vec2(17.0, 31.0);
		size *= 0.5;
	}
	return total / 0.9375;
}

void vertex() {
	world_position = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
	vec2 p = world_position.xz;
	// Bend the coordinates a little first, so patches wander instead of sitting round.
	vec2 bent = p + 14.0 * (vec2(smooth_noise(p * 0.021), smooth_noise(p * 0.021 + vec2(9.2, 3.7))) - 0.5);
	float broad = layered_noise(bent * 0.011);
	float medium = layered_noise(bent * 0.05 + vec2(40.0, 9.0));
	float fine = smooth_noise(p * 1.1);

	vec3 colour = mix(grass_dark, grass_light, smoothstep(0.36, 0.64, broad));
	colour = mix(colour, dry_grass, smoothstep(0.52, 0.70, medium) * 0.45);
	// Worn patches of bare earth.
	float bare = smoothstep(0.60, 0.70, medium * 0.5 + broad * 0.5) * 0.65;
	colour = mix(colour, earth, bare);

	vec2 uv = p / map_size;
	vec3 kinds = texture(terrain_kinds, uv).rgb;
	// Break up the straight cell edges with a little noise.
	float ragged = (medium - 0.5) * 0.5;
	float wooded = smoothstep(0.25, 0.75, kinds.r + ragged) * 0.85;
	float stony = smoothstep(0.25, 0.75, kinds.g + ragged) * 0.85;
	colour = mix(colour, forest_floor, wooded);
	colour = mix(colour, scree, stony);
	float trodden = 0.0;        // how much of this spot is town ground
	float mossy = 0.0;          // and how much of that is an elf town's, which is all growth
	// ---- town ground: each people's own, worn into the country round it ----
	vec3 town = texture(town_ground, uv).rgb;
	float settled = town.r + town.g + town.b;
	if (settled > 0.003) {
		float patchy = layered_noise(p * 0.16 + vec2(5.0, 71.0));
		float speckle = smooth_noise(p * 0.9 + vec2(31.0, 4.0));

		// Humans: trodden earth, paler where the paths are most walked, straw-coloured at the fringe.
		vec3 human = mix(earth * 1.05, picked(0.60, 0.50, 0.34), smoothstep(0.42, 0.66, patchy));
		human = mix(human, dry_grass * 0.95, smoothstep(0.60, 0.20, settled) * 0.35);
		// Orcs: scorched ground. Dark ash, blacker in blotches, with rusty burnt patches.
		vec3 orc = mix(picked(0.27, 0.215, 0.18), picked(0.13, 0.115, 0.105), smoothstep(0.45, 0.70, patchy));
		orc = mix(orc, picked(0.45, 0.21, 0.11), smoothstep(0.66, 0.80, speckle) * 0.75);
		// Elves: no bare earth at all. Deep moss and bright clover, flecked with pale blossom.
		vec3 elf = mix(picked(0.17, 0.40, 0.21), picked(0.42, 0.63, 0.30), smoothstep(0.38, 0.66, patchy));
		elf = mix(elf, picked(0.93, 0.90, 0.70), smoothstep(0.76, 0.82, smooth_noise(p * 2.6 + vec2(3.0, 19.0))) * 0.85);

		vec3 ground = (human * town.r + orc * town.g + elf * town.b) / settled;

		// How much of it shows. The strength already fades with distance; noise at two
		// sizes makes the fade ragged and lets grass push in as tufts and tongues, so
		// there is no line where the town stops.
		float edge = settled + (medium - 0.5) * 0.55 + (patchy - 0.5) * 0.45;
		float cover = smoothstep(0.16, 0.72, edge);
		cover *= mix(0.72, 1.0, smoothstep(0.30, 0.75, settled + (speckle - 0.5) * 0.5));
		colour = mix(colour, ground, cover * 0.94);
		trodden = cover * 0.94;
		mossy = town.b / settled;
	}

	colour *= 0.92 + 0.16 * fine;

	float gloss = 0.0;
	if (detail > 0.0) {
		// How much of this spot is living grass, and how much is bare (earth, scree, a
		// trodden town): the two take the grain differently.
		float dirt = clamp(bare + stony + trodden * (1.0 - mossy), 0.0, 1.0);
		float grass = (1.0 - dirt) * (1.0 - wooded * 0.7);

		// The same noise picture laid three times, each turned and at its own size (about
		// 11 m, 2.7 m and half a metre across), so the eye never finds the repeat.
		const mat2 turn_a = mat2(vec2(0.8, 0.6), vec2(-0.6, 0.8));
		const mat2 turn_b = mat2(vec2(0.6, -0.8), vec2(0.8, 0.6));
		vec2 at_far = turn_a * p * 0.093 + vec2(0.31, 0.72);
		vec2 at_mid = p * 0.37;
		vec2 at_near = turn_b * p * 1.9 + vec2(0.55, 0.13);
		float far_grain = texture(grain, at_far).r;
		float mid_grain = texture(grain, at_mid).r;
		float near_grain = texture(grain, at_near).r;

		// Grass: strokes drawn along the wind's lie, so it reads as blades and not as
		// porridge. The noise is stretched four to one before it is looked up.
		vec2 lie = normalize(wind);
		vec2 along = vec2(dot(p, lie), dot(p, vec2(-lie.y, lie.x)));
		float strokes = texture(grain, along * vec2(0.22, 0.95) + vec2(bent.y, bent.x) * 0.012).r;
		float fine_strokes = texture(grain, along * vec2(0.9, 3.6) + 0.37).r;

		float tufts = far_grain * 0.40 + mid_grain * 0.35 + mix(near_grain, fine_strokes, grass) * 0.25;
		float value = mix(tufts, tufts * 0.6 + strokes * 0.4, grass);
		colour *= mix(1.0, 0.66 + 0.68 * value, detail);
		// Tips of the tufts catch the sun and go yellow-green; the hollows between go blue-green.
		vec3 tipped = colour * vec3(1.16, 1.07, 0.74);
		vec3 hollow = colour * vec3(0.80, 0.93, 1.02);
		float lift = smoothstep(0.35, 0.75, strokes * 0.6 + fine_strokes * 0.4);
		colour = mix(colour, mix(hollow, tipped, lift), grass * detail * 0.55);
		// Bare ground: pale stones and dark damp specks, close up.
		float stones = smoothstep(0.70, 0.78, near_grain) - smoothstep(0.80, 0.90, near_grain) * 0.6;
		colour = mix(colour, colour * 1.45 + vec3(0.03), dirt * stones * detail * 0.5);
		colour *= 1.0 - dirt * smoothstep(0.42, 0.25, mid_grain) * detail * 0.22;

		// The wind: broad slow gusts with quicker ripples riding on them, crossing the
		// field as bands of grass bent over and shining.
		if (sheen > 0.0) {
			vec2 blown = p - wind * TIME;
			float gust = texture(grain, blown * 0.0045).r;
			float ripple = texture(grain, turn_a * (p - wind * TIME * 1.25) * 0.021).r;
			float band = smoothstep(0.50, 0.74, gust * 0.62 + ripple * 0.38);
			colour = mix(colour, colour * vec3(1.30, 1.27, 1.10) + vec3(0.012, 0.016, 0.0), band * grass * sheen * 0.55);
			gloss += band * grass * sheen * 0.25;
		}

		// The same grain as bumps, so a low sun rakes across it. Each lookup's lean is
		// turned back to match the way its picture was turned.
		if (relief > 0.0) {
			vec2 lean_far = texture(grain_bumps, at_far).rg * 2.0 - 1.0;
			vec2 lean_mid = texture(grain_bumps, at_mid).rg * 2.0 - 1.0;
			vec2 lean_near = texture(grain_bumps, at_near).rg * 2.0 - 1.0;
			vec2 lean = (lean_far * turn_a) * 0.55 + lean_mid * 0.45 + (lean_near * turn_b) * mix(0.25, 0.60, dirt);
			lean *= relief * mix(0.75, 1.25, dirt);
			vec3 up = normalize(vec3(-lean.x, 1.0, -lean.y));
			NORMAL = normalize((VIEW_MATRIX * vec4(up, 0.0)).xyz);
		}
		gloss += mix(0.22, 0.12, dirt) * detail;
	}

	ALBEDO = colour;
	ROUGHNESS = mix(1.0, 0.82, clamp(gloss * 2.0, 0.0, 1.0));
	SPECULAR = gloss;
}
