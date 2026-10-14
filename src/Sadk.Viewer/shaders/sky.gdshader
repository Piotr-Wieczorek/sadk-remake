// The sky. Default: the map's skydome texture as an endless cloud layer above the camera, so it reaches the horizon,
// where it fades into a haze of the map's background colour over a horizon-to-zenith gradient (the remake's own
// design; the sky is presentation only). sky_original.gdshader draws the original's sky plane (rendering.md §3.13,
// SkyRenderer::BuildGeometry S 006af490, BeginSkydomePass S 006af260), a dome y = -(x^2 + z^2) / 5010 over a 633-unit
// square whose apex sits 15 units above the main camera's eye, found per pixel by intersecting the view ray with it;
// outside the square the background colour, which cuts the water's reflection off at a hard edge.
shader_type sky;
#include "res://shaders/sky_layer.gdshaderinc"

void sky() {
	COLOR = layered_sky(EYEDIR, sadk_time);
}
