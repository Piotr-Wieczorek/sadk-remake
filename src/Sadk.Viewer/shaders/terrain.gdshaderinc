// Port of terrain_shader.fx (rendering.md §3.3, §3.4): solid patches, or with BLEND the transition patches that
// lay a pattern over the lower ones through its mask. Computed in gamma space, handed to Godot as linear.
//
// Per pattern type: 0 plain; 1 under-water ground (the vertex colour is the under-water tint, used only here; every
// other type has a white vertex colour); 2 swamp (environment cube map, wobble); 3 specular; 4, 5 lava; 6 ice
// (planar reflection of the water's reflection picture). The swamp, lava and ice colours replace the lit colour
// by the texture's alpha, after lighting: here the lit part through ALBEDO, the replacement as EMISSION.
// With sadk_ssr (the remake's own) swamp water, and ice while the planar mirror is off, are instead smooth and
// reflective where the texture's alpha is set, and Godot's screen-space reflections (with the map's reflection
// probe behind them) mirror the scene.
#ifdef BLEND
render_mode blend_mix, depth_draw_never;
uniform sampler2D mask_tex : filter_linear_mipmap, repeat_enable;
#endif
uniform sampler2D diffuse_tex : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D normal_tex : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform samplerCube env_cube : filter_linear_mipmap;          // [data]\enviroment\cube_0.dds (swamp)
uniform bool has_normal;
uniform vec2 tex_scale = vec2(1.0);
uniform vec2 nrm_scale = vec2(1.0);
uniform int type;
uniform vec2 spec;                  // specularIntensity, specularPower
uniform float water_y = -0.1;
global uniform vec3 sadk_light_color;
global uniform vec3 sadk_ambient;
global uniform float sadk_shadow;
global uniform sampler2D sadk_mirror_tex : filter_linear, repeat_disable;
global uniform mat4 sadk_mirror_vp;
global uniform bool sadk_use_mirror;
global uniform bool sadk_ssr;
varying vec3 wpos;
varying float spec_mask;

vec3 lin(vec3 c) { return pow(max(c, vec3(0.0)), vec3(2.2)); }

// D = lightColor * saturate(N.L) * shadow + ambient; type 3 adds NMap.a * k * pow(saturate(dot(R, V)), power) with
// R = normalize(2 D N - L) (D a colour used as a vector, as written) and k = specularIntensity (material specular 1).
void light() {
	float ndl = clamp(dot(NORMAL, LIGHT), 0.0, 1.0);
	vec3 D = sadk_light_color * ndl * mix(sadk_shadow, 1.0, ATTENUATION) + sadk_ambient;
	DIFFUSE_LIGHT = lin(D);
	if (type == 3) {
		vec3 R = normalize(2.0 * D * NORMAL - LIGHT);
		float S = pow(clamp(dot(R, VIEW), 0.0, 1.0), max(spec.y, 1.0));
		SPECULAR_LIGHT = lin(vec3(spec_mask * spec.x * S));
	}
}

void vertex() { wpos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz; }

void fragment() {
	// The reflection camera sits below the water: draw only what is above it (the original's user clip plane 0).
	if (CAMERA_POSITION_WORLD.y < water_y && wpos.y < water_y) discard;
	vec3 p = vec3(wpos.x, wpos.y, -wpos.z);         // the original's left-handed world
	vec3 cam = vec3(CAMERA_POSITION_WORLD.x, CAMERA_POSITION_WORLD.y, -CAMERA_POSITION_WORLD.z);
	vec2 uv = p.xz * tex_scale;                      // TEXCOORD0 = world x, z through the texScale matrix
	if (type == 1 && p.y < -0.15) {                  // BaseLayerCaustics: wobble under water
		float s = 0.008 * clamp(-p.y * 1.42, 0.0, 1.0);
		uv += s * vec2(sin((TIME + (p.z + p.y) / 0.4) * 2.25), sin((TIME + (p.x + p.y) / 0.4) * 2.25));
	}
	if (type == 2) uv.y -= sin((TIME + (p.x + p.y) * 0.1) * 1.5) * 0.004;
	vec4 d = texture(diffuse_tex, uv);
	vec3 rgb = d.rgb;
#ifdef BLEND
	vec4 mask = texture(mask_tex, UV2 + 0.5 / vec2(textureSize(mask_tex, 0)));
	rgb = rgb + (mask.r * 2.0 - 1.0);                // the mask's red channel brightens or darkens the seam
	ALPHA = mask.a;
#endif
	vec4 nm = vec4(0.5, 0.5, 1.0, 0.0);
	if (has_normal) { nm = texture(normal_tex, p.xz * nrm_scale); NORMAL_MAP = nm.rgb; }
	spec_mask = nm.a;
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	if (type == 1) {                                 // under-water tint: lerp(vertexColour, lit, vertexAlpha)
		ALBEDO = lin(rgb) * COLOR.a;
		EMISSION = lin(COLOR.rgb) * (1.0 - COLOR.a);
	} else if ((type == 2 || (type == 6 && !sadk_use_mirror)) && sadk_ssr) {   // ice prefers the planar mirror
		// non-metallic, smooth and fully specular where the alpha is set: a metallic surface would tint the
		// reflection with the swamp's murky albedo
		ALBEDO = lin(rgb);
		METALLIC = 0.0;
		ROUGHNESS = mix(1.0, type == 6 ? 0.05 : 0.1, d.a);
		SPECULAR = d.a;
	} else if (type == 2) {                          // swamp: the environment cube map, wobbling
		vec3 dir = cam - p + 5.0 * sin((TIME * 1.5 + p.x + p.z) * 1.5);
		vec3 env = texture(env_cube, vec3(dir.x, dir.y, -dir.z)).rgb;
		ALBEDO = lin(rgb) * (1.0 - d.a);
		EMISSION = lin(env) * d.a;
	} else if (type == 4 || type == 5) {             // lava: glowing where the diffuse alpha is set
		vec2 luv = type == 5 ? uv + vec2(0.0, fract(TIME * 0.1))
		                     : uv + vec2(sin((TIME + p.z + p.y) * 2.25), sin((TIME + p.x + p.y) * 2.25)) * 0.04;
		vec3 lava = mix(vec3(1.0, 0.3, 0.0), vec3(1.0, 0.7, 0.4), texture(normal_tex, luv).a);
		ALBEDO = lin(rgb) * (1.0 - d.a);
		EMISSION = lin(lava) * d.a;
	} else if (type == 6 && sadk_use_mirror) {       // ice: the water's reflection picture, toned
		vec4 c = sadk_mirror_vp * vec4(wpos, 1.0);
		vec2 m = vec2(0.5 * c.x + 0.5 * c.w, -0.5 * c.y + 0.5 * c.w) / c.w;
		m.y += nm.a * 8.0 * cam.y * 0.015 / c.w;
		vec3 r = texture(sadk_mirror_tex, m).rgb;
		r.rg *= 0.8;
		r = r * 1.5 - 0.25;
		r = clamp(r * 0.4 + vec3((r.r + r.g + r.b) / 3.0) * 0.6, 0.0, 1.0);
		ALBEDO = lin(rgb) * (1.0 - d.a);
		EMISSION = lin(r) * d.a;
	} else {
		ALBEDO = lin(rgb);
	}
}
