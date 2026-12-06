// Blackwater swamp water. Adapted from River's River.gdshader (github.com/badsadcode/river, Game/Shaders/):
// same light model (refracted bed absorbed with path length + body scatter + own screen-space reflections +
// Schlick fresnel, lap foam at the shore), but the swamp is still water at y = 0, so there is no flow field:
// instead the surface has
//   * slow wind ripples and a lazy swell (wave_height: mirrored in Game/Core/Waves.cs for buoyancy),
//   * ring ripples from a list of disturbances (boat wakes, the creature, splashes, gunfire) set by Water.cs,
//   * rain rings while it rains,
//   * tannin-black water: strong absorption, a brown-green body colour.
shader_type spatial;
render_mode blend_mix, cull_disabled, depth_draw_opaque, specular_schlick_ggx;

uniform sampler2D screen_tex : hint_screen_texture, filter_linear_mipmap, repeat_disable;
uniform sampler2D depth_tex : hint_depth_texture, filter_nearest, repeat_disable;

uniform sampler2D ripple_large : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D ripple_small : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D foam_tex : filter_linear_mipmap_anisotropic, repeat_enable;
uniform float large_scale = 17.0;
uniform float small_scale = 4.2;
uniform float ripple_strength = 0.55;
uniform vec2 wind = vec2(0.35, 0.18);

// Water colour: black-tea swamp (tannins, peat, algae). Blue is gone within a metre.
uniform vec3 absorption = vec3(0.95, 1.15, 1.9);
uniform vec3 scatter_color : source_color = vec3(0.045, 0.05, 0.028);
uniform float scatter_density = 0.9;
uniform float turbidity = 1.6;
uniform vec3 foam_color : source_color = vec3(0.42, 0.41, 0.34);    // swamp scum: yellowish, dirty
uniform float foam_scale = 3.5;
uniform float refraction_strength = 0.03;
uniform int ssr_steps = 40;
uniform float ssr_strength = 1.0;
uniform float roughness_boost = 0.0;
uniform float wave_time = 0.0;
uniform float wave_strength = 1.0;
uniform float rain = 0.0;            // 0..1
uniform float duckweed = 0.3;       // green surface scum near the banks

// Disturbances: xy = world x, z; z = age (s); w = strength (boat wake ~0.6, creature 1.5-3, bullet 0.15).
uniform vec4 ripples[64];
uniform int ripple_count = 0;

varying vec3 v_world;

// Mirror of Game/Core/Waves.cs Height(): keep the two identical, the boat floats on the C# copy.
float wave_height(vec2 p, float t) {
	return 0.022 * sin(p.x * 0.21 + t * 0.9) + 0.017 * sin(p.y * 0.17 - t * 0.7 + 1.3)
	     + 0.009 * sin((p.x + p.y) * 0.43 + t * 1.6);
}

// Ring field of all disturbances: returns (height-ish slope x, slope z, foam).
vec3 rings(vec2 p) {
	vec2 g = vec2(0.0);
	float foam = 0.0;
	for (int i = 0; i < ripple_count; i++) {
		vec4 r = ripples[i];
		vec2 d = p - r.xy;
		float dist = length(d);
		float age = r.z;
		float rad = 0.6 + age * (1.1 + 0.5 * r.w);
		float width = 0.8 + age * 0.35 + r.w * 0.6;
		float x = (dist - rad) / width;
		if (abs(x) > 3.0) {
			// Churned water at the centre (prop wash, the creature's wallow) even outside the ring.
			foam += r.w * exp(-dist * dist / (1.0 + age * 1.2)) * exp(-age * 0.8) * 0.9;
			continue;
		}
		float fade = exp(-age * 0.55) * r.w;
		float wave = sin(x * 5.0) * exp(-x * x);
		g += (d / max(dist, 0.001)) * wave * fade * 0.9;
		foam += fade * exp(-x * x * 2.0) * 0.55;
		foam += r.w * exp(-dist * dist / (1.0 + age * 1.2)) * exp(-age * 0.8) * 0.9;
	}
	return vec3(g, foam);
}

// Rain: a hashed grid of tiny ring ripples, each cell restarting at its own phase.
float hash12(vec2 p) { vec3 p3 = fract(vec3(p.xyx) * 0.1031); p3 += dot(p3, p3.yzx + 33.33); return fract((p3.x + p3.y) * p3.z); }
vec2 rain_rings(vec2 p, float t) {
	vec2 g = vec2(0.0);
	for (int layer = 0; layer < 2; layer++) {
		float sc = layer == 0 ? 0.9 : 0.55;
		vec2 q = p / sc + float(layer) * 17.3;
		vec2 cell = floor(q);
		vec2 f = fract(q) - 0.5;
		float h = hash12(cell);
		vec2 c = (vec2(hash12(cell + 3.1), hash12(cell + 7.7)) - 0.5) * 0.6;
		float ph = fract(t * (0.9 + h * 0.6) + h);
		vec2 d = f - c;
		float dist = length(d);
		float x = (dist - ph * 0.45) * 28.0;
		float k = sin(x) * exp(-x * x * 0.08) * (1.0 - ph) * step(dist, 0.48);
		g += d / max(dist, 0.001) * k;
	}
	return g * 0.35;
}

void vertex() {
	vec3 w = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	VERTEX.y += wave_height(w.xz, wave_time) * wave_strength;
	v_world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

vec3 view_pos_at(vec2 uv, mat4 inv_proj) {
	float d = textureLod(depth_tex, uv, 0.0).r;
	vec4 v = inv_proj * vec4(uv * 2.0 - 1.0, d, 1.0);
	return v.xyz / v.w;
}

vec3 unpack_n(vec3 c) { return c * 2.0 - 1.0; }
vec3 blend_n(vec3 a, vec3 b) { return normalize(vec3(a.xy + b.xy, a.z * b.z)); }

void fragment() {
	float t = TIME;
	vec2 xz = v_world.xz;

	// ------------------------------------------------------------- geometry through the water
	vec3 vpos = VERTEX;
	float dist = length(vpos);
	vec3 behind = view_pos_at(SCREEN_UV, INV_PROJECTION_MATRIX);
	float thickness = max(length(behind - vpos), 0.0);

	// ------------------------------------------------------------- surface normal
	vec2 dA = wind * t * 0.6, dB = vec2(-wind.y, wind.x) * t * 0.45;
	vec3 nL = unpack_n(texture(ripple_large, (xz - dA) / large_scale).rgb);
	vec3 nL2 = unpack_n(texture(ripple_large, (xz - dB) / (large_scale * 0.83) + vec2(0.41, 0.13)).rgb);
	vec3 nS = unpack_n(texture(ripple_small, (xz - wind * t * 1.4) / small_scale).rgb);
	vec3 nS2 = unpack_n(texture(ripple_small, (xz + dB * 2.0) / (small_scale * 1.6) + vec2(0.7, 0.2)).rgb);
	// Patchy calm: swamp water is glassy in sheltered stretches, catspaws where the wind gets in.
	float gust = smoothstep(0.35, 0.75, texture(foam_tex, xz * 0.004 + vec2(t * 0.002, 0.0)).r);
	// Never a perfect mirror: a fine shiver everywhere (cat's paws, insects, rising gas), stronger in gusts.
	float k = ripple_strength * mix(0.55, 1.15, gust);
	vec3 nF = unpack_n(texture(ripple_small, (xz + vec2(t * 0.11, -t * 0.07)) / 1.15 + vec2(0.13, 0.57)).rgb);
	vec3 n_ts = blend_n(vec3((nL.xy + nL2.xy) * 0.5 * k, 1.0), vec3((nS.xy + nS2.xy) * 0.5 * k * 0.9, 1.0));
	n_ts = blend_n(n_ts, vec3(nF.xy * 0.22 * (1.0 - smoothstep(20.0, 120.0, dist)), 1.0));
	// Disturbances and rain.
	vec3 rg = rings(xz);
	n_ts = blend_n(n_ts, vec3(rg.xy, 1.0));
	if (rain > 0.01) n_ts = blend_n(n_ts, vec3(rain_rings(xz, t) * rain, 1.0));
	// Calm the very edge.
	n_ts.xy *= mix(0.3, 1.0, smoothstep(0.0, 1.2, thickness));
	n_ts = normalize(n_ts);
	vec3 n_world = normalize(vec3(n_ts.x, n_ts.z, n_ts.y));
	vec3 n_view = normalize((VIEW_MATRIX * vec4(n_world, 0.0)).xyz);
	NORMAL = n_view;

	vec3 vdir = normalize(-vpos);
	float cos_v = clamp(dot(n_view, vdir), 0.0, 1.0);
	float fresnel = 0.02 + 0.98 * pow(1.0 - cos_v, 5.0);

	vec2 ruv = SCREEN_UV + n_world.xz * refraction_strength * clamp(thickness, 0.0, 2.0) / (1.0 + dist * 0.06);
	vec3 behind_r = view_pos_at(ruv, INV_PROJECTION_MATRIX);
	if (behind_r.z > vpos.z - 0.02) { ruv = SCREEN_UV; behind_r = behind; }
	float path = max(length(behind_r - vpos), 0.0) * turbidity;
	vec3 transmit = exp(-absorption * path);
	float lod = clamp(path * 0.5, 0.0, 5.0);
	vec3 bed = textureLod(screen_tex, ruv, lod).rgb;
	vec3 through = bed * transmit;
	float scatter_amt = 1.0 - exp(-scatter_density * path);

	// ------------------------------------------------------------- screen-space reflection (as River)
	vec3 n_ssr = normalize(mix(vec3(0.0, 1.0, 0.0), n_world, 0.6));
	vec3 n_ssr_v = normalize((VIEW_MATRIX * vec4(n_ssr, 0.0)).xyz);
	vec3 r = normalize(reflect(normalize(vpos), n_ssr_v));
	vec3 ssr_col = vec3(0.0);
	float ssr_mask = 0.0;
	if (ssr_steps > 0 && r.z < 0.25) {
		float step_len = 0.3 + dist * 0.012;
		vec3 p = vpos;
		vec3 prev = vpos;
		for (int i = 0; i < ssr_steps; i++) {
			prev = p;
			p += r * step_len;
			step_len *= 1.13;
			vec4 c = PROJECTION_MATRIX * vec4(p, 1.0);
			vec2 uv = c.xy / c.w * 0.5 + 0.5;
			if (uv.x < 0.0 || uv.x > 1.0 || uv.y < 0.0 || uv.y > 1.0 || c.w <= 0.0) break;
			vec3 s = view_pos_at(uv, INV_PROJECTION_MATRIX);
			float diff = s.z - p.z;
			if (diff > 0.0 && diff < step_len * 2.5 + 0.4) {
				vec3 a = prev, b = p;
				for (int kk = 0; kk < 5; kk++) {
					vec3 m = 0.5 * (a + b);
					vec4 cm = PROJECTION_MATRIX * vec4(m, 1.0);
					vec2 um = cm.xy / cm.w * 0.5 + 0.5;
					vec3 sm = view_pos_at(um, INV_PROJECTION_MATRIX);
					if (sm.z - m.z > 0.0) b = m; else a = m;
				}
				vec4 cb = PROJECTION_MATRIX * vec4(b, 1.0);
				uv = cb.xy / cb.w * 0.5 + 0.5;
				vec2 edge = smoothstep(vec2(0.0), vec2(0.08), uv) * smoothstep(vec2(0.0), vec2(0.08), 1.0 - uv);
				float fade = edge.x * edge.y * (1.0 - smoothstep(0.6, 1.0, float(i) / float(ssr_steps)));
				fade *= 1.0 - smoothstep(-0.1, 0.25, r.z);
				ssr_col = textureLod(screen_tex, uv, 0.0).rgb;
				ssr_mask = fade * ssr_strength;
				break;
			}
		}
	}

	// ------------------------------------------------------------- foam and scum
	vec2 fa = texture(foam_tex, (xz - wind * t * 0.3) / foam_scale).rg;
	vec2 fb = texture(foam_tex, (xz + wind * t * 0.2) / (foam_scale * 0.31)).rg;
	float pattern = fa.x + (fb.x - 0.5) * 0.3;
	float lap = 1.0 - smoothstep(0.0, 0.5, thickness);
	float coverage = clamp(lap * 0.12 + rg.z * 0.7, 0.0, 0.7);
	float th = 1.0 - coverage;
	float present = smoothstep(th, th + 0.12, pattern);
	float density = smoothstep(th, th + 0.45, pattern);
	float foam = present * (0.3 + 0.62 * density) * mix(0.35, 1.0, max(fb.y, density * density)) * smoothstep(0.01, 0.06, coverage);
	vec3 foam_albedo = foam_color * (0.62 + 0.38 * density);
	// Duckweed: a green skin on still water near the banks and in shallows, broken where things move.
	float weed_zone = (1.0 - smoothstep(0.4, 3.5, thickness)) * duckweed;
	float weed_pat = texture(foam_tex, xz / 9.0 + vec2(0.3, 0.7)).r;
	float weed = smoothstep(1.0 - weed_zone, 1.15 - weed_zone, weed_pat) * (1.0 - clamp(rg.z * 3.0, 0.0, 1.0));
	vec3 weed_col = vec3(0.07, 0.09, 0.025) * (0.7 + 0.5 * fb.y);

	// ------------------------------------------------------------- compose
	float refl_w = fresnel;
	vec3 body = scatter_color * scatter_amt;
	ALBEDO = mix(mix(body * (1.0 - refl_w), foam_albedo, foam), weed_col, weed);
	EMISSION = (through * (1.0 - refl_w) + ssr_col * refl_w * ssr_mask) * (1.0 - foam) * (1.0 - weed);
	SPECULAR = mix(mix(0.35 * (1.0 - ssr_mask), 0.1, foam), 0.2, weed);
	float far_rough = smoothstep(15.0, 450.0, dist) * 0.08;
	ROUGHNESS = mix(mix(0.04 + far_rough + roughness_boost + rain * 0.08, 0.65, foam), 0.55, weed);
	ALPHA = clamp(thickness * 6.0, 0.0, 1.0);

	if (!FRONT_FACING) {
		float up_k = clamp(dot(-n_view, vdir), 0.0, 1.0);
		float window = smoothstep(0.55, 0.8, up_k);
		vec3 deep = vec3(0.015, 0.02, 0.01);
		vec3 sky_through = vec3(0.16, 0.17, 0.09) * (0.85 + 0.3 * nS.x);
		ALBEDO = vec3(0.0);
		EMISSION = mix(deep, sky_through, window);
		SPECULAR = 0.0;
		ROUGHNESS = 1.0;
		ALPHA = 1.0;
	}
}
