// The remake's sky (docs/remake/renderer.md §11): the map's skydome texture as an endless cloud layer above the eye,
// reaching the horizon, fading into a haze of the map's background colour over a horizon-to-zenith gradient. Shared by
// sky/sky.gdshader, sky/sky_original.gdshader (the cloud texture's tiling and scroll) and the water's screen-space
// reflection (where a ray leaves the screen). Reads globals only: a sky shader that reads TIME or POSITION makes Godot
// render and filter its radiance cubemap again every frame, once per viewport, which nothing here uses.
// Colours are returned linear: the background is the original's gamma-space colour, linearised like everything else
// (sadk/gamma.gdshaderinc), so the horizon meets the fog, which Godot linearises the same way.
#include "shaders/sadk/globals.gdshaderinc"
#include "shaders/sadk/gamma.gdshaderinc"

const float SKY_SPAN = 632.8;              // the original dome's width: the texture's 7-fold tiling spans it
const float SKY_CLOUD_HEIGHT = 15.0;       // the layer's height above the eye, as the original dome's apex
const float SKY_HAZE = 0.22;               // how far above the horizon the clouds have faded in

// The cloud texture at a point of the dome's square, `grid` = position / span + 0.5: the original's 7-fold tiling, the
// skydome's rotation and its scroll (SkyRenderer::BuildGeometry S 006af490, BeginSkydomePass S 006af260).
vec4 sky_clouds(vec2 grid, float time) {
	vec2 uv = vec2(7.0 * grid.x, 7.0 * (1.0 - grid.y));
	uv = vec2(uv.x * sadk_sky_rot.x - uv.y * sadk_sky_rot.y, uv.x * sadk_sky_rot.y + uv.y * sadk_sky_rot.x)
	   + vec2(time * 0.015, time * 0.005);
	return texture(sadk_sky_tex, uv);
}

// The sky seen along a world direction `d` (Godot's axes), linear.
vec3 layered_sky(vec3 d, float time) {
	float up = d.y;
	vec3 background = sadk_lin(sadk_sky_background);
	vec3 zenith = sadk_lin(sadk_sky_background * vec3(0.72, 0.84, 1.0));
	vec3 col = mix(background, zenith, sqrt(clamp(up, 0.0, 1.0)));
	if (sadk_sky_has_tex && up > 0.0) {
		vec2 p = d.xz / max(up, 0.01) * SKY_CLOUD_HEIGHT;
		vec4 tx = sky_clouds(vec2(p.x, -p.y) / SKY_SPAN + 0.5, time);
		col = mix(col, tx.rgb, tx.a * smoothstep(0.0, SKY_HAZE, up));
	}
	return col;
}
