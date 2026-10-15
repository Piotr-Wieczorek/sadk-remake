// The flag wave of flag_shader.fx (sadk-resurrected docs/sim/rendering.md §3.11); harborflag_shader.fx computes the
// strength and never applies it. `p` in the original's model axes, tx and tz the instance's position in the
// original's axes, t the clock (sadk_time).
vec3 sadk_flag_wave(vec3 p, float tx, float tz, float t) {
	float s = 0.33 * clamp(-0.02 + dot(p.xz, p.xz), 0.0, 1.0);
	float c = 0.5 + 0.5 * cos((tx + tz + p.x + p.y + t) * 4.0);
	p.z += s * c;
	p.x += s * (1.0 - c);
	return p;
}
