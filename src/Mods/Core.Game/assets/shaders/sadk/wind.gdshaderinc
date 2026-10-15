// The tree wind of tree_shader.fx, tree_shader2.fx, tree_shader_winter.fx and tree_shader_willow.fx
// (sadk-resurrected docs/sim/rendering.md §3.11): a vertex sways by its squared distance from the model's origin,
// waveSpeed 0.35 pi, waveStrength 0.003 (tree_shader_willow.fx: 0.3 times that). `p` is in the original's model axes
// (Godot's with z negated), tx and tz the instance's position in the original's axes, sy its y scale, t the clock
// (sadk_time).
const float SADK_TREE_WAVE = 0.003;
const float SADK_WILLOW_WAVE = 0.003 * 0.3;

vec3 sadk_tree_wind(vec3 p, float strength, float tx, float tz, float sy, float t) {
	float s = clamp((dot(p, p) + 1.0) * strength, 0.0, 1.0) * sy;
	p.x += s * sin(0.35 * PI * tx + t);
	p.z += s * cos(0.35 * PI * tz + t);
	return p;
}

// tree_shader_willow.fx: the hanging branches (texture v below -0.5, below 8 units) ripple along z
vec3 sadk_willow_branches(vec3 p, vec2 uv, float t) {
	if (uv.y < -0.5 && p.y < 8.0) p.z += 0.12 * sin(p.z * 8.0 + t * 2.6);
	return p;
}
