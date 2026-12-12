// The original's light model for objects with its plain light function: ambient + direct x shadow
// (light_original_model.gdshaderinc holds the model and its notes).
#include "vfs://shaders/sadk/light_original_model.gdshaderinc"

void light() {
	float sh = receive_shadow ? sadk_shadow_factor(ATTENUATION) : sadk_no_shadow();
	DIFFUSE_LIGHT = sadk_lin(SADK_AMBIENT + original_pixel_direct(SADK_LIGHT_COLOR) * sh);
}
