// The terrain's light: D = lightColor * saturate(N . L) * shadow + ambient, in gamma space (terrain_shader.fx).
void light() {
	float ndl = clamp(dot(NORMAL, LIGHT), 0.0, 1.0);
	DIFFUSE_LIGHT = sadk_lin(sadk_light_color * ndl * sadk_shadow_factor(ATTENUATION) + sadk_ambient);
}
