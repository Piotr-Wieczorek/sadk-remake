// A kind of weather's particles (docs/remake/renderer.md §11.3; the remake's own: the original keeps an environment particle layer
// it never makes, rendering.md §3.13): quads of a MultiMesh (Weather.WeatherLayer) whose places come from their instance's number,
// the layer's clock, the wind and the box around the camera, wrapped into the box so they never run out; faded at the box's sides
// so the wrap is not seen. A long particle (rain) stands along its fall and turns to the camera about it, a round one (snow, dust,
// fog) faces the camera. The values are the weather table's (shaders/weather/weather.xml), the box, the wind and the clock the
// layer's. Unshaded: coloured by the environment's light (lit), fogged as every world pass.
shader_type spatial;
render_mode unshaded, blend_mix, depth_draw_never, cull_disabled, shadows_disabled, world_vertex_coords;
#include "../sadk/globals.gdshaderinc"
#include "../sadk/gamma.gdshaderinc"
#include "../sadk/fog.gdshaderinc"

uniform vec3 color = vec3(1.0);
uniform vec2 size = vec2(0.1, 0.1);   // half the width and half the length of a particle, world units
uniform float fall = 1.0;             // how fast it falls, world units per second
uniform float alpha = 0.5;
uniform float softness = 0.6;         // 0: a hard edge, 1: soft to the middle
uniform float sway = 0.0;             // how far it drifts from side to side, world units
uniform float spin = 1.0;             // how fast it drifts, radians per second
uniform float lit = 1.0;              // how much the environment's light colours it (0: its own colour)
// the layer's, every frame
uniform vec3 centre;
uniform vec3 box = vec3(60.0, 40.0, 60.0);
uniform vec2 wind;                    // world units per second, Godot's x and z
uniform float scale = 1.0;            // grows with the zoom
uniform float time;
uniform float strength = 1.0;

varying float edge;

float weather_hash(uint n) {
	n = (n << 13u) ^ n;
	n = n * (n * n * 15731u + 789221u) + 1376312589u;
	return float(n & 0x7fffffffu) / 2147483647.0;
}

void vertex() {
	uint id = uint(INSTANCE_ID);
	vec3 r = vec3(weather_hash(id * 4u + 1u), weather_hash(id * 4u + 2u), weather_hash(id * 4u + 3u));
	vec3 v = vec3(wind.x, -fall, wind.y);
	vec3 p = r * box + v * time * (0.85 + 0.3 * weather_hash(id * 4u + 4u));
	vec3 lo = centre - 0.5 * box;
	p = lo + mod(p - lo, box);
	float ph = r.x * 6.2831853 + time * spin;
	p.xz += sway * vec2(sin(ph), cos(0.7 * ph));
	vec3 q = abs(p - centre) / (0.5 * box);
	edge = (1.0 - smoothstep(0.7, 1.0, max(q.x, q.z))) * (1.0 - smoothstep(0.8, 1.0, q.y));
	vec3 cam = INV_VIEW_MATRIX[3].xyz;
	vec3 to_cam = normalize(cam - p);
	vec3 axis = INV_VIEW_MATRIX[1].xyz, side = INV_VIEW_MATRIX[0].xyz;
	if (size.y > 1.5 * size.x && length(v) > 0.001) {
		axis = normalize(v);
		vec3 s = cross(axis, to_cam);
		side = length(s) > 1e-4 ? normalize(s) : side;
	}
	vec2 corner = VERTEX.xy;          // the quad's corner, -1..1
	VERTEX = p + (side * corner.x * size.x + axis * corner.y * size.y) * scale;
	NORMAL = to_cam;
}

void fragment() {
	float d = length(UV * 2.0 - 1.0);
	float a = 1.0 - smoothstep(1.0 - softness, 1.0, d);
	vec3 rgb = mix(color, color * clamp(sadk_ambient + sadk_light_color, 0.0, 1.0), lit);
	ALBEDO = sadk_lin(rgb);
	ALPHA = clamp(a * alpha * edge * mix(0.6, 1.0, strength), 0.0, 1.0);
	FOG = sadk_fog(VERTEX, CAMERA_VISIBLE_LAYERS);
}
