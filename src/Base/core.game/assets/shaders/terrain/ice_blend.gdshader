shader_type spatial;
render_mode blend_mix, depth_draw_never;
#define TERRAIN_BLEND_PASS
#include "../sadk/reflection_planar.gdshaderinc"
#include "types/ice.gdshaderinc"
#include "light/diffuse.gdshaderinc"
#include "passes/blend.gdshaderinc"
