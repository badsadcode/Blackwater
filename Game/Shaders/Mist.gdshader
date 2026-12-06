// Swamp ground mist (fog volume shader). Adapted from River's Mist.gdshader: a layer hugging the water
// (y = 0) and the low ground, broken into slow drifting wisps. Density is driven by EnvironmentRig (dawn, night,
// misty weather, and dread when the creature is near).
shader_type fog;

uniform sampler3D noise3d : repeat_enable;
uniform float density = 0.08;
uniform float layer_height = 1.8;     // metres (e-folding) above the water
uniform vec3 albedo : source_color = vec3(0.85, 0.87, 0.84);
uniform vec2 drift = vec2(0.3, 0.15);

void fog() {
	vec3 wp = WORLD_POSITION;
	float h = wp.y;
	float layer = exp(-max(h - 0.2, 0.0) / layer_height);
	vec3 q = wp * vec3(0.02, 0.09, 0.02) + vec3(drift.x, 0.015, drift.y) * TIME * 0.04;
	float n = texture(noise3d, q).r;
	float n2 = texture(noise3d, q * 2.7 + 0.5).r;
	// Patches and banks with clear lanes between them, not an even soup.
	float banks = smoothstep(0.42, 0.62, texture(noise3d, wp * vec3(0.004, 0.02, 0.004) + vec3(0.3, 0.0, 0.7) * TIME * 0.003).r);
	float wisps = smoothstep(0.4, 0.85, n * 0.75 + n2 * 0.35) * banks;
	// Fade at the volume's sides so the box edges never show.
	float edge = smoothstep(0.0, 0.25, 1.0 - max(abs(UVW.x - 0.5), abs(UVW.z - 0.5)) * 2.0);
	DENSITY = density * layer * wisps * edge;
	ALBEDO = albedo;
}
