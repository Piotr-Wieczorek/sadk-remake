// lobby_shader.fx technique SoftAlpha, pass 1 of 2 (sadk-resurrected docs/sim/lobby-rendering.md §3.4).
shader_type spatial;
#define LOBBY_SOFT
#define LOBBY_CULL_FRONT
#define LOBBY_OPACITY
#include "../lobby_shader.gdshaderinc"
