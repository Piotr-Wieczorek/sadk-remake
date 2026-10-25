// The lighting of passes 1 Spherical and 2 VolumeSphere of particle_shader.fx (sadk-resurrected docs/sim/particles.md
// §3.11): the sprite is lit through a hemisphere normal map at uv1 = (0.5 + 0.5 corner.x, 0.5 - 0.5 corner.y),
// fDot = dot(2 N.xyz - 1, TANGENT_LIGHT_VECTOR) N.a with the negated light direction in the camera's axes (right, up,
// toward the viewer); rgb = c.rgb tex.rgb (light saturate(fDot) + ambient), a = c.a tex.a. Sampler 1 is never bound by
// the original's particle code (§10 Q1); game/gfx/sphere_normal.tga is the map these coordinates are made for.
#include "vfs://shaders/particles/particle.gdshaderinc"
uniform sampler2D sphere_normal : filter_linear_mipmap, repeat_enable;
varying vec2 v_corner;                   // the QuadMesh's own uv: the sphere map's coordinates

float pfx_sphere_dot(vec2 corner_uv, mat4 view) {
	vec4 n = texture(sphere_normal, corner_uv);
	vec3 l = vec3(sadk_light_dir.x, sadk_light_dir.y, -sadk_light_dir.z);   // the light's travel in Godot's axes
	vec3 tlv = (view * vec4(-l, 0.0)).xyz;
	return dot(2.0 * n.xyz - 1.0, tlv) * n.a;
}

vec3 pfx_sphere_light(float f) { return sadk_light_color * clamp(f, 0.0, 1.0) + sadk_ambient; }
