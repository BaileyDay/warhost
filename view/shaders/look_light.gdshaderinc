// How a soldier or a building takes the light, shared by both shaders and set for the
// whole game at once by the look in use (view/Looks.cs, through LookLayer). With every
// value at zero this is the engine's own plain lighting, which is the classic look.
//
// The values are global uniforms, declared in project.godot under [shader_globals]:
// one switch reaches every soldier, body and building material together.

// rgb = the colour of the bright edge, a = how strong it is.
global uniform vec4 look_unit_rim : source_color;
// x = wrap (light creeping round into the shaded side), y = bands (light in that many
// flat steps, 0 = smooth), z = gloss (iron shines), w = foot shade (darker toward the ground).
global uniform vec4 look_unit_style;
// How brightly windows and fires burn.
global uniform float look_emission;

// How much a surface is bare iron or steel, from its painted colour alone: the models
// carry no material maps, but their metal is the only thing painted a mid grey. `natural`
// is the mask that keeps team cloth out of it.
float look_iron(vec3 paint, float natural) {
	float hi = max(paint.r, max(paint.g, paint.b));
	float lo = min(paint.r, min(paint.g, paint.b));
	float grey = 1.0 - smoothstep(0.07, 0.16, (hi - lo) / max(hi, 0.001));
	// Not the very dark (leather, shadowed cloth) and not the very pale (bone, white hair).
	return natural * grey * smoothstep(0.06, 0.16, hi) * (1.0 - smoothstep(0.62, 0.85, hi)) * look_unit_style.z;
}

void light() {
	float n_dot_l = dot(NORMAL, LIGHT);
	float wrap = look_unit_style.x;
	float lit = clamp((n_dot_l + wrap) / (1.0 + wrap), 0.0, 1.0);
	float shade = ATTENUATION;
	float bands = look_unit_style.y;
	if (bands > 0.5) {
		// Stepped as in a drawing. The steps have a soft edge a tenth of a step wide,
		// so they do not crawl as a body turns.
		float stepped = lit * bands;
		lit = (floor(stepped) + smoothstep(0.0, 0.14, fract(stepped))) / bands;
		shade = smoothstep(0.35, 0.65, shade);
	}
	DIFFUSE_LIGHT += lit * shade * LIGHT_COLOR / PI;

	float n_dot_v = max(dot(NORMAL, VIEW), 0.0001);

	// The bright edge: on faces turned side-on to the camera, and only where the light
	// reaches them, so it never lights up the shaded side or anything in shadow.
	if (look_unit_rim.a > 0.0) {
		float edge = pow(1.0 - n_dot_v, 2.6) * smoothstep(-0.25, 0.45, n_dot_l);
		DIFFUSE_LIGHT += edge * look_unit_rim.a * look_unit_rim.rgb * shade * LIGHT_COLOR / PI;
	}

	// The glint: the usual rough-mirror highlight, sharp on iron and faint on cloth.
	float n_dot_lc = max(n_dot_l, 0.0);
	if (n_dot_lc > 0.0) {
		vec3 halfway = normalize(VIEW + LIGHT);
		float n_dot_h = max(dot(NORMAL, halfway), 0.0);
		float alpha = ROUGHNESS * ROUGHNESS;
		float alpha2 = alpha * alpha;
		float spread = n_dot_h * n_dot_h * (alpha2 - 1.0) + 1.0;
		float lobe = alpha2 / (PI * spread * spread);
		float k = alpha * 0.5;
		float seen = 0.25 / ((n_dot_lc * (1.0 - k) + k) * (n_dot_v * (1.0 - k) + k));
		vec3 f0 = mix(vec3(0.04), ALBEDO, METALLIC);
		vec3 fresnel = f0 + (1.0 - f0) * pow(1.0 - max(dot(VIEW, halfway), 0.0), 5.0);
		SPECULAR_LIGHT += lobe * seen * fresnel * n_dot_lc * shade * LIGHT_COLOR;
	}
}
