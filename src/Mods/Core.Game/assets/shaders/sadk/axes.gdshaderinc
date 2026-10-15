// The original's world is left-handed with y up; Godot's is right-handed: the same point has z negated
// (sadk-resurrected docs/sim/rendering.md §2.1). A D3D RotationY(h) is a Godot turn by -h.
vec3 sadk_to_d3d(vec3 p) { return vec3(p.x, p.y, -p.z); }
vec3 sadk_from_d3d(vec3 p) { return vec3(p.x, p.y, -p.z); }
