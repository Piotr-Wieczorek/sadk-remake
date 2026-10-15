// sadk_reflect() from the planar mirror picture (sadk/reflection.gdshaderinc; the original's g_MirrorTex and
// tex2Dproj, sadk-resurrected docs/sim/rendering.md §3.5): the picture at the point's projected position plus the
// offset over its depth. The original's picture covers the screen, so its offset is a fraction of the screen; the
// remake's is taller by its guard band (MirrorView.GuardBand), which sadk_mirror_offset_scale takes out. Nothing is
// found while the picture is not drawn (sadk_mirror_enabled false).
#include "reflection.gdshaderinc"
#include "mirror.gdshaderinc"

vec4 sadk_reflect(SadkView view, vec3 world, vec3 normal, vec2 offset) {
	if (!sadk_mirror_enabled) return vec4(0.0);
	vec4 clip;
	vec2 uv = sadk_mirror_uv(world, clip) + offset * sadk_mirror_offset_scale / max(clip.w, sadk_mirror_min_depth);
	// the picture is the mirror view's sRGB output, as the original's formulas want it
	return vec4(texture(sadk_mirror_tex, uv).rgb, 1.0);
}
