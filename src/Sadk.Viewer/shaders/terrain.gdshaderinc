// Port of terrain_shader.fx (rendering.md §3.3, §3.4): solid patches, or with BLEND the transition patches that
// lay a pattern over the lower ones through its mask. Computed in gamma space, handed to Godot as linear.
#ifdef BLEND
render_mode blend_mix, depth_draw_never, diffuse_lambert;
uniform sampler2D mask_tex : filter_linear_mipmap, repeat_enable;
#else
render_mode diffuse_lambert;
#endif
uniform sampler2D diffuse_tex : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D normal_tex : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool has_normal;
uniform vec2 tex_scale = vec2(1.0);
uniform vec2 nrm_scale = vec2(1.0);
uniform int type;
uniform vec2 spec;
uniform float water_y = -0.1;
varying vec3 wpos;

#include "res://shaders/original_light.gdshaderinc"

vec3 lin(vec3 c) { return pow(max(c, vec3(0.0)), vec3(2.2)); }

void vertex() { wpos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz; }

void fragment() {
	// The reflection camera sits below the water: draw only what is above it (the original's user clip plane 0).
	if (CAMERA_POSITION_WORLD.y < water_y && wpos.y < water_y) discard;
	vec3 p = vec3(wpos.x, wpos.y, -wpos.z);         // the original's left-handed world
	vec2 uv = p.xz * tex_scale;                      // TEXCOORD0 = world x, z through the texScale matrix
	if (type == 1 && p.y < -0.15) {                  // BaseLayerCaustics: wobble under water
		float s = 0.008 * clamp(-p.y * 1.42, 0.0, 1.0);
		uv += s * vec2(sin((TIME + (p.z + p.y) / 0.4) * 2.25), sin((TIME + (p.x + p.y) / 0.4) * 2.25));
	}
	if (type == 2) uv.y += sin((TIME + (p.x + p.y) * 0.1) * 1.5) * 0.004;
	vec4 d = texture(diffuse_tex, uv);
	vec3 rgb = d.rgb;
#ifdef BLEND
	vec4 mask = texture(mask_tex, UV2 + 0.5 / vec2(textureSize(mask_tex, 0)));
	rgb = clamp(rgb + (mask.r * 2.0 - 1.0), 0.0, 1.0);   // the mask's red channel brightens or darkens the seam
	ALPHA = mask.a;
#endif
	vec4 nm = vec4(0.5, 0.5, 1.0, 0.0);
	if (has_normal) { nm = texture(normal_tex, p.xz * nrm_scale); NORMAL_MAP = nm.rgb; }
	ROUGHNESS = 1.0;
	SPECULAR = type == 3 ? clamp(spec.x * nm.a, 0.0, 1.0) : 0.0;
	if (type == 4 || type == 5) {                    // lava: glowing where the diffuse alpha is set
		vec2 luv = type == 5 ? uv + vec2(0.0, fract(TIME * 0.1)) : uv + 0.04 * sin(TIME * 2.25 + uv.yx * 6.28) - 0.02 * sin(TIME * 1.3 + uv * 6.28);
		vec3 lava = mix(vec3(1.0, 0.3, 0.0), vec3(1.0, 0.7, 0.4), texture(diffuse_tex, luv).a);
		ALBEDO = lin(rgb * (1.0 - d.a));
		EMISSION = lin(lava) * d.a;
	} else if (type == 1) {                          // under-water tint: lerp(vertexColour, lit, vertexAlpha)
		ALBEDO = lin(rgb) * COLOR.a;
		EMISSION = lin(COLOR.rgb) * (1.0 - COLOR.a);
	} else {
		ALBEDO = lin(rgb * COLOR.rgb);
	}
}
