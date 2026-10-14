// The original's sky (rendering.md §3.13, SkyRenderer::BuildGeometry S 006af490, BeginSkydomePass S 006af260): a
// dome y = -(x^2 + z^2) / 5010 over a 633-unit square whose apex sits 15 units above the main camera's eye, found per
// pixel by intersecting the view ray with it; outside the square the background colour, which cuts the water's
// reflection off at a hard edge. sky.gdshader is the remake's own sky.
shader_type sky;
#include "res://shaders/sky_layer.gdshaderinc"
global uniform vec3 sadk_sky_apex;   // the main camera's eye + (0, 15, 0)
const float OUTER = 5010.0;

vec3 dome_sky(vec3 pos, vec3 d, float time) {
	vec3 o = pos - sadk_sky_apex;                            // dome space: y = -(x^2 + z^2) / outer
	float a = (d.x * d.x + d.z * d.z) / OUTER;
	float b = d.y + 2.0 * (o.x * d.x + o.z * d.z) / OUTER;
	float c = o.y + (o.x * o.x + o.z * o.z) / OUTER;
	float t = -1.0;
	if (abs(a) < 1e-9) { if (abs(b) > 1e-9) t = -c / b; }
	else {
		float disc = b * b - 4.0 * a * c;
		if (disc >= 0.0) {
			float s = sqrt(disc), t0 = (-b - s) / (2.0 * a), t1 = (-b + s) / (2.0 * a);
			t = min(t0, t1) > 0.0 ? min(t0, t1) : max(t0, t1);
		}
	}
	vec3 col = sadk_sky_background;
	if (sadk_sky_has_tex && t > 0.0) {
		vec3 p = o + t * d;
		vec2 g = vec2(p.x, -p.z) / SKY_SPAN + 0.5;
		if (all(greaterThanEqual(g, vec2(0.0))) && all(lessThanEqual(g, vec2(1.0)))) {
			vec4 tx = sky_clouds(g, time);
			col = mix(sadk_sky_background, tx.rgb, tx.a);
		}
	}
	return col;
}

void sky() {
	// the eye of the camera being drawn (the reflection camera's for the mirror), so Godot re-renders this sky's
	// radiance whenever a camera moves
	COLOR = dome_sky(POSITION, EYEDIR, sadk_time);
}
