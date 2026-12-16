// A map object's far picture (the remake's own, docs/remake/renderer.md §12 "Impostors"; Objects/ObjectImpostors.cs): a quad
// facing the camera of the pass (the sun's in the shadow pass, so the shadow is the outline seen from the sun), showing the
// view of the element's baked hemi-octahedral atlas nearest to the direction it is seen from in the model's axes, cut to
// the rectangle the view covers and laid through the model's transform (its own three scales and turn). The quad stands in
// front of the element's bounding sphere, toward the camera, so the ground, the water and the object's own shadow do not
// cut into it; its size is kept on screen. It is lit per pixel as the
// mesh is (light_original: ambient + N . L times the light factor times the shadow) from the baked normal and light factor,
// darkened by the ground's occlusion at the object's place by the baked model height as the mesh's foot and turned into
// the water haze by that height (the kinds that have them), cut at the water by that height (clip_water elements;
// everything in the mirror), fogged and hidden by the fog
// of war as the mesh, and cross-faded with the mesh by the ordered dither over the distance band (common.gdshaderinc,
// object_far).
// The mesh's quad: four corners whose UV (0..1) says the corner; its transform is the object's own (the batch's instance).
// The wrappers: impostor.gdshader, and impostor_depth.gdshader (SADK_IMPOSTOR_DEPTH) for the kinds with the water haze,
// whose pixels take the depth of the model's point at the height the picture shows, so the water surface covers what
// lies under it as it covers the mesh's (a depth written per pixel costs the early depth test: 3 to 5 ms at 12 to 20
// notches out on integrated graphics when every picture writes it).
#include "vfs://shaders/objects/common.gdshaderinc"
// the ground's occlusion and the water haze as functions alone: Forward+ allows the shader few varyings
#include "vfs://shaders/terrain/occlusion.gdshaderinc"
#include "vfs://shaders/sadk/light_original.gdshaderinc"
#define SADK_HAZE_FUNCTIONS_ONLY
#include "vfs://shaders/sadk/haze.gdshaderinc"

uniform sampler2D impostor_colour : filter_linear_mipmap, repeat_disable;
uniform sampler2D impostor_normal : filter_linear_mipmap, repeat_disable;
uniform sampler2D impostor_light : hint_default_white, filter_linear_mipmap, repeat_disable;
uniform sampler2D impostor_height : hint_default_black, filter_linear_mipmap, repeat_disable;
// the atlas's views per side, and the finest mip level that still keeps one view in its own texels
uniform int impostor_frames = 8;
uniform float impostor_max_lod = 6.0;
// xyz: the centre of the model's bounds in model space; w: half the side of a view's square in model units
uniform vec4 impostor_square = vec4(0.0, 0.0, 0.0, 1.0);
// per view (row by row): the rectangle of its square the model covers (u0, v0, u1, v1; v downward)
uniform vec4 impostor_rects[64];
// the model height range of the height picture; whether the kind darkens its foot by the ground's occlusion
uniform vec2 impostor_height_range = vec2(0.0, 1.0);
uniform bool impostor_has_height = false;
uniform bool impostor_ground_occlusion = false;
// the kind's water haze (haze.gdshaderinc; its own uniforms, copied by ObjectImpostors): the lower the pixel, the more of it
uniform bool impostor_haze = false;
uniform vec3 haze_top = vec3(0.0);
uniform vec3 haze_bottom = vec3(0.0);
uniform float haze_max = 1.0;

varying vec2 v_uv;
// the bake's view axes (right, up, toward the camera) through the model's transform: a baked normal's components
varying vec3 v_right;
varying vec3 v_up;
varying vec3 v_toward;
varying float v_far;
varying vec3 v_origin;
varying float v_scale_y;

// a direction of the upper hemisphere (y >= 0) to the unit square: the octahedron's upper half seen from above, turned 45°
vec2 impostor_hemi_oct(vec3 d) {
	vec3 a = d / (abs(d.x) + abs(d.y) + abs(d.z));
	return vec2(a.x + a.z, a.z - a.x) * 0.5 + 0.5;
}

void vertex() {
	vec3 origin = MODEL_MATRIX[3].xyz;
	mat3 m = mat3(MODEL_MATRIX);
	vec3 centre = (MODEL_MATRIX * vec4(impostor_square.xyz, 1.0)).xyz;
	bool ortho = PROJECTION_MATRIX[3][3] > 0.5;
	// the direction toward the camera: an orthographic pass (the sun's shadow) looks along one direction
	vec3 toward = ortho ? -CAMERA_DIRECTION_WORLD : normalize(CAMERA_POSITION_WORLD - centre);
	// the direction in the model's own axes (its turn and its three scales taken out); from below the horizon (the
	// mirror's camera) the side view
	vec3 local = inverse(m) * toward;
	local.y = max(local.y, 0.0);
	local = dot(local, local) < 1e-12 ? vec3(0.0, 1.0, 0.0) : normalize(local);
	float n = float(impostor_frames);
	vec2 frame = clamp(floor(impostor_hemi_oct(local) * n), vec2(0.0), vec2(n - 1.0));
	vec4 rect = impostor_rects[int(frame.y) * impostor_frames + int(frame.x)];
	vec2 f = vec2(mix(rect.x, rect.z, UV.x), mix(rect.w, rect.y, UV.y));
	v_uv = (frame + f) / n;
	// the view's axes in the model's space as the bake turns them (ObjectImpostors.ViewTurn)
	vec3 r = cross(vec3(0.0, 1.0, 0.0), local);
	r = dot(r, r) < 1e-8 ? vec3(1.0, 0.0, 0.0) : normalize(r);
	vec3 u = cross(local, r);
	// The quad is laid in the model's space across the view and goes through the model's transform: an affine map keeps
	// a parallel view, so the picture shows the model as its own scales and turn draw it. It stands where the view line
	// leaves the model's bounding sphere toward the camera, scaled so that it keeps its size on screen.
	vec3 front = (MODEL_MATRIX * vec4(impostor_square.xyz + local * impostor_square.w, 1.0)).xyz;
	float d = max(distance(CAMERA_POSITION_WORLD, centre), 1e-3);
	float keep = ortho ? 1.0 : max(d - distance(front, centre), 1e-3) / d;
	vec3 p = front + m * ((r * (2.0 * f.x - 1.0) + u * (1.0 - 2.0 * f.y)) * impostor_square.w) * keep;
	v_far = object_far(MODEL_MATRIX);
	// fog of war: not drawn in a block not revealed; nor while its mesh is drawn whole
	VERTEX = fow_block_shown(origin, CAMERA_VISIBLE_LAYERS) && v_far > 0.0 ? p : origin;
	NORMAL = toward;
	world_pos = VERTEX;
	v_right = m * r;
	v_up = m * u;
	v_toward = m * local;
	v_origin = origin;
	v_scale_y = length(m[1]);
}

void fragment() {
	// the mesh's pixels keep the dither at or above the far factor, the picture's take the rest
	if (object_dither(FRAGCOORD.xy) >= v_far) discard;
	float lod = clamp(textureQueryLod(impostor_colour, v_uv).y, 0.0, impostor_max_lod);
	// the height over the model's origin the pixel shows, in the world: the cut at the water and the ground's occlusion
	float above = mix(impostor_height_range.x, impostor_height_range.y, textureLod(impostor_height, v_uv, lod).r) * v_scale_y;
	if (impostor_has_height && (clip_water || sadk_is_mirror_pass(CAMERA_VISIBLE_LAYERS))) {
		if (v_origin.y + above < sadk_water_level) discard;
	} else if (object_clipped(CAMERA_VISIBLE_LAYERS)) discard;
#ifdef SADK_IMPOSTOR_DEPTH
	// The pixel's depth is the model's: the point of its view line at the height the picture shows (the quad itself stands
	// in front of the model), so the ground, the water surface and other objects cover the picture where they cover the
	// mesh (a rock's base under the water lies under it).
	vec3 q = world_pos;
	vec3 ray = PROJECTION_MATRIX[3][3] > 0.5 ? CAMERA_DIRECTION_WORLD : q - CAMERA_POSITION_WORLD;
	vec3 surface = abs(ray.y) > 1e-4 ? q + ray * ((v_origin.y + above - q.y) / ray.y) : q;
	vec4 clip = PROJECTION_MATRIX * (VIEW_MATRIX * vec4(surface, 1.0));
	DEPTH = clip.z / clip.w;
#endif
	vec4 c = textureLod(impostor_colour, v_uv, lod);
	vec3 nb = textureLod(impostor_normal, v_uv, lod).xyz * 2.0 - 1.0;
	nb = dot(nb, nb) < 1e-8 ? vec3(0.0, 0.0, 1.0) : normalize(nb);
	vec3 f = textureLod(impostor_light, v_uv, lod).rgb;
	// the model's normal through the model's transform, as the mesh's (sadk_object_normal: the mesh normal times
	// normal_scale is about one unit long in the model, so the transform's scale makes its length)
	vec3 nw = v_right * nb.x + v_up * nb.y + v_toward * nb.z;
	v_normal = nw;
	v_normal_len = length(nw);
	v_factor = f;
	v_direct = original_direct(nw, f, SADK_LIGHT_COLOR);
	float occlusion = impostor_ground_occlusion ? sadk_object_occlusion_gamma(v_origin, above) : 1.0;
	ALBEDO = sadk_lin(c.rgb * occlusion);
	if (impostor_haze) {
		// lerp(hazeColour, lit, hazeA) as the kind's pass: the lit part through ALBEDO, the haze as emission
		float a = sadk_haze_amount(v_origin.y + above, haze_max);
		ALBEDO *= a;
		EMISSION = sadk_lin(sadk_haze_colour(haze_top, haze_bottom, a)) * (1.0 - a);
	}
	ALPHA = c.a;
	ALPHA_SCISSOR_THRESHOLD = 0.5;
	ALPHA_ANTIALIASING_EDGE = 0.3;
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	FOG = sadk_fog_fow(VERTEX, CAMERA_VISIBLE_LAYERS, world_pos);
}
