// The passes of particle_shader.fx, technique Default (sadk-resurrected docs/sim/particles.md §3.11). One pass per
// variant, chosen by defining PASS_0 .. PASS_5 before this file is included (ShaderFiles.Particle):
//   PASS_0  FlatDecal           blend SrcAlpha/InvSrcAlpha, rgb = clamp((ambient + light) * c.rgb) * tex.rgb
//   PASS_1  Spherical           blend SrcAlpha/InvSrcAlpha, c * tex lit through a sphere normal map
//   PASS_2  VolumeSphere        as PASS_1, blended toward the light on a normal from the emitter's bounds
//   PASS_3  FlatDecalAdditive   blend One/One, rgb = c.rgb * tex.rgb * c.a
//   PASS_4  FlatNormal          blend SrcAlpha/InvSrcAlpha, the texture is a normal map (no shipped effect)
//   PASS_5  FlatDecalAlphaTest  no blending, alpha test >= 128 (no shipped effect)
// All passes test depth and never write it; the scene's fog is off (the vertex alpha carries the distance fade).
// The quads arrive as world positions: camera-facing ones (billboard) as the particle centre with the corner in UV2
// and half the size in CUSTOM0.x, expanded here with the camera's right and up vectors, so the reflection camera
// gets quads facing it; ground quads arrive finished. Colours are computed in gamma space as in the original and
// handed to Godot as linear values (original_light.gdshaderinc); the blending itself is Godot's, in linear space.
#if defined(PASS_3)
render_mode unshaded, blend_add, depth_draw_never, cull_disabled, fog_disabled, world_vertex_coords;
#elif defined(PASS_5)
render_mode unshaded, depth_draw_never, cull_disabled, fog_disabled, world_vertex_coords;
#else
render_mode unshaded, blend_mix, depth_draw_never, cull_disabled, fog_disabled, world_vertex_coords;
#endif

global uniform vec3 sadk_light_color;
global uniform vec3 sadk_ambient;
global uniform vec3 sadk_light_dir;      // the direction the light travels, in the original's world

// [data]\gfx\particles_texture.tga, sampler 0 (wrap, linear)
uniform sampler2D atlas : source_color, filter_linear_mipmap, repeat_enable;
uniform bool billboard = true;
#if defined(PASS_1) || defined(PASS_2)
// Sampler 1, which the original never binds (particles.md §3.11, §10 Q1): game/gfx/sphere_normal.tga, the
// hemisphere normal map these passes' texture coordinates are made for.
uniform sampler2D sphere_normal : filter_linear_mipmap, repeat_enable;
#endif
#if defined(PASS_2)
uniform float volume_min_y;              // VOLUME_MIN.y and VOLUME_EX.y of the emitter's bounds
uniform float volume_ex_y = 1.0;
varying vec4 volume_normal;
#endif
#if defined(PASS_4)
uniform sampler2D atlas_raw : filter_linear_mipmap, repeat_enable;
#endif

void vertex() {
	if (billboard) {
		VERTEX += CUSTOM0.x * (UV2.x * INV_VIEW_MATRIX[0].xyz + UV2.y * INV_VIEW_MATRIX[1].xyz);
	}
#if defined(PASS_0) || defined(PASS_5)
	// VS_FlatDecal: the tint leaves the vertex shader through COLOR0, which vs_2_0 clamps to 0..1
	COLOR.rgb = clamp((sadk_ambient + sadk_light_color) * COLOR.rgb, 0.0, 1.0);
#endif
#if defined(PASS_2)
	// VS_VolumeSphere, in the original's axes: normal = position - float3(0, VolumeMin.y, 0) / VolumeEx (the
	// shader's own precedence), weight = 1 - |position.y - VolumeMin.y| / (2 VolumeEx.y)
	vec3 p = vec3(VERTEX.x, VERTEX.y, -VERTEX.z);
	volume_normal.xyz = p - vec3(0.0, volume_min_y / volume_ex_y, 0.0);
	volume_normal.w = 1.0 - abs(p.y - volume_min_y) / (2.0 * volume_ex_y);
#endif
}

void fragment() {
	vec4 c = COLOR;
#if defined(PASS_0) || defined(PASS_5)
	vec4 t = texture(atlas, UV);
	ALBEDO = pow(c.rgb, vec3(2.2)) * t.rgb;
	ALPHA = c.a * t.a;
#if defined(PASS_5)
	if (ALPHA < 128.0 / 255.0) discard;
	ALPHA = 1.0;
#endif
#elif defined(PASS_3)
	ALBEDO = pow(c.rgb * c.a, vec3(2.2)) * texture(atlas, UV).rgb;
	ALPHA = 1.0;                         // Godot's blend_add is SrcAlpha/One
#elif defined(PASS_4)
	vec3 n = 2.0 * texture(atlas_raw, UV).rgb - 1.0;
	vec3 d = sadk_light_color * clamp(dot(n, -sadk_light_dir), 0.0, 1.0) + sadk_ambient;
	ALBEDO = pow(d * c.rgb, vec3(2.2));
	ALPHA = c.a;
#else
	vec4 t = texture(atlas, UV);
	vec4 n = texture(sphere_normal, vec2(0.5 + 0.5 * UV2.x, 1.0 - (0.5 + 0.5 * UV2.y)));
	n.xyz = 2.0 * n.xyz - 1.0;
	// TANGENT_LIGHT_VECTOR: the negated light direction in the camera's axes (right, up, toward the viewer)
	vec3 l = vec3(sadk_light_dir.x, sadk_light_dir.y, -sadk_light_dir.z);
	vec3 tlv = (VIEW_MATRIX * vec4(-l, 0.0)).xyz;
	float f = dot(n.xyz, tlv) * n.a;
#if defined(PASS_2)
	float fv = dot(normalize(volume_normal.xyz), -sadk_light_dir);
	f += volume_normal.w * (fv - f);
#endif
	vec3 d = sadk_light_color * clamp(f, 0.0, 1.0) + sadk_ambient;
	ALBEDO = pow(c.rgb * d, vec3(2.2)) * t.rgb;
	ALPHA = c.a * t.a;
#endif
}
