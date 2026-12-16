// Buildings: house_shader.fx pass RenderHouse (sadk-resurrected docs/sim/rendering.md §3.9 "Building shading";
// docs/remake/renderer.md §13):
//     vertex:  direct = saturate(N . -mainLight) * lightColor           (N through the first bone, not normalised)
//              uv0 = texcoord0 + texel/2, uv1 = texcoord1 + texel/2, uv2 = texcoord2 + texel/2 + (colorMapOffset, 0)
//     pixel:   D   = ambient + direct * shadow
//              rgb = D * diffuse * colourMap
//              rgb = lerp(rgb, rgb * lightMap, saturate(1.5 - D))       per channel: the light map shows where D < 1.5
//              alpha test > 127 (ATEST127: AlphaFunc Greater, AlphaRef 127, shared.inc)
// Computed in gamma space and handed to Godot as linear: the diffuse and the colour map through ALBEDO, D and the
// light-map term through DIFFUSE_LIGHT (their product is the original's). The bone and the placement are Godot's: the
// mesh is bound to the type's skeleton with weight 1 on its first bone, so VERTEX is already in the building's model
// space. Per building: the colour map offset of its variation slot, a copy of the type's material per slot shared by the
// buildings in that slot (BuildingPart.WholeWith; not an instance uniform: Godot reserves 16 slots of its global buffer for
// every instance that has one, renderer.md §7.4). A wrapper includes, before this
// file, the cut it draws with (cut_none.gdshaderinc or cut_plane.gdshaderinc, which define house_cut_away()).
#include "vfs://shaders/sadk/globals.gdshaderinc"
#include "vfs://shaders/sadk/gamma.gdshaderinc"
#include "vfs://shaders/sadk/mirror.gdshaderinc"
#include "vfs://shaders/sadk/fog.gdshaderinc"
#include "vfs://shaders/fow/fow.gdshaderinc"
#include "vfs://shaders/sadk/light_original_model.gdshaderinc"
#include "vfs://shaders/sadk/ground_cover.gdshaderinc"
#include "vfs://shaders/buildings/base.gdshaderinc"
uniform sampler2D diffuse_tex : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D light_tex : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D color_map : filter_linear, repeat_enable;
// every shipped house has a light map; one without is drawn without (the original would keep the previous draw's)
uniform bool has_light_map = false;
uniform bool has_color_map = false;
uniform float color_map_offset = 0.0;
varying vec2 v_color_uv;
varying vec3 v_world;
varying float v_model_y;
varying vec3 v_light_map;                 // written in fragment(), read in light()

// ATEST127 passes alpha > 127 of 255: Godot's scissor keeps alpha >= the threshold
const float SADK_HOUSE_ALPHA_REF = 128.0 / 255.0;

void vertex() {
	// the construction cut goes by the model's own height; the base then reaches the ground (buildings/base.gdshaderinc)
	v_model_y = VERTEX.y;
	VERTEX = sadk_house_base(VERTEX, MODEL_MATRIX);
	vec3 nw = sadk_object_normal(MODEL_MATRIX, NORMAL);
	v_factor = vec3(1.0);
	v_normal = nw;
	v_normal_len = length(nw);
	v_direct = original_direct(nw, v_factor, SADK_LIGHT_COLOR);
	v_color_uv = CUSTOM0.xy + 0.5 / vec2(textureSize(color_map, 0)) + vec2(color_map_offset, 0.0);
	v_world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
	// the construction cut, and in the mirror pass everything below the water (the original's user clip plane 0)
	if (house_cut_away(v_model_y)) discard;
	if (sadk_is_mirror_pass(CAMERA_VISIBLE_LAYERS) && v_world.y < sadk_water_level) discard;
	vec4 c = texture(diffuse_tex, UV + 0.5 / vec2(textureSize(diffuse_tex, 0)));
	vec3 cm = has_color_map ? texture(color_map, v_color_uv).rgb : vec3(1.0);
	v_light_map = has_light_map ? texture(light_tex, UV2 + 0.5 / vec2(textureSize(light_tex, 0))).rgb : vec3(1.0);
	ALBEDO = sadk_lin(c.rgb * cm);
	ALPHA = c.a;
	ALPHA_SCISSOR_THRESHOLD = SADK_HOUSE_ALPHA_REF;
	ALPHA_ANTIALIASING_EDGE = 0.3;                 // the remake's own: alpha to coverage, as the map objects' cutouts
	ALPHA_TEXTURE_COORDINATE = UV * vec2(textureSize(diffuse_tex, 0));
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	FOG = sadk_fog_fow(VERTEX, CAMERA_VISIBLE_LAYERS, v_world);
}

void light() {
	float sh = receive_shadow ? sadk_shadow_factor(ATTENUATION) : sadk_no_shadow();
	vec3 d = SADK_AMBIENT + original_pixel_direct(SADK_LIGHT_COLOR) * sh;
	DIFFUSE_LIGHT = sadk_lin(d * mix(vec3(1.0), v_light_map, clamp(1.5 - d, 0.0, 1.0)));
}
