shader_type particles;
// One effect file's particles (sadk-resurrected docs/sim/particles.md §3.3 - §3.7; docs/remake/renderer.md §16), in the
// original's closed form: nothing is integrated, every frame derives each particle's cycle from the time since the
// emitter's start, so Godot may skip an emitter while it is out of view and the particles are where they would be when it
// comes back. The emitter (EffectEmitter.cs) sets the definition's values once at the start.
//   particle n (of the file's pool) begins its first cycle at s0 = (n + 1) spawn + max(0, spawn ± spawnVar) (Restart
//   S 004f04b0); it keeps its ttl and size (Particle::Spawn S 004f1660) and draws position, velocity and colour again
//   for every cycle k (Particle::Update S 004f16c0); a cycle that starts at s is shown when trunc(s0 / ttl) + k <
//   maxLoops (maxLoops > 0) and when it starts while the emitter emits (emit_from <= s < emit_until).
//   Within a cycle at t = age / ttl - k (ApplyCurves S 004f1960): velocity = v fVel(t), size = s fSize(t),
//   rgb = c.rgb fColour(t), a = c.a fOpacity(t), position = start + velocity t ttl (not an integral).
// The random draws are base + var (2r - 1) as the original's (§3.3), but from a hash of (emitter, particle, cycle, draw),
// not from the original's generator sequence, which depends on the frame cadence and need not be reproduced (§8).
// The particle's start point and velocity are taken from the emitter's place and rotation when a cycle begins
// (Particle::Update S 004f16c0 draws them through R(q), §3.3), so a born particle neither follows a moving emitter (§3.5)
// nor turns with a turning one. Positions are in Godot's axes; the definition's vectors are in the original's (z negated).
// Outputs for the draw pass: TRANSFORM = the quad's axes times the size at the particle's position (zero for a hidden
// particle), COLOR = the curved colour (unclamped; the draw pass clamps after the distance fade), CUSTOM.x = t,
// CUSTOM.z = the emitter's height this frame (the volume pass's box).
render_mode disable_velocity, disable_force;
#include "vfs://shaders/sadk/globals.gdshaderinc"

uniform float start_time;                 // sadk_time at the start (both wrap at an hour)
uniform float emit_from = 0.0;            // seconds after the start: cycles beginning in [emit_from, emit_until) show
uniform float emit_until = 1e30;
uniform int pool = 1;                     // the file's particleCount
uniform int amount = 1;                   // the particles drawn (a lower detail spreads them over the pool)
uniform int max_loops = 0;
uniform uint seed = 0u;                   // differs per emitter
uniform bool billboard = true;            // camera-facing; else flat along the horizontal motion
uniform vec3 pos; uniform vec3 pos_var;
uniform vec3 vel; uniform vec3 vel_var;
uniform float size = 1.0; uniform float size_var;
uniform float ttl = 3.0; uniform float ttl_var;
uniform float spawn = 0.25; uniform float spawn_var;
uniform vec4 color = vec4(1.0); uniform vec4 color_var;
// the four curves (§2.5): type ids, then the properties in file order (p0..p3 and, for the hermite, tension and bias;
// the noise curves: phase, scale, bias and the integer offset)
uniform ivec4 curve_type;
uniform ivec4 curve_offset;
uniform vec4 vel_a; uniform vec2 vel_b;
uniform vec4 size_a; uniform vec2 size_b;
uniform vec4 colour_a; uniform vec2 colour_b;
uniform vec4 opacity_a; uniform vec2 opacity_b;

uint pfx_hash(uint x) {
	x ^= x >> 16u; x *= 0x7feb352du;
	x ^= x >> 15u; x *= 0x846ca68bu;
	x ^= x >> 16u;
	return x;
}

// one draw r in 0..1 for particle n, cycle k, draw slot j
float pfx_unit(uint n, uint k, uint j) {
	return float(pfx_hash(seed ^ pfx_hash(n * 0x9e3779b9u ^ pfx_hash(k * 0x85ebca6bu + j)))) / 4294967295.0;
}

float pfx_draw(float base, float var, uint n, uint k, uint j) { return base + var * (2.0 * pfx_unit(n, k, j) - 1.0); }

vec3 pfx_draw3(vec3 base, vec3 var, uint n, uint k, uint j) {
	return vec3(pfx_draw(base.x, var.x, n, k, j), pfx_draw(base.y, var.y, n, k, j + 1u), pfx_draw(base.z, var.z, n, k, j + 2u));
}

// Math_FastCosLut S 006e8a50: a cosine quantised to 256 steps per turn
float pfx_cos_lut(float x) { return cos(round(x * 40.743664) * (6.2831853 / 256.0)); }

// the noise lattice of S 004f2620 / S 004f2830 (32-bit wrapping), values in (0.875, 1]
float pfx_lattice(int j) {
	uint n = uint(j) * 0x3au;
	n ^= n << 13u;
	return 1.0 - float((n * (n * n * 0x3d73u + 0xc0ae5u) + 0x208dd0du) & 0x7ffffffu) / 1073741824.0;
}

// f(t) of one curve (§3.6; ParticleCurves.cs holds the same formulas)
float pfx_curve(int type, vec4 a, vec2 b, int offset, float t) {
	if (type == 1) return a.x + (a.y - a.x) * t;
	if (type == 2) return a.x + (a.y - a.x) * (1.0 - pfx_cos_lut(3.14159265 * t)) * 0.5;
	if (type == 3) {
		float c3 = a.w - a.z - a.y + a.x, c2 = a.y - a.x - c3, c1 = a.z - a.y;
		return a.x + c1 * t + c2 * t * t + c3 * t * t * t;
	}
	if (type == 4) {
		float k = (1.0 - b.x) * 0.5;
		float m0 = k * (1.0 + b.y) * (a.x - a.y) + k * (1.0 - b.y) * (a.w - a.x);
		float m1 = k * (1.0 + b.y) * (a.w - a.x) + k * (1.0 - b.y) * (a.z - a.w);
		float t2 = t * t, t3 = t2 * t;
		return a.x * (2.0 * t3 - 3.0 * t2 + 1.0) + m0 * (t3 - 2.0 * t2 + t) + m1 * (t3 - t2) + a.z * (3.0 * t2 - 2.0 * t3);
	}
	if (type == 5 || type == 6) {
		float x = a.x * t;
		int i = int(x);
		float f = x - float(i);
		float w = type == 5 ? f : (1.0 - cos(3.14159265 * f)) * 0.5;
		return ((1.0 - w) * pfx_lattice(i + offset) + w * pfx_lattice(i + offset + 1)) * a.y + a.z;
	}
	return a.x;
}

vec3 pfx_godot(vec3 v) { return vec3(v.x, v.y, -v.z); }

void start() {
	CUSTOM = vec4(0.0, 0.0, EMISSION_TRANSFORM[3].y, 0.0);
	TRANSFORM = mat4(vec4(0.0), vec4(0.0), vec4(0.0), vec4(EMISSION_TRANSFORM[3].xyz, 1.0));
}

void process() {
	// the emitter's height for the volume pass's box (pass_volume.gdshader)
	CUSTOM.z = EMISSION_TRANSFORM[3].y;
	float elapsed = mod(sadk_time - start_time + 3600.0, 3600.0);
	uint n = uint(int(INDEX) * pool / max(amount, 1));
	// per particle, kept for its whole life: ttl (clamped at 0.1), the first delay (clamped at 0), the size
	float life = max(pfx_draw(ttl, ttl_var, n, 0u, 0u), 0.1);
	float s0 = float(n + 1u) * spawn + max(pfx_draw(spawn, spawn_var, n, 0u, 1u), 0.0);
	float start_size = pfx_draw(size, size_var, n, 0u, 2u);
	float age = elapsed - s0;
	float k = floor(age / life);
	float begins = s0 + k * life;
	bool shown = age >= 0.0 && begins >= emit_from && begins < emit_until
		&& (max_loops <= 0 || floor(s0 / life) + k < float(max_loops));
	if (!shown) {
		TRANSFORM = mat4(vec4(0.0), vec4(0.0), vec4(0.0), vec4(EMISSION_TRANSFORM[3].xyz, 1.0));
		COLOR = vec4(0.0);
	} else {
		uint cyc = uint(k) + 1u;
		// a new cycle takes the emitter's place and rotation of now: its start point and its velocity, kept for the cycle
		if (CUSTOM.y != k + 1.0) {
			CUSTOM.y = k + 1.0;
			mat3 turn = mat3(normalize(EMISSION_TRANSFORM[0].xyz), normalize(EMISSION_TRANSFORM[1].xyz), normalize(EMISSION_TRANSFORM[2].xyz));
			USERDATA1 = vec4(EMISSION_TRANSFORM[3].xyz + turn * pfx_godot(pfx_draw3(pos, pos_var, n, cyc, 3u)), 0.0);
			USERDATA2 = vec4(turn * pfx_godot(pfx_draw3(vel, vel_var, n, cyc, 6u)), 0.0);
		}
		vec3 p0 = USERDATA1.xyz;
		vec3 v0 = USERDATA2.xyz;
		vec4 c0 = vec4(pfx_draw3(color.rgb, color_var.rgb, n, cyc, 9u), pfx_draw(color.a, color_var.a, n, cyc, 12u));
		float t = age / life - k;
		vec3 v = v0 * pfx_curve(curve_type.x, vel_a, vel_b, curve_offset.x, t);
		float s = start_size * pfx_curve(curve_type.y, size_a, size_b, curve_offset.y, t);
		COLOR = vec4(c0.rgb * pfx_curve(curve_type.z, colour_a, colour_b, curve_offset.z, t),
		             c0.a * pfx_curve(curve_type.w, opacity_a, opacity_b, curve_offset.w, t));
		vec3 p = p0 + v * (t * life);
		vec3 ax = vec3(s, 0.0, 0.0), ay = vec3(0.0, s, 0.0), az = vec3(0.0, 0.0, s);
		if (!billboard) {
			// BuildDirectionalVertices S 004f43d0: axes up x d and d, d the horizontal direction of the curved velocity
			// ((0, 0, 1) in the original's axes when it has none)
			vec2 h = vec2(v.x, v.z);
			vec3 d = dot(h, h) > 0.0 ? normalize(vec3(h.x, 0.0, h.y)) : vec3(0.0, 0.0, -1.0);
			ax = vec3(-d.z, 0.0, d.x) * s;
			ay = d * s;
			az = vec3(0.0, s, 0.0);
		}
		TRANSFORM = mat4(vec4(ax, 0.0), vec4(ay, 0.0), vec4(az, 0.0), vec4(p, 1.0));
		CUSTOM.x = t;
	}
}
