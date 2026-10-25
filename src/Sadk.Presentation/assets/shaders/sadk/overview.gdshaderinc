// The minimap's overview picture (Scene::RenderOverviewTexture S 00680d90; core.game's MinimapOverview). The overview
// camera's cull mask holds a marker layer that no other camera has (RenderLayers.OverviewMarker, bit 18); a shader tells
// the overview pass by it. The original draws that pass with the device fog off (EnableFog(false)), every cell revealed
// (CLandscape::PrepareFullCellPass S 0068a270: the cells' revealed flags set, the fog-of-war overlay's alpha forced to 0xff,
// so CalcFOW leaves the colour alone and no object is hidden) and the water's technique without the mirror
// (BeginWaterPass S 006a7c70 with useReflection false: RenderWaterNoMirror).
const uint SADK_OVERVIEW_MARKER = 1u << 18u;
// `layers`: CAMERA_VISIBLE_LAYERS
bool sadk_is_overview_pass(uint layers) { return (layers & SADK_OVERVIEW_MARKER) != 0u; }
