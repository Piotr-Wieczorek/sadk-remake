shader_type spatial;
// both sides: the open cut shows the inner faces (the original's D3DCULL_NONE for clipped draws)
render_mode cull_disabled;
#include "vfs://shaders/buildings/cut_plane.gdshaderinc"
#include "vfs://shaders/buildings/house.gdshaderinc"
