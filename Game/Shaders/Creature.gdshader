// The Miremaw's skin: pale, diseased, mottled grey-green with dark veins and scars, wet and glistening, light
// bleeding through thin parts (subsurface scattering). growth = 1 for the dark parasitic growths (glossy, black-
// purple, faintly pulsing). Built for an enormous salamander-catfish that has been very unwell for a long time.
shader_type spatial;
render_mode cull_back, specular_schlick_ggx;

uniform float growth = 0.0;
uniform vec3 skin : source_color = vec3(0.42, 0.44, 0.36);
uniform vec3 skin_dark : source_color = vec3(0.16, 0.18, 0.13);
uniform vec3 belly : source_color = vec3(0.6, 0.56, 0.47);
uniform vec3 vein : source_color = vec3(0.22, 0.08, 0.1);
uniform float wet = 1.0;
uniform float hurt = 0.0;          // flashes red-raw when hit
uniform float burn = 0.0;          // charred by the flamethrower
uniform float shock = 0.0;         // electric glow from the Shocker

varying vec3 v_obj;
varying vec3 v_nobj;

void vertex() { v_obj = VERTEX; v_nobj = NORMAL; }

float hash13(vec3 p) { p = fract(p * 0.1031); p += dot(p, p.zyx + 31.32); return fract((p.x + p.y) * p.z); }
float noise3(vec3 p) {
	vec3 i = floor(p), f = fract(p);
	vec3 u = f * f * (3.0 - 2.0 * f);
	float n = mix(mix(mix(hash13(i), hash13(i + vec3(1,0,0)), u.x), mix(hash13(i + vec3(0,1,0)), hash13(i + vec3(1,1,0)), u.x), u.y),
	              mix(mix(hash13(i + vec3(0,0,1)), hash13(i + vec3(1,0,1)), u.x), mix(hash13(i + vec3(0,1,1)), hash13(i + vec3(1,1,1)), u.x), u.y), u.z);
	return n;
}
float fbm3(vec3 p) { float s = 0.0, a = 0.5; for (int i = 0; i < 4; i++) { s += noise3(p) * a; p = p * 2.1 + 1.7; a *= 0.5; } return s; }

void fragment() {
	vec3 p = v_obj * 3.0;
	float blotch = fbm3(p * 0.6);
	float fine = fbm3(p * 4.0);
	// Veins: thin ridges of a warped noise.
	float vn = abs(fbm3(p * 1.4 + fbm3(p * 0.8) * 2.0) - 0.5);
	float veins = 1.0 - smoothstep(0.0, 0.035, vn);
	float down = clamp(-v_nobj.y, 0.0, 1.0);
	vec3 c = mix(skin, skin_dark, smoothstep(0.42, 0.68, blotch));
	c = mix(c, belly, smoothstep(0.3, 0.8, down) * 0.7);
	c *= 0.8 + 0.35 * fine;
	c = mix(c, vein, veins * 0.6);
	// Pale sores.
	float sore = smoothstep(0.72, 0.78, fbm3(p * 1.1 + 9.0));
	c = mix(c, vec3(0.7, 0.62, 0.55), sore * 0.7);
	float rough = mix(0.32, 0.55, fine) * (1.0 - wet * 0.5);
	vec3 sss = vec3(0.45, 0.2, 0.15);
	if (growth > 0.5) {
		c = mix(vec3(0.02, 0.025, 0.015), vec3(0.07, 0.05, 0.06), fine);
		rough = 0.12;
		sss = vec3(0.15, 0.04, 0.1);
		EMISSION = vec3(0.025, 0.008, 0.02) * (0.5 + 0.5 * sin(TIME * 1.7 + blotch * 10.0)) * fine;
	}
	c = mix(c, vec3(0.55, 0.05, 0.03), hurt * 0.6);
	c = mix(c, vec3(0.04, 0.03, 0.02), burn * smoothstep(0.3, 0.7, fine + 0.2));
	EMISSION += vec3(0.4, 0.6, 1.0) * shock * (0.5 + 0.5 * sin(TIME * 60.0 + fine * 20.0)) * veins * 3.0;
	ALBEDO = c;
	ROUGHNESS = rough;
	SPECULAR = 0.6;
	SSS_STRENGTH = 0.6;
	SSS_TRANSMITTANCE_COLOR = vec4(sss, 1.0);
	SSS_TRANSMITTANCE_DEPTH = 0.6;
	BACKLIGHT = sss * 0.25;
	// Bumpy hide.
	vec3 e = vec3(0.04, 0.0, 0.0);
	vec3 g = vec3(fbm3(p * 4.0 + e.xyy * 20.0) - fine, fbm3(p * 4.0 + e.yxy * 20.0) - fine, fbm3(p * 4.0 + e.yyx * 20.0) - fine);
	NORMAL = normalize(NORMAL + (VIEW_MATRIX * vec4(g * 1.6, 0.0)).xyz);
}
