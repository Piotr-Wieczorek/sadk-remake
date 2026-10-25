// The original's fog (sadk-resurrected docs/sim/rendering.md §3.13): Direct3D table fog, D3DFOG_LINEAR on view depth,
// in the background colour, on for every draw except particles and additive objects; the sky dome and the reflection
// view are fogged as well. Every world pass hands it to Godot through its FOG output:
//   FOG = sadk_fog(VERTEX, CAMERA_VISIBLE_LAYERS);
// Godot then mixes the pixel toward the colour before blending, as Direct3D's fog stage does, and skips its own
// Environment fog for that material (whose depth fog is a smoothstep on the radial distance, not the original's).
// Godot mixes in linear light where the original mixed in gamma space: the same at no fog and at full fog, lighter in
// between (a black pixel half fogged toward a background of 0.5 shows 0.37 instead of 0.25). The pixel's final colour
// is known only after Godot's light pass, so the mix cannot be moved into gamma space here.
#include "globals.gdshaderinc"
#include "gamma.gdshaderinc"
#include "mirror.gdshaderinc"
#include "overview.gdshaderinc"
// The world's own fog distances, without the remake's scaling with the zoom (docs/remake/renderer.md §11.1): for what
// keeps the original's distances at any zoom (the border skirt's edge fade).
global uniform float sadk_fog_start;
global uniform float sadk_fog_end;
// The fog in effect this frame (EnvironmentRig.Frame): the view depths where it starts and where it is full, scaled with
// the zoom as the fog setting says; an end not beyond the start means no fog.
global uniform vec2 sadk_fog_range;
// Whether the mirror view is fogged (the original's: it is; RenderSettings.ReflectionFog).
global uniform bool sadk_mirror_fog;
// The fog's curve (RenderSettings.FogCurve): false the original's, linear on the view depth; true the refined one,
// Godot's own depth fog (smoothstep on the distance from the eye), softer at both ends.
global uniform bool sadk_fog_smooth;
// The main camera's forward direction in Godot's world, for passes without a view space of their own (the sky).
global uniform vec3 sadk_view_forward;

// 0 before `start`, rising linearly to 1 at `end`; 0 without fog (end not beyond start).
float sadk_linear_fog(float depth, float start, float end) {
	return end > start ? clamp((depth - start) / (end - start), 0.0, 1.0) : 0.0;
}

// The world's own fog at a view depth, unscaled.
float sadk_original_fog(float depth) { return sadk_linear_fog(depth, sadk_fog_start, sadk_fog_end); }

// The fog in effect at a point: `depth` its view depth, `distance` its distance from the eye.
float sadk_fog_amount(float depth, float distance) {
	if (sadk_fog_range.y <= sadk_fog_range.x) return 0.0;
	return sadk_fog_smooth ? smoothstep(sadk_fog_range.x, sadk_fog_range.y, distance)
	                       : sadk_linear_fog(depth, sadk_fog_range.x, sadk_fog_range.y);
}

// The fog colour: the background colour, linear like every colour handed to Godot.
vec3 sadk_fog_color() { return sadk_lin(sadk_sky_background); }

// The FOG output of a world pass: `view_pos` is VERTEX in fragment() (view space), `layers` CAMERA_VISIBLE_LAYERS. The
// overview pass has no fog (RenderOverviewTexture S 00680d90: EnableFog(false)).
vec4 sadk_fog(vec3 view_pos, uint layers) {
	if (sadk_is_overview_pass(layers)) return vec4(0.0);
	if (sadk_is_mirror_pass(layers) && !sadk_mirror_fog) return vec4(0.0);
	return vec4(sadk_fog_color(), sadk_fog_amount(-view_pos.z, length(view_pos)));
}
