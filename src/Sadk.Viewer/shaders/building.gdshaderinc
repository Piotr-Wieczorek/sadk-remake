// Buildings: pass RenderHouse of house_shader.fx (sadk-resurrected docs/sim/rendering.md §3.9 "Building shading"):
//     vertex:  direct = saturate(N . -mainLight) * lightColor           (N through the instance matrix, not normalised)
//     pixel:   D   = ambient + direct * shadow
//              rgb = D * diffuse * colourMap
//              rgb = lerp(rgb, rgb * lightMap, saturate(1.5 - D))       per channel: the light map shows where D < 1.5
//              alpha test > 127
// Texture coordinates get half a texel of their texture; the colour map (third set, in CUSTOM0) is shifted in u by
// the variation, (instanceId mod numVariations) / numVariations. Computed in gamma space and handed to Godot as linear:
// the diffuse and colour map through ALBEDO, D and the light-map term through DIFFUSE_LIGHT (the product is the same).
// Define CUT for a building rising out of its construction site: what lies above clip_y is cut away and both sides
// are drawn, so the open cut shows the inner faces (the original's user clip plane and D3DCULL_NONE).
#ifdef CUT
render_mode cull_disabled;
#else
render_mode cull_back;
#endif

global uniform vec3 sadk_light_color;
global uniform vec3 sadk_ambient;
global uniform float sadk_shadow;
global uniform vec3 sadk_light_dir;
global uniform bool sadk_pixel_light;    // the remake's option: N . L per pixel (original_light.gdshaderinc)

uniform sampler2D diffuse_tex : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D light_tex : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D color_map : filter_linear, repeat_enable;
uniform bool has_light_map = false;
uniform bool has_color_map = false;
uniform float color_map_offset = 0.0;
uniform float clip_y = 1e9;
uniform float normal_scale = 1.0;        // see original_light.gdshaderinc

varying vec3 v_direct;
varying vec3 v_normal;
varying float v_normal_len;
varying vec2 uv_cm;
varying vec3 w_pos;
varying vec3 lm;

void vertex() {
	vec3 n = (MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz * normal_scale;
	vec3 l = vec3(sadk_light_dir.x, sadk_light_dir.y, -sadk_light_dir.z);
	v_direct = clamp(clamp(dot(n, -l), 0.0, 1.0) * sadk_light_color, 0.0, 1.0);
	v_normal = n;
	v_normal_len = length(n);
	uv_cm = CUSTOM0.xy + 0.5 / vec2(textureSize(color_map, 0)) + vec2(color_map_offset, 0.0);
	w_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
#ifdef CUT
	if (w_pos.y > clip_y) discard;
#endif
	vec4 c = texture(diffuse_tex, UV + 0.5 / vec2(textureSize(diffuse_tex, 0)));
	if (c.a <= 127.0 / 255.0) discard;
	vec3 cm = has_color_map ? texture(color_map, uv_cm).rgb : vec3(1.0);
	lm = has_light_map ? texture(light_tex, UV2 + 0.5 / vec2(textureSize(light_tex, 0))).rgb : vec3(1.0);
	ALBEDO = pow(c.rgb * cm, vec3(2.2));
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
}

void light() {
	float sh = mix(sadk_shadow, 1.0, ATTENUATION);
	vec3 direct = v_direct;
	if (sadk_pixel_light && v_normal_len > 0.0) {
		vec3 l = vec3(sadk_light_dir.x, sadk_light_dir.y, -sadk_light_dir.z);
		direct = clamp(clamp(dot(normalize(v_normal), -l) * v_normal_len, 0.0, 1.0) * sadk_light_color, 0.0, 1.0);
	}
	vec3 D = sadk_ambient + direct * sh;
	vec3 k = D * mix(vec3(1.0), lm, clamp(1.5 - D, 0.0, 1.0));
	DIFFUSE_LIGHT = pow(max(k, vec3(0.0)), vec3(2.2));
}
