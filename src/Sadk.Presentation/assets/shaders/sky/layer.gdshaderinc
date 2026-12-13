// The remake's sky (docs/remake/renderer.md §11): the map's skydome texture as an endless cloud layer 15 units above the
// main camera's eye (the original dome's apex, sadk_sky_apex), reaching the horizon, fading into a haze of the map's
// background colour over a horizon-to-zenith gradient. Shared by sky/sky.gdshader, sky/sky_original.gdshader (the cloud
// texture's tiling and scroll) and the water's screen-space reflection (where a ray leaves the screen). Reads globals
// only: a sky shader that reads TIME or POSITION makes Godot render and filter its radiance cubemap again every frame,
// once per viewport, which nothing here uses.
// The layer is the main camera's in every view, as the original's dome is (SkyRenderer::Update S 006af210 takes the eye
// once per frame; RenderReflectionPass S 00680ab0 draws that dome from the mirrored camera, rendering.md §3.13): a ray
// seen in the mirror starts at the mirrored eye, as far below the water as the eye is above it, and meets the layer
// 2 × (eye height above the water) + 15 units up, not 15. Mirrored rays see the clouds that much farther away, so they
// move and repeat that much less on the screen.
// Colours are returned linear: the background is the original's gamma-space colour, linearised like everything else
// (sadk/gamma.gdshaderinc), so the horizon meets the fog, which Godot linearises the same way.
#include "../sadk/globals.gdshaderinc"
#include "../sadk/gamma.gdshaderinc"

const float SKY_SPAN = 632.8;              // the original dome's width: the texture's 7-fold tiling spans it
const float SKY_CLOUD_HEIGHT = 15.0;       // the layer's height above the eye, as the original dome's apex
const float SKY_HAZE = 0.22;               // how far above the horizon the clouds have faded in

// The cloud scroll in texture units per second of `time` (enviroment_shader.fx Main_VertexShader: texcoord0 +=
// g_Timer.y * (0.015, 0.005), after the rotation). g_Timer.y is Scene +0x4c, which Scene::UpdateDetailFlagsAndTime
// S 0067f6b0 copies each frame from the logic's accumulatedTime (NLogic::System +0x7c, seconds of game time: scaled by
// the game speed, stopped while paused, logic-core.md §3.1) and BeginRendering S 004d78a0 hands to the main view and to
// the mirror (RenderReflectionPass S 00680ab0) alike. `time` is sadk_time, the presentation clock in the same seconds.
const vec2 SKY_SCROLL = vec2(0.015, 0.005);

// The cloud texture at a point of the dome's square, `grid` = position / span + 0.5: the original's 7-fold tiling, the
// skydome's rotation and its scroll (SkyRenderer::BuildGeometry S 006af490, RenderSkydome S 00683e50).
vec4 sky_clouds(vec2 grid, float time) {
	vec2 uv = vec2(7.0 * grid.x, 7.0 * (1.0 - grid.y));
	uv = vec2(uv.x * sadk_sky_rot.x - uv.y * sadk_sky_rot.y, uv.x * sadk_sky_rot.y + uv.y * sadk_sky_rot.x)
	   + time * SKY_SCROLL;
	return texture(sadk_sky_tex, uv);
}

// The main camera's eye (the apex less its 15 units) mirrored about the water plane: where a mirrored ray starts.
vec3 sky_mirrored_eye() {
	vec3 eye = sadk_sky_apex - vec3(0.0, SKY_CLOUD_HEIGHT, 0.0);
	return vec3(eye.x, 2.0 * sadk_water_level - eye.y, eye.z);
}

// A picture on a disc of angular radius `r` around the direction `axis`, seen along `d` (both normalised): its colour and alpha,
// alpha 0 outside the disc.
vec4 sky_disc_picture(sampler2D tex, vec3 axis, vec3 d, float r) {
	float c = dot(d, axis);
	if (c <= cos(r)) return vec4(0.0);
	vec3 t = normalize(cross(axis, abs(axis.y) < 0.99 ? vec3(0.0, 1.0, 0.0) : vec3(1.0, 0.0, 0.0)));
	vec3 b = cross(t, axis);
	vec2 uv = vec2(dot(d, t), dot(d, b)) / sin(r) * 0.5 + 0.5;
	return textureLod(tex, uv, 0.0);
}

// The sun's disc (the remake's own, docs/remake/renderer.md §11.3; sadk_sun_disc degrees across, 0: none) over a colour `col`
// seen along `d`: toward the light's source (sadk_light_dir is the way the light travels, in the original's axes), tinted by the
// sunlight's colour; the picture of graphics.xml's <Sun> where the world has one (sadk_celestial.x), else a drawn disc with a
// soft rim and a faint glow. The moon (graphics.xml's <Moon>, sadk_celestial.y) stands opposite the sun and shows while the sun is
// below the horizon, its disc sadk_celestial.z times the sun's.
vec3 sky_sun(vec3 col, vec3 d) {
	if (sadk_sun_disc <= 0.0) return col;
	vec3 nd = normalize(d);
	vec3 to_sun = normalize(vec3(-sadk_light_dir.x, -sadk_light_dir.y, sadk_light_dir.z));
	float r = radians(sadk_sun_disc) * 0.5;
	vec3 sun = sadk_lin(clamp(sadk_light_color * 1.3, 0.0, 1.0));
	if (sadk_celestial.y > 0.5 && sadk_celestial.z > 0.0) {
		vec4 moon = sky_disc_picture(sadk_moon_tex, -to_sun, nd, r * sadk_celestial.z);
		col = mix(col, moon.rgb, moon.a * smoothstep(0.05, -0.15, to_sun.y));
	}
	if (sadk_celestial.x > 0.5) {
		vec4 pic = sky_disc_picture(sadk_sun_tex, to_sun, nd, r);
		return mix(col, pic.rgb * sun / max(max(sun.r, sun.g), max(sun.b, 0.001)), pic.a);
	}
	float c = dot(nd, to_sun);
	float disc = smoothstep(cos(r * 1.25), cos(r), c);
	float glow = 0.25 * pow(max(c, 0.0), 800.0 / max(sadk_sun_disc, 0.5));
	return mix(col, sun, clamp(disc + glow * (1.0 - disc), 0.0, 1.0));
}

// The sky seen along a world direction `d` (Godot's axes) from the point `origin`, linear: the cloud layer at the apex's
// height, its texture fixed to the apex (the dome moves with the eye).
vec3 layered_sky_from(vec3 origin, vec3 d, float time) {
	float up = d.y;
	vec3 background = sadk_lin(sadk_sky_background);
	vec3 zenith = sadk_lin(mix(sadk_sky_background * vec3(0.72, 0.84, 1.0), sadk_sky_zenith.rgb, clamp(sadk_sky_zenith.w, 0.0, 1.0)));
	vec3 col = mix(background, zenith, sqrt(clamp(up, 0.0, 1.0)));
	col = sky_sun(col, d);
	float rise = sadk_sky_apex.y - origin.y;
	if (sadk_sky_has_tex && up > 0.0 && rise > 0.0) {
		vec2 p = origin.xz - sadk_sky_apex.xz + d.xz / max(up, 0.01) * rise;
		vec4 tx = sky_clouds(vec2(p.x, -p.y) / SKY_SPAN + 0.5, time);
		col = mix(col, tx.rgb, tx.a * smoothstep(0.0, SKY_HAZE, up));
	}
	return col;
}

// The sky seen along `d` from the main camera's eye.
vec3 layered_sky(vec3 d, float time) {
	return layered_sky_from(sadk_sky_apex - vec3(0.0, SKY_CLOUD_HEIGHT, 0.0), d, time);
}
