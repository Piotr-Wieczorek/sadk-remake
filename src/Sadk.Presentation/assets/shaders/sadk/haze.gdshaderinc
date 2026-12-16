// The "water haze" of rock_shader.fx, rock_shader2.fx, waterplants_shader.fx, waterlily_shader.fx and duck_shader.fx
// (sadk-resurrected docs/sim/rendering.md §3.11): the lower a vertex, the more its colour turns into the haze colour,
// lerp(hazeColour, lit, hazeA). Each of those files has its own g_waterHazeColorTop, g_waterHazeColorBottom and
// g_waterHazeMax, written as constants in the kind's include. A kind with haze writes the varyings in its vertex():
//     haze_a = sadk_haze_amount(world_pos.y, MAX); haze_col = sadk_haze_colour(TOP, BOTTOM, haze_a);
// and returns vec4(haze_col, haze_a) from object_haze(). A shader that needs only the two functions (a map object's far
// picture) defines SADK_HAZE_FUNCTIONS_ONLY before the include and spends no varyings on it.
#ifndef SADK_HAZE_FUNCTIONS_ONLY
varying float haze_a;
varying vec3 haze_col;
#endif

float sadk_haze_amount(float world_y, float haze_max) { return clamp((world_y + haze_max + 0.05) / haze_max, 0.0, 1.0); }
vec3 sadk_haze_colour(vec3 top, vec3 bottom, float a) { return mix(bottom, top, a - 0.3); }
