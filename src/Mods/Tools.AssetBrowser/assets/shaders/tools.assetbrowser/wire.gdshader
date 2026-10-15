// The asset browser's wireframe over a shaded model (LodCompareView): the triangle edges as lines in black, pulled a
// little towards the camera so they show on the surface they lie on and hide behind what is in front of it.
shader_type spatial;
render_mode unshaded, cull_disabled, fog_disabled, shadows_disabled;
uniform vec4 color : source_color = vec4(0.0, 0.0, 0.0, 1.0);

void vertex() {
	POSITION = PROJECTION_MATRIX * MODELVIEW_MATRIX * vec4(VERTEX, 1.0);
	// Godot draws with reversed depth (near is 1) on every renderer
	POSITION.z += 0.002 * POSITION.w;
}

void fragment() {
	ALBEDO = color.rgb;
}
