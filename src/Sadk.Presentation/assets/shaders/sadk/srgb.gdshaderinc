// sRGB encoding and decoding, as Godot's output transform applies them (linear_to_srgb / srgb_to_linear): the framebuffer's
// display values that the original's Direct3D 9 blends (gamma_blend.gdshaderinc, gamma_add.gdshaderinc).
vec3 sadk_srgb_encode(vec3 c) {
	c = clamp(c, vec3(0.0), vec3(1.0));
	return mix(1.055 * pow(c, vec3(1.0 / 2.4)) - 0.055, 12.92 * c, lessThan(c, vec3(0.0031308)));
}
vec3 sadk_srgb_decode(vec3 c) {
	return mix(pow((c + 0.055) / 1.055, vec3(2.4)), c / 12.92, lessThan(c, vec3(0.04045)));
}
