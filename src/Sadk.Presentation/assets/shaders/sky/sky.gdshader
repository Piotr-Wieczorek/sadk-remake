// The remake's sky (the default): the map's skydome as an endless cloud layer to the horizon (sky/layer.gdshaderinc).
shader_type sky;
#include "layer.gdshaderinc"
// The mirror view's copy (EnvironmentRig): its rays start at the mirrored eye and meet the main camera's layer.
uniform bool mirror_view;

void sky() {
	COLOR = mirror_view ? layered_sky_from(sky_mirrored_eye(), EYEDIR, sadk_time) : layered_sky(EYEDIR, sadk_time);
}
