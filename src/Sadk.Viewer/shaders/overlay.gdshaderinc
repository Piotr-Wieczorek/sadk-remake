// The viewer's overlay layers: vertex colours, unlit, blended; with ON_TOP drawn through the terrain.
#ifdef ON_TOP
render_mode unshaded, blend_mix, depth_draw_never, cull_disabled, shadows_disabled, depth_test_disabled;
#else
render_mode unshaded, blend_mix, depth_draw_never, cull_disabled, shadows_disabled;
#endif
void fragment() { ALBEDO = COLOR.rgb; ALPHA = COLOR.a * 0.75; }
