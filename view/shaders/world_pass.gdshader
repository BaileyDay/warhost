shader_type spatial;
render_mode unshaded, blend_mul, depth_test_disabled, depth_draw_never, cull_disabled, fog_disabled, shadows_disabled;

// One sheet across the whole screen that darkens what is already drawn (it multiplies):
// the shadows of clouds drifting over the world, and ink lines round whatever stands in
// front of something else. Doing both here, from the depth of each pixel, means every
// material in the game gets them alike: the ground, soldiers, buildings and the nature
// kit's own shaders, none of which had to be touched.
//
// It is drawn before every other see-through thing (LookLayer gives it the lowest
// priority), so blood, arrows and sparks go on top of it as before.

uniform sampler2D depth_texture : hint_depth_texture, filter_nearest, repeat_disable;
uniform sampler2D cloud_noise : filter_linear_mipmap, repeat_enable, hint_default_white;

// 0 = no cloud shadows. The tint is what full shade multiplies the picture by: a cool
// colour, not black, because under a cloud the blue sky still lights the ground.
uniform float cloud_strength = 0.0;
uniform vec3 cloud_tint : source_color = vec3(0.55, 0.62, 0.78);
uniform float cloud_size = 260.0;          // metres across one broad cloud
uniform vec2 cloud_drift = vec2(0.39, 0.23); // metres a second
uniform vec3 to_sun = vec3(0.4, 0.7, 0.4); // world direction toward the sun

// 0 = no ink. Lines fade out with distance and are gone by `ink_reach` metres, where a
// soldier is a few pixels tall and outlines would turn an army into soot.
uniform float ink_strength = 0.0;
uniform vec3 ink : source_color = vec3(0.10, 0.08, 0.12);
uniform float ink_reach = 110.0;

void vertex() {
	POSITION = vec4(VERTEX.xy, 1.0, 1.0);
}

// View-space position of what is drawn at a screen point (the camera looks down -z).
vec3 seen_at(vec2 uv, mat4 unproject) {
	float depth = texture(depth_texture, uv).r;
	vec4 v = unproject * vec4(uv * 2.0 - 1.0, depth, 1.0);
	return v.xyz / v.w;
}

void fragment() {
	vec3 darken = vec3(1.0);
	float depth = texture(depth_texture, SCREEN_UV).r;
	// (Depth runs from 1 at the lens to 0 at the far end: 0 is open sky, left alone.)
	if (depth > 0.0) {
		vec3 here = seen_at(SCREEN_UV, INV_PROJECTION_MATRIX);
		float away = -here.z;

		if (cloud_strength > 0.0) {
			vec3 world = (INV_VIEW_MATRIX * vec4(here, 1.0)).xyz;
			// Follow the sunbeam up from this point to where it left the clouds, so a
			// treetop and the ground under it are shaded by the same cloud.
			vec2 under = world.xz + to_sun.xz * (world.y / max(to_sun.y, 0.15));
			// (The noise picture holds about four clouds across.)
			vec2 at = (under - cloud_drift * TIME) / (cloud_size * 4.0);
			float broad = texture(cloud_noise, at).r;
			float ragged = texture(cloud_noise, at * 3.1 + vec2(0.37, 0.61) - cloud_drift * TIME * 0.0006).r;
			float cover = smoothstep(0.46, 0.66, broad * 0.72 + ragged * 0.28);
			darken *= mix(vec3(1.0), cloud_tint, cover * cloud_strength);
		}

		if (ink_strength > 0.0) {
			float near = 1.0 - smoothstep(ink_reach * 0.45, ink_reach, away);
			if (near > 0.0) {
				// How sharply depth bends here, not how fast it changes: flat ground seen at
				// a slant changes fast but does not bend, and must not be inked.
				vec2 px = 1.0 / VIEWPORT_SIZE * 1.25;
				float l = -seen_at(SCREEN_UV - vec2(px.x, 0.0), INV_PROJECTION_MATRIX).z;
				float r = -seen_at(SCREEN_UV + vec2(px.x, 0.0), INV_PROJECTION_MATRIX).z;
				float d = -seen_at(SCREEN_UV - vec2(0.0, px.y), INV_PROJECTION_MATRIX).z;
				float u = -seen_at(SCREEN_UV + vec2(0.0, px.y), INV_PROJECTION_MATRIX).z;
				float bend = (abs(l + r - 2.0 * away) + abs(u + d - 2.0 * away)) / away;
				float line = smoothstep(0.006, 0.022, bend);
				darken = mix(darken, darken * ink, line * near * ink_strength);
			}
		}
	}
	ALBEDO = darken;
}
