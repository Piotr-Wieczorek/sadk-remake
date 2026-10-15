// The original's fog (sadk-resurrected docs/sim/rendering.md §3.13): linear on view depth between the map's fog start
// and end, the environment's values blended at the camera's focus (EnvironmentLayer), without the remake's scaling
// with the zoom (docs/remake/renderer.md §11.1). The scaled fog of the map itself is Godot's; these globals are for
// what keeps the original's distances at any zoom.
global uniform float sadk_fog_start;
global uniform float sadk_fog_end;

// 0 before the map's fog start, rising linearly to 1 at its end; 0 without fog (end not beyond start).
float sadk_original_fog(float depth) {
	return sadk_fog_end > sadk_fog_start ? clamp((depth - sadk_fog_start) / (sadk_fog_end - sadk_fog_start), 0.0, 1.0) : 0.0;
}
