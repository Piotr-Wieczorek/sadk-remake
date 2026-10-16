// GPU skinning from an animation texture (docs/remake/renderer.md §9). A skeleton's clips are baked once on the CPU
// (Core.Game's BakedSkeleton): per frame (a clip's key) and bone the skin matrix inverseBind × world in model space, as
// three RGBA32F texels holding its columns (x' = dot(column0, (x, y, z, 1))); frames lie side by side in rows of the texture,
// anim_frames_per_row per row. The clip table holds per clip its first frame, key count and length in seconds.
//
// Per instance (Core.Game's CharacterInstance; the Compatibility renderer hands COLOR and INSTANCE_CUSTOM over as half
// floats, which the layout survives):
//     INSTANCE_CUSTOM.x   the clip; -(clip + 1) for a clip played once, which holds its last key
//     INSTANCE_CUSTOM.y/z its start on the presentation clock (sadk_time): 2 × y + z
//     COLOR.a             the clip's speed factor
// The clip's time is the presentation clock's (it stops when the game is paused and follows its speed) times
// sadk_anim_speed (graphics.xml <Animations globalSpeed>) times the speed factor. A looping clip runs on the global clock,
// so every instance playing it is in phase, as the original's shared pose pool makes them (animation-models.md §3.8), unless
// sadk_anim_own_phase lets each run from its own start; a clip played once runs from its start. The keys shown follow the
// original's KAnimation::ComputeKeyInterp (S 0072d650; §3.4): the fraction of the current loop picks key0, key1 is the
// next one or, after the last key of a looping clip, key 0; a clip played once shows its first key before its start, its
// last key unblended from that key on, and holds it after its length. Two keys are fetched and blended (a linear blend of
// the skin matrices between neighbouring keys; the original slerps the bones' rotations, which the baked matrices cannot).
// A shader skins with:
//     SadkClip clip = sadk_clip(INSTANCE_CUSTOM, COLOR.a);
//     SadkKeys keys = sadk_clip_keys(clip);
//     sadk_skin(keys, CUSTOM0, CUSTOM1, VERTEX, NORMAL);    // CUSTOM0: four bone indices, CUSTOM1: four weights
#include "vfs://shaders/sadk/globals.gdshaderinc"
uniform sampler2D anim_tex : filter_nearest, repeat_disable;
uniform sampler2D clip_tex : filter_nearest, repeat_disable;
uniform int anim_bones = 1;
uniform int anim_frames_per_row = 1;
global uniform bool sadk_anim_own_phase;

// the presentation clock wraps every hour (ClockDriver)
const float SADK_CLOCK_WRAP = 3600.0;

struct SadkClip {
	int first;      // first frame
	int keys;       // key count
	float len;      // seconds of the file's own axis
	bool once;
	float time;     // seconds of the file's own axis played
};

struct SadkKeys {
	int f0;
	int f1;
	float t;
};

SadkClip sadk_clip(vec4 custom, float speed) {
	SadkClip c;
	c.once = custom.x < -0.5;
	int index = int(round(c.once ? -custom.x - 1.0 : custom.x));
	vec4 entry = texelFetch(clip_tex, ivec2(index, 0), 0);
	c.first = int(round(entry.x));
	c.keys = int(round(entry.y));
	c.len = entry.z;
	// the seconds since the start, across the clock's wrap: within half an hour either way (a start still ahead is
	// negative, so a clip played once shows its first key until then)
	float since = mod(sadk_time - (custom.y * 2.0 + custom.z) + 0.5 * SADK_CLOCK_WRAP, SADK_CLOCK_WRAP) - 0.5 * SADK_CLOCK_WRAP;
	float t = (c.once || sadk_anim_own_phase) ? since : sadk_time;
	c.time = t * sadk_anim_speed * speed;
	return c;
}

SadkKeys sadk_clip_keys(SadkClip c) {
	SadkKeys k;
	k.f0 = c.first;
	k.f1 = c.first;
	k.t = 0.0;
	if (c.keys <= 1 || c.len <= 0.0) return k;
	if (c.once && c.time <= 0.0) return k;
	if (c.once && c.time >= c.len) {
		k.f0 = c.first + c.keys - 1;
		k.f1 = k.f0;
		return k;
	}
	float f = fract(c.time / c.len) * float(c.keys);
	int key0 = min(int(floor(f)), c.keys - 1);
	if (c.once && key0 == c.keys - 1) {
		k.f0 = c.first + key0;
		k.f1 = k.f0;
		return k;
	}
	int key1 = key0 < c.keys - 1 ? key0 + 1 : 0;
	k.f0 = c.first + key0;
	k.f1 = c.first + key1;
	k.t = f - float(key0);
	return k;
}

// the texel of a frame's bone (column 0; columns 1 and 2 follow)
ivec2 sadk_bone_texel(int frame, int bone) {
	int fpr = max(anim_frames_per_row, 1);
	return ivec2((frame % fpr) * 3 * anim_bones + bone * 3, frame / fpr);
}

// one influence: the bone's skin matrix (blended between the two keys) applied with weight w
void sadk_skin_bone(SadkKeys k, bool blend, float bone_value, float w, vec4 p, vec3 n, inout vec3 rp, inout vec3 rn) {
	int bone = int(round(bone_value));
	ivec2 a = sadk_bone_texel(k.f0, bone);
	vec4 c0 = texelFetch(anim_tex, a, 0);
	vec4 c1 = texelFetch(anim_tex, a + ivec2(1, 0), 0);
	vec4 c2 = texelFetch(anim_tex, a + ivec2(2, 0), 0);
	if (blend) {
		ivec2 b = sadk_bone_texel(k.f1, bone);
		c0 = mix(c0, texelFetch(anim_tex, b, 0), k.t);
		c1 = mix(c1, texelFetch(anim_tex, b + ivec2(1, 0), 0), k.t);
		c2 = mix(c2, texelFetch(anim_tex, b + ivec2(2, 0), 0), k.t);
	}
	rp += w * vec3(dot(c0, p), dot(c1, p), dot(c2, p));
	rn += w * vec3(dot(c0.xyz, n), dot(c1.xyz, n), dot(c2.xyz, n));
}

// skins a model-space position and normal with up to four bones; influences of weight 0 are skipped
void sadk_skin(SadkKeys k, vec4 bones, vec4 weights, inout vec3 position, inout vec3 normal) {
	vec4 p = vec4(position, 1.0);
	vec3 rp = vec3(0.0);
	vec3 rn = vec3(0.0);
	bool blend = k.f0 != k.f1 && k.t > 0.0;
	if (weights.x > 0.0) sadk_skin_bone(k, blend, bones.x, weights.x, p, normal, rp, rn);
	if (weights.y > 0.0) sadk_skin_bone(k, blend, bones.y, weights.y, p, normal, rp, rn);
	if (weights.z > 0.0) sadk_skin_bone(k, blend, bones.z, weights.z, p, normal, rp, rn);
	if (weights.w > 0.0) sadk_skin_bone(k, blend, bones.w, weights.w, p, normal, rp, rn);
	position = rp;
	normal = rn;
}
