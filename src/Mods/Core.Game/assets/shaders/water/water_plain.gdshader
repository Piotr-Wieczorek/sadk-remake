// The water without reflections (water/reflective.gdshaderinc): the original's branch for hardware without a
// reflection target, M = 1.
shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_disabled;
#include "../sadk/reflection_none.gdshaderinc"
#include "reflective.gdshaderinc"
