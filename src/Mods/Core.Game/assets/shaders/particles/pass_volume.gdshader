shader_type spatial;
// Pass 2 VolumeSphere of particle_shader.fx (sphere.gdshaderinc), blended SrcAlpha / InvSrcAlpha: the sphere's light is
// moved toward the light on a normal of the emitter's volume, per vertex in the original's axes:
//   n = position - float3(0, VolumeMin.y, 0) / VolumeEx (the shader's own precedence), w = 1 - |position.y - VolumeMin.y|
//   / (2 VolumeEx.y), fDot += w (dot(normalize(n), -g_MainLight) - fDot).
// VOLUME_MIN and VOLUME_EX are the emitter's box (RenderAll S 004dfdc0): here the box the setup computed for the effect
// (EmitterSetup.cs) at the emitter's place, set once as instance uniforms, where the original takes this frame's box.
render_mode unshaded, blend_mix, depth_draw_never, cull_disabled, fog_disabled, skip_vertex_transform;
#include "vfs://shaders/particles/sphere.gdshaderinc"
instance uniform float volume_min_y;
instance uniform float volume_ex_y = 1.0;
varying vec4 v_volume;

void vertex() {
	v_corner = UV;
	VERTEX = pfx_view_vertex(VERTEX, MODEL_MATRIX, VIEW_MATRIX, INV_VIEW_MATRIX);
	vec3 w = (INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz;
	vec3 p = vec3(w.x, w.y, -w.z);
	float ex = max(volume_ex_y, 0.001);
	v_volume = vec4(p - vec3(0.0, volume_min_y / ex, 0.0), 1.0 - abs(p.y - volume_min_y) / (2.0 * ex));
	UV = pfx_uv(UV, INSTANCE_CUSTOM.x);
	COLOR = pfx_colour(COLOR, MODEL_MATRIX[3].xyz, INV_VIEW_MATRIX[3].xyz);
}

void fragment() {
	vec4 t = texture(atlas, UV);
	float f = pfx_sphere_dot(v_corner, VIEW_MATRIX);
	f += v_volume.w * (dot(normalize(v_volume.xyz), -sadk_light_dir) - f);
	ALBEDO = sadk_lin(COLOR.rgb * pfx_sphere_light(f)) * t.rgb;
	ALPHA = COLOR.a * t.a;
}
