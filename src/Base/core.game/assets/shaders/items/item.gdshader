shader_type spatial;
render_mode cull_back;
// item_shader.fx (sadk-resurrected docs/sim/world-objects-rendering.md §3.4): the goods at flags, on building sites and in
// hands. Its light is doodads_shader.fx's (per-vertex saturate(N·-L) × light colour through the world matrix, CalcLight,
// the texture, CalcFOW), its render state STATES_ZENABLE_ZWRITE_NOABLEND_ATEST127: the cutout pass.
// carried goods have no foot on the ground: no baked ground occlusion (objects/ground_occlusion.gdshaderinc)
#define SADK_NO_GROUND_OCCLUSION
#include "vfs://shaders/objects/doodad.gdshaderinc"
#include "vfs://shaders/objects/pass_cutout.gdshaderinc"
