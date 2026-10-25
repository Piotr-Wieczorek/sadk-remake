// A tangent-space normal from one sample of a normal map, for shaders that read z themselves rather than through
// Godot's NORMAL_MAP (assets.md §6.2). Maps converted to BC5 hold x and y only (for a map read here the converter writes
// BC5 only when the original's stored z is the rebuilt z): they sample as (x, y, 0, 1), so a blue of exactly 0 (never a
// valid z of a tangent normal) marks them and z is rebuilt as sqrt(1 - x * x - y * y). Maps with a stored z (DXT and
// the A8R8G8B8 ones) are read as they are.
vec3 sadk_unpack_normal(vec4 s) {
	vec3 n = s.rgb * 2.0 - 1.0;
	if (s.b == 0.0) n.z = sqrt(max(0.0, 1.0 - dot(n.xy, n.xy)));
	return n;
}
