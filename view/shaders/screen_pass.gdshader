shader_type canvas_item;

// The lens: what happens to the finished picture of the world, after the light has been
// worked out and the colours graded, and before the HUD is drawn over it. A sharpening
// pass, darkened corners, and film grain. LookLayer hides it when the look uses none.

uniform sampler2D screen : hint_screen_texture, filter_linear, repeat_disable;
uniform float vignette = 0.0;
uniform float grain = 0.0;
uniform float sharpen = 0.0;

float hash(vec2 p) {
	vec3 q = fract(vec3(p.xyx) * 0.1031);
	q += dot(q, q.yzx + 33.33);
	return fract((q.x + q.y) * q.z);
}

void fragment() {
	vec3 colour = texture(screen, SCREEN_UV).rgb;

	if (sharpen > 0.0) {
		vec2 px = SCREEN_PIXEL_SIZE;
		vec3 around = texture(screen, SCREEN_UV + vec2(px.x, 0.0)).rgb + texture(screen, SCREEN_UV - vec2(px.x, 0.0)).rgb
				+ texture(screen, SCREEN_UV + vec2(0.0, px.y)).rgb + texture(screen, SCREEN_UV - vec2(0.0, px.y)).rgb;
		// Held back where the difference is already large, so hard edges do not ring.
		vec3 edge = colour - around * 0.25;
		colour += clamp(edge, vec3(-0.08), vec3(0.08)) * sharpen * 2.0;
	}

	if (vignette > 0.0) {
		vec2 from_middle = (SCREEN_UV - 0.5) * vec2(1.0, 0.82);
		float corner = smoothstep(0.32, 0.78, length(from_middle));
		colour *= 1.0 - corner * vignette;
	}

	if (grain > 0.0) {
		float speck = hash(FRAGCOORD.xy + fract(TIME * 7.13) * 311.0) - 0.5;
		float light = dot(colour, vec3(0.299, 0.587, 0.114));
		// Strongest in the mid-tones, as on film; none in pure black or white.
		colour += speck * grain * (0.35 + 1.3 * light * (1.0 - light));
	}

	COLOR = vec4(colour, 1.0);
}
