// Swamp ground: black wet mud at the waterline, sticky brown mud, moss, dark grass and leaf litter on the
// higher ground, silty bed under the water. COLOR.r carries the distance to the shore (TerrainView.cs:
// 0 at the waterline, 1 at 40 m inland), so banks read as banks wherever they are.
shader_type spatial;
render_mode cull_back, specular_schlick_ggx;

uniform vec3 mud_wet : source_color = vec3(0.075, 0.065, 0.05);
uniform vec3 mud : source_color = vec3(0.19, 0.15, 0.1);
uniform vec3 moss : source_color = vec3(0.13, 0.17, 0.06);
uniform vec3 grass : source_color = vec3(0.2, 0.22, 0.08);
uniform vec3 litter : source_color = vec3(0.24, 0.17, 0.09);
uniform vec3 silt : source_color = vec3(0.12, 0.11, 0.07);
uniform float wetness_rain = 0.0;

varying vec3 v_world;
varying float v_shore;

void vertex() {
	v_world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	v_shore = COLOR.r;
}

float hash12(vec2 p) { vec3 p3 = fract(vec3(p.xyx) * 0.1031); p3 += dot(p3, p3.yzx + 33.33); return fract((p3.x + p3.y) * p3.z); }
// Gradient noise (value noise draws a visible lattice on shiny wet mud), ~[0, 1].
vec2 grad(vec2 i) { float a = hash12(i) * 6.2831853; return vec2(cos(a), sin(a)); }
float vnoise(vec2 p) {
	vec2 i = floor(p), f = fract(p);
	vec2 u = f * f * f * (f * (f * 6.0 - 15.0) + 10.0);
	float a = dot(grad(i), f), b = dot(grad(i + vec2(1, 0)), f - vec2(1, 0));
	float c = dot(grad(i + vec2(0, 1)), f - vec2(0, 1)), d = dot(grad(i + vec2(1, 1)), f - vec2(1, 1));
	return 0.5 + 0.7 * mix(mix(a, b, u.x), mix(c, d, u.x), u.y);
}
const mat2 ROT = mat2(vec2(0.8, 0.6), vec2(-0.6, 0.8));
float fbm(vec2 p) {
	float s = 0.0, a = 0.5;
	for (int i = 0; i < 5; i++) { s += vnoise(p) * a; p = ROT * p * 2.03 + vec2(1.7, 9.2); a *= 0.5; }
	return s;
}

void fragment() {
	vec2 xz = v_world.xz;
	float h = v_world.y;
	float dist = length(VERTEX);
	float n1 = fbm(xz * 0.07);
	float n2 = fbm(xz * 0.6 + 13.0);
	float n3 = fbm(xz * 3.1 + 5.0);

	// Bands by height above water and distance from the shore, broken up by noise.
	float wet = 1.0 - smoothstep(0.0, 0.5 + 0.4 * n1, h);
	float bank = 1.0 - smoothstep(0.05, 0.35 + 0.25 * n2, v_shore);
	float mossy = smoothstep(0.45, 0.62, n1 + 0.25 * n2) * (1.0 - wet);
	float grassy = smoothstep(0.5, 0.7, n2 + 0.3 * n1 - 0.2 * bank) * (1.0 - wet) * (1.0 - bank);
	float leaves = smoothstep(0.55, 0.75, n3) * (1.0 - wet) * 0.8;

	vec3 col = mud * (0.75 + 0.5 * n2);
	col = mix(col, litter * (0.7 + 0.6 * n3), leaves);
	col = mix(col, moss * (0.7 + 0.6 * n3), mossy);
	col = mix(col, grass * (0.7 + 0.6 * n3), grassy);
	col = mix(col, mud_wet, max(wet, bank * 0.7));
	col = mix(col, silt * (0.8 + 0.4 * n2), smoothstep(0.0, -0.6, h));

	// Detail normal from the fine noise (bumpy mud, clumps of moss).
	float e = 0.05;
	float d0 = fbm(xz * 2.0), dx = fbm((xz + vec2(e, 0.0)) * 2.0), dz = fbm((xz + vec2(0.0, e)) * 2.0);
	vec3 bump = vec3(d0 - dx, 0.0, d0 - dz) * (6.0 - 4.0 * wet) * (1.0 - smoothstep(30.0, 90.0, dist));
	vec3 nw = normalize((INV_VIEW_MATRIX * vec4(NORMAL, 0.0)).xyz + bump);
	NORMAL = normalize((VIEW_MATRIX * vec4(nw, 0.0)).xyz);

	float wetness = clamp(max(wet, bank * 0.6) + wetness_rain * 0.6, 0.0, 1.0);
	ALBEDO = col * mix(1.0, 0.6, wetness);
	ROUGHNESS = mix(0.92, 0.42, wetness) - leaves * 0.05;
	SPECULAR = mix(0.3, 0.6, wetness);
}
