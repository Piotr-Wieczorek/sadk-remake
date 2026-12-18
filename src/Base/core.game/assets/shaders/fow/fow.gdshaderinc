// The fog of war (sadk-resurrected docs/sim/rendering.md §3.7; docs/remake/renderer.md §4.5): the viewing player's
// exploration, as core.game's fog-of-war layer keeps it (FogOfWarLayer, FogOfWarGrid), for every world shader.
//   sadk_fow_tex     the original's overlay "WorldElevationMap" (TerrainMesh::CreateOverlayTexture S 006c0ca0): (2W + 1) x H
//                    texels, cell (x, y) owning texels 2x and 2x + 1 of row y, shifted right by one on odd rows; 1 = explored.
//                    Bilinear (shared.inc FILTER_MODE_3 Linear; one level, no mipmaps), clamped: the original wraps for the
//                    objects and clamps for the water, and both give the same since the map's edge cells are never explored
//                    (Exploration::RevealHexArea S 00677570). Kept in tiles (vfs://shaders/tiles.gdshaderinc, a texel's
//                    border; sadk_fow_tiles their shape), so an exploration change sends only the tiles it touches.
//   sadk_fow_noise   [data]/map/textures/fow_noise.tga (S 006c0ec0), grey; point sampled and wrapped (FILTER_MODE_6 Point)
//   sadk_fow_blocks  the terrain blocks' reveal flags (ceil(W / 4) x ceil(H / 4)); 1 = revealed; in tiles without a border
//                    (sadk_fow_block_tiles their shape)
//   sadk_fow_map     the overlay's coordinate from the original's world x, z: u = x * .x + .y, v = z * .z + .w (texGen,
//                    S 006c0ca0: 1 / (4 W stepX), 0.5 / (2 W + 1) + 0.5, 1 / (4 H stepZ), 0.5 / H + 0.5)
//   sadk_fow_grid    the cells' grid in the original's axes: origin x, origin z, step x, step z (a cell is 4 steps square)
//   sadk_fow_on      false: no fog of war (the map view, the setting off)
// A world pass hands its FOG output through sadk_fog_fow() in place of sadk_fog(), which folds the original's CalcFOW
// darkening into the distance fog; the additive passes (fog_disabled) multiply by sadk_fow_linear(); the water multiplies
// by fow_alpha() itself.
// Kinds the original hides in the fog collapse in their vertex(): map objects and goods piles whose block is not revealed
// (fow_block_shown), characters, animals and ships on cells not explored (fow_cell_shown). A whole batch none of whose blocks
// is revealed never reaches the shaders: the layers hide it on the processor by the same cell rule (FogBlockSpan.At ports
// fow_cell), so the shaders decide only within the batches at the edge of the explored area.
// The minimap's overview pass (sadk_is_overview_pass) has no fog of war: the original reveals every cell for it
// (CLandscape::PrepareFullCellPass S 0068a270), so CalcFOW changes nothing and no map object is hidden.
#include "vfs://shaders/sadk/globals.gdshaderinc"
#include "vfs://shaders/sadk/axes.gdshaderinc"
#include "vfs://shaders/sadk/fog.gdshaderinc"
#include "vfs://shaders/tiles.gdshaderinc"
global uniform sampler2DArray sadk_fow_tex : filter_linear, repeat_disable;
global uniform ivec4 sadk_fow_tiles;
global uniform sampler2D sadk_fow_noise : filter_nearest_mipmap, repeat_enable;
global uniform sampler2DArray sadk_fow_blocks : filter_nearest, repeat_disable;
global uniform ivec4 sadk_fow_block_tiles;
global uniform vec4 sadk_fow_map;
global uniform vec4 sadk_fow_grid;
global uniform bool sadk_fow_on;

// The overlay's coordinate of a point in the original's axes (WorldTexMatrix, shared.inc CalcVSWorldCoord_1_1).
vec2 fow_uv(vec3 p) { return vec2(p.x * sadk_fow_map.x + sadk_fow_map.y, p.z * sadk_fow_map.z + sadk_fow_map.w); }

// The overlay's bilinear alpha at an overlay coordinate (fow_uv).
float fow_overlay(vec2 uv) { return texture(sadk_fow_tex, sadk_tile_uv(uv * vec2(sadk_fow_tiles.xy), sadk_fow_tiles, 1)).r; }

// The overlay's bilinear alpha at a point in the original's axes: 1 explored, 0 not, the ramp between.
float fow_alpha(vec3 p) { return sadk_fow_on ? fow_overlay(fow_uv(p)) : 1.0; }

// CalcFOW (shared.inc, USE_NOISE_FOW): c.rgb *= a; c.rgb = lerp(noise(uv * 16).rgb * c.rgb, c.rgb, a). The noise is grey,
// so the colour is multiplied by a * lerp(noise, 1, a) (FogOfWarGrid.Factor); in the original's gamma space.
float fow_factor(vec3 p) {
	if (!sadk_fow_on) return 1.0;
	vec2 uv = fow_uv(p);
	float a = fow_overlay(uv);
	float n = texture(sadk_fow_noise, uv * 16.0).r;
	return a * mix(n, 1.0, a);
}

// The FOG output of a world pass with CalcFOW folded in: `world` is the pixel's Godot world position. The original darkens
// the lit colour, then Direct3D fogs it: mix(c * f, background, d). Godot mixes the pixel's linear colour toward FOG.rgb by
// FOG.a, so with k = f^2.2 (the gamma-space factor in linear light) t = 1 - k (1 - d) and the colour background * d / t
// give the same.
vec4 sadk_fog_fow(vec3 view_pos, uint layers, vec3 world) {
	if (sadk_is_overview_pass(layers)) return vec4(0.0);
	vec4 fog = sadk_fog(view_pos, layers);
	float k = pow(fow_factor(sadk_to_d3d(world)), 2.2);
	float t = 1.0 - k * (1.0 - fog.a);
	return t > 1e-6 ? vec4(fog.rgb * (fog.a / t), t) : vec4(0.0);
}

// CalcFOW's factor in linear light at a Godot world point, for a pass without fog (fog_disabled drops FOG): it multiplies
// the pass's ALBEDO and EMISSION, whose sum (lit) is the colour CalcFOW darkens. `layers`: CAMERA_VISIBLE_LAYERS.
float sadk_fow_linear(vec3 world, uint layers) {
	return sadk_is_overview_pass(layers) ? 1.0 : pow(fow_factor(sadk_to_d3d(world)), 2.2);
}

// The cell whose sample vertex (4x + 2 (y & 1), 4y) is nearest to a point in the original's axes, clamped to the map.
ivec2 fow_cell(vec3 p) {
	int h = sadk_fow_tiles.y, w = (sadk_fow_tiles.x - 1) / 2;
	int cy = clamp(int(round((p.z - sadk_fow_grid.y) / (4.0 * sadk_fow_grid.w))), 0, h - 1);
	float shift = float(cy & 1) * 2.0 * sadk_fow_grid.z;
	int cx = clamp(int(round((p.x - sadk_fow_grid.x - shift) / (4.0 * sadk_fow_grid.z))), 0, w - 1);
	return ivec2(cx, cy);
}

// Whether what stands at a Godot world point is drawn by its cell: explored, or no fog of war (characters: the movement's
// visible flag, CharacterMovement::Update S 006c57b0, tested by CCharacter::IsInFrustum S 00690f80; animals:
// Animal::UpdateVisibility S 006cdfe3; ships: Ship::UpdateEnabledFlag S 006a4e60).
bool fow_cell_shown(vec3 world) {
	if (!sadk_fow_on) return true;
	ivec2 c = fow_cell(sadk_to_d3d(world));
	return texelFetch(sadk_fow_tex, sadk_tile_texel(ivec2(2 * c.x + (c.y & 1), c.y), sadk_fow_tiles, 1), 0).r > 0.5;
}

// Whether what belongs to the block of a Godot world point's cell (x / 4, y / 4; CTerrainCellMgr::AddObject S 006b7070) is
// drawn: the block revealed, or no fog of war (TerrainCell::SetVisible S 006b4f80: map objects and goods piles), or the
// overview pass, which reveals every block. `layers`: CAMERA_VISIBLE_LAYERS.
bool fow_block_shown(vec3 world, uint layers) {
	if (!sadk_fow_on || sadk_is_overview_pass(layers)) return true;
	ivec2 c = fow_cell(sadk_to_d3d(world));
	return texelFetch(sadk_fow_blocks, sadk_tile_texel(c / 4, sadk_fow_block_tiles, 0), 0).r > 0.5;
}

// A vertex of an instance that is not drawn: every vertex at the model's origin, so it rasterises nothing and casts no
// shadow. `shown` comes from fow_cell_shown or fow_block_shown of the instance's origin (MODEL_MATRIX[3].xyz).
vec3 fow_vertex(bool shown, vec3 v) { return shown ? v : vec3(0.0); }
