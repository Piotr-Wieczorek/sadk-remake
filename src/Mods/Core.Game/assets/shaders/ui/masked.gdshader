shader_type canvas_item;
// A layout picture drawn through a mask texture (sadk-resurrected docs/sim/ingame-ui.md §3.1.6: <shape mask="…" maskUV0="…"
// maskUV1="…">): the picture's colour times the item's colour, its alpha times the mask's alpha, the mask read between
// maskUV0 and maskUV1 over the widget. The minimap's pictures (hud-panels.md §3.7) and the selection picture's
// background use it; src_rect is the part of the picture shown (the minimap's source rectangle, 0..1). The mask is
// placed by the item's own rectangle (rect_size, its size in pixels), so an atlas picture masks as a whole picture does.

uniform sampler2D mask_tex : filter_linear, repeat_disable;
uniform vec4 mask_uv = vec4(0.0, 0.0, 1.0, 1.0);
uniform vec4 src_rect = vec4(0.0, 0.0, 1.0, 1.0);
uniform vec2 rect_size = vec2(1.0, 1.0);

varying vec2 local_uv;
// the item's colour (modulate and vertex colour): in fragment() COLOR already holds it times the texture at UV, so the picture
// is read here once, at the source rectangle, and multiplied by the item's colour alone (reading TEXTURE again and multiplying
// by COLOR squared every channel: a render's 23 of 255 showed as 2, the selection picture's buildings nearly black)
varying vec4 item_color;

void vertex() {
	local_uv = VERTEX / rect_size;
	item_color = COLOR;
}

void fragment() {
	vec2 uv = src_rect.xy + UV * src_rect.zw;
	vec4 c = texture(TEXTURE, uv) * item_color;
	c.a *= texture(mask_tex, mix(mask_uv.xy, mask_uv.zw, local_uv)).a;
	COLOR = c;
}
