shader_type spatial;
render_mode blend_mix, depth_draw_never;
#define TERRAIN_BLEND_PASS
#include "types/underwater.gdshaderinc"
#include "light/diffuse.gdshaderinc"
#include "passes/blend.gdshaderinc"
