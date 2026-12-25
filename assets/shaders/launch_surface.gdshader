// Procedural launch-site surface detail for primitive concrete, asphalt and sand meshes.
// This is a calibrated visual reconstruction, not measured photogrammetry.
// Opaque: writing ALPHA would move a slab to the transparent pass, where it leaves no depth and
// the ground patch, transparent too, paints over it. launch_surface_fade.gdshader is that variant.
shader_type spatial;
render_mode diffuse_burley, cull_back;
#include "res://assets/shaders/launch_surface.gdshaderinc"

// Position on the slab's own plane, in render units. World coordinates do not serve: the origin
// floats with the vessel, so the grain would slide, and its Y axis is not the local vertical.
varying vec2 v_slab_position;

void vertex() {
	v_slab_position = VERTEX.xz;
}

void fragment() {
	surface(v_slab_position, ALBEDO, ROUGHNESS);
	METALLIC = 0.0;
}
