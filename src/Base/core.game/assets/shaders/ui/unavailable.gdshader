shader_type canvas_item;
// An unavailable button of the radial action menu (core.game's ActionPanelView): its icon greyed out, so it reads as
// unavailable exactly where it is drawn. The original lays the round button's mapping_marked picture over the icon instead
// (ActionButton::SetAvailability S 00623470); the remake greys the icon itself (the maintainer's decision, 2026-10-28). A
// mod changes the look by replacing this file or its defaults.

// how far the icon's colours go to their grey (0: kept, 1: grey)
uniform float desaturation : hint_range(0.0, 1.0) = 0.85;
// the colour the greyed icon is multiplied by: below white darkens it
uniform vec4 shade : source_color = vec4(0.5, 0.5, 0.5, 1.0);

void fragment() {
	// COLOR holds the icon's texel times the item's colour
	float grey = dot(COLOR.rgb, vec3(0.299, 0.587, 0.114));
	COLOR.rgb = mix(COLOR.rgb, vec3(grey), desaturation) * shade.rgb;
}
