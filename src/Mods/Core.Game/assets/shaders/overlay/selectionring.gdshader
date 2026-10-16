shader_type spatial;
// The selection marker: a projected ground decal of the DecalRenderer (sadk-resurrected docs/sim/rendering.md §3.14;
// ai::render::SelectionMarker::UpdateDecal S 006b0d00, DecalProjector::BuildVertices S 004efe20). The mesh is the square laid
// on the terrain with UV 0..1 across it; the original turns its projection frame by `angle` (DecalProjector::SetOrientation
// S 004efb60), here the texture coordinates turn about the square's centre, and what falls outside the square is not drawn
// (the original clips the projected triangles to the square's side planes). Colour white (CreateDecal S 006b0b50), z test
// without z write, blended [inferred: the decal pass's states and lighting were not read; drawn unlit].
render_mode unshaded, blend_mix, depth_draw_never, cull_disabled, fog_disabled;
#include "vfs://shaders/sadk/gamma.gdshaderinc"
uniform sampler2D albedo_tex : source_color, filter_linear_mipmap, repeat_disable;
uniform float angle = 0.0;

void fragment() {
	vec2 d = UV - vec2(0.5);
	float c = cos(angle);
	float s = sin(angle);
	vec2 uv = vec2(c * d.x - s * d.y, s * d.x + c * d.y) + vec2(0.5);
	if (uv.x < 0.0 || uv.y < 0.0 || uv.x > 1.0 || uv.y > 1.0) discard;
	vec4 t = texture(albedo_tex, uv);
	ALBEDO = sadk_lin(t.rgb);
	ALPHA = t.a;
}
