// A ground layer (docs/remake/renderer.md §8.2): drawn by the original before the buildings, map objects and characters
// and without z write, so what is drawn later covers it (sadk/ground_cover.gdshaderinc). Godot draws it in the
// transparent pass, after the opaque objects; it skips the pixels a covering surface marked in the stencil buffer.
// Include it in a transparent (blended) shader only: Godot reads the stencil only there.
stencil_mode read, compare_not_equal, 1;
#include "pull.gdshaderinc"
