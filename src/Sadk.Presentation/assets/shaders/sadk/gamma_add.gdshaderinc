// Additive blending as the original adds: srcAlpha, one on the framebuffer's 8-bit display values (blend mode 2 of a map
// object: MapObjLayer::RenderEntries S 0068d360 and RenderClippedEntries S 0068d610 set SetAlphaBlend(true, additive)
// without the alpha test; Direct3D 9 adds to what it stores, sRGB-encoded colour, clamped at white). The Compatibility
// renderer shows its 3D picture as stored, so Godot's blend_add there adds the shown values as the original does. Forward+
// adds linear light in a float buffer: a faint layer (the highland and lava fog sheets add 0.015 to 0.1 of the display
// range) then brightens mid-tone ground four to five times less than in the original, and the fog all but vanishes. For
// Forward+ this file adds the layer itself, as gamma_blend.gdshaderinc blends: it reads what lies below from the screen
// texture (Godot's copy of the opaque picture), takes the original's result
//     T = decode(min(encode(dst) + a * encode(src), 1))
// and hands Godot the premultiplied difference S = T - dst with alpha 0, so S + dst = T for that dst; where a blended layer
// drawn after the copy changed the pixel, S is added onto it as Godot's own addition would add.
// A shader that includes this file (the additive pass of the map objects, objects/pass_add.gdshaderinc):
//   - fragment(): v_add_dst = sadk_add_dst(SCREEN_UV); ALBEDO = sadk_add_albedo(texture colour, linear);
//     EMISSION = sadk_add_emission(unlit colour, linear); ALPHA = the layer's alpha
//   - light(): vec4 o = sadk_add_light(light (linear), texture colour (linear), unlit colour (linear), alpha, v_add_dst);
//     DIFFUSE_LIGHT = o.rgb; ALPHA = o.a
// and hands the colours and the alpha from fragment() to light() through varyings. It draws without Godot's fog in both
// modes (the original's additive objects have none).
#include "vfs://shaders/sadk/srgb.gdshaderinc"
varying vec3 v_add_dst;

#if CURRENT_RENDERER == RENDERER_COMPATIBILITY
render_mode blend_add, fog_disabled;

vec3 sadk_add_dst(vec2 screen_uv) { return vec3(0.0); }
vec3 sadk_add_albedo(vec3 tex_lin) { return tex_lin; }
vec3 sadk_add_emission(vec3 unlit_lin) { return unlit_lin; }
vec4 sadk_add_light(vec3 light_lin, vec3 tex_lin, vec3 unlit_lin, float alpha, vec3 dst) { return vec4(light_lin, alpha); }
#else
render_mode blend_premul_alpha, fog_disabled;
uniform sampler2D sadk_add_screen : hint_screen_texture, filter_nearest, repeat_disable;

vec3 sadk_add_dst(vec2 screen_uv) { return max(texture(sadk_add_screen, screen_uv).rgb, vec3(0.0)); }
vec3 sadk_add_albedo(vec3 tex_lin) { return vec3(1.0); }
vec3 sadk_add_emission(vec3 unlit_lin) { return vec3(0.0); }
vec4 sadk_add_light(vec3 light_lin, vec3 tex_lin, vec3 unlit_lin, float alpha, vec3 dst) {
	// the source pixel as Godot would draw it: albedo x light plus the unlit part
	vec3 src = tex_lin * light_lin + unlit_lin;
	vec3 t = sadk_srgb_decode(min(sadk_srgb_encode(dst) + alpha * sadk_srgb_encode(src), vec3(1.0)));
	return vec4(max(t - dst, vec3(0.0)), 0.0);
}
#endif
