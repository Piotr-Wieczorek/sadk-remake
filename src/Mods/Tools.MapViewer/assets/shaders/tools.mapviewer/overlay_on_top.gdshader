// The map viewer's overlay layers drawn through the terrain ("on top"): as overlay.gdshader without the depth test.
shader_type spatial;
render_mode unshaded, blend_mix, depth_draw_never, cull_disabled, shadows_disabled, fog_disabled, depth_test_disabled;
void fragment() { ALBEDO = COLOR.rgb; ALPHA = COLOR.a * 0.75; }
