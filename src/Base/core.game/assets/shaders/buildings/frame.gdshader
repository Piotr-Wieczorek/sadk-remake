shader_type spatial;
render_mode cull_back;
// Construction frames and ruins: house_shader.fx pass RenderFrame (sadk-resurrected docs/sim/rendering.md §3.9 "Frame
// and ruin shading"): no light map, no colour map, no alpha test;
//     rgb = (ambient + saturate(N . -L) * lightColor * shadow) * tex0(uv0 + texel/2).rgb
// A frame draws its subsets "0" .. stage - 1 (BuildingRenderer::RenderConstructionSites S 006a0180): the subset index
// is in CUSTOM0.x, and a vertex of a later subset collapses onto the model's origin, so its triangles raster nothing
// (in the shadow pass too). A ruin's mesh carries index 0 and the default stage draws it whole.
#include "vfs://shaders/sadk/globals.gdshaderinc"
#include "vfs://shaders/sadk/gamma.gdshaderinc"
#include "vfs://shaders/sadk/mirror.gdshaderinc"
#include "vfs://shaders/sadk/fog.gdshaderinc"
#include "vfs://shaders/fow/fow.gdshaderinc"
#include "vfs://shaders/sadk/light_original.gdshaderinc"
#include "vfs://shaders/sadk/ground_cover.gdshaderinc"
#include "vfs://shaders/buildings/base.gdshaderinc"
uniform sampler2D albedo_tex : filter_linear_mipmap_anisotropic, repeat_enable;
// the stages shown (a construction frame's, BuildingVisual.FrameAt: a copy per stage; 1e9 for a ruin, which shows all)
uniform float stage = 1e9;
varying vec3 v_world;

void vertex() {
	// a frame's or a ruin's base reaches the ground as a house's does (buildings/base.gdshaderinc)
	if (CUSTOM0.x >= stage) VERTEX = vec3(0.0);
	else VERTEX = sadk_house_base(VERTEX, MODEL_MATRIX);
	vec3 nw = sadk_object_normal(MODEL_MATRIX, NORMAL);
	v_factor = vec3(1.0);
	v_normal = nw;
	v_normal_len = length(nw);
	v_direct = original_direct(nw, v_factor, SADK_LIGHT_COLOR);
	v_world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
	if (sadk_is_mirror_pass(CAMERA_VISIBLE_LAYERS) && v_world.y < sadk_water_level) discard;
	ALBEDO = sadk_lin(texture(albedo_tex, UV + 0.5 / vec2(textureSize(albedo_tex, 0))).rgb);
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	FOG = sadk_fog_fow(VERTEX, CAMERA_VISIBLE_LAYERS, v_world);
}
