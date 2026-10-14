// The original's light model (sadk-resurrected docs/sim/rendering.md §3.4, §3.13; shared.inc CalcLight):
//     light = ambient + lightColor * saturate(dot(N, -mainLight)) * shadow       (gamma space)
// handed to Godot as its linear value, so that light times the linearised texture comes out as the original's
// gamma-space product. `shadow` is 1 where lit and sadk_shadow in shadow; the one directional light's shadow map
// gives ATTENUATION. Define DIRECT_TINT (a vec3 expression) to scale the direct term, as the trees do with their
// vertex colour. The globals are set by OriginalLight.cs.
global uniform vec3 sadk_light_color;
global uniform vec3 sadk_ambient;
global uniform float sadk_shadow;
#ifndef DIRECT_TINT
#define DIRECT_TINT vec3(1.0)
#endif

void light() {
	float ndl = clamp(dot(NORMAL, LIGHT), 0.0, 1.0);
#ifdef NO_SHADOW_RECEIVE
	float sh = 1.0;                  // shadowReceive="false" in map_objects.xml
#else
	float sh = mix(sadk_shadow, 1.0, ATTENUATION);
#endif
	DIFFUSE_LIGHT = pow(max(sadk_ambient + sadk_light_color * ndl * sh * DIRECT_TINT, vec3(0.0)), vec3(2.2));
}
