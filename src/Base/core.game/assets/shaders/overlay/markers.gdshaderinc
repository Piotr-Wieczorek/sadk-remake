// The selection markers on the ground (sadk-resurrected docs/sim/rendering.md §3.14; core.game's SelectionRing sets the
// globals). The original projects each marker as a decal mesh onto its terrain every frame (SelectionMarker::UpdateDecal
// S 006b0d00, CLandscape::ProjectDecal S 0068aad0) and draws it after the terrain, the streets and the building decals,
// unlit and additive (gfx/fx_20/decal_shader.fx, technique Default, pass RenderDecal: SrcBlend SrcAlpha, DestBlend One).
// Here every shader that draws the ground (the terrain passes, the streets, the ground decals) adds the markers' light to
// its own pixel, so there is no mesh to lay and the marker lies exactly on whatever terrain detail is drawn. The ground
// under the water carries it too, and the water drawn over it dims it by its alpha, as the original's water covers the
// marker it lifted to the sea level (here the point under the pixel, not its lift to the sea level).
// The projection frame (DecalProjector::SetOrientation S 004efb60, BuildVertices S 004efe20): U = (cos, 0, -sin),
// V = (sin, 0, cos) in the original's axes; with d the offset from the centre over the size in Godot's x, z,
// u = d.x cos - d.y sin + 0.5, v = 0.5 - (d.x sin + d.y cos); outside 0..1 nothing is drawn (the side planes' clip).
#include "vfs://shaders/sadk/gamma.gdshaderinc"
#include "vfs://shaders/sadk/mirror.gdshaderinc"

// a marker: x, z of its centre (Godot), its size, its style + 1 (the layer of the textures + 1; 0: no marker)
global uniform vec4 sadk_marker_0;
global uniform vec4 sadk_marker_1;
global uniform vec4 sadk_marker_2;
global uniform vec4 sadk_marker_3;
// the turn of every marker (UpdateDecal S 006b0d00: the simulation's seconds × 2π / 250)
global uniform float sadk_marker_angle;
// the textures of settings/decals.xml, one layer each in their order (the style is the index)
global uniform sampler2DArray sadk_marker_textures : source_color, filter_linear_mipmap, repeat_disable;

// the view shows the markers (RenderLayers.Overlays in its cull mask: not while the HUD is hidden, not in the mirror)
const uint SADK_OVERLAYS_LAYER = 1u << 5u;

vec3 sadk_marker_light(vec4 m, vec2 xz) {
	if (m.w <= 0.0) return vec3(0.0);
	vec2 d = (xz - m.xy) / m.z;
	float c = cos(sadk_marker_angle);
	float s = sin(sadk_marker_angle);
	vec2 uv = vec2(c * d.x - s * d.y + 0.5, 0.5 - (s * d.x + c * d.y));
	// the derivatives before the clip: they need the whole pixel quad
	vec2 gx = dFdx(uv), gy = dFdy(uv);
	if (uv.x < 0.0 || uv.y < 0.0 || uv.x > 1.0 || uv.y > 1.0) return vec3(0.0);
	vec4 t = textureGrad(sadk_marker_textures, vec3(uv, m.w - 1.0), gx, gy);
	return sadk_lin(t.rgb) * t.a;
}

// The markers' light at a ground point (linear, added: EMISSION), for the view with these visible layers.
vec3 sadk_markers(vec3 world, uint layers) {
	if ((layers & SADK_OVERLAYS_LAYER) == 0u || sadk_is_mirror_pass(layers)) return vec3(0.0);
	vec2 xz = world.xz;
	return sadk_marker_light(sadk_marker_0, xz) + sadk_marker_light(sadk_marker_1, xz)
		+ sadk_marker_light(sadk_marker_2, xz) + sadk_marker_light(sadk_marker_3, xz);
}
