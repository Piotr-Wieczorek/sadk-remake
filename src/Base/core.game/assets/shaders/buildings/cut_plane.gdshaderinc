// The construction cut (Building::GetConstructionClipPlane S 006aabe0; docs/remake/renderer.md §13): a horizontal plane
// at cut_height above the building's base in model space (the original's world plane, the same since a building turns
// only about the vertical). cut_side 1 keeps what lies below it (the building rising, and an upgrade's target), -1 what
// lies above it (an upgrade's old building, cut away from below). Per building: a cut building draws with copies of its
// type's materials of its own while the cut lasts (BuildingParts).
uniform float cut_height = 1e9;
uniform float cut_side = 1.0;
bool house_cut_away(float model_y) { return (model_y - cut_height) * cut_side > 0.0; }
