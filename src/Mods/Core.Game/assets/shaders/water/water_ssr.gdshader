// The water with the screen-space reflection (the remake's option; water/reflective.gdshaderinc).
shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_disabled;
#include "../sadk/reflection_ssr.gdshaderinc"
#include "reflective.gdshaderinc"
