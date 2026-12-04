shader_type spatial;
render_mode unshaded, blend_add, depth_draw_never, cull_disabled, shadows_disabled, fog_disabled;

// Light with no body to it: the goblin shaman's bolt, the wisps it sheds, the sparks it
// bursts into and the flash where it lands. One soft round glow on a flat square, added
// onto the picture (so it can only brighten), white-hot in the middle and the magic's
// colour toward the rim. Bright enough to bloom in the looks that have bloom.
//
// Drawn three ways by ArrowLayer: as MultiMesh squares turned to face the camera here
// (`face_camera`), and as particles, which the particle system turns itself.

uniform vec3 tint : source_color = vec3(0.30, 1.0, 0.28);
// How bright. Above 1 it is brighter than white paper in sunlight, which is what blooms.
uniform float energy = 3.0;
// How much of the glow, from the middle out, burns white.
uniform float core = 0.35;
// Stretches a particle along the way it is going, so a fast spark is a streak.
uniform float streak = 0.0;
// For squares that are not particles: turn each to face the camera, keeping its size.
uniform bool face_camera = false;

void vertex() {
	VERTEX.y *= 1.0 + streak;
	if (face_camera) {
		vec3 size = vec3(length(MODEL_MATRIX[0].xyz), length(MODEL_MATRIX[1].xyz), length(MODEL_MATRIX[2].xyz));
		mat4 facing = mat4(INV_VIEW_MATRIX[0] * size.x, INV_VIEW_MATRIX[1] * size.y, INV_VIEW_MATRIX[2] * size.z, MODEL_MATRIX[3]);
		MODELVIEW_MATRIX = VIEW_MATRIX * facing;
		MODELVIEW_NORMAL_MATRIX = mat3(MODELVIEW_MATRIX);
	}
}

void fragment() {
	// 0 in the middle of the square, 1 at the edge of the circle that fits in it.
	float out_from_middle = length(UV - 0.5) * 2.0;
	float glow = pow(clamp(1.0 - out_from_middle, 0.0, 1.0), 2.0);
	float hot = smoothstep(core, 0.0, out_from_middle);
	// COLOR is the particle's own colour as it ages (white for the bolt itself).
	ALBEDO = mix(tint * COLOR.rgb, vec3(1.0), hot * 0.85) * energy;
	ALPHA = glow * COLOR.a;
}
