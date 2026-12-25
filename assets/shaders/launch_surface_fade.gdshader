// Launch-site surface that dissolves at its border or with its opacity.
shader_type spatial;
render_mode diffuse_burley, cull_back, blend_mix, depth_draw_opaque;
#include "res://assets/shaders/launch_surface.gdshaderinc"

uniform float surface_opacity : hint_range(0.0, 1.0) = 1.0;
uniform float edge_fade : hint_range(0.0, 1.0) = 0.0;
uniform vec2 edge_half = vec2(1.0, 1.0);

varying vec2 v_slab_position;   // as in launch_surface.gdshader

void vertex() {
	v_slab_position = VERTEX.xz;
}

void fragment() {
	surface(v_slab_position, ALBEDO, ROUGHNESS);
	METALLIC = 0.0;
	// Soft radial falloff so a finite civil skirt does not read as a floating
	// cookie against the planetary ground patch from the play camera.
	vec2 half_ext = max(edge_half, vec2(0.001));
	float radial = max(abs(v_slab_position.x) / half_ext.x,
		abs(v_slab_position.y) / half_ext.y);
	float fade = 1.0 - smoothstep(0.58, 0.98, radial) * clamp(edge_fade, 0.0, 1.0);
	ALPHA = fade * surface_opacity;
}
