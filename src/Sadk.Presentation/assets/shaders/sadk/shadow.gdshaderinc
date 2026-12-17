// The direct light's factor at a pixel: 1 where lit, sadk_shadow in shadow; ATTENUATION is the sun's shadow map
// (sadk-resurrected docs/sim/rendering.md §3.4). Elements with shadowReceive="false" use sadk_no_shadow().
#include "vfs://shaders/sadk/globals.gdshaderinc"
#include "vfs://shaders/sadk/lit.gdshaderinc"
float sadk_shadow_factor(float attenuation) { return mix(sadk_shadow, 1.0, attenuation); }
float sadk_no_shadow() { return 1.0; }
