// The border skirt's ground (Water/BorderSkirt.cs): black and unlit, as the original's, seen through the original's
// fog when the edge fade is on (water/edge.gdshaderinc).
shader_type spatial;
render_mode unshaded, cull_disabled;
#include "../sadk/globals.gdshaderinc"
#include "../sadk/gamma.gdshaderinc"
#include "edge.gdshaderinc"

void fragment() {
	ALBEDO = sadk_lin(sadk_sky_background) * water_edge_fade(-VERTEX.z);
}
