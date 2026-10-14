// Map objects and models from .KEX files: texture times the original's light (original_light.gdshaderinc).
// Variants, defined before this file is included (OriginalLight.ObjectShader):
//   BLEND_MIX       blend mode 1: alpha test and blending (rendering.md §3.11); the opaque pixels write depth first
//                   (Godot's alpha depth prepass), unlike the original, whose blending turns depth writes off
//   BLEND_ADD       blend mode 2: additive, no fog
//   ALPHA_TEST      discard below alpha 0.5 (texture with alpha)
//   DOUBLE_SIDED    no culling (the shaders whose passes set Cullmode = None: weed_shader.fx); otherwise back faces
//                   are culled as in the original's main view (D3DCULL_CW)
//   ANIM_TREE, ANIM_WILLOW, ANIM_FLAG, ANIM_WATERPLANT, ANIM_WATERLILY, ANIM_DUCK, ANIM_ICE, ANIM_ROUTEBUOY
//                   the vertex animation of the original shader (game/gfx/fx_20/*.fx) or of RouteBuoy::UpdateAnimation
// The animations work on the mesh's own coordinates p (the original's left-handed model space: Godot's with z
// negated) before the instance matrix, except the two marked "world". tx, ty, tz are the instance's world
// translation in the original's axes (mat._41, _42, _43), sy is mat._22.
#if defined(DOUBLE_SIDED) && defined(BLEND_MIX)
render_mode cull_disabled, blend_mix, depth_prepass_alpha;
#elif defined(DOUBLE_SIDED) && defined(BLEND_ADD)
render_mode cull_disabled, blend_add, depth_draw_never, fog_disabled;
#elif defined(DOUBLE_SIDED)
render_mode cull_disabled;
#elif defined(BLEND_MIX)
render_mode cull_back, blend_mix, depth_prepass_alpha;
#elif defined(BLEND_ADD)
render_mode cull_back, blend_add, depth_draw_never, fog_disabled;
#else
render_mode cull_back;
#endif

uniform sampler2D albedo_tex : filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool has_tex = false;
uniform vec3 tint = vec3(1.0);
uniform float water_y = -0.1;
varying vec3 vcol;

#define DIRECT_TINT vcol
#include "res://shaders/original_light.gdshaderinc"

void vertex() {
#if defined(ANIM_TREE) || defined(ANIM_WILLOW)
	vcol = COLOR.rgb;                    // the trees multiply the direct light by the vertex colour (tree_shader*.fx)
#else
	vcol = vec3(1.0);
#endif
	float tx = MODEL_MATRIX[3].x, ty = MODEL_MATRIX[3].y, tz = -MODEL_MATRIX[3].z, sy = MODEL_MATRIX[1].y;
	vec3 p = vec3(VERTEX.x, VERTEX.y, -VERTEX.z);
#if defined(ANIM_TREE) || defined(ANIM_WILLOW)
	// tree_shader*.fx: waveSpeed 0.35 pi, waveStrength 0.003 (0.3 times that for the willow)
#ifdef ANIM_WILLOW
	float s = clamp((dot(p, p) + 1.0) * 0.003 * 0.3, 0.0, 1.0) * sy;
#else
	float s = clamp((dot(p, p) + 1.0) * 0.003, 0.0, 1.0) * sy;
#endif
	p.x += s * sin(0.35 * PI * tx + TIME);
	p.z += s * cos(0.35 * PI * tz + TIME);
#ifdef ANIM_WILLOW
	if (UV.y < -0.5 && p.y < 8.0) p.z += 0.12 * sin(p.z * 8.0 + TIME * 2.6);
#endif
#endif
#ifdef ANIM_FLAG
	// flag_shader.fx (harborflag_shader.fx computes the strength and never applies it)
	float s = 0.33 * clamp(-0.02 + dot(p.xz, p.xz), 0.0, 1.0);
	float c = 0.5 + 0.5 * cos((tx + tz + p.x + p.y + TIME) * 4.0);
	p.z += s * c;
	p.x += s * (1.0 - c);
#endif
#ifdef ANIM_WATERPLANT
	vec3 p0 = p;                         // waterplants_shader.fx
	p.y += 0.12 * sin(TIME) * p0.x;
	p.x += 0.12 * sin(TIME) * p0.y;
#endif
#ifdef ANIM_DUCK
	p.y += 0.07 * sin(p.z * 2.0 + TIME * 4.0);    // duck_shader.fx: bobbing, swimming in circles
	float r = 4.5, fac = 1.3, px = p.x, zr = p.z / r;
	float c = cos(3.142 - zr - TIME * 0.2), sn = sin(3.142 - zr - TIME * 0.2) * fac;
	p.x = r + (r - px) * c;
	p.z = (r * (1.0 / fac) - px) * sn;
#endif
#ifdef ANIM_ICE
	float m = 0.6 * COLOR.r;             // ice_shader.fx: rocking, scaled by the vertex colour's red
	float a = sin(TIME * 1.2 + tx + ty), b = sin(TIME * 1.2 * 0.73 + tx + ty);
	p.y += m * a * p.z;
	p.z -= m * a * p.y;
	p.x += m * b * p.y;
	p.y -= m * b * p.x;
#endif
	VERTEX = vec3(p.x, p.y, -p.z);
#ifdef ANIM_WATERLILY
	// waterlily_shader.fx, world: only what is below 0.125 bobs
	vec3 w = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	if (w.y < 0.125) w.y += 0.11 * sin((tx + tz + w.x * 2.0) * 2.0 + TIME * 2.0);
	VERTEX = (inverse(MODEL_MATRIX) * vec4(w, 1.0)).xyz;
#endif
#ifdef ANIM_ROUTEBUOY
	// RouteBuoy::UpdateAnimation S 006dba70, world: the buoy at the water level + 0.15 sin(t * 0.45 pi + x + z * 143.5)
	vec3 w = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	w.y += water_y - MODEL_MATRIX[3].y + 0.15 * sin(TIME * PI * 0.45 + tx + tz * 143.5);
	VERTEX = (inverse(MODEL_MATRIX) * vec4(w, 1.0)).xyz;
#endif
}

void fragment() {
	vec4 t = has_tex ? texture(albedo_tex, UV) : vec4(tint, 1.0);
	ALBEDO = pow(max(t.rgb, vec3(0.0)), vec3(2.2));
#if defined(ALPHA_TEST) || defined(BLEND_MIX)
	if (t.a < 0.5) discard;
#endif
#if defined(BLEND_MIX) || defined(BLEND_ADD)
	ALPHA = t.a;
#endif
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	// Godot turns the normal of a back face toward the viewer; the original lights the back of a double-sided mesh
	// with the mesh's own normal.
	if (!FRONT_FACING) NORMAL = -NORMAL;
}
