shader_type spatial;
// The map editor's marks drawn through the hills (View, "Overlays through the hills"; marks.gdshaderinc).
render_mode unshaded, blend_mix, cull_disabled, skip_vertex_transform, depth_test_disabled;
#include "vfs://shaders/mapeditor/marks.gdshaderinc"
