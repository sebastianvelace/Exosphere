// Clouds in front of the Earth, once per frame for every surface that shows them: the globe and the
// local ground sample this layer instead of repeating the integral at each of their pixels.
// Same density field, light and foreground air as cloud_surface.gdshaderinc. Linear HDR, no blending.
shader_type canvas_item;
render_mode unshaded, blend_disabled;

#include "res://assets/shaders/surface_atmosphere.gdshaderinc"
#include "res://assets/shaders/cloud_surface.gdshaderinc"

// Camera axes in world space; right and up are scaled by the tangent of the half field of view.
uniform vec3 camera_forward = vec3(0.0, 0.0, -1.0);
uniform vec3 camera_right = vec3(1.0, 0.0, 0.0);
uniform vec3 camera_up = vec3(0.0, 1.0, 0.0);
uniform vec3 sun_dir = vec3(0.42, 0.78, 0.46);
uniform float solar_visibility : hint_range(0.0, 1.0) = 1.0;

void fragment() {
    vec3 ray = normalize(camera_forward + camera_right * (UV.x * 2.0 - 1.0)
        + camera_up * (1.0 - UV.y * 2.0));
    float distance_m = surface_distance_m(ray);
    if (distance_m < 0.0) {
        // Just above the limb, end at the closest approach: the filter blends these texels into
        // the last visible row of ground. Further up the sky has its own clouds.
        float radius = physical_planet_radius_m + physical_camera_altitude_m;
        distance_m = -radius * dot(ray, physical_camera_up);
        float texel = 2.0 * length(camera_up) * SCREEN_PIXEL_SIZE.y;
        float margin_m = 3.0 * texel * distance_m;
        if (distance_m <= 0.0
            || sqrt(radius * radius - distance_m * distance_m) - physical_planet_radius_m > margin_m)
            distance_m = 0.0;
    }
    COLOR = distance_m > 0.0 ? surface_cloud_layer(ray, distance_m, normalize(sun_dir),
        vec3(0.0), solar_visibility, 1.0, cloud_dither4(FRAGCOORD.xy)) : vec4(0.0);
}
