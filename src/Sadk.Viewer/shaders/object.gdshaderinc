// Map objects and models from .KEX files: texture times the original's light (original_light.gdshaderinc).
// Variants, defined before this file is included (OriginalLight.ObjectShader):
//   BLEND_MIX       blend mode 1: alpha test and blending (rendering.md §3.11); the opaque pixels write depth first
//                   (Godot's alpha depth prepass), unlike the original, whose blending turns depth writes off
//   BLEND_ADD       blend mode 2: additive, no fog
//   DECAL           a building's ground decal (house_decal): blended by the texture's alpha, no depth write, no
//                   alpha test
//   ALPHA_TEST      discard below alpha 0.5 (texture with alpha)
//   DOUBLE_SIDED    no culling (the shaders whose passes set Cullmode = None: weed_shader.fx); otherwise back faces
//                   are culled as in the original's main view (D3DCULL_CW)
//   PASS_BLEND      the shader's own pass states blend with the alpha test and keep writing depth
//                   (tree_shader2, tree_shader_winter, tree_shader_willow, weed_shader: STATES_ZENABLE_ZWRITE_ABLEND_ATEST127;
//                   a pass's states are set after the element's, so they win)
//   STONE           stone_shader.fx: no alpha test, the texture's alpha masks a specular highlight
//   VCOL_ALL        rock_shader2.fx: the whole light times the vertex colour
//   HAZE            the "water haze" of rock_shader*, waterplants, waterlily and duck_shader: the lower a vertex, the more
//                   its colour turns into the haze colour (haze_top, haze_bottom, haze_max per shader)
//   NO_SHADOW_RECEIVE  the element's shadowReceive="false": no shadow falls on it
//   CLIP_WATER      only the part above the water is drawn (elements with transparent="true" are drawn by
//                   MapObjLayer::RenderClippedEntries S 0068d610 with a clip plane at the water height)
//   VCOL_DIRECT     tree_shader.fx: the direct light times the vertex colour (tree_shader2, _winter, _willow leave it out)
//   WEED            weed_shader.fx: direct light = lightColor - ambient without N.L, the colour tinted by
//                   saturate(lerp((0.5, 8, 0.2), 1, scaleY))
//   ANIM_TREE, ANIM_WILLOW, ANIM_FLAG, ANIM_WATERPLANT, ANIM_WATERLILY, ANIM_DUCK, ANIM_ICE, ANIM_ROUTEBUOY
//                   the vertex animation of the original shader (game/gfx/fx_20/*.fx) or of RouteBuoy::UpdateAnimation
// The animations work on the mesh's own coordinates p (the original's left-handed model space: Godot's with z
// negated) before the instance matrix, except the two marked "world". tx, ty, tz are the instance's world
// translation in the original's axes (mat._41, _42, _43), sy is mat._22.
// An alpha-tested material that does not blend: an opaque cutout (Godot's alpha scissor: depth, shadows and the
// opaque pass, no sorting), with alpha to coverage, which smooths the cut edge when MSAA is on. Blended foliage of
// the original is drawn this way unless MapScene.BlendedFoliage asks for the original's blending.
#if defined(ALPHA_TEST) && !defined(BLEND_MIX) && !defined(BLEND_ADD) && !defined(PASS_BLEND) && !defined(DECAL)
#define CUTOUT
#endif
#if defined(DECAL)
render_mode cull_back, blend_mix, depth_draw_never;
#elif defined(DOUBLE_SIDED) && defined(PASS_BLEND)
render_mode cull_disabled, blend_mix, depth_draw_always;
#elif defined(PASS_BLEND)
render_mode cull_back, blend_mix, depth_draw_always;
#elif defined(DOUBLE_SIDED) && defined(BLEND_MIX)
render_mode cull_disabled, blend_mix, depth_prepass_alpha;
#elif defined(DOUBLE_SIDED) && defined(BLEND_ADD)
render_mode cull_disabled, blend_add, depth_draw_never, fog_disabled;
#elif defined(DOUBLE_SIDED) && defined(CUTOUT)
render_mode cull_disabled, alpha_to_coverage;
#elif defined(DOUBLE_SIDED)
render_mode cull_disabled;
#elif defined(BLEND_MIX)
render_mode cull_back, blend_mix, depth_prepass_alpha;
#elif defined(BLEND_ADD)
render_mode cull_back, blend_add, depth_draw_never, fog_disabled;
#elif defined(CUTOUT)
render_mode cull_back, alpha_to_coverage;
#else
render_mode cull_back;
#endif

uniform sampler2D albedo_tex : filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool has_tex = false;
uniform vec3 tint = vec3(1.0);
uniform float water_y = -0.1;
uniform vec3 haze_top = vec3(0.0, 0.8, 0.3);
uniform vec3 haze_bottom = vec3(0.0, 0.0, 0.05);
uniform float haze_max = 7.0;
varying vec3 world_pos;
varying vec3 weed_tint;
varying float haze_a;
varying vec3 haze_col;
varying float spec_mask;

#ifdef STONE
// stone_shader.fx: D = lightColor * saturate(N.L) * shadow + ambient; refl = normalize(2 D N + mainLight);
// colour = tex * D + pow(saturate(dot(refl, V)), 16) * tex.a * tex (D is a colour used as a vector, as written)
global uniform vec3 sadk_light_color;
global uniform vec3 sadk_ambient;
global uniform float sadk_shadow;
void light() {
	float ndl = clamp(dot(NORMAL, LIGHT), 0.0, 1.0);
#ifdef NO_SHADOW_RECEIVE
	vec3 D = sadk_light_color * ndl + sadk_ambient;
#else
	vec3 D = sadk_light_color * ndl * mix(sadk_shadow, 1.0, ATTENUATION) + sadk_ambient;
#endif
	vec3 refl = normalize(2.0 * D * NORMAL - LIGHT);
	float S = pow(clamp(dot(refl, VIEW), 0.0, 1.0), 16.0);
	DIFFUSE_LIGHT = pow(max(D + S * spec_mask, vec3(0.0)), vec3(2.2));
}
#else
#include "res://shaders/original_light.gdshaderinc"
#endif

void vertex() {
	float tx = MODEL_MATRIX[3].x, ty = MODEL_MATRIX[3].y, tz = -MODEL_MATRIX[3].z, sy = MODEL_MATRIX[1].y;
#ifndef STONE
	// the direct light per vertex, from the mesh normal before the vertex animation moves the vertex (as the original)
#if defined(WEED)
	v_direct = sadk_light_color - sadk_ambient;          // no N . L, per pixel or not
	v_normal_len = 0.0;
	weed_tint = clamp(mix(vec3(0.5, 8.0, 0.2), vec3(1.0), sy), 0.0, 1.0);
#else
	vec3 nw = (MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz * normal_scale;
#if defined(VCOL_DIRECT)
	v_factor = COLOR.rgb;
#else
	v_factor = vec3(1.0);
#endif
	v_normal = nw;
	v_normal_len = length(nw);
	v_direct = original_direct(nw, v_factor);
#endif
#endif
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
	world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	haze_a = clamp((world_pos.y + haze_max + 0.05) / haze_max, 0.0, 1.0);
	haze_col = mix(haze_bottom, haze_top, haze_a - 0.3);
}

void fragment() {
	// The reflection camera sits below the water: draw only what is above it (the original's user clip plane 0,
	// set for the whole mirrored view).
	if (CAMERA_POSITION_WORLD.y < water_y && world_pos.y < water_y) discard;
#ifdef CLIP_WATER
	if (world_pos.y < water_y) discard;
#endif
	vec4 t = has_tex ? texture(albedo_tex, UV) : vec4(tint, 1.0);
	vec3 rgb = t.rgb;
#ifdef VCOL_ALL
	rgb *= COLOR.rgb;
#endif
#ifdef WEED
	rgb *= weed_tint;
#endif
	ALBEDO = pow(max(rgb, vec3(0.0)), vec3(2.2));
#ifdef STONE
	spec_mask = t.a;
#else
#if defined(CUTOUT)
	ALPHA = t.a;
	ALPHA_SCISSOR_THRESHOLD = 0.5;
	ALPHA_ANTIALIASING_EDGE = 0.3;
	ALPHA_TEXTURE_COORDINATE = UV * vec2(textureSize(albedo_tex, 0));
#elif defined(ALPHA_TEST) || defined(BLEND_MIX) || defined(PASS_BLEND)
	if (t.a < 0.5) discard;
#endif
#if defined(BLEND_MIX) || defined(BLEND_ADD) || defined(PASS_BLEND) || defined(DECAL)
	ALPHA = t.a;
#endif
#endif
#ifdef HAZE
	// lerp(hazeColour, lit, hazeA): the lit part through ALBEDO, the haze as emission
	ALBEDO *= haze_a;
	EMISSION = pow(max(haze_col, vec3(0.0)), vec3(2.2)) * (1.0 - haze_a);
#endif
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
#ifdef STONE
	// Godot turns the normal of a back face toward the viewer; the original lights the back of a double-sided mesh
	// with the mesh's own normal (the other variants take the normal per vertex, unturned).
	if (!FRONT_FACING) NORMAL = -NORMAL;
#endif
}
