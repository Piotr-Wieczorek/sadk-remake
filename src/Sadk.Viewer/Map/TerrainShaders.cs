using Godot;

namespace Sadk.Viewer.Map;

/// Ports of `terrain_shader.fx` (rendering.md §3.4) and `water_shader.fx` (§3.5) to Godot shaders.
/// The original computes in gamma space; these do the same and convert the result to linear for Godot.
/// The terrain is lit by the original's model (OriginalLight); the water computes its own light, as the original.
public static class TerrainShaders
{
    static string Terrain(bool blend) => (blend ? "#define BLEND\n" : "") + """
shader_type spatial;
#ifdef BLEND
render_mode blend_mix, depth_draw_never, diffuse_lambert;
uniform sampler2D mask_tex : filter_linear_mipmap, repeat_enable;
#else
render_mode diffuse_lambert;
#endif
uniform sampler2D diffuse_tex : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D normal_tex : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool has_normal;
uniform vec2 tex_scale = vec2(1.0);
uniform vec2 nrm_scale = vec2(1.0);
uniform int type;
uniform vec2 spec;
uniform float water_y = -0.1;
varying vec3 wpos;
""" + OriginalLight.LightFunction + """

vec3 lin(vec3 c) { return pow(max(c, vec3(0.0)), vec3(2.2)); }

void vertex() { wpos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz; }

void fragment() {
	// The reflection camera sits below the water: draw only what is above it (the original's user clip plane 0).
	if (CAMERA_POSITION_WORLD.y < water_y && wpos.y < water_y) discard;
	vec3 p = vec3(wpos.x, wpos.y, -wpos.z);         // the original's left-handed world
	vec2 uv = p.xz * tex_scale;                      // TEXCOORD0 = world x, z through the texScale matrix
	if (type == 1 && p.y < -0.15) {                  // BaseLayerCaustics: wobble under water
		float s = 0.008 * clamp(-p.y * 1.42, 0.0, 1.0);
		uv += s * vec2(sin((TIME + (p.z + p.y) / 0.4) * 2.25), sin((TIME + (p.x + p.y) / 0.4) * 2.25));
	}
	if (type == 2) uv.y += sin((TIME + (p.x + p.y) * 0.1) * 1.5) * 0.004;
	vec4 d = texture(diffuse_tex, uv);
	vec3 rgb = d.rgb;
#ifdef BLEND
	vec4 mask = texture(mask_tex, UV2 + 0.5 / vec2(textureSize(mask_tex, 0)));
	rgb = clamp(rgb + (mask.r * 2.0 - 1.0), 0.0, 1.0);   // the mask's red channel brightens or darkens the seam
	ALPHA = mask.a;
#endif
	vec4 nm = vec4(0.5, 0.5, 1.0, 0.0);
	if (has_normal) { nm = texture(normal_tex, p.xz * nrm_scale); NORMAL_MAP = nm.rgb; }
	ROUGHNESS = 1.0;
	SPECULAR = type == 3 ? clamp(spec.x * nm.a, 0.0, 1.0) : 0.0;
	if (type == 4 || type == 5) {                    // lava: glowing where the diffuse alpha is set
		vec2 luv = type == 5 ? uv + vec2(0.0, fract(TIME * 0.1)) : uv + 0.04 * sin(TIME * 2.25 + uv.yx * 6.28) - 0.02 * sin(TIME * 1.3 + uv * 6.28);
		vec3 lava = mix(vec3(1.0, 0.3, 0.0), vec3(1.0, 0.7, 0.4), texture(diffuse_tex, luv).a);
		ALBEDO = lin(rgb * (1.0 - d.a));
		EMISSION = lin(lava) * d.a;
	} else if (type == 1) {                          // under-water tint: lerp(vertexColour, lit, vertexAlpha)
		ALBEDO = lin(rgb) * COLOR.a;
		EMISSION = lin(COLOR.rgb) * (1.0 - COLOR.a);
	} else {
		ALBEDO = lin(rgb * COLOR.rgb);
	}
}
""";

    public static readonly Shader Solid = new() { Code = Terrain(false) };
    public static readonly Shader Blend = new() { Code = Terrain(true) };

    /// `Water_PS_2_0`, unexplored parts left out. Without `use_mirror` the branch for hardware without a reflection
    /// target; with it the mirror branch, sampling the reflection camera's picture at the projected position plus
    /// `reflectionNoise * N.xz` in projective coordinates (the original's g_MirrorTex and tex2Dproj).
    /// The sky. Default: the map's skydome texture as an endless cloud layer above the camera, so it reaches the
    /// horizon, where it fades into a haze of the map's background colour over a horizon-to-zenith gradient (the
    /// remake's own design; the sky is presentation only). With `original_sky`: the original's sky plane
    /// (rendering.md §3.13, SkyRenderer::BuildGeometry S 006af490, BeginSkydomePass S 006af260), a dome
    /// y = -(x^2 + z^2) / 5010 over a 633-unit square whose apex sits 15 units above the main camera's eye, found per
    /// pixel by intersecting the view ray with it; outside the square the background colour, which cuts the water's
    /// reflection off at a hard edge.
    public static readonly Shader Sky = new()
    {
        Code = """
shader_type sky;
uniform sampler2D sky_tex : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool has_tex = false;
uniform vec3 background : source_color;
uniform vec2 rot = vec2(1.0, 0.0);   // cos, sin of the skydome's rotation
uniform vec3 apex;                   // the main camera's eye + (0, 15, 0)
uniform float span = 632.8;
uniform float outer = 5010.0;
uniform bool original_sky = false;
uniform float cloud_height = 15.0;   // the layer's height above the eye, as the original dome's apex
uniform float haze = 0.22;           // how far above the horizon the clouds have faded in

vec4 clouds(vec2 grid, float time) { // grid = position / span: the original's 7-fold tiling and scroll
	vec2 uv = vec2(7.0 * grid.x, 7.0 * (1.0 - grid.y));
	uv = vec2(uv.x * rot.x - uv.y * rot.y, uv.x * rot.y + uv.y * rot.x) + vec2(time * 0.015, time * 0.005);
	return texture(sky_tex, uv);
}

vec3 layered_sky(vec3 d, float time) {
	float up = d.y;
	vec3 zenith = background * vec3(0.72, 0.84, 1.0);
	vec3 col = mix(background, zenith, sqrt(clamp(up, 0.0, 1.0)));
	if (has_tex && up > 0.0) {
		vec2 p = d.xz / max(up, 0.01) * cloud_height;      // where the ray meets the layer, relative to the eye
		vec4 tx = clouds(vec2(p.x, -p.y) / span + 0.5, time);
		col = mix(col, tx.rgb, tx.a * smoothstep(0.0, haze, up));
	}
	return col;
}

vec3 dome_sky(vec3 pos, vec3 d, float time) {
	vec3 o = pos - apex;                            // dome space: y = -(x^2 + z^2) / outer
	float a = (d.x * d.x + d.z * d.z) / outer;
	float b = d.y + 2.0 * (o.x * d.x + o.z * d.z) / outer;
	float c = o.y + (o.x * o.x + o.z * o.z) / outer;
	float t = -1.0;
	if (abs(a) < 1e-9) { if (abs(b) > 1e-9) t = -c / b; }
	else {
		float disc = b * b - 4.0 * a * c;
		if (disc >= 0.0) {
			float s = sqrt(disc), t0 = (-b - s) / (2.0 * a), t1 = (-b + s) / (2.0 * a);
			t = min(t0, t1) > 0.0 ? min(t0, t1) : max(t0, t1);
		}
	}
	vec3 col = background;
	if (has_tex && t > 0.0) {
		vec3 p = o + t * d;
		vec2 g = vec2(p.x, -p.z) / span + 0.5;
		if (all(greaterThanEqual(g, vec2(0.0))) && all(lessThanEqual(g, vec2(1.0)))) {
			vec4 tx = clouds(g, time);
			col = mix(background, tx.rgb, tx.a);
		}
	}
	return col;
}

void sky() {
	COLOR = original_sky ? dome_sky(POSITION, EYEDIR, TIME) : layered_sky(EYEDIR, TIME);
}
""",
    };

    public static readonly Shader Water = new()
    {
        Code = """
shader_type spatial;
render_mode unshaded, blend_mix, depth_draw_never, cull_disabled, shadows_disabled;
uniform sampler2D normal0 : filter_linear_mipmap, repeat_enable;
uniform sampler2D normal1 : filter_linear_mipmap, repeat_enable;
uniform sampler2D overlay : filter_linear, repeat_disable;     // "WorldElevationMap": blue = 1 - relative depth
uniform vec3 water_color;
uniform vec3 wave_color;
uniform vec2 opacity;
global uniform vec3 sadk_light_dir;      // direction the light travels, original's world
global uniform vec3 sadk_light_color;
global uniform vec3 sadk_ambient;
uniform bool use_mirror = false;
uniform sampler2D mirror_tex : filter_linear, repeat_disable;
uniform mat4 mirror_vp;        // view-projection of the reflection camera
uniform vec2 reflection_noise;
uniform float reflection_factor;
uniform vec4 tex_rot;          // cos, sin of tex0Rot, tex1Rot
uniform vec4 phase;            // phaseSpeed0, phaseSpeed1
uniform vec4 overlay_map;      // u = x * .x + .y ; v = z * .z + .w
varying vec3 wpos;

void vertex() { wpos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz; }

vec2 rot(vec2 v, float c, float s) { return vec2(v.x * c - v.y * s, v.x * s + v.y * c); }

void fragment() {
	vec3 p = vec3(wpos.x, wpos.y, -wpos.z);
	vec3 cam = vec3(CAMERA_POSITION_WORLD.x, CAMERA_POSITION_WORLD.y, -CAMERA_POSITION_WORLD.z);
	vec2 t0 = rot(p.xz * vec2(0.19, 0.17) * 0.3, tex_rot.x, tex_rot.y) + TIME * phase.xy;
	vec2 t1 = rot(p.zx * vec2(0.23, 0.19) * 0.3, tex_rot.z, tex_rot.w) + TIME * phase.zw;
	vec3 V = normalize(cam - p);
	vec3 N0 = 2.0 * texture(normal0, t0 * 1.7).rgb - 1.0;
	vec3 N1 = 2.0 * texture(normal1, t1 * 1.6).rgb - 1.0;
	vec3 N = normalize(N0.xzy * N1.xzy * 2.0);
	vec3 L = -sadk_light_dir;
	vec3 D = mix(1.0, 0.4, clamp(dot(L, N), 0.0, 1.0)) * sadk_light_color + sadk_ambient;
	vec3 C = mix(wave_color, water_color, N.y);
	vec3 M = vec3(1.0);
	if (use_mirror) {
		vec4 c = mirror_vp * vec4(wpos, 1.0);
		vec2 m = vec2(0.5 * c.x + 0.5 * c.w, -0.5 * c.y + 0.5 * c.w) + reflection_noise * N.xz;
		M = texture(mirror_tex, m / c.w).rgb;                       // the viewport's picture is sRGB, as the formula wants
	}
	vec3 rgb = use_mirror ? clamp(D, 0.0, 1.0) * mix(C, M, reflection_factor * D.r) : D * C;
	vec3 h = normalize(normalize(L) + V);
	float S = clamp(pow(max(dot(h, N), 0.0), 8.0), 0.0, 1.0) * 0.4;
	float a = (M.r + 0.15) * clamp(opacity.y - abs(V.y) * opacity.x, 0.0, 1.0);
	vec4 hm = texture(overlay, vec2(p.x * overlay_map.x + overlay_map.y, p.z * overlay_map.z + overlay_map.w));
	a += S * 0.6;
	a *= clamp(1.2 - hm.b, 0.0, 1.0);
	ALBEDO = pow(max(rgb, vec3(0.0)), vec3(2.2));
	ALPHA = clamp(a, 0.0, 1.0);
}
""",
    };
}
