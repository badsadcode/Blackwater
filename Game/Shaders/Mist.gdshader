// Swamp mist (fog volume shader). Started from River's Mist.gdshader; reshaped for the swamp so the fog is NOT one
// even haze:
//   * BANKS: drifting walls of fog a few to a dozen metres tall, scattered over the county with clear lanes between
//     them. You can see a bank from outside (a grey shape over the water) and sail into it.
//   * a thin ground layer everywhere, broken into wisps, hugging the water and low ground.
// Strength comes from EnvironmentRig (thicker at dawn and night, in misty weather, and when the creature is near).
shader_type fog;

uniform sampler3D noise3d : repeat_enable;
uniform float density = 0.1;          // inside a bank
uniform float base_density = 0.006;   // the thin ground layer
uniform float layer_height = 1.5;     // metres (e-folding) of the ground layer
uniform vec3 albedo : source_color = vec3(0.85, 0.87, 0.84);
uniform vec2 drift = vec2(0.3, 0.15);

void fog() {
	vec3 wp = WORLD_POSITION;
	float h = wp.y;
	float t = TIME;
	// Where the banks are: a slow 2D field (~300 m features), drifting with the wind.
	vec3 bq = vec3(wp.x * 0.0032, 0.37, wp.z * 0.0032) + vec3(drift.x, 0.0, drift.y) * t * 0.0015;
	float field = texture(noise3d, bq).r * 0.7 + texture(noise3d, bq * 2.3 + 0.41).r * 0.3;
	float bank = smoothstep(0.5, 0.64, field);
	// How tall the bank stands here (3..14 m), with a soft, billowing top.
	float top = 3.0 + 11.0 * texture(noise3d, bq * 1.7 + 0.77).r;
	vec3 q = wp * vec3(0.03, 0.08, 0.03) + vec3(drift.x, 0.02, drift.y) * t * 0.05;
	float n = texture(noise3d, q).r;
	float n2 = texture(noise3d, q * 2.7 + 0.5).r;
	float billow = n * 0.7 + n2 * 0.3;
	float profile = 1.0 - smoothstep(top * (0.45 + 0.3 * billow), top, max(h, 0.0));
	float wisps = smoothstep(0.38, 0.8, billow);
	float layer = exp(-max(h - 0.2, 0.0) / layer_height);
	// Fade at the volume's sides so the box edges never show.
	float edge = smoothstep(0.0, 0.25, 1.0 - max(abs(UVW.x - 0.5), abs(UVW.z - 0.5)) * 2.0);
	DENSITY = (density * bank * profile * mix(0.45, 1.0, billow) + base_density * layer * wisps) * edge;
	ALBEDO = albedo;
}
