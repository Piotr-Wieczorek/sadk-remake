// lobby_shader.fx technique HardAlpha_VertexColor_Opacity_Mirror, pass 1 of 2 (sadk-resurrected docs/sim/lobby-rendering.md §3.4). The original draws CW before CCW for the mirror view, whose winding it flips; the remake's mirror camera keeps the winding, so the passes are the plain technique's.
shader_type spatial;
#define LOBBY_SOFT
#define LOBBY_CULL_FRONT
#define LOBBY_VERTEX_COLOR
#define LOBBY_OPACITY
#include "../lobby_shader.gdshaderinc"
