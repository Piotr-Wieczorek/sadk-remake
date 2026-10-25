// The terrain's levels of detail as its shaders and the meshes laid on it read them (docs/remake/renderer.md §10.3;
// core.game's globals, set by the terrain layer): the point the levels are chosen from (x, z) and whether the refined
// settings' vertices blend toward the next coarser level (false: the faithful look, whose levels switch).
#ifndef SADK_TERRAIN_LEVELS
#define SADK_TERRAIN_LEVELS
global uniform vec2 sadk_terrain_eye;
global uniform bool sadk_terrain_morph;
#endif
