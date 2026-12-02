shader_type spatial;
render_mode diffuse_lambert;

// Batched soldier shader for MultiMeshInstance3D.
//   COLOR.rgb           = mesh vertex colour (linear, from glTF)
//   UV.x                = natural-material mask (0.0 = team-tinted cloth, 1.0 = natural skin/straw/wood/iron)
//   INSTANCE_CUSTOM.rgb = team colour (sRGB, picked by eye)
//   INSTANCE_CUSTOM.a   = shade (0.5..1.0 health, 0.38 fallen), plus +2.0 when selected

varying vec4 v_custom;

void vertex() {
	v_custom = INSTANCE_CUSTOM;
}

void fragment() {
	float selected = step(1.5, v_custom.a);
	float shade = v_custom.a - selected * 2.0;

	vec3 team_linear = pow(max(v_custom.rgb, vec3(0.0)), vec3(2.2));
	vec3 base = mix(COLOR.rgb * team_linear, COLOR.rgb, UV.x);

	ALBEDO = base * shade + vec3(selected * 0.14);
	ROUGHNESS = 0.78;
}
