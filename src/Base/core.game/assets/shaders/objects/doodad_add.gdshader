shader_type spatial;
render_mode cull_back, depth_draw_never;
// the blend mode and the fog come from the pass (sadk/gamma_add.gdshaderinc)
#include "vfs://shaders/objects/doodad_core.gdshaderinc"
#include "vfs://shaders/objects/pass_add.gdshaderinc"
