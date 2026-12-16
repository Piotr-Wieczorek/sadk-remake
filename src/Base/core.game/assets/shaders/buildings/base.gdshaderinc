// A house's base over sloping ground (docs/remake/renderer.md §10.3 "A house's base over sloping ground"): a plot's levelling
// (Bulldozing::Begin S 00568040, LevelVertexDisk S 00674100; village.levelPlot) levels the anchor's vertex disk, and for a
// large type its six neighbour cells; a house on a one-cell plot stands on more than its cell (a mine's base reaches about
// 4.5 units, its cell 3), so on a slope it floats above the neighbour cells' ground on the downhill side, its base 0.05 below
// its floor. The remake pulls the vertices of a house's base down onto the ground where it lies below them
// (terrain/surface.gdshaderinc, sadk_ground_height), so the walls reach the ground; presentation only, the heights stay the
// simulation's. Above ground under the water level (a jetty, stilts) and without a shown terrain the model stays as it is.
// Needs sadk/globals.gdshaderinc.
#include "vfs://shaders/terrain/surface.gdshaderinc"

// the model height below which a vertex belongs to the base: the shipped houses stand with their floor at 0 and their
// lowest vertices at most 0.05 below it
const float SADK_BASE_TOP = 0.05;
// the farthest a base vertex is pulled down: on the legal sites of nine multiplayer maps a mine's base lay up to 3.25 units
// above the ground (a fortress's 0.86, other houses' 0.31)
const float SADK_BASE_REACH = 3.5;
// how far below the ground a pulled vertex ends, so no sliver of light shows along the seam
const float SADK_BASE_SINK = 0.02;

// A vertex of a house's model (its model matrix turns it about the vertical only) with its base pulled onto the ground.
vec3 sadk_house_base(vec3 vertex, mat4 model) {
	if (vertex.y >= SADK_BASE_TOP || !sadk_ground_shown()) return vertex;
	vec3 w = (model * vec4(vertex, 1.0)).xyz;
	float ground = sadk_ground_height(w.xz);
	if (ground < sadk_water_level) return vertex;
	float drop = w.y - (ground - SADK_BASE_SINK);
	if (drop <= 0.0) return vertex;
	return vertex - vec3(0.0, min(drop, SADK_BASE_REACH) / max(length(model[1].xyz), 1e-6), 0.0);
}
