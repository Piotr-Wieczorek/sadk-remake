// The remake's sky (the default): the map's skydome as an endless cloud layer to the horizon (sky/layer.gdshaderinc).
shader_type sky;
#include "shaders/sky/layer.gdshaderinc"

void sky() {
	COLOR = layered_sky(EYEDIR, sadk_time);
}
