shader_type spatial;
render_mode cull_back;
// The frame of a ship on the slipway: ships.fx pass RenderFrame (Frame_VertexShader_2_0, Frame_PixelShader_2_0;
// RENDERSTATES = STATES_ZENABLE_ZWRITE_NOABLEND_ATEST127), drawn by ShipMgr::RenderVisibleShips S 00697e70 on the ship's
// world matrix:
//     vertex:  direct = saturate(N . -mainLight) * lightColor          (N through the world matrix)
//     pixel:   rgb = (ambient + direct * shadow) * tex0(uv + texel/2).rgb,  a = tex0.a, alpha tested at 127
// The frame draws its subsets 0 .. stage - 1 (Ship::GetFrameSubsetStart S 006a4c20; ShipFeed sets the stage): the subset
// index is in CUSTOM0.x, and a vertex of a later subset collapses onto the model's origin, so its triangles raster nothing
// (in the shadow pass too). Not drawn on a cell the viewing player has not explored, as its ship (ShipMgr::UpdateVisibility
// S 00698100 lists only enabled ships, Ship::UpdateEnabledFlag S 006a4e60); ships.fx has no CalcFOW; the mirror pass cuts
// at the water (the original's user clip plane 0).
#include "vfs://shaders/sadk/globals.gdshaderinc"
#include "vfs://shaders/sadk/gamma.gdshaderinc"
#include "vfs://shaders/sadk/mirror.gdshaderinc"
#include "vfs://shaders/sadk/fog.gdshaderinc"
#include "vfs://shaders/fow/fow.gdshaderinc"
#include "vfs://shaders/sadk/light_original.gdshaderinc"
#include "vfs://shaders/sadk/ground_cover.gdshaderinc"
uniform sampler2D albedo_tex : filter_linear_mipmap_anisotropic, repeat_enable;
// the stages shown: a copy of the material per stage (ShipFrames)
uniform float stage = 0.0;
varying vec3 v_world;

// ATEST127 is AlphaFunc Greater with AlphaRef 127 (shared.inc): alpha 127 of 255 is rejected
const float FRAME_ALPHA_REF = 128.0 / 255.0;

void vertex() {
	if (CUSTOM0.x >= stage) VERTEX = vec3(0.0);
	VERTEX = fow_vertex(fow_cell_shown(MODEL_MATRIX[3].xyz), VERTEX);
	vec3 nw = sadk_object_normal(MODEL_MATRIX, NORMAL);
	v_factor = vec3(1.0);
	v_normal = nw;
	v_normal_len = length(nw);
	v_direct = original_direct(nw, v_factor, SADK_LIGHT_COLOR);
	v_world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	UV += 0.5 / vec2(textureSize(albedo_tex, 0));
}

void fragment() {
	if (sadk_is_mirror_pass(CAMERA_VISIBLE_LAYERS) && v_world.y < sadk_water_level) discard;
	vec4 t = texture(albedo_tex, UV);
	ALBEDO = sadk_lin(t.rgb);
	ALPHA = t.a;
	ALPHA_SCISSOR_THRESHOLD = FRAME_ALPHA_REF;
	ALPHA_ANTIALIASING_EDGE = 0.3;                 // the remake's own: alpha to coverage, as the map objects' cutouts
	ALPHA_TEXTURE_COORDINATE = UV * vec2(textureSize(albedo_tex, 0));
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	FOG = sadk_fog(VERTEX, CAMERA_VISIBLE_LAYERS);
}
