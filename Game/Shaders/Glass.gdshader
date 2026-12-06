// Window glass, aiming for "photograph" rather than "game": Blackwater's look is chibi people in an ultra-realistic
// world, so glass behaves like glass.
//   * Clear float glass: almost no absorption, Fresnel reflection (strong at grazing angles, faint head-on), so you
//     always read the pane without it hiding what is behind it. Premultiplied blending keeps the reflections at full
//     strength while the glass itself stays transparent.
//   * Grime: dirt and smudges, heavier towards the frame, raising roughness and adding a faint haze.
//   * Rain (rain > 0): beads of water that act as little lenses (they refract and flip what is behind them) and
//     drops that run DOWN, along real gravity in the pane's plane (a rolling boat tips them sideways), wiping a clean
//     path and leaving a trail of tiny beads.
//   * interior = 1 (house windows): a fake room behind the pane (interior mapping): plank walls, a floor, a ceiling,
//     curtains, lit by a warm lamp when lamp > 0, near-black when not. Per window variety via instance uniform seed.
// The mesh is a QuadMesh (XY plane, facing +Z); pane_size must match its size in metres.
shader_type spatial;
render_mode blend_premul_alpha, cull_disabled, depth_draw_opaque, specular_schlick_ggx;

uniform sampler2D screen_tex : hint_screen_texture, filter_linear_mipmap, repeat_disable;
uniform vec2 pane_size = vec2(1.0, 1.0);
uniform float rain = 0.0;
uniform float grime = 0.5;
uniform vec3 tint : source_color = vec3(0.92, 0.97, 0.95);   // float glass is faintly green
uniform int interior = 0;
uniform float lamp = 1.0;
uniform vec3 lamp_color : source_color = vec3(1.0, 0.62, 0.3);
uniform vec2 mullions = vec2(1.0, 1.0);                      // panes across, down (frame bars between them)
uniform float frame_width = 0.035;
uniform vec3 frame_color : source_color = vec3(0.16, 0.12, 0.08);
instance uniform float seed = 0.0;

varying vec3 v_local;
varying vec2 v_down;      // gravity in the pane's plane (local x, y)
varying vec3 v_cam_local;

void vertex() {
	v_local = VERTEX;
	mat4 inv = inverse(MODEL_MATRIX);
	vec3 g = (inv * vec4(0.0, -1.0, 0.0, 0.0)).xyz;
	v_down = length(g.xy) > 0.05 ? normalize(g.xy) : vec2(0.0, -1.0);
	v_cam_local = (inv * vec4(CAMERA_POSITION_WORLD, 1.0)).xyz;
}

float hash12(vec2 p) { vec3 p3 = fract(vec3(p.xyx) * 0.1031); p3 += dot(p3, p3.yzx + 33.33); return fract((p3.x + p3.y) * p3.z); }
float vnoise(vec2 p) {
	vec2 i = floor(p), f = fract(p);
	vec2 u = f * f * (3.0 - 2.0 * f);
	return mix(mix(hash12(i), hash12(i + vec2(1, 0)), u.x), mix(hash12(i + vec2(0, 1)), hash12(i + vec2(1, 1)), u.x), u.y);
}

// Water on the pane as a height field (metres-ish, only the shape matters). q: x across, y DOWN the pane (metres).
float water(vec2 q, float t) {
	if (rain <= 0.001) return 0.0;
	float h = 0.0;
	// Running drops: one per 6 cm column now and then, sliding down with a slight wobble.
	float colw = 0.06;
	float col = floor(q.x / colw);
	float hc = hash12(vec2(col, 7.1));
	float running = step(hc, 0.55 * rain);
	float speed = 0.05 + 0.18 * hash12(vec2(col, 3.3));
	float span = pane_size.y + 0.6;
	float dropY = mod(t * speed + hc * 17.0, span) - 0.3;
	float wob = sin(q.y * 23.0 + hc * 40.0) * 0.004;
	vec2 dc = vec2((col + 0.5) * colw + (hc - 0.5) * 0.02 + wob, dropY);
	vec2 dd = (q - dc) * vec2(1.0, 0.75);
	float rr = 0.007 + 0.005 * hc;
	h = max(h, running * sqrt(max(0.0, 1.0 - dot(dd, dd) / (rr * rr))) * rr);
	// The trail it leaves: tiny beads above the drop (it has passed there), fading with distance.
	vec2 tq = q / 0.012;
	vec2 tc = floor(tq);
	float th = hash12(tc + 91.0);
	vec2 tp = (tc + 0.5 + (vec2(hash12(tc + 3.0), hash12(tc + 5.0)) - 0.5) * 0.6) * 0.012;
	float inTrail = running * step(abs(tp.x - dc.x), 0.006) * step(tp.y, dc.y) * (1.0 - smoothstep(0.05, 0.35, dc.y - tp.y));
	float tr = 0.0018 * th;
	h = max(h, inTrail * step(0.45, th) * sqrt(max(0.0, 1.0 - dot(q - tp, q - tp) / (tr * tr + 1e-9))) * tr);
	// Static beads: appear, grow, and get wiped by passing drops.
	for (int layer = 0; layer < 2; layer++) {
		float cell = layer == 0 ? 0.016 : 0.009;
		vec2 c = floor(q / cell) + float(layer) * 37.0;
		float hb = hash12(c);
		if (hb > rain * 0.5) continue;
		vec2 bp = (floor(q / cell) + 0.5 + (vec2(hash12(c + 1.3), hash12(c + 2.7)) - 0.5) * 0.7) * cell;
		float life = 6.0 + 10.0 * hash12(c + 4.1);
		float age = fract(t / life + hb * 13.0);
		float r = cell * (0.12 + 0.26 * hash12(c + 8.8)) * smoothstep(0.0, 0.15, age);
		// Wiped where the running drop of this column has passed recently.
		float bcol = floor(bp.x / colw);
		float wiped = (bcol == col && running > 0.5 && bp.y < dc.y && dc.y - bp.y < 0.5 && abs(bp.x - dc.x) < 0.01) ? 1.0 : 0.0;
		float d2 = dot(q - bp, q - bp);
		h = max(h, (1.0 - wiped) * sqrt(max(0.0, 1.0 - d2 / (r * r + 1e-9))) * r);
	}
	return h;
}

// Interior mapping: the colour of a fake room seen through the pane at local point p, looking along dir.
vec3 room(vec3 p, vec3 dir) {
	float s = seed;
	vec3 rmin = vec3(-1.6, -1.15, -3.0), rmax = vec3(1.6, 1.25, 0.0);
	vec3 inv = 1.0 / dir;
	vec3 t1 = (rmin - p) * inv, t2 = (rmax - p) * inv;
	vec3 tf = max(t1, t2);
	float t = min(min(tf.x, tf.y), tf.z);
	vec3 hit = p + dir * t;
	vec3 base;
	float plank;
	vec3 n;
	if (t == tf.z) { n = vec3(0, 0, 1); plank = fract(hit.x / 0.2); base = vec3(0.28, 0.2, 0.13); }
	else if (t == tf.x) { n = vec3(-sign(dir.x), 0, 0); plank = fract(hit.z / 0.2); base = vec3(0.26, 0.19, 0.12); }
	else if (dir.y < 0.0) { n = vec3(0, 1, 0); plank = fract(hit.x / 0.14); base = vec3(0.16, 0.11, 0.07); }
	else { n = vec3(0, -1, 0); plank = fract(hit.z / 0.25); base = vec3(0.12, 0.09, 0.07); }
	base *= mix(0.55, 1.0, smoothstep(0.0, 0.06, plank) * smoothstep(1.0, 0.94, plank));
	base *= 0.8 + 0.4 * vnoise(hit.xz * 3.0 + hit.y * 2.0 + s * 10.0);
	// A table and a shelf: dark shapes against the light.
	if (t == tf.z && abs(hit.x - (hash12(vec2(s, 1.0)) - 0.5) * 1.6) < 0.5 && hit.y < -0.35 && hit.y > -0.45) base *= 0.25;
	if (t == tf.z && hit.y > 0.3 && hit.y < 0.36 && hit.x > -1.2 && hit.x < 0.2 + hash12(vec2(s, 2.0))) base *= 0.3;
	// Lamp near the ceiling.
	vec3 lp = vec3((hash12(vec2(s, 3.0)) - 0.5) * 1.6, 0.9, -1.2 - hash12(vec2(s, 4.0)) * 1.2);
	vec3 l = lp - hit;
	float d = length(l);
	float diffuse = max(dot(n, l / d), 0.0) * 0.8 + 0.2;
	vec3 lc = lamp_color * mix(0.85, 1.15, hash12(vec2(s, 5.0)));
	vec3 lit = base * lc * lamp * 3.2 * diffuse / (1.0 + d * d * 0.55);
	// Ambient: the room is never quite black (moonlight through the window, embers).
	return lit + base * 0.03;
}

void fragment() {
	vec2 uv = UV;                       // 0..1 across the pane (y down)
	vec2 pl = (uv - 0.5) * pane_size;   // metres from the centre, y down
	// Pane coordinates aligned with gravity: x across, y down the slope of the glass.
	vec2 down = normalize(v_down * vec2(1.0, -1.0));    // local y is up in the quad, UV y is down
	vec2 across = vec2(down.y, -down.x);
	vec2 q = vec2(dot(pl, across), dot(pl, down));

	// Frame and mullions: solid painted wood.
	vec2 cells = uv * mullions;
	vec2 fcell = fract(cells);
	vec2 bar = frame_width / pane_size * mullions;
	float edgeBar = step(min(uv.x, 1.0 - uv.x), frame_width / pane_size.x) + step(min(uv.y, 1.0 - uv.y), frame_width / pane_size.y);
	float midBar = step(min(fcell.x, 1.0 - fcell.x), bar.x * 0.5) * step(1.5, mullions.x) + step(min(fcell.y, 1.0 - fcell.y), bar.y * 0.5) * step(1.5, mullions.y);
	float frame = clamp(edgeBar + midBar, 0.0, 1.0);

	// Water height field and its slope (three samples).
	float e = 0.0008;
	float h0 = water(q, TIME);
	float hx = water(q + vec2(e, 0.0), TIME);
	float hy = water(q + vec2(0.0, e), TIME);
	vec2 slope = vec2(hx - h0, hy - h0) / e;
	float wet = smoothstep(0.0, 0.0006, h0);

	// Grime: towards the frame and in smudges.
	float edge = min(min(uv.x, 1.0 - uv.x) * pane_size.x, min(uv.y, 1.0 - uv.y) * pane_size.y);
	float dirt = grime * (0.55 * (1.0 - smoothstep(0.0, 0.12, edge)) + 0.35 * smoothstep(0.55, 0.85, vnoise(pl * 9.0 + seed * 3.0)) + 0.15 * vnoise(pl * 40.0));
	dirt = clamp(dirt, 0.0, 1.0) * (1.0 - wet * 0.7);

	// Surface normal: flat glass, bent by the water.
	vec2 gpl = slope.x * across + slope.y * down;          // slope in pane coords (y down)
	vec3 nl = normalize(vec3(-gpl.x, gpl.y, 1.0));          // quad-local normal (y up)
	vec3 nw = normalize((MODEL_MATRIX * vec4(nl, 0.0)).xyz);
	if (!FRONT_FACING) nw = -nw;
	NORMAL = normalize((VIEW_MATRIX * vec4(nw, 0.0)).xyz);
	vec3 vdir = normalize(-VERTEX);
	float cosv = clamp(dot(NORMAL, vdir), 0.0, 1.0);

	vec3 emission = vec3(0.0);
	float alpha;
	vec3 albedo;
	if (interior == 1) {
		// A room behind the glass: the glass reflects on top (specular), the room shows through (emission).
		vec3 dir = normalize(v_local - v_cam_local);
		dir.xy += slope * 0.6 * wet;
		vec3 r = dir.z < -0.01 ? room(v_local, normalize(dir)) : vec3(0.0);
		// Curtains: cloth at the sides, lit from behind (translucent) when the lamp is on.
		float cw = 0.16 + 0.12 * hash12(vec2(seed, 9.0));
		float curtain = smoothstep(cw, cw - 0.03, uv.x) + smoothstep(1.0 - cw, 1.0 - cw + 0.03, uv.x);
		vec3 cloth = mix(vec3(0.45, 0.3, 0.18), vec3(0.35, 0.12, 0.1), hash12(vec2(seed, 7.0))) * (0.75 + 0.25 * sin(uv.x * 140.0));
		r = mix(r, cloth * (lamp * lamp_color * 0.9 + 0.02), clamp(curtain, 0.0, 1.0) * 0.92);
		float fres = 0.04 + 0.96 * pow(1.0 - cosv, 5.0);
		emission = r * tint * (1.0 - fres) * (1.0 - dirt * 0.5);
		albedo = mix(vec3(0.0), vec3(0.2, 0.19, 0.16), dirt * 0.4);
		alpha = 1.0;
	} else {
		// See-through glass. Only water beads are drawn as refracting lenses (they flip the view behind them).
		alpha = 0.01 + dirt * 0.1;
		albedo = mix(tint * 0.01, vec3(0.32, 0.3, 0.25) * 0.1, dirt);
		if (wet > 0.0) {
			// A bead is a tiny lens: it gathers (and flips) the view from around it, darkens at its rim where
			// light bends away, and catches a sharp highlight (the specular, from the bent normal).
			float rim = smoothstep(0.35, 1.2, length(slope));
			vec2 ruv = SCREEN_UV + slope * 0.012 * vec2(1.0, -1.0);
			vec3 behind = textureLod(screen_tex, ruv, 0.0).rgb;
			// Mostly see-through: real beads read as bright little lenses with a thin darker rim, not as specks.
			float lens = wet * mix(0.55, 0.8, rim);
			emission = behind * lens * mix(1.25, 0.75, rim) * vec3(0.96, 0.99, 0.98);
			alpha = mix(alpha, 1.0, lens);
			albedo *= (1.0 - lens);
		}
	}
	// The frame is opaque wood.
	albedo = mix(albedo, frame_color, frame);
	emission *= (1.0 - frame);
	alpha = mix(alpha, 1.0, frame);

	ALBEDO = albedo;           // premultiplied
	EMISSION = emission;
	ALPHA = alpha;
	ROUGHNESS = mix(mix(0.02 + dirt * 0.35, 0.05, wet), 0.75, frame);
	SPECULAR = mix(0.5, 0.35, frame);
	METALLIC = 0.0;
}
