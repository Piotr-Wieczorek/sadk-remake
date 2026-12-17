// The render settings a shader compiles against (docs/remake/renderer.md §7.3; Rendering/ShaderSettings.cs). The engine
// writes this include's code from the render settings before the first world is shown and again when a setting named
// here changes, and Godot compiles every shader that includes it anew. The file itself stands for the settings' defaults:
// nothing defined.
//
//   SADK_NO_SHADOWS   defined while the sun casts no shadows (Shadows off): nothing reads a shadow map
