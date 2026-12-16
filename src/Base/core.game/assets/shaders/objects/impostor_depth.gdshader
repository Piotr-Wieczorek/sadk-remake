// A map object's far picture (objects/impostor.gdshaderinc) whose pixels take the model's depth: the kinds with the water
// haze (ObjectImpostors).
shader_type spatial;
render_mode cull_disabled, world_vertex_coords, alpha_to_coverage;
#define SADK_IMPOSTOR_DEPTH
#include "vfs://shaders/objects/impostor.gdshaderinc"
