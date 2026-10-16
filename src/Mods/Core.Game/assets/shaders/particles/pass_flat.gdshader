shader_type spatial;
// Pass 0 FlatDecal of particle_shader.fx (sadk-resurrected docs/sim/particles.md §3.11): blended SrcAlpha / InvSrcAlpha,
// rgb = saturate((ambient + light) c.rgb) tex.rgb (the tint leaves the vertex shader through COLOR0, which vs_2_0
// clamps), a = c.a tex.a.
render_mode unshaded, blend_mix, depth_draw_never, cull_disabled, fog_disabled, skip_vertex_transform;
#include "vfs://shaders/particles/particle.gdshaderinc"

void vertex() {
	VERTEX = pfx_view_vertex(VERTEX, MODEL_MATRIX, VIEW_MATRIX, INV_VIEW_MATRIX);
	UV = pfx_uv(UV, INSTANCE_CUSTOM.x);
	COLOR = pfx_colour(COLOR, MODEL_MATRIX[3].xyz, INV_VIEW_MATRIX[3].xyz);
	COLOR.rgb = clamp((sadk_ambient + sadk_light_color) * COLOR.rgb, 0.0, 1.0);
}

void fragment() {
	vec4 t = texture(atlas, UV);
	ALBEDO = sadk_lin(COLOR.rgb) * t.rgb;
	ALPHA = COLOR.a * t.a;
}
