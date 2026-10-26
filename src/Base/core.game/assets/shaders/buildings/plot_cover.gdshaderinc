// The ground the house decals cover (docs/remake/renderer.md §8.2; the remake's own; Sadk.Client PlotCoverLayer, core.game's
// globals): R8 over the map's x, z, the plots' decal alpha. The original draws the streets before the house decals and
// blends the decal over them, so a street under a plot's soft rim (its alpha rises from 0 to about 0.8) shows through it. A
// ground layer drawn before the decals is cut off by sadk_plot_uncovered() instead: drawn up to the line where the cover
// reaches SADK_PLOT_COVER_CUT [the remake's own: where the rim shows plainly] and not beyond it, the cut one pixel wide, so
// the street runs up to the plot and ends under it. Off (no map shown, or its cover not rastered yet) leaves the layer as
// it is.
global uniform sampler2D sadk_plot_cover : filter_linear, repeat_disable;
global uniform vec4 sadk_plot_cover_map;        // u = x * a + b, v = z * c + d
global uniform bool sadk_plot_cover_on;

const float SADK_PLOT_COVER_CUT = 0.5;

// The share of a ground layer left at a world point: 1 off the plots, 0 under them. It takes the cover's screen-space
// derivative: call it in fragment() before any discard (the whole pixel quad in uniform control flow).
float sadk_plot_uncovered(vec3 world) {
	if (!sadk_plot_cover_on) return 1.0;
	vec2 uv = vec2(world.x * sadk_plot_cover_map.x + sadk_plot_cover_map.y, world.z * sadk_plot_cover_map.z + sadk_plot_cover_map.w);
	float c = texture(sadk_plot_cover, uv).r;
	float w = max(fwidth(c), 1e-4) * 0.5;
	return 1.0 - smoothstep(SADK_PLOT_COVER_CUT - w, SADK_PLOT_COVER_CUT + w, c);
}
