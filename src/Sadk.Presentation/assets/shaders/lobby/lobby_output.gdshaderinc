// How a lobby effect hands its pixel to Godot (after lobby_common.gdshaderinc). Without LOBBY_RS the material is
// unshaded: the colour is final in fragment(). With LOBBY_RS (the "_rs" techniques: receive the shadow map) it is lit by
// the zone's sun only to read Godot's shadow map: fragment() leaves the colour before the shadow and the fog amount in
// varyings, and light() multiplies the shadow factor in (calculateShadow in shared.inc: 1 where lit, SHADOW_INTENSITY in
// shadow, times the whole colour, ambient included; lobby-rendering.md §3.7), clamps, fogs and hands it on. One light is
// visible to each lobby camera (OriginalLobbyMaterials: the sun, or in the mirror view its copy), so light() runs once.
//
// In fragment():  LOBBY_OUTPUT(rgb, fog);
#ifdef LOBBY_RS
render_mode fog_disabled, ambient_light_disabled, specular_disabled;
varying vec3 v_lit_color;
varying float v_lit_fog;
#define LOBBY_OUTPUT(rgb, fog) v_lit_color = (rgb); v_lit_fog = (fog); ALBEDO = vec3(1.0)

void light() {
	DIFFUSE_LIGHT = sadk_lin(lobby_fogged(v_lit_color * mix(sadk_lobby_shadow_intensity, 1.0, ATTENUATION), v_lit_fog));
}
#else
render_mode unshaded, fog_disabled;
#define LOBBY_OUTPUT(rgb, fog) ALBEDO = lobby_unshaded(lobby_fogged((rgb), (fog)))
#endif
