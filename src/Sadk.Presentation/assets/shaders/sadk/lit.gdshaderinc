// The render modes of everything the game lights with a light() of its own (docs/remake/renderer.md §7.3), included by
// sadk/shadow.gdshaderinc, which every such light() reads its shadow factor from. The game's light is the original's model:
// the sun's direct light and the ambient colour, both worked out in light() from the globals; Godot's own ambient light and
// reflected light are black and off in the worlds' environments (EnvironmentRig). The modes compile Godot's code for them out
// of the pixel shader instead of running it with nothing to add:
//   ambient_light_disabled   Godot's ambient light, reflections and global illumination (measured on integrated graphics,
//                            §20: 4.7 ms of a 44 ms frame)
//   shadows_disabled         the shadow maps' sampling, while the sun casts no shadows (3.3 ms more); with shadows on the
//                            code stays, and ATTENUATION carries the shadow
// A shader that needs Godot's ambient light (a view with an environment of its own that sets one) does not include this.
#ifndef SADK_LIT
#define SADK_LIT
#include "vfs://shaders/sadk/settings.gdshaderinc"
render_mode ambient_light_disabled;
#ifdef SADK_NO_SHADOWS
render_mode shadows_disabled;
#endif
#endif
