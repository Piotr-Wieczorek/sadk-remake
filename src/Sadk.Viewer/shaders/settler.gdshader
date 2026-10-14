// Settlers: Main_PixelShader_2_0 of skin_color_mesh.fx (sadk-resurrected docs/sim/animation-models.md §3.15 part 7).
// The mesh's texture is an index map: R = palette row + 1 (the 1-based Material index of color_slots.xml, which the
// original decrements at load), G = luminance, B = specular mask, A = 1 for the palette colour, 0 for the player
// colour. The palette is the settler's own 16 x 16 block (row = slot, column = shade), sampled bilinearly; only the
// luminances of ambient and light enter, so the light's hue does not tint settlers. Computed in gamma space as the
// original and handed to Godot as linear (original_light.gdshaderinc).
shader_type spatial;
render_mode cull_back;

global uniform vec3 sadk_light_color;
global uniform vec3 sadk_ambient;
global uniform float sadk_shadow;
global uniform vec3 sadk_light_dir;      // the direction the light travels, in the original's world

uniform sampler2D index_tex : filter_nearest_mipmap, repeat_enable;     // point min, mag and mip (FILTER_MODE_0 Point)
uniform sampler2D palette_tex : filter_linear, repeat_disable;
uniform vec3 player_color = vec3(1.0);
uniform float normal_scale = 1.0;        // the original's baked normal length (original_light.gdshaderinc)   // g_PlayerColors[owner]; white for a settler shown without a player

varying vec3 n_world;                    // interpolated, not renormalised (as the original)
varying vec3 w_pos;
varying vec4 idx;
varying float slot_row;

void vertex() {
	n_world = (MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz * normal_scale;
	w_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
	// point sampling with the nearest mip level: the level from the texel footprint, rounded (D3DTEXF_POINT mip filter)
	vec2 ts = vec2(textureSize(index_tex, 0));
	vec2 dx = dFdx(UV * ts), dy = dFdy(UV * ts);
	float lod = max(round(0.5 * log2(max(max(dot(dx, dx), dot(dy, dy)), 1e-8))), 0.0);
	idx = textureLod(index_tex, UV, lod);
	slot_row = mod(round(idx.r * 255.0) - 1.0 + 256.0, 256.0);    // Texture_DecrementIndexChannel S 00692170
	ALBEDO = vec3(1.0);                                            // the whole colour comes from light()
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
}

void light() {
	vec3 lum = vec3(0.299, 0.587, 0.114);
	vec3 l = vec3(sadk_light_dir.x, sadk_light_dir.y, -sadk_light_dir.z);    // Godot's axes
	float D = clamp(dot(n_world, -l), 0.0, 1.0) * dot(sadk_light_color, lum) * mix(sadk_shadow, 1.0, ATTENUATION)
	        + dot(sadk_ambient, lum);
	// in texels of the palette block: x = saturate(G D) * 15 + 0.5, y = k * 256 / 255 + 0.5
	vec2 t = vec2(clamp(idx.g * D, 0.0, 1.0) * 15.0 + 0.5, slot_row * 256.0 / 255.0 + 0.5) / 16.0;
	vec3 pal = textureLod(palette_tex, t, 0.0).rgb;
	vec3 rgb = mix(player_color * idx.g * D * 2.0, pal, idx.a);
	vec3 N = normalize(n_world);
	vec3 V = normalize(INV_VIEW_MATRIX[3].xyz - w_pos);
	vec3 refl = normalize(2.0 * D * N + l);                       // a reflection that uses D instead of dot(N, L)
	rgb = clamp(rgb + pow(clamp(dot(refl, V), 0.0, 1.0), 16.0) * idx.b, 0.0, 1.0);
	DIFFUSE_LIGHT = pow(rgb, vec3(2.2));
}
