// What lies beyond the map's edge (docs/remake/renderer.md §11.1; the remake's own): the border skirt and the border
// water keep the original's fog distances at any zoom (sadk/fog.gdshaderinc), so from a zoom the original never allowed
// the area around the map reads as the original intends it, haze in the background colour, instead of a black frame.
// At the original's zoom the scaled fog equals the map's, and the skirt looks as in the original. Off (with the map's
// fixed fog, which already is the original's), the skirt has only the fog in effect.
#include "../sadk/fog.gdshaderinc"
uniform bool edge_fade;

// How far the original's fog has hidden a point of the skirt at a view depth; 0 without the edge fade.
float water_edge_fade(float depth) { return edge_fade ? sadk_original_fog(depth) : 0.0; }
