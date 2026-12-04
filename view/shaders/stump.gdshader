shader_type spatial;

// The cut face of a severed limb: a slab of raw flesh with the bone showing in the middle
// (RagdollLayer puts one on each side of every cut). The slab's corners carry UV.x = 1
// and the bone's 0; the instance colour is the blood's (red, or green for orcs), picked
// by eye, so it is turned into the shader's own colour space here. Wet, so it glints.

void fragment() {
	vec3 flesh = pow(COLOR.rgb, vec3(2.2));
	// A darker ring toward the bone, so the slab reads as meat and not as paint.
	ALBEDO = mix(vec3(0.74, 0.70, 0.60), flesh, UV.x);
	ROUGHNESS = mix(0.55, 0.22, UV.x);
	SPECULAR = 0.6;
}
