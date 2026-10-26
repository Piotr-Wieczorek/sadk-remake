// The ground the house decals cover (docs/remake/renderer.md §8.2; the remake's own; Sadk.Client PlotCoverLayer, core.game's
// globals): R8 over the map's x, z, the plots' decal alpha. The original draws the streets before the house decals and
// blends the decal over them, so a street under a plot's soft rim (its alpha rises from 0 to about 0.8) shows through it. A
// ground layer drawn before the decals fades out by sadk_plot_uncovered() instead: gone where the rim's alpha reaches
// SADK_PLOT_COVER_FULL [the remake's own: half the rim], so the plot covers it while the rim still fades into the terrain.
// Off (no map shown, or its cover not rastered yet) leaves the layer as it is.
global uniform sampler2D sadk_plot_cover : filter_linear, repeat_disable;
global uniform vec4 sadk_plot_cover_map;        // u = x * a + b, v = z * c + d
global uniform bool sadk_plot_cover_on;

const float SADK_PLOT_COVER_FULL = 0.4;

// The share of a ground layer left at a world point: 1 off the plots, 0 under them.
float sadk_plot_uncovered(vec3 world) {
	if (!sadk_plot_cover_on) return 1.0;
	vec2 uv = vec2(world.x * sadk_plot_cover_map.x + sadk_plot_cover_map.y, world.z * sadk_plot_cover_map.z + sadk_plot_cover_map.w);
	return 1.0 - clamp(texture(sadk_plot_cover, uv).r / SADK_PLOT_COVER_FULL, 0.0, 1.0);
}
