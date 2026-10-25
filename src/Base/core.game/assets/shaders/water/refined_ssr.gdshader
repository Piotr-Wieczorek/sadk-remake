// The refined water with the screen-space reflection (water/refined.gdshaderinc).
shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_disabled;
#include "../sadk/reflection_ssr.gdshaderinc"
#include "refined.gdshaderinc"
