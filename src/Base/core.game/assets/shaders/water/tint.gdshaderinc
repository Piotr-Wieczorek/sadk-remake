// The water's own colour of a map and its zones (the remake's own, docs/remake/renderer.md §11.3; map-editor.md §3.3): baked on
// the CPU over the map (MapExtras.WaterTint, set by the environment layer): red, green, blue premultiplied by the strength, the
// strength in alpha, so the filter blends a zone's edge right. It moves the water look's colour toward its own by the strength,
// keeping the waves' contrast (the look's wave colour moves with it). Included by water/common.gdshaderinc after its uniforms,
// and by terrain/types/underwater.gdshaderinc for the ground under the water, whose tint (the water preset's shallow and deep
// colours) is most of what the water looks like from above: the surface is mostly clear there.
#ifndef SADK_WATER_TINT
#define SADK_WATER_TINT
global uniform sampler2D sadk_water_tint : filter_linear, repeat_disable;
global uniform vec4 sadk_water_tint_map;      // u = x * .x + .y, v = z * .z + .w (original axes)
global uniform bool sadk_water_tint_on;

// `c`: the look's colour at a point `p` of the original's axes; `own`: the look's water colour the tint moves away from
vec3 water_tinted(vec3 c, vec3 own, vec3 p) {
	if (!sadk_water_tint_on) return c;
	vec4 t = texture(sadk_water_tint, vec2(p.x * sadk_water_tint_map.x + sadk_water_tint_map.y, p.z * sadk_water_tint_map.z + sadk_water_tint_map.w));
	return clamp(c + t.rgb - t.a * own, 0.0, 1.0);
}
#endif
