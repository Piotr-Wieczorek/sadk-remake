// The pull toward the eye of a layer drawn on the remake's terrain without z write: the ground layers that lie on it
// (streets/street.gdshader, the sea routes) and the terrain's blend passes (terrain/common.gdshaderinc). The clip
// position of v with its view-space position moved bias units toward the camera; a bias of 0 leaves it in place.
vec4 sadk_pulled_position(mat4 modelview, mat4 projection, vec3 v, float bias) {
	vec4 view = modelview * vec4(v, 1.0);
	float d = length(view.xyz);
	if (bias > 0.0 && d > bias) view.xyz *= (d - bias) / d;
	return projection * view;
}
