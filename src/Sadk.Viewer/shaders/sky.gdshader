// The sky. Default: the map's skydome texture as an endless cloud layer above the camera, so it reaches the horizon,
// where it fades into a haze of the map's background colour over a horizon-to-zenith gradient (the remake's own
// design; the sky is presentation only). With original_sky: the original's sky plane (rendering.md §3.13,
// SkyRenderer::BuildGeometry S 006af490, BeginSkydomePass S 006af260), a dome y = -(x^2 + z^2) / 5010 over a 633-unit
// square whose apex sits 15 units above the main camera's eye, found per pixel by intersecting the view ray with it;
// outside the square the background colour, which cuts the water's reflection off at a hard edge.
shader_type sky;
uniform sampler2D sky_tex : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool has_tex = false;
uniform vec3 background : source_color;
uniform vec2 rot = vec2(1.0, 0.0);   // cos, sin of the skydome's rotation
uniform vec3 apex;                   // the main camera's eye + (0, 15, 0)
uniform float span = 632.8;
uniform float outer = 5010.0;
uniform bool original_sky = false;
uniform float cloud_height = 15.0;   // the layer's height above the eye, as the original dome's apex
uniform float haze = 0.22;           // how far above the horizon the clouds have faded in

vec4 clouds(vec2 grid, float time) { // grid = position / span: the original's 7-fold tiling and scroll
	vec2 uv = vec2(7.0 * grid.x, 7.0 * (1.0 - grid.y));
	uv = vec2(uv.x * rot.x - uv.y * rot.y, uv.x * rot.y + uv.y * rot.x) + vec2(time * 0.015, time * 0.005);
	return texture(sky_tex, uv);
}

vec3 layered_sky(vec3 d, float time) {
	float up = d.y;
	vec3 zenith = background * vec3(0.72, 0.84, 1.0);
	vec3 col = mix(background, zenith, sqrt(clamp(up, 0.0, 1.0)));
	if (has_tex && up > 0.0) {
		vec2 p = d.xz / max(up, 0.01) * cloud_height;      // where the ray meets the layer, relative to the eye
		vec4 tx = clouds(vec2(p.x, -p.y) / span + 0.5, time);
		col = mix(col, tx.rgb, tx.a * smoothstep(0.0, haze, up));
	}
	return col;
}

vec3 dome_sky(vec3 pos, vec3 d, float time) {
	vec3 o = pos - apex;                            // dome space: y = -(x^2 + z^2) / outer
	float a = (d.x * d.x + d.z * d.z) / outer;
	float b = d.y + 2.0 * (o.x * d.x + o.z * d.z) / outer;
	float c = o.y + (o.x * o.x + o.z * o.z) / outer;
	float t = -1.0;
	if (abs(a) < 1e-9) { if (abs(b) > 1e-9) t = -c / b; }
	else {
		float disc = b * b - 4.0 * a * c;
		if (disc >= 0.0) {
			float s = sqrt(disc), t0 = (-b - s) / (2.0 * a), t1 = (-b + s) / (2.0 * a);
			t = min(t0, t1) > 0.0 ? min(t0, t1) : max(t0, t1);
		}
	}
	vec3 col = background;
	if (has_tex && t > 0.0) {
		vec3 p = o + t * d;
		vec2 g = vec2(p.x, -p.z) / span + 0.5;
		if (all(greaterThanEqual(g, vec2(0.0))) && all(lessThanEqual(g, vec2(1.0)))) {
			vec4 tx = clouds(g, time);
			col = mix(background, tx.rgb, tx.a);
		}
	}
	return col;
}

void sky() {
	COLOR = original_sky ? dome_sky(POSITION, EYEDIR, TIME) : layered_sky(EYEDIR, TIME);
}
