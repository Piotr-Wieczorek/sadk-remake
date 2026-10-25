shader_type spatial;
render_mode cull_back;
// ships.fx (animation-models.md §3.15): lit as animals.fx (no fog of war in its pixel shader), then
//     rgb = lerp(colour, colour * lerp(1, playerColour * 1.8, texture.a), playerColorWeight),  a = lerp(texture.a, 1, weight)
// alpha tested at 127. PLAYER_COLOR_WEIGHT is the index of the mesh subset drawn (S2CG::Ship::OnMaterialChange S 006a49b0;
// set per surface by core.game's character library): the hull (0) keeps its texture, the sail (1) takes the owner's colour
// where the texture's alpha says.
// The swell of S2CG::Ship::UpdateVisuals S 006a5cc0 (animation-models.md §3.17), per frame on the GPU. The instance value says
// 1 at rest, 2 under way, and -1 - clip for a ship still on the slipway (ShipFeed): no tilt there, and the hull cut by the
// clip plane below. Each ship has its own phase (S2CG::Ship +0x74): it starts at a global that advances by 0.89759797 for
// every ship made (S 0088d9b0, S 006a547b; ShipSwell) and advances 0.25 turns per second of presentation time while the
// ship is finished (phase += dt * 0.25 * 2pi, the double at S 007e5df8, the float at S 00882840). ShipFeed hands the
// instance time `start` with phase = (time - start) * pi / 2, taken within the 200 seconds after which every term below
// repeats (100 pi of phase); on the slipway the phase stands at its start, read at time 0. The hull is tilted by
//     pitch = (sin(f1 * phase + 0.2) + 1) * a1,  roll = (sin(f2 * phase + 0.4) + 1) * a2
// (at rest f1 0.66, f2 0.4, a1 0.01, a2 0.02; under way 2.5, 1.7, 0.04, 0.08: S 007fa3a4, S 007fa3a8, S 007e349c, S 007e77f0,
// S 007dee88, S 007e1d98, S 007f6b3c, S 007fa3b8) in D3DXMatrixRotationYawPitchRoll's order (roll, then pitch, then the
// instance's yaw), and lifted (sin(phase) + 1) * 0.06 above the water level. Direct3D's left-handed angles turn into Godot's
// axes (z negated) as a turn about x by -pitch and about z by +roll.
void character_sway(float value, float time, float start, float scale, inout vec3 v, inout vec3 n) {
	// on the slipway the phase does not advance and only the lift of its phase stays (UpdateVisuals adds the lift always)
	if (value < 0.5) {
		v.y += (sin(mod(-start, 200.0) * 0.25 * 6.2831855) + 1.0) * 0.06 / max(scale, 1e-6);
		return;
	}
	bool way = value > 1.5;
	float phase = mod(time - start, 200.0) * 0.25 * 6.2831855;
	float pitch = (sin((way ? 2.5 : 0.66) * phase + 0.2) + 1.0) * (way ? 0.04 : 0.01);
	float roll = (sin((way ? 1.7 : 0.4) * phase + 0.4) + 1.0) * (way ? 0.08 : 0.02);
	float cr = cos(roll), sr = sin(roll), cp = cos(-pitch), sp = sin(-pitch);
	mat3 rz = mat3(vec3(cr, sr, 0.0), vec3(-sr, cr, 0.0), vec3(0.0, 0.0, 1.0));
	mat3 rx = mat3(vec3(1.0, 0.0, 0.0), vec3(0.0, cp, sp), vec3(0.0, -sp, cp));
	mat3 r = rx * rz;
	v = r * v;
	n = r * n;
	v.y += (sin(phase) + 1.0) * 0.06 / max(scale, 1e-6);
}
// The unfinished ship's clip plane (S2CG::Ship::BeginRender S 006a4ae0, while the byte +0xd4 says unfinished): user clip
// plane 1 through the ship's position raised by
//     aabb.min.y + (aabb.size.y - 0.1) * clip / 0.9        (0.1 and 0.9 float constants, S 007db630, S 007ea340)
// with the normal (0, -1, 0) (the up axis at S 00882864 negated), so what lies above it is cut away; aabb is the hull
// mesh's box as loaded with the ship's scale (ShipMgr::LoadFromXml S 00698cb0), clip the fade value +0xc0 (ShipFeed: 1 -
// remainingMain, eased over the tick). The ship then has neither pitch nor roll, so the world plane is a model-space one:
// with the model scale s, keep y <= min + (s * size - 0.1) * clip / (0.9 * s), on the skinned vertex before the lift.
uniform float hull_bottom = 0.0;   // the hull mesh's lowest y in model space (set by core.game's character library)
uniform float hull_height = 0.0;   // the hull mesh's height in model space
float character_cut(float value, float scale, vec3 v) {
	if (value >= 0.0) return 1.0;
	float clip = -value - 1.0;
	float s = max(scale, 1e-6);
	return hull_bottom + (s * hull_height - 0.1) * clip / (0.9 * s) - v.y;
}
#include "vfs://shaders/characters/animal.gdshaderinc"
uniform float player_color_weight = 0.0;

void fragment() {
	if (character_clipped(CAMERA_VISIBLE_LAYERS) || v_cut < 0.0) discard;
	vec4 t = character_texel(UV);
	vec3 owned = t.rgb * mix(vec3(1.0), v_owner * 1.8, t.a);
	ALBEDO = sadk_lin(mix(t.rgb, owned, player_color_weight));
	ALPHA = mix(t.a, 1.0, player_color_weight);
	ALPHA_SCISSOR_THRESHOLD = CHARACTER_ALPHA_REF;
	ALPHA_ANTIALIASING_EDGE = 0.3;                 // the remake's own: alpha to coverage, as the map objects' cutouts
	ALPHA_TEXTURE_COORDINATE = UV * vec2(textureSize(albedo_tex, 0));
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	FOG = sadk_fog(VERTEX, CAMERA_VISIBLE_LAYERS);
}
