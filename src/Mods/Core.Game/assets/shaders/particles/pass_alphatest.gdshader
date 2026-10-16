shader_type spatial;
// Pass 5 FlatDecalAlphaTest of particle_shader.fx (sadk-resurrected docs/sim/particles.md §3.11; no shipped effect uses
// it): not blended, alpha test >= 128, the colour as pass 0.
render_mode unshaded, depth_draw_opaque, cull_disabled, fog_disabled, skip_vertex_transform;
#include "vfs://shaders/particles/particle.gdshaderinc"

void vertex() {
	VERTEX = pfx_view_vertex(VERTEX, MODEL_MATRIX, VIEW_MATRIX, INV_VIEW_MATRIX);
	UV = pfx_uv(UV, INSTANCE_CUSTOM.x);
	COLOR = pfx_colour(COLOR, MODEL_MATRIX[3].xyz, INV_VIEW_MATRIX[3].xyz);
	COLOR.rgb = clamp((sadk_ambient + sadk_light_color) * COLOR.rgb, 0.0, 1.0);
}

void fragment() {
	vec4 t = texture(atlas, UV);
	if (COLOR.a * t.a < 128.0 / 255.0) discard;
	ALBEDO = sadk_lin(COLOR.rgb) * t.rgb;
}
