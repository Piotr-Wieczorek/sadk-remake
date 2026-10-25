shader_type spatial;
// The build overlay's construction-place icons: infomap_shader.fx technique Default (sadk-resurrected
// docs/sim/rendering.md §3.14): a camera-facing quad per cell, its corners (−s/2, 0), (s/2, 0), (−s/2, s), (s/2, s) plus
// iconOffset taken along the camera's axes (the original multiplies the corner by the view matrix's rotation), at the
// cell's world point; z test without z write, no culling of either side, blended srcAlpha / 1 − srcAlpha,
// result = tex * COLOR (the overlay colour, its alpha the info-map fade). No fog: the shader writes none. Drawn after the
// whole map and before the particles (Scene::RenderPostFxAndOverlay S 00680a00): the layer gives the material the render
// priority DrawOrder.BuildOverlay.
// The remake's own addition for cameras the original does not have: the quad is a world-sized billboard, so it grows on
// screen without limit as the eye nears the ground; a quad nearer than min_view_depth (view-space depth) shrinks towards
// its cell point in proportion, which keeps it at the size it has at min_view_depth. The layer sets min_view_depth below the
// nearest view depth of the original's camera, so the original's look is unchanged.
// Per instance: the transform's origin is the cell's point, INSTANCE_CUSTOM.x the icon's table entry (column · 88/1024 +
// row), which the vertex shader splits as the original's does.
render_mode unshaded, blend_mix, depth_draw_never, cull_disabled, skip_vertex_transform, fog_disabled;
#include "vfs://shaders/sadk/gamma.gdshaderinc"
uniform sampler2D atlas : source_color, filter_linear, repeat_enable;
// the overlay colour (COLOR of infomap_shader.fx): white, alpha the fade
uniform vec4 overlay_color = vec4(1.0);
// <Landscape iconSize iconOffset> of graphics.xml (set by the layer), the offset in the original's view space (x right,
// y up, z forward); the defaults are the executable's (iconSize 1.5 at S 008814ec, the offset zero-initialised)
uniform float icon_size = 1.5;
uniform vec3 icon_offset = vec3(0.0);
// the quad's own UV rectangle: the first icon (u0, v0, du, dv); the row step is dv (88 / 1024 in both)
// the view-space depth up to which the quads keep their full size; 0 caps nothing
uniform float min_view_depth = 0.0;
uniform vec4 icon_rect = vec4(0.015625, 0.7890625, 0.0859375, 0.0859375);

void vertex() {
	// VERTEX.xy is the corner in units (x −0.5 .. 0.5, y 0 .. 1)
	vec3 origin = (VIEW_MATRIX * vec4(MODEL_MATRIX[3].xyz, 1.0)).xyz;
	// Godot's view space looks along −z, the original's along +z
	float scale = clamp(-origin.z / max(min_view_depth, 0.001), 0.0, 1.0);
	VERTEX = origin + scale * vec3(VERTEX.x * icon_size + icon_offset.x, VERTEX.y * icon_size + icon_offset.y, -icon_offset.z);
	NORMAL = vec3(0.0, 0.0, 1.0);
	float w = INSTANCE_CUSTOM.x;
	float x_offset = fract(w);
	UV = vec2(icon_rect.x + UV.x * icon_rect.z + x_offset, icon_rect.y + UV.y * icon_rect.w + (w - x_offset) * icon_rect.w);
}

void fragment() {
	vec4 t = texture(atlas, UV) * overlay_color;
	ALBEDO = sadk_lin(t.rgb);
	ALPHA = t.a;
}
