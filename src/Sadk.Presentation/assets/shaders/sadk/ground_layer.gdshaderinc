// A ground layer (docs/remake/renderer.md §8.2): drawn by the original before the buildings, map objects and characters
// and without z write, so what is drawn later covers it (sadk/ground_cover.gdshaderinc). Godot draws it in the
// transparent pass, after the opaque objects; it skips the pixels a covering surface marked in the stencil buffer.
// Include it in a transparent (blended) shader only: Godot reads the stencil only there.
stencil_mode read, compare_not_equal, 1;

// The pull toward the eye of the ground layers that lie on the remake's terrain (streets/street.gdshader, the sea routes,
// buildings/decal.gdshader): the clip position of v with its view-space position moved bias units toward the camera; a bias
// of 0 leaves it in place.
vec4 sadk_pulled_position(mat4 modelview, mat4 projection, vec3 v, float bias) {
	vec4 view = modelview * vec4(v, 1.0);
	float d = length(view.xyz);
	if (bias > 0.0 && d > bias) view.xyz *= (d - bias) / d;
	return projection * view;
}
