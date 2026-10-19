// Alpha blending as the original blends: srcAlpha, 1 - srcAlpha on the framebuffer's 8-bit display values (Direct3D 9
// blends what it stores, sRGB-encoded colour; STATES_..._ABLEND in shared.inc). The Compatibility renderer shows its 3D
// picture as stored (linear values, unencoded, so darker), so Godot's blend_mix there blends the shown values as the
// original does. Forward+ blends linear light in a float buffer and encodes it for the screen: where alpha lies between
// 0 and 1 a dark layer over bright ground shows much more of the ground than in the original (a building plot's border
// strips, alpha about 0.45, and the cracks between its stones). For Forward+ this file
// blends the layer itself: it reads what lies below from the screen texture (Godot's copy of the opaque picture), takes
// the original's result
//     T = decode(a * encode(src) + (1 - a) * encode(dst))
// and hands Godot a premultiplied colour S and an alpha A with S + (1 - A) * dst = T for that dst, A chosen so that S stays
// non-negative and the result follows the original to first order where a blended ground layer drawn earlier (a terrain
// transition, a street) changed the pixel after the copy. Godot's own fog is off in that mode: the source colour comes
// with the fog already mixed in, as Godot would mix it.
// A shader that includes this file:
//   - fragment(): v_blend_dst = sadk_blend_dst(SCREEN_UV); ALBEDO = sadk_blend_albedo(texture colour, linear);
//     ALPHA = the layer's alpha; FOG as usual (ignored in the Forward+ mode)
//   - light(): vec4 o = sadk_blend_light(light (linear), texture colour (linear), alpha, fog, v_blend_dst);
//     DIFFUSE_LIGHT = o.rgb; ALPHA = o.a
// and hands the texture colour, alpha and fog from fragment() to light() through varyings.
varying vec3 v_blend_dst;

// sRGB encoding and decoding, as Godot's output transform applies them (linear_to_srgb / srgb_to_linear)
vec3 sadk_srgb_encode(vec3 c) {
	c = clamp(c, vec3(0.0), vec3(1.0));
	return mix(1.055 * pow(c, vec3(1.0 / 2.4)) - 0.055, 12.92 * c, lessThan(c, vec3(0.0031308)));
}
vec3 sadk_srgb_decode(vec3 c) {
	return mix(pow((c + 0.055) / 1.055, vec3(2.4)), c / 12.92, lessThan(c, vec3(0.04045)));
}

#if CURRENT_RENDERER == RENDERER_COMPATIBILITY
render_mode blend_mix;

vec3 sadk_blend_dst(vec2 screen_uv) { return vec3(0.0); }
vec3 sadk_blend_albedo(vec3 tex_lin) { return tex_lin; }
vec4 sadk_blend_light(vec3 light_lin, vec3 tex_lin, float alpha, vec4 fog, vec3 dst) { return vec4(light_lin, alpha); }
#else
render_mode blend_premul_alpha, fog_disabled;
uniform sampler2D sadk_blend_screen : hint_screen_texture, filter_nearest, repeat_disable;

vec3 sadk_blend_dst(vec2 screen_uv) { return max(texture(sadk_blend_screen, screen_uv).rgb, vec3(0.0)); }
vec3 sadk_blend_albedo(vec3 tex_lin) { return vec3(1.0); }
vec4 sadk_blend_light(vec3 light_lin, vec3 tex_lin, float alpha, vec4 fog, vec3 dst) {
	// the source pixel as Godot would draw it: albedo x light, then the fog mixed in
	vec3 src = mix(tex_lin * light_lin, fog.rgb, fog.a);
	vec3 b = sadk_srgb_encode(dst);
	vec3 g = alpha * sadk_srgb_encode(src) + (1.0 - alpha) * b;
	vec3 t = sadk_srgb_decode(g);
	// 1 - A: the weight of what lies below, its rate of change dT / dDst = (1 - a) (g / b)^1.2 (2.2 power law), the
	// smallest over the channels; never so large that S = T - (1 - A) dst turns negative
	vec3 bb = max(b, vec3(1e-4));
	vec3 r = (1.0 - alpha) * pow(g / bb, vec3(1.2));
	float k = clamp(min(r.r, min(r.g, r.b)), 0.0, 1.0);
	vec3 q = t / max(dst, vec3(1e-6));
	k = min(k, min(q.r, min(q.g, q.b)));
	return vec4(max(t - k * dst, vec3(0.0)), 1.0 - k);
}
#endif
