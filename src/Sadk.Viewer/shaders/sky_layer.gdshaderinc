// The remake's sky: the map's skydome texture as an endless cloud layer above the eye, reaching the horizon, fading
// into a haze of the map's background colour over a horizon-to-zenith gradient. Shared by sky.gdshader and the
// water's screen-space reflection (where a ray leaves the screen). Parameters are globals set by MapViewer.
global uniform sampler2D sadk_sky_tex : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
global uniform bool sadk_sky_has_tex;
global uniform vec3 sadk_sky_background;
global uniform vec2 sadk_sky_rot;          // cos, sin of the skydome's rotation
// The clock of the clouds, set every frame by MapViewer. A sky shader that reads TIME or POSITION makes Godot render
// and filter its radiance cubemap again every frame, once per viewport, which nothing here uses; globals do not.
global uniform float sadk_time;

const float SKY_SPAN = 632.8;              // the original dome's width: the texture's 7-fold tiling spans it
const float SKY_CLOUD_HEIGHT = 15.0;       // the layer's height above the eye, as the original dome's apex
const float SKY_HAZE = 0.22;               // how far above the horizon the clouds have faded in

vec4 sky_clouds(vec2 grid, float time) {   // grid = position / span: the original's tiling and scroll
	vec2 uv = vec2(7.0 * grid.x, 7.0 * (1.0 - grid.y));
	uv = vec2(uv.x * sadk_sky_rot.x - uv.y * sadk_sky_rot.y, uv.x * sadk_sky_rot.y + uv.y * sadk_sky_rot.x)
	   + vec2(time * 0.015, time * 0.005);
	return texture(sadk_sky_tex, uv);
}

vec3 layered_sky(vec3 d, float time) {     // d: a world direction (Godot axes)
	float up = d.y;
	vec3 zenith = sadk_sky_background * vec3(0.72, 0.84, 1.0);
	vec3 col = mix(sadk_sky_background, zenith, sqrt(clamp(up, 0.0, 1.0)));
	if (sadk_sky_has_tex && up > 0.0) {
		vec2 p = d.xz / max(up, 0.01) * SKY_CLOUD_HEIGHT;
		vec4 tx = sky_clouds(vec2(p.x, -p.y) / SKY_SPAN + 0.5, time);
		col = mix(col, tx.rgb, tx.a * smoothstep(0.0, SKY_HAZE, up));
	}
	return col;
}
