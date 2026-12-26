#include "res://assets/shaders/earth_geometry.gdshaderinc"
// Camera-to-surface optical segment. Off-limb transport stays in space_sky.
uniform float surface_atmosphere_height_m = 140000.0;
uniform vec3 surface_rayleigh_scattering = vec3(5.802e-6, 13.558e-6, 33.100e-6);
uniform vec3 surface_mie_scattering = vec3(3.996e-6);
uniform vec3 surface_mie_extinction = vec3(4.440e-6);
uniform vec3 surface_ozone_absorption = vec3(0.650e-6, 1.881e-6, 0.085e-6);
uniform float surface_rayleigh_height_m = 8000.0;
uniform float surface_mie_height_m = 1200.0;
uniform float surface_ozone_center_m = 25000.0;
uniform float surface_ozone_half_width_m = 15000.0;
uniform float surface_mie_g = 0.8;
uniform float surface_sun_illuminance = 20.0;
uniform sampler2D surface_density_lut : filter_linear;
uniform float surface_density_lut_top_m = 140000.0;
uniform bool surface_density_lut_enabled = false;
uniform sampler2D surface_solar_lut : filter_linear;
uniform bool surface_solar_lut_enabled = false;


// Extinction, and sunlight scattered towards the camera, per metre at a point of the air.
void surface_medium(vec3 point, vec3 sun, float phase_r, float phase_m, out vec3 extinction, out vec3 source) {
    float height = max(length(point) - physical_planet_radius_m, 0.0);
    vec3 densities;
    if (surface_density_lut_enabled) {
        float u = sqrt(clamp(height / max(surface_density_lut_top_m, 1.0), 0.0, 1.0));
        densities = max(textureLod(surface_density_lut, vec2(u, 0.5), 0.0).rgb, vec3(0.0));
    } else {
        densities = vec3(exp(-height / max(surface_rayleigh_height_m, 1.0)),
            exp(-height / max(surface_mie_height_m, 1.0)),
            max(1.0 - abs(height - surface_ozone_center_m) / max(surface_ozone_half_width_m, 1.0), 0.0));
    }
    float rho_r = densities.x;
    float rho_m = densities.y;
    float rho_o = densities.z;
    extinction = surface_rayleigh_scattering * rho_r
        + surface_mie_extinction * rho_m + surface_ozone_absorption * rho_o;
    float sun_mu = dot(normalize(point), sun);
    float horizon_mu = -sqrt(max(1.0 - pow(physical_planet_radius_m / max(length(point), physical_planet_radius_m), 2.0), 0.0));
    float air_mass = 1.0 / max(sun_mu + 0.025 * exp(-11.0 * max(sun_mu, 0.0)), 0.025);
    vec3 sun_depth = surface_rayleigh_scattering * (surface_rayleigh_height_m * rho_r)
        + surface_mie_extinction * (surface_mie_height_m * rho_m)
        + surface_ozone_absorption * max(surface_ozone_half_width_m * rho_o, 0.0);
    vec3 solar = sun_mu > horizon_mu ? exp(-sun_depth * min(air_mass, 40.0)) : vec3(0.0);
    if (surface_solar_lut_enabled && sun_mu > horizon_mu) {
        float u = sqrt(clamp(height / max(surface_atmosphere_height_m, 1.0), 0.0, 1.0));
        float v = sqrt(clamp((sun_mu + 0.04) / 1.04, 0.0, 1.0));
        solar = sun_mu >= -0.04 ? textureLod(surface_solar_lut, vec2(u, v), 0.0).rgb : vec3(0.0);
    }
    source = solar * (surface_rayleigh_scattering * rho_r * phase_r
        + surface_mie_scattering * rho_m * phase_m);
}

// Adds the light scattered in, and the optical depth, between two distances along the ray.
void surface_segment(vec3 origin, vec3 ray, vec3 sun, float t0, float t1, float phase_r, float phase_m,
                     inout vec3 optical_depth, inout vec3 radiance) {
    float ds = t1 - t0;
    vec3 extinction;
    vec3 source;
    surface_medium(origin + ray * ((t0 + t1) * 0.5), sun, phase_r, phase_m, extinction, source);
    radiance += exp(-optical_depth - extinction * ds * 0.5) * source * ds;
    optical_depth += extinction * ds;
}

// The same over one segment with the two-point Gauss rule: the light and the depth in front of it
// are both fourth order, so few segments beat many midpoints wherever the air is smooth.
void surface_gauss_segment(vec3 origin, vec3 ray, vec3 sun, float t0, float ds, float phase_r, float phase_m,
                           inout vec3 optical_depth, inout vec3 radiance) {
    const float NODE = 0.28867513; // sqrt(3) / 6
    vec3 extinction_a;
    vec3 extinction_b;
    vec3 source_a;
    vec3 source_b;
    surface_medium(origin + ray * (t0 + ds * (0.5 - NODE)), sun, phase_r, phase_m, extinction_a, source_a);
    surface_medium(origin + ray * (t0 + ds * (0.5 + NODE)), sun, phase_r, phase_m, extinction_b, source_b);
    vec3 depth_a = optical_depth + (extinction_a * 0.25 + extinction_b * (0.25 - NODE)) * ds;
    vec3 depth_b = optical_depth + (extinction_a * (0.25 + NODE) + extinction_b * 0.25) * ds;
    radiance += (exp(-depth_a) * source_a + exp(-depth_b) * source_b) * (0.5 * ds);
    optical_depth += (extinction_a + extinction_b) * (0.5 * ds);
}

vec3 surface_aerial_radiance(vec3 ground, vec3 ray, float distance_m,
                            vec3 sun, vec3 vertical_depth, float solar_visibility) {
    vec3 origin = physical_camera_up * (physical_planet_radius_m + physical_camera_altitude_m);
    float outer = physical_planet_radius_m + surface_atmosphere_height_m;
    float b = dot(origin, ray);
    float disc = b * b - (dot(origin, origin) - outer * outer);
    if (disc < 0.0) return ground;
    float start = max(-b - sqrt(disc), 0.0);
    float end = min(distance_m, -b + sqrt(disc));
    if (end <= start) return ground;
    vec3 optical_depth = vec3(0.0);
    vec3 radiance = vec3(0.0);
    float mu = dot(ray, sun);
    float phase_r = 3.0 * (1.0 + mu * mu) / (16.0 * PI);
    float g2 = surface_mie_g * surface_mie_g;
    float phase_m = 3.0 * (1.0 - g2) * (1.0 + mu * mu)
        / (8.0 * PI * (2.0 + g2) * pow(max(1.0 + g2 - 2.0 * surface_mie_g * mu, 0.001), 1.5));
    // By day the Gauss rule needs six samples from below 10 km and ten from below 25 km, and is closer
    // to the converged radiance than the 24 midpoints were (tools/tests/surface_air_quadrature_test.py).
    // Higher up, or near the terminator, the dense air and the shadow edge fill a small part of the
    // ray: warped midpoints resolve that end. Keep every count constant: a loop with a variable count
    // cost more on the GPU than the samples it saved.
    float sun_up = dot(physical_camera_up, sun);
    if (physical_camera_altitude_m < 10000.0 && sun_up > 0.05) {
        float step_m = (end - start) / 3.0;
        for (int i = 0; i < 3; i++)
            surface_gauss_segment(origin, ray, sun, start + step_m * float(i), step_m,
                phase_r, phase_m, optical_depth, radiance);
    } else if (physical_camera_altitude_m < 25000.0 && sun_up > 0.14) {
        float step_m = (end - start) / 5.0;
        for (int i = 0; i < 5; i++)
            surface_gauss_segment(origin, ray, sun, start + step_m * float(i), step_m,
                phase_r, phase_m, optical_depth, radiance);
    } else {
        for (int i = 0; i < 24; i++) {
            float u0 = 1.0 - float(i) / 24.0;
            float u1 = 1.0 - float(i + 1) / 24.0;
            surface_segment(origin, ray, sun, end - (end - start) * u0 * u0, end - (end - start) * u1 * u1,
                phase_r, phase_m, optical_depth, radiance);
        }
    }
    return ground * exp(-optical_depth) + radiance * surface_sun_illuminance * solar_visibility;
}
