shader_type canvas_item;
// An unavailable button of the radial action menu (core.game's ActionPanelView): its icon with a colour added, so it reads
// as greyed out exactly where it is drawn. The original lays the round button's mapping_marked picture over the icon instead
// (ActionButton::SetAvailability S 00623470); the remake tints the icon itself (the maintainer's decision, 2026-10-28). A mod
// changes the look by replacing this file or its default tint.

uniform vec4 tint : source_color = vec4(0.3, 0.3, 0.3, 1.0);

void fragment() {
	// COLOR holds the icon's texel times the item's colour; the tint is added, its alpha scaling it
	COLOR.rgb = clamp(COLOR.rgb + tint.rgb * tint.a, 0.0, 1.0);
}
