shader_type spatial;
render_mode diffuse_lambert, specular_disabled;

// The battlefield floor. Colour comes from layered noise in world space (so it never
// tiles or stretches), darkened to bare earth under woods and to scree around rock.

// Red = woodland, green = rock, blue = town ground. One texel per map cell.
uniform sampler2D terrain_kinds : filter_linear, repeat_disable, hint_default_black;
uniform vec2 map_size = vec2(512.0, 512.0);

uniform vec3 grass_light : source_color = vec3(0.40, 0.60, 0.17);
uniform vec3 grass_dark : source_color = vec3(0.24, 0.45, 0.13);
uniform vec3 dry_grass : source_color = vec3(0.55, 0.60, 0.20);
uniform vec3 earth : source_color = vec3(0.42, 0.34, 0.22);
uniform vec3 forest_floor : source_color = vec3(0.24, 0.27, 0.13);
uniform vec3 scree : source_color = vec3(0.45, 0.43, 0.38);

varying vec3 world_position;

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
	colour = mix(colour, earth, smoothstep(0.60, 0.70, medium * 0.5 + broad * 0.5) * 0.65);

	vec2 uv = p / map_size;
	vec3 kinds = texture(terrain_kinds, uv).rgb;
	// Break up the straight cell edges with a little noise.
	float ragged = (medium - 0.5) * 0.5;
	colour = mix(colour, forest_floor, smoothstep(0.25, 0.75, kinds.r + ragged) * 0.85);
	colour = mix(colour, scree, smoothstep(0.25, 0.75, kinds.g + ragged) * 0.85);
	// Trodden earth in and around a town.
	colour = mix(colour, earth * 1.1, smoothstep(0.25, 0.75, kinds.b + ragged) * 0.9);

	colour *= 0.92 + 0.16 * fine;
	ALBEDO = colour;
	ROUGHNESS = 1.0;
}
