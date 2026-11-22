// What every effect of the lobby world shares (sadk-resurrected docs/sim/lobby-rendering.md §3.2, §3.4; the original's
// game/gfx/fx_20/shared.inc as the lobby's effects use it). OriginalLobbyMaterials (Sadk.Presentation.Lobby) declares the
// globals and sets them every frame; nothing here reads the match renderer's globals.
//
// Colour: the original computes in gamma space on the textures as stored. The lobby's shaders sample every texture
// without source_color (the stored values), compute the original's formula, mix the fog in gamma space as Direct3D's
// fog stage does (lobby_fogged) and hand Godot the value its output turns back into the original's (lobby_unshaded).
//
// Passes: one material draws in the passes its lobby_passes bits name (1 the main view, 2 the mirror view, 4 the
// shadow map), as materials.xml's pass slots std, mirror and shadow say; in the others it folds its vertices onto one
// point, so nothing is drawn (the original's "no pass, not drawn"). The mirror camera's cull mask holds the marker layer
// (LobbyLayers.MirrorMarker); the shadow pass is told by its orthographic projection.
#include "vfs://shaders/sadk/gamma.gdshaderinc"

// the application clock in seconds (the effects' TIMER.y)
global uniform float sadk_lobby_time;
// the zone's light: light_dir normalised in Godot's axes (the direction the light travels), diffuse, ambient (gamma space)
global uniform vec3 sadk_lobby_light_dir;
global uniform vec3 sadk_lobby_light_color;
global uniform vec3 sadk_lobby_ambient;
// SHADOW_INTENSITY: the factor in shadow, 1 - clamp(shadow_light_intensity, 0, 1)
global uniform float sadk_lobby_shadow_intensity;
// the device's linear table fog: colour (gamma) and the depth buffer's z where it starts and where it is full (no fog when
// the end is not beyond the start; lobby_fog)
global uniform vec3 sadk_lobby_fog_color;
global uniform vec2 sadk_lobby_fog_range;
// the planar light map (stage 6, PlanarLightMapTexMatrix): u = dot(vec4(world, 1), lm_u), v = dot(vec4(world, 1), lm_v)
global uniform vec4 sadk_lobby_lm_u;
global uniform vec4 sadk_lobby_lm_v;
global uniform sampler2D sadk_lobby_light_map : filter_linear_mipmap, repeat_enable;
// the main camera's eye in Godot's world: the distance fade of every pass (lobby-rendering.md §2.4)
global uniform vec3 sadk_lobby_eye;

uniform int lobby_passes = 1;
// the object's fade (fadeout_start, fadeout_end); an end below 0: no fade
uniform vec2 lobby_fade = vec2(-1.0, -1.0);
// which objects of a fading class this material draws: 0 all, 1 those at opacity 1 (the normal pair), 2 those fading
// (the transparent pair)
uniform int lobby_fade_part = 0;

const float LOBBY_PI = 3.1415297;           // shared.inc's PI, as written
const uint LOBBY_MIRROR_MARKER = 1u << 19u; // LobbyLayers.MirrorMarker
const int LOBBY_PASS_MAIN = 1;
const int LOBBY_PASS_MIRROR = 2;
const int LOBBY_PASS_SHADOW = 4;

// `projection`: PROJECTION_MATRIX; `layers`: CAMERA_VISIBLE_LAYERS. The lobby's cameras are perspective; Godot draws the
// directional shadow map with an orthographic projection.
int lobby_pass(mat4 projection, uint layers) {
	if (projection[3][3] > 0.5) return LOBBY_PASS_SHADOW;
	return (layers & LOBBY_MIRROR_MARKER) != 0u ? LOBBY_PASS_MIRROR : LOBBY_PASS_MAIN;
}

// CGfxObjStd::CollectRenderItems S 00518b70: d = the main eye's distance to the object's position; beyond fadeout_end
// not drawn (0), between fadeout_start and fadeout_end 1 - (d - start) / (end - start), else 1
float lobby_opacity(vec3 origin) {
	if (lobby_fade.y < 0.0) return 1.0;
	float d = distance(sadk_lobby_eye, origin);
	if (d > lobby_fade.y) return 0.0;
	if (d > lobby_fade.x) return 1.0 - (d - lobby_fade.x) / (lobby_fade.y - lobby_fade.x);
	return 1.0;
}

// whether this material draws an object at `opacity` in `pass` (GetMaterialTechniquePair S 0050ba10: opacity < 1 takes
// the transparent pair)
bool lobby_drawn(int pass, float opacity) {
	if ((lobby_passes & pass) == 0 || opacity <= 0.0) return false;
	if (lobby_fade_part == 1) return opacity >= 1.0;
	if (lobby_fade_part == 2) return opacity < 1.0;
	return true;
}

// the planar light map's coordinate of a world point (Godot's axes; lobby-rendering.md §3.2)
vec2 lobby_light_map_uv(vec3 world) {
	vec4 p = vec4(world, 1.0);
	return vec2(dot(p, sadk_lobby_lm_u), dot(p, sadk_lobby_lm_v));
}

// the effects' wind (_bAnimate; lobby_shader.fx 95..104, lobby_parallax_shader.fx 72..81): in object space before the
// world matrix W, s = saturate(dot(float4(pos, 1), float4(pos, 1)) * 0.001) * W._22, phi = frac(0.05 pi t) 2 pi,
// pos.x += s sin(W._41 + phi), pos.z += s cos(W._43 + phi). In Godot's axes the engine's z is negated: W._43 is
// -model[3].z and the object's z moves the other way.
vec3 lobby_wind_tree(vec3 v, mat4 model) {
	float s = clamp((dot(v, v) + 1.0) * 0.001, 0.0, 1.0) * model[1][1];
	float phi = fract(0.05 * LOBBY_PI * sadk_lobby_time) * 2.0 * LOBBY_PI;
	v.x += s * sin(model[3].x + phi);
	v.z -= s * cos(-model[3].z + phi);
	return v;
}

// the user clip plane of the mirror view (SetWaterClipPlane S 004feeb0): only what lies above the mirror at y = +0.1
void lobby_mirror_clip(int pass, vec3 world) {
	if (pass == LOBBY_PASS_MIRROR && world.y < 0.1) discard;
}

// the device's linear table fog (lobby-rendering.md §3.2) on the depth buffer's z of the original's projection, near 0.1 and
// far 500 (S 004fef10): z = far / (far - near) * (1 - near / depth), which stays below 1, so the zones' ranges (40 to 160,
// 10 to 50) never fog, as the original shows; LobbyCameraMath.FogDepth is the same in C#
#define LOBBY_NEAR 0.1
#define LOBBY_FAR 500.0
float lobby_fog(float depth) {
	vec2 r = sadk_lobby_fog_range;
	float z = LOBBY_FAR / (LOBBY_FAR - LOBBY_NEAR) * (1.0 - LOBBY_NEAR / max(depth, LOBBY_NEAR));
	return r.y > r.x ? clamp((z - r.x) / (r.y - r.x), 0.0, 1.0) : 0.0;
}

// the pixel as the original writes it (clamped to the target's range), fogged in gamma space
vec3 lobby_fogged(vec3 gamma, float fog) {
	return mix(clamp(gamma, vec3(0.0), vec3(1.0)), sadk_lobby_fog_color, fog);
}

// what an unshaded material hands Godot for a gamma-space colour: Forward+ and Mobile encode every material's output for
// the screen, so the linear value; the Compatibility renderer shows an unshaded material's output as stored (a linear 0.5
// came out as 55 of 255, a lit one as 128), so the gamma value itself, which its blending then mixes as the original's
// does. A lit material (lobby_output.gdshaderinc with LOBBY_RS) hands the linear value on both.
vec3 lobby_unshaded(vec3 gamma) {
#if CURRENT_RENDERER == RENDERER_COMPATIBILITY
	return gamma;
#else
	return sadk_lin(gamma);
#endif
}
