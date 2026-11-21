// A surface the original never draws (sadk-resurrected docs/sim/lobby-rendering.md §3.1: a material without a pass in any
// of the views, or whose technique file is missing): its vertices fold onto one point.
shader_type spatial;
render_mode unshaded, fog_disabled;

void vertex() {
	VERTEX = vec3(0.0);
}

void fragment() {
	ALBEDO = vec3(0.0);
}
