shader_type spatial;
render_mode cull_back;
// The military flag: house_soldierflag.fx (sadk-resurrected docs/sim/rendering.md §3.9 "Military flags"), z test and
// write, no blending, no alpha test.
//     vertex (CalcBigFlagVertexPos, model space): s = 0.14 * saturate(x*x + z*z - 0.02)
//              w = WORLD._41 + WORLD._43 + 0.5x + 0.5y + TIMER.y,  c = 0.5 + 0.5 cos(4w)
//              z -= s * c;  y += s * (1 - c)
//     pixel:   base = tex(uv0);  base.rgb = lerp(flagColor * 1.8, base.rgb, base.a)      alpha 0 = the owner's colour
//              over = tex(uv1);  rgb = lerp(base.rgb, over.rgb, over.a) * D;  a = 1
// The original's model and world z are Godot's negated (sadk/axes.gdshaderinc); its timer is the presentation clock
// (sadk_time, renderer.md §7.3). The owner's colour is per building: a copy of the material per colour
// (BuildingVisuals.FlagMaterial).
#include "vfs://shaders/sadk/globals.gdshaderinc"
#include "vfs://shaders/sadk/gamma.gdshaderinc"
#include "vfs://shaders/sadk/axes.gdshaderinc"
#include "vfs://shaders/sadk/mirror.gdshaderinc"
#include "vfs://shaders/sadk/fog.gdshaderinc"
#include "vfs://shaders/fow/fow.gdshaderinc"
#include "vfs://shaders/sadk/light_original.gdshaderinc"
#include "vfs://shaders/sadk/ground_cover.gdshaderinc"
uniform sampler2D flag_tex : filter_linear_mipmap_anisotropic, repeat_enable;
uniform vec3 flag_color = vec3(1.0);
varying vec3 v_world;

void vertex() {
	vec3 p = sadk_to_d3d(VERTEX);
	vec3 origin = sadk_to_d3d(MODEL_MATRIX[3].xyz);
	float s = 0.14 * clamp(-0.02 + dot(p.xz, p.xz), 0.0, 1.0);
	float w = origin.x + origin.z + p.x * 0.5 + p.y * 0.5 + sadk_time;
	float c = 0.5 + 0.5 * cos(w * 4.0);
	p.z -= s * c;
	p.y += s * (1.0 - c);
	VERTEX = sadk_from_d3d(p);
	vec3 nw = sadk_object_normal(MODEL_MATRIX, NORMAL);
	v_factor = vec3(1.0);
	v_normal = nw;
	v_normal_len = length(nw);
	v_direct = original_direct(nw, v_factor, SADK_LIGHT_COLOR);
	v_world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
	if (sadk_is_mirror_pass(CAMERA_VISIBLE_LAYERS) && v_world.y < sadk_water_level) discard;
	vec4 base = texture(flag_tex, UV);
	base.rgb = mix(flag_color * 1.8, base.rgb, base.a);
	vec4 over = texture(flag_tex, UV2);
	ALBEDO = sadk_lin(mix(base.rgb, over.rgb, over.a));
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	FOG = sadk_fog_fow(VERTEX, CAMERA_VISIBLE_LAYERS, v_world);
}
