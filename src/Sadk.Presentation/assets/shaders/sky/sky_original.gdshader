// The original's sky (sadk-resurrected docs/sim/rendering.md §3.13, SkyRenderer::BuildGeometry S 006af490,
// BeginSkydomePass S 006af260): a dome y = -(x^2 + z^2) / 5010 over a 633-unit square whose apex sits 15 units above
// the main camera's eye (sadk_sky_apex), found per pixel by intersecting the view ray with it; outside the square the
// background colour, which cuts the water's reflection off at a hard edge. It reads POSITION (the eye of the camera
// being drawn, the mirror camera's for the mirror), so Godot re-renders its radiance as the camera moves; the
// environment gives it the real-time mode. The dome is fogged as the original's (RenderSkydome S 00683e50 with the
// scene's fog flag, which its constructor sets, S 0067ff07): linear on the view depth of the point the ray meets.
shader_type sky;
#include "layer.gdshaderinc"
#include "../sadk/fog.gdshaderinc"
const float OUTER = 5010.0;
// The mirror view's copy (EnvironmentRig): its camera looks along the main camera's forward mirrored about the water.
uniform bool mirror_view;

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
	vec3 background = sadk_lin(sadk_sky_background);
	vec3 col = background;
	if (sadk_sky_has_tex && t > 0.0) {
		vec3 p = o + t * d;
		vec2 g = vec2(p.x, -p.z) / SKY_SPAN + 0.5;
		if (all(greaterThanEqual(g, vec2(0.0))) && all(lessThanEqual(g, vec2(1.0)))) {
			vec4 tx = sky_clouds(g, time);
			col = mix(background, tx.rgb, tx.a);
		}
		vec3 forward = mirror_view ? sadk_view_forward * vec3(1.0, -1.0, 1.0) : sadk_view_forward;
		float fog = mirror_view && !sadk_mirror_fog ? 0.0 : sadk_fog_amount(t * dot(d, forward), t);
		col = mix(col, sadk_fog_color(), fog);
	}
	return col;
}

void sky() {
	COLOR = dome_sky(POSITION, EYEDIR, sadk_time);
}
