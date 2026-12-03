shader_type spatial;

uniform vec3 team_color : source_color = vec3(0.18, 0.44, 0.88);

void fragment() {
    // UV.x == 0.0 => team-colored roof/banners/pennant; UV.x == 1.0 => natural stone/timber/gold/fire.
    vec3 tinted = COLOR.rgb * team_color;
    float mask = clamp(UV.x, 0.0, 1.0);
    ALBEDO = mix(tinted, COLOR.rgb, mask);
    ROUGHNESS = 0.78;
    METALLIC = 0.04;

    // Subtle warm lantern/fire glow on lit windows and brazier flames (bright warm orange/yellow, natural material).
    float warm = smoothstep(0.75, 0.96, COLOR.r) * smoothstep(0.28, 0.06, COLOR.b) * mask;
    EMISSION = COLOR.rgb * (warm * 0.55);
}
