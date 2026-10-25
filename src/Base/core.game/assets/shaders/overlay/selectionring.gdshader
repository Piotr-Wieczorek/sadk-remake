shader_type spatial;
// The selection marker: a projected ground decal of the DecalRenderer (sadk-resurrected docs/sim/rendering.md §3.14;
// ai::render::SelectionMarker::UpdateDecal S 006b0d00, DecalProjector::BuildVertices S 004efe20). The mesh is a square laid
// on the terrain around the marker, large enough for every turn, its UV the offset from the centre over the marker's size.
// The original turns its projection frame by `angle` (DecalProjector::SetOrientation S 004efb60: U = (cos, 0, -sin),
// V = U x up = (sin, 0, cos)) and writes u = dot(p - c, U) / size + 0.5, v = 0.5 - dot(p - c, V) / size; it clips the
// projected triangles to the side planes u, v = 0 and 1, so what falls outside 0..1 is not drawn. Colour white
// (CreateDecal S 006b0b50). The pass (gfx/fx_20/decal_shader.fx, technique Default, pass RenderDecal) [known]: z test
// without z write, unlit, texture × diffuse, and additive (SrcBlend SrcAlpha, DestBlend One): the textures'
// halos are drawn for it, so the marker adds light to the ground and glows (blend_add is the same factors).
render_mode unshaded, blend_add, depth_draw_never, cull_disabled, fog_disabled;
#include "vfs://shaders/sadk/gamma.gdshaderinc"
uniform sampler2D albedo_tex : source_color, filter_linear_mipmap, repeat_disable;
uniform float angle = 0.0;

void fragment() {
	vec2 d = UV;
	float c = cos(angle);
	float s = sin(angle);
	vec2 uv = vec2(c * d.x - s * d.y + 0.5, 0.5 - (s * d.x + c * d.y));
	if (uv.x < 0.0 || uv.y < 0.0 || uv.x > 1.0 || uv.y > 1.0) discard;
	vec4 t = texture(albedo_tex, uv);
	ALBEDO = sadk_lin(t.rgb);
	ALPHA = t.a;
}
