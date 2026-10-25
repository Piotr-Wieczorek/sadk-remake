shader_type spatial;
// Pass 1 Spherical of particle_shader.fx (sphere.gdshaderinc): blended SrcAlpha / InvSrcAlpha.
render_mode unshaded, blend_mix, depth_draw_never, cull_disabled, fog_disabled, skip_vertex_transform;
#include "vfs://shaders/particles/sphere.gdshaderinc"

void vertex() {
	v_corner = UV;
	VERTEX = pfx_view_vertex(VERTEX, MODEL_MATRIX, VIEW_MATRIX, INV_VIEW_MATRIX);
	UV = pfx_uv(UV, INSTANCE_CUSTOM.x);
	COLOR = pfx_colour(COLOR, MODEL_MATRIX[3].xyz, INV_VIEW_MATRIX[3].xyz);
}

void fragment() {
	vec4 t = texture(atlas, UV);
	ALBEDO = sadk_lin(COLOR.rgb * pfx_sphere_light(pfx_sphere_dot(v_corner, VIEW_MATRIX))) * t.rgb;
	ALPHA = COLOR.a * t.a;
}
