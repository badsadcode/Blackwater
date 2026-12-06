// Trees, reeds and hanging moss moving in the wind. Adapted from River's Foliage.gdshader (the trunk-sway and
// gust maths); the JustBad trees carry no wind data in UV2, so leaf flutter is driven by position instead.
//   * the whole plant sways from its base, growing with height (stiff trunk, loose crown), in slow gusts that roll
//     across the swamp (a phase from the plant's position), stronger in storms (wind uniform from EnvironmentRig);
//   * leaf cards flutter fast and small;
//   * hanging = 1 (Spanish moss): it swings like a pendulum from its attachment point, more towards the tips.
// Works on MultiMesh instances (MODEL_MATRIX is the instance's transform).
shader_type spatial;
render_mode cull_disabled, specular_schlick_ggx;

global uniform float wind_strength;     // 0 calm .. 1 storm (EnvironmentRig)
uniform sampler2D albedo_tex : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform vec4 albedo_color : source_color = vec4(1.0);
uniform bool has_texture = true;
uniform bool use_vertex_color = false;
uniform bool cutout = false;
uniform float tree_height = 12.0;
uniform float sway = 0.012;
uniform float flutter = 0.035;
uniform float hanging = 0.0;
uniform float translucency = 0.35;

void vertex() {
	vec3 origin = MODEL_MATRIX[3].xyz;
	float phase = origin.x * 0.11 + origin.z * 0.07;
	float w = 0.35 + 1.3 * wind_strength;
	// Gusts roll across the swamp: a slow travelling wave plus a quicker wobble.
	float gust = sin(TIME * 0.8 - origin.x * 0.02 - origin.z * 0.015) * 0.6 + sin(TIME * 2.1 + phase * 1.7) * 0.25 + 0.35;
	vec2 dir = vec2(0.8, 0.6);
	if (hanging > 0.5) {
		float drop = max(-VERTEX.y, 0.0);
		float swing = sin(TIME * 1.3 + phase * 3.0) * 0.6 + sin(TIME * 2.7 + phase) * 0.3;
		VERTEX.xz += dir * drop * drop * 0.05 * w * (swing + gust * 0.5);
		VERTEX.x += sin(TIME * 4.0 + VERTEX.y * 3.0 + phase) * 0.015 * drop;
	} else {
		float h = clamp(VERTEX.y / max(tree_height, 0.5), 0.0, 1.5);
		float bend = sway * tree_height * h * h * gust * w;
		VERTEX.xz += dir * bend;
		if (cutout) {
			float leaf = flutter * h * w * sin(TIME * 7.0 + phase * 5.0 + dot(VERTEX, vec3(3.1, 1.7, 2.3)));
			VERTEX += vec3(leaf * 0.6, leaf, leaf * 0.4);
		}
	}
}

void fragment() {
	vec4 a = (has_texture ? texture(albedo_tex, UV) : vec4(1.0)) * albedo_color;
	if (use_vertex_color) a.rgb *= COLOR.rgb;
	ALBEDO = a.rgb;
	if (cutout) {
		// Keep distant crowns full: mipmapping averages the alpha away otherwise (River's trick).
		float lod = has_texture ? max(textureQueryLod(albedo_tex, UV).x, 0.0) : 0.0;
		ALPHA = a.a * (1.0 + lod * 0.3);
		ALPHA_SCISSOR_THRESHOLD = 0.4;
		BACKLIGHT = a.rgb * translucency;   // sunlight through leaves
	}
	ROUGHNESS = 0.85;
	SPECULAR = 0.35;
}
