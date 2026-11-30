// The terrain's levels of detail (docs/remake/renderer.md §10.3; core.game's globals, set by the terrain layer every frame):
// the point the levels are chosen from and whether the refined settings' blend runs. Read by the terrain (common.gdshaderinc)
// and by the layers laid on it (lod.gdshaderinc).
#ifndef SADK_TERRAIN_LOD_GLOBALS
#define SADK_TERRAIN_LOD_GLOBALS
global uniform vec2 sadk_terrain_eye;
global uniform bool sadk_terrain_morph;
#endif
