// lobby_shader.fx technique Shadow_TextureMask_instanced (sadk-resurrected docs/sim/lobby-rendering.md §3.4).
shader_type spatial;
#define LOBBY_SHADOW_CASTER
#define LOBBY_SHADOW_MASK
#include "../lobby_shader.gdshaderinc"
