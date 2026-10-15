// The border skirt's ground (Water/BorderSkirt.cs): black and unlit, as the original's, under one fog: the fog in
// effect, or where it is stronger, the original's unscaled fog when the edge fade is on (water/edge.gdshaderinc).
shader_type spatial;
render_mode unshaded, cull_disabled;
#include "../sadk/globals.gdshaderinc"
#include "../sadk/gamma.gdshaderinc"
#include "edge.gdshaderinc"

void fragment() {
	ALBEDO = vec3(0.0);
	FOG = vec4(sadk_fog_color(), max(sadk_fog(VERTEX, CAMERA_VISIBLE_LAYERS).a, water_edge_fade(-VERTEX.z)));
}
