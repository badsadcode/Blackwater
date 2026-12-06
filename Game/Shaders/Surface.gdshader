// Procedural weathered surfaces for everything built by hand in Blackwater (boat, docks, cabins, ruins).
// World-space triplanar patterns, so meshes need no UVs: just pick a kind.
//   kind 0  planks      weathered boards with grain, gaps and grime (decks, docks, cabin walls)
//   kind 1  steel       painted steel, chipped, rust streaks running down (hull, machinery)
//   kind 2  tin         corrugated tin roof, rusted
//   kind 3  concrete    stained, cracked (research buildings, lab)
//   kind 4  brick       old red brick, mossy (plantation, church)
//   kind 5  plain       just the colour with a little grime (props)
// Wetness darkens and glosses the lower part of things near the water (and everything in the rain).
shader_type spatial;
render_mode cull_back, specular_schlick_ggx;

uniform int kind = 0;
uniform vec3 color : source_color = vec3(0.35, 0.28, 0.2);
uniform vec3 color2 : source_color = vec3(0.3, 0.1, 0.05);   // rust / moss / second paint
uniform float wear = 0.5;          // 0 new .. 1 wrecked
uniform float plank_width = 0.22;
uniform float rain = 0.0;
uniform float emission_k = 0.0;    // lit windows etc.
uniform vec3 emission_color : source_color = vec3(1.0, 0.7, 0.35);

// Things that move (the boat) draw their patterns in their own frame, or the texture would slide over them:
// space = 1 and frame_inv = the inverse of the vehicle's transform, updated every frame (Boat.cs).
uniform int space = 0;
uniform mat4 frame_inv = mat4(1.0);

varying vec3 v_world;
varying vec3 v_wnormal;
varying vec3 v_local;

void vertex() {
	vec4 w = MODEL_MATRIX * vec4(VERTEX, 1.0);
	vec3 n = (MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz;
	if (space == 1) { w = frame_inv * w; n = (frame_inv * vec4(n, 0.0)).xyz; }
	v_world = w.xyz;
	v_wnormal = normalize(n);
	v_local = VERTEX;
}

float hash12(vec2 p) { vec3 p3 = fract(vec3(p.xyx) * 0.1031); p3 += dot(p3, p3.yzx + 33.33); return fract((p3.x + p3.y) * p3.z); }
vec2 grad(vec2 i) { float a = hash12(i) * 6.2831853; return vec2(cos(a), sin(a)); }
float gnoise(vec2 p) {
	vec2 i = floor(p), f = fract(p);
	vec2 u = f * f * f * (f * (f * 6.0 - 15.0) + 10.0);
	float a = dot(grad(i), f), b = dot(grad(i + vec2(1, 0)), f - vec2(1, 0));
	float c = dot(grad(i + vec2(0, 1)), f - vec2(0, 1)), d = dot(grad(i + vec2(1, 1)), f - vec2(1, 1));
	return 0.5 + 0.7 * mix(mix(a, b, u.x), mix(c, d, u.x), u.y);
}
const mat2 ROT = mat2(vec2(0.8, 0.6), vec2(-0.6, 0.8));
float fbm(vec2 p) { float s = 0.0, a = 0.5; for (int i = 0; i < 4; i++) { s += gnoise(p) * a; p = ROT * p * 2.07 + 3.1; a *= 0.5; } return s; }

// One planar pattern; the caller blends three of them (triplanar).
// uv: the plane's coordinates, up: is this plane's v axis world-up (walls), returns albedo in rgb, roughness in a.
vec4 pattern(vec2 uv, bool wall, out float bump) {
	vec3 c = color;
	float rough = 0.85;
	bump = 0.0;
	float n = fbm(uv * 1.3);
	float fine = fbm(uv * 9.0);
	if (kind == 0) {
		// Boards run along u on floors; vertical on walls (board-and-batten).
		vec2 q = wall ? uv.yx : uv;
		float row = floor(q.y / plank_width);
		float along = q.x + hash12(vec2(row, 1.0)) * 7.0;
		float seg = floor(along / 2.4);
		float id = hash12(vec2(row, seg));
		// Gap lines are filtered by their size on screen: thinner than a pixel, they fade out instead of shimmering.
		float fw = max(fwidth(q.y), 1e-4), fa = max(fwidth(along), 1e-4);
		float gw = max(0.012, fw * 1.5);
		float gap = smoothstep(0.0, gw, fract(q.y / plank_width) * plank_width) * smoothstep(0.0, gw, (1.0 - fract(q.y / plank_width)) * plank_width);
		float butt = smoothstep(0.0, max(0.01, fa * 1.5), fract(along / 2.4) * 2.4);
		float fade = smoothstep(0.03, 0.006, fw);
		gap = mix(0.75, gap, fade); butt = mix(1.0, butt, fade);
		float grain = gnoise(vec2(along * 0.6, q.y * 38.0 + id * 9.0));
		c = color * (0.72 + 0.45 * id) * (0.85 + 0.3 * grain);
		c = mix(c, vec3(0.32, 0.3, 0.27) * (0.8 + 0.3 * grain), wear * 0.6 * n);   // silvered, sun-bleached
		c *= mix(0.25, 1.0, gap * butt);
		bump = (gap * butt - 1.0) * 0.6 + grain * 0.15;
		rough = 0.9;
	} else if (kind == 1 || kind == 2) {
		float corr = kind == 2 ? sin(uv.x * 40.0) : 0.0;
		// Paint: faded, uneven. Rust: small chips and speckles, worse with wear, plus streaks running down walls.
		vec3 paint = color * (0.85 + 0.2 * n) * mix(1.0, 0.8, fbm(uv * 0.35 + 3.0));
		float chips = smoothstep(0.66 - wear * 0.12, 0.72 - wear * 0.12, fbm(uv * 7.0 + 7.0));
		float speck = smoothstep(0.78, 0.82, fbm(uv * 22.0 + 1.0)) * wear;
		float streak = wall ? smoothstep(0.6, 0.85, fbm(vec2(uv.x * 9.0, uv.y * 0.5))) * smoothstep(0.4, 0.7, fbm(uv * 1.5)) : 0.0;
		float rust = clamp(chips * 0.85 + speck + streak * wear * 0.7 + (kind == 2 ? wear * 0.35 * smoothstep(0.45, 0.7, n) : 0.0), 0.0, 1.0);
		vec3 rustc = mix(color2, color2 * vec3(1.3, 0.9, 0.7), fine) * (0.55 + 0.5 * fine);
		c = mix(paint, rustc, rust);
		rough = mix(0.55, 0.92, rust);
		bump = corr * 0.5 + rust * fine * 0.4;
	} else if (kind == 3) {
		c = color * (0.75 + 0.35 * n) * (0.9 + 0.2 * fine);
		float stain = wall ? smoothstep(0.5, 0.85, fbm(vec2(uv.x * 3.0, uv.y * 0.4))) : 0.0;
		c = mix(c, c * 0.45, stain * wear);
		c = mix(c, color2, smoothstep(0.7, 0.9, fbm(uv * 2.0 + 11.0)) * wear * 0.6);
		rough = 0.92;
		bump = fine * 0.3;
	} else if (kind == 4) {
		vec2 b = uv / vec2(0.24, 0.075);
		b.x += mod(floor(b.y), 2.0) * 0.5;
		vec2 f = fract(b);
		float mortar = smoothstep(0.0, 0.06, f.x) * smoothstep(0.0, 0.06, 1.0 - f.x) * smoothstep(0.0, 0.12, f.y) * smoothstep(0.0, 0.12, 1.0 - f.y);
		float id = hash12(floor(b));
		c = mix(vec3(0.5, 0.47, 0.4), color * (0.75 + 0.4 * id), mortar);
		c = mix(c, color2, smoothstep(0.6, 0.85, n) * wear);   // moss
		rough = 0.9;
		bump = mortar - 1.0;
	} else {
		c = color * (0.85 + 0.25 * n);
		rough = 0.7;
		bump = fine * 0.1;
	}
	return vec4(c, rough);
}

void fragment() {
	vec3 nw = normalize(v_wnormal);
	vec3 w = abs(nw);
	w = pow(w, vec3(6.0));
	w /= (w.x + w.y + w.z);
	vec3 p = v_world;
	float bx, by, bz;
	vec4 px = pattern(p.zy, true, bx);
	vec4 py = pattern(p.xz, false, by);
	vec4 pz = pattern(p.xy, true, bz);
	vec4 s = px * w.x + py * w.y + pz * w.z;
	float bump = bx * w.x + by * w.y + bz * w.z;

	// Grime collects low down; near the waterline things are wet and dark with a scum line.
	float h = p.y;
	float grime = (1.0 - smoothstep(0.0, 2.5, h)) * 0.35 * wear;
	vec3 albedo = s.rgb * (1.0 - grime);
	float wet = clamp((1.0 - smoothstep(-0.1, 0.6, h)) + rain * 0.7, 0.0, 1.0);
	albedo *= mix(1.0, 0.55, wet);
	if (h < 0.25 && h > -0.2) albedo = mix(albedo, vec3(0.12, 0.13, 0.06), 0.5);

	// Small bump from the pattern (derivative-based, cheap).
	vec3 dpdx = dFdx(p), dpdy = dFdy(p);
	float dbx = dFdx(bump), dby = dFdy(bump);
	vec3 r1 = cross(dpdy, nw), r2 = cross(nw, dpdx);
	float det = dot(dpdx, r1);
	vec3 surf_grad = sign(det) * (dbx * r1 + dby * r2);
	vec3 nb = normalize(abs(det) * nw - surf_grad * 0.02);
	if (space == 1) nb = (inverse(frame_inv) * vec4(nb, 0.0)).xyz;
	NORMAL = normalize((VIEW_MATRIX * vec4(nb, 0.0)).xyz);

	ALBEDO = albedo;
	ROUGHNESS = mix(s.a, 0.25, wet * 0.8);
	SPECULAR = 0.4;
	METALLIC = (kind == 1 || kind == 2) ? 0.35 * (1.0 - s.a) : 0.0;
	EMISSION = emission_color * emission_k;
}
