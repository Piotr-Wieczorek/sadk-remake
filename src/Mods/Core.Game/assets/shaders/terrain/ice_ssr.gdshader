// The ice's opaque pass with the screen-space reflection. Reading the screen moves the material into Godot's transparent
// pass; it writes depth there, and the terrain layer gives every opaque pass the lowest render priority, so it is still
// drawn before the blend layers that cover its edges.
shader_type spatial;
render_mode depth_draw_always;
#include "../sadk/reflection_ssr.gdshaderinc"
#include "types/ice.gdshaderinc"
#include "light/diffuse.gdshaderinc"
#include "passes/solid.gdshaderinc"
