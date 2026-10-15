// Pattern type 3: the diffuse light plus NMap.a * k * pow(saturate(dot(R, V)), power) with R = normalize(2 D N - L)
// (D, a colour, used as a vector, as written) and k = specularIntensity (the material's specular is 1).
uniform vec2 spec;                   // specularIntensity, specularPower

void light() {
	float ndl = clamp(dot(NORMAL, LIGHT), 0.0, 1.0);
	vec3 D = sadk_light_color * ndl * sadk_shadow_factor(ATTENUATION) + sadk_ambient;
	DIFFUSE_LIGHT = sadk_lin(D);
	vec3 R = normalize(2.0 * D * NORMAL - LIGHT);
	float S = pow(clamp(dot(R, VIEW), 0.0, 1.0), max(spec.y, 1.0));
	SPECULAR_LIGHT = sadk_lin(vec3(spec_mask * spec.x * S));
}
