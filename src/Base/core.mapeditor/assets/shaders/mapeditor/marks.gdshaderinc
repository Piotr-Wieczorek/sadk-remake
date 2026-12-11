// The map editor's marks on the ground and the water (docs/remake/map-editor.md §3, View): the overlays' hexagons, dashes,
// rings, ribbons and grid lines and the modes' cursors, in their vertices' colours (alpha as given), unshaded.
// A mark drapes over the ground at a few points of each cell, while the terrain is drawn from the finer vertex grid (or its
// smooth patches): between the points the ground may rise above the mark and cut holes into it (the maintainer's tester,
// 2026-12-11). So every vertex is pulled towards the eye along its own line of sight by `pull` world units (at most half its
// distance): it stays on the same pixel, and wins the depth test against ground that rises up to about that far above it.
uniform float pull = 1.0;

void vertex() {
	VERTEX = (MODELVIEW_MATRIX * vec4(VERTEX, 1.0)).xyz;
	float d = length(VERTEX);
	VERTEX *= 1.0 - min(pull, 0.5 * d) / max(d, 0.0001);
}

void fragment() {
	ALBEDO = COLOR.rgb;
	ALPHA = COLOR.a;
}
