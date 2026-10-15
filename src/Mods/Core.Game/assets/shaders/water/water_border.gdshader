// The water over the border skirt (water/common.gdshaderinc): it mirrors nothing and has the opacity of deep water in
// every reflection mode, so it reads as the black ground under a faint sheen. The remake's choice: in the original the
// reflection view draws neither skirt nor water, and beyond the map the overlay clamps to its edge column, which
// alternates per row and would stripe the water's opacity. With the edge fade (water/edge.gdshaderinc) it thins out
// in the original's fog, with the skirt under it.
shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_disabled;
#include "common.gdshaderinc"
#include "edge.gdshaderinc"

void fragment() {
	WaterSample s = water_sample(wpos, CAMERA_POSITION_WORLD);
	vec4 c = water_finish(s, vec3(0.0), true, 1.0);
	ALBEDO = c.rgb;
	ALPHA = c.a * (1.0 - water_edge_fade(-VERTEX.z));
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	FOG = sadk_fog(VERTEX, CAMERA_VISIBLE_LAYERS);
}
