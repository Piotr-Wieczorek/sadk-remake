// The original's Garamond look on a vector font drawn with multichannel signed distance fields (Sadk.Presentation.Ui.UiFonts,
// docs/remake/godot-capabilities.md §3). The original's glyphs (game/language/<lang>/fonts/*_Garamond_00.png) are
// embossed: a body colour; inside the edge a band lit where it faces the upper left (yellowish) and warm gold where it
// faces away; at the edge itself a rim, orange on the lit side and deep brown on the shaded side; then a dark brown
// outline and a soft shadow down and to the right. The two steps of the edge (warm gold, then deep brown toward the
// outline) are the band and the rim. Godot computes a glyph's coverage from the distance field before this
// shader's fragment() runs (servers/rendering/renderer_rd/shaders/canvas.glsl, the MSDF branch ahead of the user code;
// the same in drivers/gles3/shaders/canvas.glsl), and leaves TEXTURE and UV pointing at the distance field, so the
// distance is read again here and shaped: the stroke made heavier by `weight_px`, the outline drawn inside the glyph's
// quad (whose distance field reaches px_range / 2 texels beyond the edge), the emboss from the direction of the distance
// gradient.
//
// Godot draws each glyph up to three times with one material: its shadow (in the theme's font_shadow_color), its outline
// (font_outline_color, left at size 0: the outline is drawn here) and its body (font_color). The theme gives the body a
// light font colour and the shadow a dark one; that tells the passes apart (a font colour also tints the body, so a
// button's hover colour brightens it).
shader_type canvas_item;

// off: the text is drawn as Godot drew it (the original's bitmap fonts carry their look in their glyphs)
uniform bool enabled = true;
// the font's msdf_pixel_range (the vector font loader's, GodotLoaders.VectorMsdfPixelRange)
uniform float px_range = 16.0;
uniform vec4 body_color : source_color = vec4(0.643, 0.333, 0.0, 1.0);
uniform vec4 highlight_color : source_color = vec4(1.0, 1.0, 0.745, 1.0);
uniform vec4 shade_color : source_color = vec4(0.761, 0.557, 0.247, 1.0);
// the rim at the glyph's edge: where it faces the light, and where it faces away
uniform vec4 rim_color : source_color = vec4(0.643, 0.333, 0.0, 1.0);
uniform vec4 edge_color : source_color = vec4(0.408, 0.212, 0.0, 1.0);
uniform vec4 outline_color : source_color = vec4(0.216, 0.11, 0.0, 0.85);
// how much heavier the stroke is drawn, in screen pixels
uniform float weight_px = 0.0;
uniform float outline_px = 1.0;
// the rim's width, and how far the lit or shaded band reaches beyond it, in screen pixels
uniform float rim_px = 0.8;
uniform float bevel_px = 1.6;
// how soft the shadow's edge is, in screen pixels
uniform float shadow_soft_px = 1.5;
// where the light comes from, in the glyph's texture space (y down): the original's upper left
uniform vec2 light_dir = vec2(-0.6, -0.8);

varying vec4 tint;

void vertex() {
	tint = COLOR;
}

float msdf_median(vec3 c) {
	return max(min(c.r, c.g), min(max(c.r, c.g), c.b));
}

void fragment() {
	if (enabled) {
		vec4 s = texture(TEXTURE, UV);
		vec2 msdf_size = vec2(textureSize(TEXTURE, 0));
		vec2 dest_size = vec2(1.0) / fwidth(UV);
		// screen pixels per unit of distance, as Godot computes it
		float px_size = max(0.5 * dot(vec2(px_range) / msdf_size, dest_size), 1.0);
		float m = msdf_median(s.rgb);
		// signed distances in screen pixels, positive inside: the median is exact near the edge, the true distance
		// field in alpha beyond it (as Godot's outline uses min of both)
		float sd = (m - 0.5) * px_size + weight_px;
		float sd_out = (min(m, s.a) - 0.5) * px_size + weight_px;
		bool body_pass = dot(tint.rgb, vec3(1.0 / 3.0)) > 0.5;
		if (body_pass) {
			float fill = clamp(sd + 0.5, 0.0, 1.0);
			float covered = clamp(sd_out + outline_px + 0.5, 0.0, 1.0);
			// the outward normal from the distance gradient in texture space (y down on every renderer)
			vec2 t = TEXTURE_PIXEL_SIZE;
			vec2 g = vec2(msdf_median(texture(TEXTURE, UV + vec2(t.x, 0.0)).rgb) - msdf_median(texture(TEXTURE, UV - vec2(t.x, 0.0)).rgb),
			              msdf_median(texture(TEXTURE, UV + vec2(0.0, t.y)).rgb) - msdf_median(texture(TEXTURE, UV - vec2(0.0, t.y)).rgb));
			float facing = dot(g, g) > 1e-8 ? dot(normalize(-g), normalize(light_dir)) : 0.0;
			// the band inside the rim, then the rim itself
			float band = 1.0 - clamp((sd - rim_px) / max(bevel_px, 1e-3), 0.0, 1.0);
			vec3 inner = facing > 0.0 ? mix(body_color.rgb, highlight_color.rgb, facing * band)
			                          : mix(body_color.rgb, shade_color.rgb, -facing * band);
			float ring = 1.0 - clamp(sd - rim_px + 0.5, 0.0, 1.0);
			vec3 rim = mix(edge_color.rgb, rim_color.rgb, smoothstep(-0.6, 0.6, facing));
			vec3 lit = mix(inner, rim, ring);
			vec3 rgb = mix(outline_color.rgb, lit * tint.rgb, fill);
			float a = covered * mix(outline_color.a, body_color.a, fill);
			COLOR = vec4(rgb, a * tint.a);
		} else {
			float soft = max(shadow_soft_px, 1e-3);
			COLOR = vec4(tint.rgb, tint.a * clamp((sd_out + outline_px) / soft + 0.5, 0.0, 1.0));
		}
	}
}
