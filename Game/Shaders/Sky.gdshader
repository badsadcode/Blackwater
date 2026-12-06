// Blackwater's sky: an art-directed atmosphere gradient (colours from EnvironmentRig, so dawn/dusk/night/storm
// stay under our control) with real VOLUMETRIC CLOUDS on top, plus a sun disc, a moon and stars.
//
// Clouds: a slab between cloud_bottom and cloud_top metres, raymarched (half resolution for speed) through two
// 3D noise textures (round billowing shapes, eroded by a finer detail noise). Lit by the sun with Beer-Lambert
// extinction, a "powder" darkening on the shadowed side and a forward-scattering phase function, so they get
// bright silver edges against the sun and heavy dark bellies. coverage (0 clear .. 1 overcast) and darkness
// (storm) come from the weather; the wind slides them across the sky.
// The radiance pass (reflections and ambient light) uses a cheaper march so the sky colours the world too.
shader_type sky;
render_mode use_half_res_pass;

uniform vec3 zenith_color : source_color = vec3(0.3, 0.4, 0.5);
uniform vec3 horizon_color : source_color = vec3(0.6, 0.6, 0.55);
uniform vec3 ground_color : source_color = vec3(0.1, 0.1, 0.08);
uniform vec3 sun_dir = vec3(0.0, 0.5, -0.8);       // towards the sun
uniform vec3 moon_dir = vec3(0.3, 0.6, 0.7);
uniform vec3 sun_color : source_color = vec3(1.0, 0.9, 0.8);
uniform float sun_energy = 1.0;     // 0 at night
uniform float night = 0.0;
uniform float coverage = 0.5;
uniform float darkness = 0.0;
uniform float flash = 0.0;          // lightning, lights the clouds from inside
uniform vec2 wind_offset = vec2(0.0);
uniform float cloud_bottom = 1100.0;
uniform float cloud_top = 2600.0;
uniform sampler3D cloud_noise : repeat_enable, filter_linear;
uniform sampler3D detail_noise : repeat_enable, filter_linear;

float hash13(vec3 p) { p = fract(p * 0.1031); p += dot(p, p.zyx + 31.32); return fract((p.x + p.y) * p.z); }

vec3 atmosphere(vec3 dir) {
	float y = dir.y;
	vec3 c;
	if (y >= 0.0) c = mix(horizon_color, zenith_color, pow(clamp(y, 0.0, 1.0), 0.45));
	else c = mix(horizon_color, ground_color, smoothstep(0.0, 0.25, -y));
	// Sun glow (Mie): a warm halo around the sun, wider and stronger near the horizon.
	float sd = max(dot(dir, normalize(sun_dir)), 0.0);
	float low = 1.0 - smoothstep(0.0, 0.5, sun_dir.y);
	c += sun_color * sun_energy * (pow(sd, 8.0) * (0.15 + 0.35 * low) + pow(sd, 64.0) * 0.4);
	return c;
}

float remap(float v, float a, float b, float c, float d) { return c + (v - a) / (b - a) * (d - c); }

// Cloud density at a point (metres).
float density(vec3 p, bool cheap) {
	float hf = clamp((p.y - cloud_bottom) / (cloud_top - cloud_bottom), 0.0, 1.0);
	// Cumulus profile: flat-ish base, rounded tops; storm clouds fill the slab.
	float profile = smoothstep(0.0, 0.12, hf) * (1.0 - smoothstep(mix(0.55, 0.95, coverage), 1.0, hf));
	vec3 q = vec3(p.x + wind_offset.x, p.y, p.z + wind_offset.y);
	float base = texture(cloud_noise, q * 0.00012).r * 0.65 + texture(cloud_noise, q * 0.00031 + 0.37).r * 0.35;
	float d = clamp(remap(base * profile, 1.0 - coverage * 0.78, 1.0, 0.0, 1.0), 0.0, 1.0);
	if (!cheap && d > 0.0) {
		float det = texture(detail_noise, q * 0.0011 + vec3(0.0, -TIME * 0.002, 0.0)).r;
		d = clamp(remap(d, det * 0.35 * (1.0 - hf * 0.5), 1.0, 0.0, 1.0), 0.0, 1.0);
	}
	return d * mix(0.018, 0.035, darkness);
}

float hg(float c, float g) { float g2 = g * g; return (1.0 - g2) / (4.0 * PI * pow(1.0 + g2 - 2.0 * g * c, 1.5)); }

// Raymarch the cloud slab from the camera along dir. Returns light (rgb) and opacity (a).
vec4 clouds(vec3 dir, int steps, int lsteps, bool cheap) {
	if (dir.y < 0.015) return vec4(0.0);
	float t0 = (cloud_bottom - 2.0) / dir.y, t1 = (cloud_top - 2.0) / dir.y;
	t1 = min(t1, t0 + 9000.0);
	float stepLen = (t1 - t0) / float(steps);
	float jitter = hash13(dir * 1000.0 + fract(TIME));
	vec3 sdir = normalize(sun_dir.y > -0.05 ? sun_dir : moon_dir);
	float lightK = sun_energy + night * 0.06;
	vec3 lcol = mix(sun_color, vec3(0.55, 0.62, 0.8), night);
	float cosang = dot(dir, sdir);
	float phase = mix(hg(cosang, 0.6), hg(cosang, -0.2), 0.3) * 4.0 * PI;
	vec3 amb = mix(zenith_color, horizon_color, 0.5) * (0.65 - darkness * 0.35);
	float trans = 1.0;
	vec3 light = vec3(0.0);
	for (int i = 0; i < steps; i++) {
		if (trans < 0.02) break;
		float t = t0 + (float(i) + jitter) * stepLen;
		vec3 p = dir * t;
		float d = density(p, cheap);
		if (d <= 0.0) continue;
		// Light march towards the sun: how much cloud is in the way.
		float ld = 0.0;
		float ls = 160.0;
		for (int j = 1; j <= lsteps; j++) ld += density(p + sdir * ls * float(j), true) * ls;
		float beer = exp(-ld * 1.1);
		float powder = 1.0 - exp(-d * stepLen * 2.0);
		vec3 sun_l = lcol * lightK * beer * mix(1.0, powder, 0.5) * phase;
		float hf = clamp((p.y - cloud_bottom) / (cloud_top - cloud_bottom), 0.0, 1.0);
		vec3 lit = sun_l * 1.3 + amb * mix(0.45, 1.0, hf) + vec3(0.75, 0.8, 1.0) * flash * 3.0 * (1.0 - hf);
		float a = 1.0 - exp(-d * stepLen);
		light += trans * a * lit;
		trans *= 1.0 - a;
	}
	// Far clouds melt into the horizon haze.
	float far = smoothstep(0.02, 0.18, dir.y);
	return vec4(light * far, (1.0 - trans) * far);
}

vec3 stars_and_moon(vec3 dir) {
	vec3 c = vec3(0.0);
	if (night <= 0.0) return c;
	vec3 g = floor(dir * 300.0);
	float h = hash13(g);
	if (h > 0.9975) {
		float tw = 0.6 + 0.4 * sin(TIME * (1.0 + h * 5.0) + h * 40.0);
		c += vec3(0.85, 0.9, 1.0) * tw * smoothstep(0.0, 0.15, dir.y) * (h - 0.9975) * 400.0;
	}
	float md = dot(dir, normalize(moon_dir));
	c += vec3(0.9, 0.92, 0.85) * smoothstep(0.99955, 0.9997, md) * 4.0;      // the disc
	c += vec3(0.4, 0.45, 0.55) * pow(max(md, 0.0), 200.0) * 0.8;            // glow
	return c * night;
}

void sky() {
	vec3 dir = EYEDIR;
	if (AT_CUBEMAP_PASS) {
		vec4 cl = clouds(dir, 10, 2, true);
		COLOR = atmosphere(dir) * (1.0 - cl.a) + cl.rgb;
	} else if (AT_HALF_RES_PASS) {
		vec4 cl = clouds(dir, 44, 5, false);
		COLOR = cl.rgb;
		ALPHA = cl.a;
	} else {
		vec3 base = atmosphere(dir);
		// Sun disc (hidden behind clouds).
		float sd = dot(dir, normalize(sun_dir));
		base += sun_color * sun_energy * smoothstep(0.9993, 0.99965, sd) * 25.0;
		vec4 cl = HALF_RES_COLOR;   // the half-resolution cloud pass, already sampled for this pixel
		base += stars_and_moon(dir) * (1.0 - cl.a);
		COLOR = base * (1.0 - cl.a) + cl.rgb;
	}
}
