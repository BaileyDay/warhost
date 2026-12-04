shader_type spatial;

uniform vec3 team_color : source_color = vec3(0.18, 0.44, 0.88);

#include "res://view/shaders/look_light.gdshaderinc"

varying float v_height;      // metres above the ground, for the shade at the foot of the walls

void vertex() {
	v_height = (MODEL_MATRIX * vec4(VERTEX, 1.0)).y;
}

void fragment() {
	// UV.x == 0.0 => team-colored roof/banners/pennant; UV.x == 1.0 => natural stone/timber/gold/fire.
	vec3 tinted = COLOR.rgb * team_color;
	float mask = clamp(UV.x, 0.0, 1.0);
	vec3 colour = mix(tinted, COLOR.rgb, mask);

	// Subtle warm lantern/fire glow on lit windows and brazier flames (bright warm orange/yellow, natural material).
	float warm = smoothstep(0.75, 0.96, COLOR.r) * smoothstep(0.28, 0.06, COLOR.b) * mask;

	// Walls darken toward the ground they stand on, if the look says so (never the lit windows).
	colour *= mix(1.0 - look_unit_style.w * (1.0 - warm), 1.0, smoothstep(0.0, 2.2, v_height));

	// (No iron here: a building's greys are stone.)
	ALBEDO = colour;
	ROUGHNESS = 0.78;
	METALLIC = 0.04;
	EMISSION = COLOR.rgb * (warm * 0.55 * look_emission);
}
