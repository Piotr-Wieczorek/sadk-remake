shader_type spatial;
// Pass 4 FlatNormal of particle_shader.fx (sadk-resurrected docs/sim/particles.md §3.11; no shipped effect uses it):
// blended SrcAlpha / InvSrcAlpha, the atlas is a normal map: rgb = (light saturate(N . -L) + ambient) c.rgb, a = c.a.
render_mode unshaded, blend_mix, depth_draw_never, cull_disabled, fog_disabled, skip_vertex_transform;
#include "vfs://shaders/particles/particle.gdshaderinc"
uniform sampler2D atlas_raw : filter_linear_mipmap, repeat_enable;

void vertex() {
	VERTEX = pfx_view_vertex(VERTEX, MODEL_MATRIX, VIEW_MATRIX, INV_VIEW_MATRIX);
	UV = pfx_uv(UV, INSTANCE_CUSTOM.x);
	COLOR = pfx_colour(COLOR, MODEL_MATRIX[3].xyz, INV_VIEW_MATRIX[3].xyz);
}

void fragment() {
	vec3 n = 2.0 * texture(atlas_raw, UV).rgb - 1.0;
	vec3 d = sadk_light_color * clamp(dot(n, -sadk_light_dir), 0.0, 1.0) + sadk_ambient;
	ALBEDO = sadk_lin(d * COLOR.rgb);
	ALPHA = COLOR.a;
}
