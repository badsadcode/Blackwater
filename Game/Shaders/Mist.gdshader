// Swamp mist (fog volume shader). Started from River's Mist.gdshader. Real marsh mist is water vapour, not smoke:
// bright (it scatters light rather than absorbing it), low (lying on the water, a few metres deep at most) and
// LAYERED in thin horizontal sheets that slide slowly over each other. So:
//   * BANKS: where the mist gathers (a slow 2D field with clear lanes between banks), 1.5 to 6 m deep, densest at
//     the water and thinning upwards;
//   * SHEETS: the noise is stretched flat (40x wider than tall), so it reads as drifting veils, never as puffs;
//   * a thin ground layer everywhere, in wisps.
// Colour and strength come from EnvironmentRig: nearly white by day, warm at dusk, moon-blue at night; thicker at
// dawn, at night, in misty weather and when the creature is near.
shader_type fog;

uniform sampler3D noise3d : repeat_enable;
uniform float density = 0.06;         // inside a bank, at the water
uniform float base_density = 0.005;   // the thin ground layer
uniform float layer_height = 1.2;     // metres (e-folding) of the ground layer
uniform vec3 albedo : source_color = vec3(0.93, 0.95, 0.96);
uniform vec2 drift = vec2(0.3, 0.15);

void fog() {
	vec3 wp = WORLD_POSITION;
	float h = max(wp.y, 0.0);
	float t = TIME;
	// Where the mist gathers.
	vec3 bq = vec3(wp.x * 0.003, 0.37, wp.z * 0.003) + vec3(drift.x, 0.0, drift.y) * t * 0.0012;
	float field = texture(noise3d, bq).r * 0.7 + texture(noise3d, bq * 2.3 + 0.41).r * 0.3;
	float bank = smoothstep(0.46, 0.66, field);
	float depth = 1.5 + 4.5 * texture(noise3d, bq * 1.7 + 0.77).r;
	// Thin sheets: flat, wide noise that slides sideways at slightly different speeds with height.
	vec3 q = vec3(wp.x * 0.012, wp.y * 0.45, wp.z * 0.012) + vec3(drift.x, 0.0, drift.y) * t * (0.012 + 0.004 * h);
	float sheet = texture(noise3d, q).r * 0.65 + texture(noise3d, q * vec3(2.6, 1.3, 2.6) + 0.31).r * 0.35;
	float veil = smoothstep(0.32, 0.72, sheet);
	float profile = exp(-h / (depth * 0.5)) * (1.0 - smoothstep(depth * 0.75, depth, h));
	float layer = exp(-h / layer_height);
	// Fade at the volume's sides so the box edges never show.
	float edge = smoothstep(0.0, 0.25, 1.0 - max(abs(UVW.x - 0.5), abs(UVW.z - 0.5)) * 2.0);
	DENSITY = (density * bank * profile * mix(0.35, 1.0, veil) + base_density * layer * veil) * edge;
	ALBEDO = albedo;
}
