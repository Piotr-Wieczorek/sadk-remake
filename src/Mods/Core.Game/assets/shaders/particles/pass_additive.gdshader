shader_type spatial;
// Pass 3 FlatDecalAdditive of particle_shader.fx (sadk-resurrected docs/sim/particles.md §3.11): blended One / One,
// rgb = c.rgb tex.rgb c.a; the texture's alpha has no effect (the sparkles live in its RGB only).
render_mode unshaded, blend_add, depth_draw_never, cull_disabled, fog_disabled, skip_vertex_transform;
#include "vfs://shaders/particles/particle.gdshaderinc"

void vertex() {
	VERTEX = pfx_view_vertex(VERTEX, MODEL_MATRIX, VIEW_MATRIX, INV_VIEW_MATRIX);
	UV = pfx_uv(UV, INSTANCE_CUSTOM.x);
	COLOR = pfx_colour(COLOR, MODEL_MATRIX[3].xyz, INV_VIEW_MATRIX[3].xyz);
}

void fragment() {
	ALBEDO = sadk_lin(COLOR.rgb * COLOR.a) * texture(atlas, UV).rgb;
	ALPHA = 1.0;                              // Godot's blend_add is SrcAlpha / One
}
