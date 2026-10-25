// The map viewer's overlay layers: vertex colours, unlit, blended over the terrain (hidden behind hills).
shader_type spatial;
render_mode unshaded, blend_mix, depth_draw_never, cull_disabled, shadows_disabled, fog_disabled;
void fragment() { ALBEDO = COLOR.rgb; ALPHA = COLOR.a * 0.75; }
