// What every character shader shares (docs/remake/renderer.md §7.1, §9): the GPU skinning, the player colour table, the
// world position and the cut at the water in the mirror pass. A kind's include (characters/<kind>.gdshaderinc) includes
// this file; its vertex() skins with character_skin() and writes world_pos. The fog of war (renderer.md §4.5): a character,
// animal or ship on a cell the viewing player has not explored is not drawn (fow_cell_shown of its origin), and the settlers'
// and animals' passes darken by CalcFOW (ships.fx does not).
#include "vfs://shaders/sadk/ground_cover.gdshaderinc"
#include "vfs://shaders/sadk/globals.gdshaderinc"
#include "vfs://shaders/sadk/gamma.gdshaderinc"
#include "vfs://shaders/sadk/axes.gdshaderinc"
#include "vfs://shaders/sadk/mirror.gdshaderinc"
#include "vfs://shaders/sadk/fog.gdshaderinc"
#include "vfs://shaders/sadk/skin.gdshaderinc"
#include "vfs://shaders/fow/fow.gdshaderinc"
// the player colour table (g_PlayerColors as scripts/menu.cfg sets it, then core.game's colours, PlayerPalette; one texel per
// colour index, set by core.game's character layer)
global uniform sampler2D sadk_player_colors : filter_nearest, repeat_disable;
varying vec3 world_pos;

// The owner's colour of COLOR.r (CharacterInstance): white without an owner, as the original's other fallbacks
// (Render_GetPlayerColorOrWhite S 006d8d00).
vec3 character_owner_colour(float owner) {
	int i = int(round(owner));
	return i < 0 || i >= textureSize(sadk_player_colors, 0).x ? vec3(1.0) : texelFetch(sadk_player_colors, ivec2(i, 0), 0).rgb;
}

// The instance time of COLOR.g, COLOR.b (CharacterInstance: 2 × g + b, on the presentation clock as sadk_time; a character
// without a palette only, the ship's swell).
float character_instance_time(vec4 colour) { return 2.0 * colour.g + colour.b; }

// The instance's scale (the descriptor's model scale; the original bakes it into its vertices, so its world matrix carries
// none and its normals stay unit length through the skinning, animation-models.md §3.1, §2.4).
float character_scale(mat4 model) { return length(model[0].xyz); }

// Whether this pixel is cut: in the mirror pass everything below the water (the original's user clip plane 0).
bool character_clipped(uint camera_layers) {
	return world_pos.y < sadk_water_level && sadk_is_mirror_pass(camera_layers);
}
