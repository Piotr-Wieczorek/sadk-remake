// The border skirt's ground (Water/BorderSkirt.cs): the original's RenderMapBorderGround pass (water_shader.fx: the
// texture factor 0, black; no blending, no depth writes, culling off), unlit, under one fog: the fog in effect, or where
// it is stronger, the original's unscaled fog when the edge fade is on (water/edge.gdshaderinc). The opaque ALPHA puts it
// into Godot's transparent pass, which runs after the terrain, so it is drawn over the terrain as in the original (its
// material's render priority sets it after the map's other passes and before the water).
shader_type spatial;
render_mode unshaded, cull_disabled, depth_draw_never;
#include "../sadk/globals.gdshaderinc"
#include "../sadk/gamma.gdshaderinc"
#include "edge.gdshaderinc"

void fragment() {
	ALBEDO = vec3(0.0);
	ALPHA = 1.0;
	FOG = vec4(sadk_fog_color(), max(sadk_fog(VERTEX, CAMERA_VISIBLE_LAYERS).a, water_edge_fade(-VERTEX.z)));
}
