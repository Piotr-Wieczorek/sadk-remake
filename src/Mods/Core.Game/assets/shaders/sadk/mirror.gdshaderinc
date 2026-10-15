// The planar mirror (docs/remake/renderer.md §8.3). The mirror camera's cull mask holds a marker layer that no other
// camera has (RenderLayers.MirrorMarker, bit 19); a shader tells the mirror pass by it and draws only what is above the
// water there (the original's user clip plane 0).
#include "vfs://shaders/sadk/globals.gdshaderinc"
const uint SADK_MIRROR_MARKER = 1u << 19u;
// `layers`: CAMERA_VISIBLE_LAYERS
bool sadk_is_mirror_pass(uint layers) { return (layers & SADK_MIRROR_MARKER) != 0u; }
// The mirror picture's texture coordinate of a world point, before any offset; `clip` receives the projected
// position (its w is the depth the 1 / depth offsets divide by).
vec2 sadk_mirror_uv(vec3 world, out vec4 clip) {
	clip = sadk_mirror_vp * vec4(world, 1.0);
	return vec2(0.5 * clip.x + 0.5 * clip.w, -0.5 * clip.y + 0.5 * clip.w) / clip.w;
}
