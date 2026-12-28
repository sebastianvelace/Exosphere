shader_type spatial;
// Flame of a small solid motor in near vacuum: bright at the nozzle, thinning as it widens.
render_mode unshaded, blend_add, depth_draw_never, cull_disabled, shadows_disabled;

uniform float flame_length = 5.0;
varying float along;

void vertex() {
    along = 0.5 - VERTEX.y / flame_length;
}

void fragment() {
    float edge = pow(abs(dot(normalize(NORMAL), normalize(VIEW))), 1.5);
    float fade = pow(1.0 - along, 2.0);
    ALBEDO = mix(vec3(1.0, 0.55, 0.22), vec3(1.0, 0.92, 0.75), fade) * (0.6 + 5.0 * fade);
    ALPHA = edge * fade;
}
