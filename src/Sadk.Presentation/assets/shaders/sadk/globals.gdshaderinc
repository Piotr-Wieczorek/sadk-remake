// Every global shader parameter of core.game's renderer, declared once (docs/remake/renderer.md §7.3). core.game
// declares them to the rendering server when it loads (RenderGlobals.cs); a shader that reads one includes this file.
// Light: the original's model (sadk-resurrected docs/sim/rendering.md §3.4, §3.13), colours in gamma space.
global uniform vec3 sadk_light_color;
global uniform vec3 sadk_ambient;
// The map's own light, without its environment zones, for the pictures of the whole map (the minimap's overview, the map
// editor's preview), whose cameras alone are orthographic. SADK_LIGHT_COLOR and SADK_AMBIENT are the light of the view being
// drawn; they read PROJECTION_MATRIX, so they stand in vertex(), fragment() and light() only.
global uniform vec3 sadk_map_light_color;
global uniform vec3 sadk_map_ambient;
#define SADK_LIGHT_COLOR (PROJECTION_MATRIX[3][3] > 0.5 ? sadk_map_light_color : sadk_light_color)
#define SADK_AMBIENT (PROJECTION_MATRIX[3][3] > 0.5 ? sadk_map_ambient : sadk_ambient)
global uniform float sadk_shadow;          // the direct light's factor in shadow (1 = no shadow)
global uniform vec3 sadk_light_dir;        // the direction the light travels, in the original's axes
global uniform bool sadk_pixel_light;      // the object light's N . L per pixel (the remake's option)
// Sky
global uniform sampler2D sadk_sky_tex : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
global uniform bool sadk_sky_has_tex;
global uniform vec3 sadk_sky_background;   // the map's background (fog) colour
global uniform vec2 sadk_sky_rot;          // cos, sin of the skydome's rotation
global uniform vec3 sadk_sky_apex;         // the main camera's eye + (0, 15, 0): the original dome's apex
global uniform vec4 sadk_sky_zenith;       // the remake's: the sky's colour overhead (gamma) and how much of it is named (w)
global uniform float sadk_sun_disc;        // the remake's: the sun's disc in degrees across (0: none)
global uniform sampler2D sadk_sun_tex : source_color, filter_linear_mipmap;   // the remake's: the sun's picture on its disc
global uniform sampler2D sadk_moon_tex : source_color, filter_linear_mipmap;  // the remake's: the moon's picture
global uniform vec3 sadk_celestial;        // the remake's: x the sun's picture shown, y the moon's, z the moon's disc over the sun's
// Time: the presentation clock (stops when the game is paused) and real time, in seconds, wrapped every hour. Shaders
// read these instead of TIME; a sky shader that read TIME would also re-render its radiance every frame.
global uniform float sadk_time;
global uniform float sadk_real_time;
// Mirror: the planar reflection picture and the view-projection it was taken with
global uniform sampler2D sadk_mirror_tex : filter_linear, repeat_disable;
global uniform mat4 sadk_mirror_vp;
global uniform float sadk_mirror_min_depth; // below this depth the 1 / depth offsets stop growing (0 = the original)
global uniform bool sadk_mirror_enabled;
global uniform vec2 sadk_mirror_offset_scale; // the mirror picture's coordinates per screen fraction (its guard band)
// Map
global uniform float sadk_water_level;     // the water plane's world height
global uniform vec4 sadk_map_rect;         // the map's x0, x1, z0, z1 in Godot's axes; beyond lies the border skirt
global uniform float sadk_height_scale;
// Animation
global uniform float sadk_anim_speed;      // graphics.xml <Animations globalSpeed>
