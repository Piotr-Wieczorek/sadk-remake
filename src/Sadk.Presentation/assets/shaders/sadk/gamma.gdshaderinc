// The original lights and blends in gamma space; Godot's renderer works in linear light. A colour computed the
// original's way is handed to Godot as its linear value, and textures are linearised the same way, so their product
// comes out as the original's gamma-space product (docs/remake/renderer.md §7.1).
vec3 sadk_lin(vec3 c) { return pow(max(c, vec3(0.0)), vec3(2.2)); }
vec3 sadk_gamma(vec3 c) { return pow(max(c, vec3(0.0)), vec3(1.0 / 2.2)); }
