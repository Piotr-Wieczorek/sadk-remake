// The water with the planar mirror (the original's look; water/reflective.gdshaderinc). Drawn after the blended
// objects (render priority), so what lies under the water is behind it.
shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_disabled;
#include "../sadk/reflection_planar.gdshaderinc"
#include "reflective.gdshaderinc"
