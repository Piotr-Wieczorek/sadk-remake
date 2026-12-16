// The ground's baked ambient occlusion at a map object's foot (terrain/occlusion.gdshaderinc; renderer.md §25 item 1): a
// kind that stands on the ground (trees, rocks, doodads, crops) includes this file, writes the varying in its vertex()
// after world_pos,
//     v_ground_occlusion = sadk_object_ground_occlusion(world_pos, MODEL_MATRIX);
// and multiplies its gamma colour by it in object_colour(). One float varying; 1 with the setting Off, and in a shader
// that defines SADK_NO_GROUND_OCCLUSION before its includes (the goods, which settlers also carry: their foot is not
// on the ground).
#include "vfs://shaders/terrain/occlusion.gdshaderinc"
varying float v_ground_occlusion;

#ifdef SADK_NO_GROUND_OCCLUSION
float sadk_object_ground_occlusion(vec3 world, mat4 model) { return 1.0; }
#else
// the far picture's bake (impostor_bake.gdshaderinc) takes the factor out of the colour and records that the kind has one
#define SADK_GROUND_OCCLUSION_ON
float sadk_object_ground_occlusion(vec3 world, mat4 model) { return sadk_object_occlusion_gamma(world, world.y - model[3].y); }
#endif
