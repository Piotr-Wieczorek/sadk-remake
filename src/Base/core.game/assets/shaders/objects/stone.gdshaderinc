// stone_shader.fx (sadk-resurrected docs/sim/rendering.md §3.11): no alpha test; the texture's alpha masks a
// specular highlight. Per pixel:
//     D = lightColor * saturate(N.L) * shadow + ambient; refl = normalize(2 D N + mainLight);
//     colour = tex * D + pow(saturate(dot(refl, V)), 16) * tex.a * tex
// (D is a colour used as a vector, as written). The kind has its own light() and fragment(); its wrapper includes no
// pass.
#include "vfs://shaders/objects/common.gdshaderinc"
#include "vfs://shaders/objects/ground_occlusion.gdshaderinc"
#include "vfs://shaders/sadk/shadow.gdshaderinc"
uniform bool receive_shadow = true;
varying float spec_mask;

void vertex() {
	VERTEX = fow_vertex(object_shown(MODEL_MATRIX, CAMERA_VISIBLE_LAYERS), VERTEX);   // fog of war: not drawn in a block not revealed; nor wholly far
	world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	v_ground_occlusion = sadk_object_ground_occlusion(world_pos, MODEL_MATRIX);
}

void light() {
	float ndl = clamp(dot(NORMAL, LIGHT), 0.0, 1.0);
	float sh = receive_shadow ? sadk_shadow_factor(ATTENUATION) : sadk_no_shadow();
	vec3 D = SADK_LIGHT_COLOR * ndl * sh + SADK_AMBIENT;
	vec3 refl = normalize(2.0 * D * NORMAL - LIGHT);
	float S = pow(clamp(dot(refl, VIEW), 0.0, 1.0), 16.0);
	DIFFUSE_LIGHT = sadk_lin(D + S * spec_mask);
}

void fragment() {
	if (object_clipped(CAMERA_VISIBLE_LAYERS) || object_faded(FRAGCOORD.xy, CAMERA_POSITION_WORLD)) discard;
	vec4 t = object_texel(UV);
	ALBEDO = sadk_lin(t.rgb * v_ground_occlusion);
	spec_mask = t.a;
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	FOG = sadk_fog_fow(VERTEX, CAMERA_VISIBLE_LAYERS, world_pos);
	// Godot turns the normal of a back face toward the viewer; the original lights the back of a double-sided mesh
	// with the mesh's own normal.
	if (!FRONT_FACING) NORMAL = -NORMAL;
}
