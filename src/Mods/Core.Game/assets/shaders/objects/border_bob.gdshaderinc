// The water posts of border_shader.fx float at the water level + 0.05 sin(t * 2pi * 0.3 + x + z), x and z the post's
// position in the original's axes, t the frame time (BorderMgr::RenderSet S 006b2ae0: float S 00882840 = 2pi, doubles
// S 007e6af0 = 0.3 and S 007e6d80 = 0.05); the instance stands at the water level.
float border_lift(vec3 origin_d3d) { return 0.05 * sin(sadk_time * 6.2831855 * 0.3 + origin_d3d.x + origin_d3d.z); }
