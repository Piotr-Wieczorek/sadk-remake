// What every pass of particle_shader.fx shares (sadk-resurrected docs/sim/particles.md §3.10, §3.11; docs/remake/renderer.md
// §16): the quad of one particle from the process shader's transform (pfx_process.gdshader), its atlas rectangle and
// flip-book frame, and the colour with the distance fade, clamped as the original packs it into a D3DCOLOR.
//   camera-facing (Decal, TexAnim): P + size (x right + y up) with the viewing camera's axes, so the mirror camera gets
//   quads facing it too; flat (GroundDecal, GroundDecalAnimated): P + x A + y B with the axes the process shader made.
//   uv: texMin + half texel (Decal only) .. texMax; a flip-book shows frame k = trunc((numFrames - 1) t + 0.5), the
//   frames side by side to the right of the first.
//   fade = 1 - (d² - start²) / (end² - start²) on the squared distance to the eye with the fog in effect (FillVertices
//   S 004f0530); the scene's fog is off for particles.
// A pass shader includes this file, calls pfx_vertex in its vertex() with render_mode skip_vertex_transform and writes
// its own fragment().
#include "vfs://shaders/sadk/globals.gdshaderinc"
#include "vfs://shaders/sadk/gamma.gdshaderinc"
#include "vfs://shaders/sadk/fog.gdshaderinc"

// [data]\gfx\particles_texture.tga (ParticleManager::InitResources S 004e0ad0), sampler 0: wrap, linear
uniform sampler2D atlas : source_color, filter_linear_mipmap, repeat_enable;
uniform vec2 tex_min;
uniform vec2 tex_max = vec2(1.0);
uniform int num_frames = 1;
uniform bool animated = false;
uniform bool billboard = true;
uniform bool half_texel = false;

// the quad's vertex in view space; `vertex` is the QuadMesh corner (±0.5), `model` the particle's transform
vec3 pfx_view_vertex(vec3 vertex, mat4 model, mat4 view, mat4 inv_view) {
	vec3 p = model[3].xyz;
	vec3 w = billboard
		? p + length(model[0].xyz) * (vertex.x * inv_view[0].xyz + vertex.y * inv_view[1].xyz)
		: p + vertex.x * model[0].xyz + vertex.y * model[1].xyz;
	return (view * vec4(w, 1.0)).xyz;
}

// the atlas coordinates of a corner (QuadMesh uv: 0 at the corner (-, +)) at the life t
vec2 pfx_uv(vec2 uv, float t) {
	vec2 a = tex_min, b = tex_max;
	if (animated) {
		float k = floor(float(num_frames - 1) * t + 0.5);
		float w = tex_max.x - tex_min.x;
		a.x += k * w;
		b.x += k * w;
	} else if (half_texel) {
		vec2 h = 0.5 / vec2(textureSize(atlas, 0));
		a += h;
		b += h;
	}
	return mix(a, b, uv);
}

// the vertex colour: rgb and alpha times the distance fade, each clamped to 0..1 (the D3DCOLOR pack)
vec4 pfx_colour(vec4 c, vec3 world, vec3 eye) {
	float s2 = sadk_fog_range.x * sadk_fog_range.x, e2 = sadk_fog_range.y * sadk_fog_range.y;
	vec3 d = world - eye;
	float fade = e2 > s2 ? 1.0 - (dot(d, d) - s2) / (e2 - s2) : 1.0;
	return clamp(vec4(c.rgb, c.a * fade), 0.0, 1.0);
}
