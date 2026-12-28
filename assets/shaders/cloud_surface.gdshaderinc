#include "res://assets/shaders/cloud_field.gdshaderinc"
#include "res://assets/shaders/night_light.gdshaderinc"
// Eclipse attenuation excludes the observing planet; each elevated sample
// resolves its own planetary horizon in surface_cloud_solar.
uniform float cloud_solar_visibility : hint_range(0.0, 1.0) = 1.0;
// The clouds in front of the Earth as cloud_layer.gdshader integrated them for this frame, at a
// lower resolution: radiance after the foreground air times opacity, and opacity. Without the
// layer each material integrates its own.
uniform sampler2D cloud_layer_tex : hint_default_transparent, filter_linear, repeat_disable;
uniform bool cloud_layer_enabled = false;
// Sixteen sample offsets in a 4x4 pattern: a coarse march shows its steps as stripes, and the box
// that reads the layer averages the pattern away, as if every texel had marched sixteen times.
const float CLOUD_NO_DITHER = -1.0;

float cloud_dither4(vec2 pixel) {
    ivec2 p = ivec2(pixel) & ivec2(3);
    int m = p.x ^ p.y;
    return (float(((m & 1) << 3) | ((p.y & 1) << 2) | (m & 2) | ((p.y & 2) >> 1)) + 0.5) / 16.0;
}

// The mean of exactly 4x4 texels: four bilinear taps around the nearest texel corner.
vec4 cloud_layer_read(vec2 screen_uv) {
    vec2 size = vec2(textureSize(cloud_layer_tex, 0));
    vec2 corner = floor(screen_uv * size + 0.5) / size;
    vec2 texel = 1.0 / size;
    return 0.25 * (textureLod(cloud_layer_tex, corner + texel * vec2(-1.0, -1.0), 0.0)
        + textureLod(cloud_layer_tex, corner + texel * vec2(1.0, -1.0), 0.0)
        + textureLod(cloud_layer_tex, corner + texel * vec2(-1.0, 1.0), 0.0)
        + textureLod(cloud_layer_tex, corner + texel, 0.0));
}

// Bounded visual transport through an elevated cloud shell, not a ground decal.
// Twenty-four camera and two to four shadow samples share the sky's density field. Molecular
// foreground transport uses a radiance-weighted distance closure at the caller.
vec2 surface_cloud_sphere(vec3 origin, vec3 ray, float radius) {
    float b = dot(origin, ray);
    float d = b * b - (dot(origin, origin) - radius * radius);
    if (d < 0.0) return vec2(-1.0);
    return vec2(-b - sqrt(d), -b + sqrt(d));
}

float surface_cloud_shadow(vec3 point, vec3 sun) {
    vec2 hit = surface_cloud_sphere(point, sun, cloud_planet_radius_m + cloud_top_altitude);
    if (dot(normalize(point), sun) <= 0.0) return 1.0;
    float distance_m = max(hit.y, 0.0);
    if (cloud_in_local_core(point) && cloud_in_local_core(point + sun * distance_m))
        distance_m = max(surface_cloud_sphere(point, sun,
            cloud_planet_radius_m + cloud_local_top_m).y, 0.0);
    if (cloud_in_local_core(point) && cloud_in_local_core(point + sun * distance_m))
        return cloud_local_sun_transmission_samples(point, sun, distance_m,
            clamp(cloud_light_sample_budget, 2, 4));
    float depth = 0.0;
    int light_steps = clamp(cloud_light_sample_budget, 2, 4);
    for (int i = 0; i < 4; i++) {
        if (i >= light_steps) break;
        float t = (float(i) + 0.5) / float(light_steps);
        // Quadratic placement resolves the nearby lit cloud face on tangent rays.
        float a = float(i) / float(light_steps);
        float b = float(i + 1) / float(light_steps);
        float ds = (b * b - a * a) * distance_m;
        depth += cloud_density(point + sun * (t * t * distance_m))
            * cloud_extinction * ds;
    }
    return exp(-min(depth, 80.0));
}

vec3 surface_cloud_solar(vec3 point, vec3 sun) {
    float height = max(length(point) - cloud_planet_radius_m, 0.0);
    float mu = dot(normalize(point), sun);
    float horizon = -sqrt(max(1.0 - pow(cloud_planet_radius_m / length(point), 2.0), 0.0));
    if (mu <= horizon) return vec3(0.0);
    if (surface_solar_lut_enabled && mu >= -0.04) {
        float u = sqrt(clamp(height / max(surface_atmosphere_height_m, 1.0), 0.0, 1.0));
        float v = sqrt(clamp((mu + 0.04) / 1.04, 0.0, 1.0));
        return textureLod(surface_solar_lut, vec2(u, v), 0.0).rgb;
    }
    float air_mass = min(40.0, 1.0 / max(mu + 0.025 * exp(-11.0 * max(mu, 0.0)), 0.025));
    vec3 depth = surface_rayleigh_scattering * surface_rayleigh_height_m
        * exp(-height / max(surface_rayleigh_height_m, 1.0))
        + surface_mie_extinction * surface_mie_height_m
        * exp(-height / max(surface_mie_height_m, 1.0))
        + surface_ozone_absorption * surface_ozone_half_width_m
        * max(1.0 - abs(height - surface_ozone_center_m) / max(surface_ozone_half_width_m, 1.0), 0.0);
    return exp(-depth * air_mass);
}

float surface_cloud_phase(float mu, float g) {
    return (1.0 - g * g) / (4.0 * PI
        * pow(max(1.0 + g * g - 2.0 * g * mu, 0.001), 1.5));
}

vec4 surface_cloud_radiance(vec3 ray, float ground_distance, vec3 sun,
                            float amount, float dither, out float mean_distance) {
    mean_distance = 0.0;
    if (!cloud_enabled || amount <= 0.0) return vec4(0.0);
    vec3 origin = physical_camera_up * (physical_planet_radius_m + physical_camera_altitude_m);
    vec2 outer = surface_cloud_sphere(origin, ray, cloud_planet_radius_m + cloud_top_altitude);
    vec2 inner = surface_cloud_sphere(origin, ray, cloud_planet_radius_m + cloud_base_altitude);
    float start = max(outer.x, 0.0);
    float end = min(outer.y, ground_distance);
    if (length(origin) < cloud_planet_radius_m + cloud_base_altitude && inner.y > start)
        start = inner.y;
    else if (inner.x > start && inner.x < end) end = inner.x;
    vec2 local_hit = surface_cloud_sphere(origin, ray, cloud_planet_radius_m + cloud_local_top_m);
    if (cloud_in_local_core(origin + ray * max(start, local_hit.x))
            && cloud_in_local_core(origin + ray * min(end, local_hit.y))) {
        start = max(start, local_hit.x);
        end = min(end, local_hit.y);
    }
    if (end <= start) return vec4(0.0);
    float phase = 0.82 * surface_cloud_phase(dot(ray, sun), 0.82)
        + 0.18 * surface_cloud_phase(dot(ray, sun), -0.20);
    vec3 radiance = vec3(0.0);
    float transmission = 1.0;
    float distance_weight = 0.0;
    // Seen from high above, the dense end of the ray is the far one. From inside or beside the
    // layer it is the near one, where kilometre-long steps show as stripes.
    float from_above = smoothstep(1.0, 2.0, physical_camera_altitude_m / max(cloud_top_altitude, 1.0));
    for (int i = 0; i < 24; i++) {
        // Opaque cloud interiors do not need another nested density/light march
        // for each terrain fragment. Keep residual throughput below 0.5%.
        if (transmission < 0.005) break;
        // Quadratic placement concentrates samples at the dense end of the ray.
        // Without the layer's dither, direction-stable jitter breaks coherent shell bands.
        float u0 = float(i) / 24.0;
        float u1 = float(i + 1) / 24.0;
        float a = start + (end - start) * mix(u0 * u0, 1.0 - (1.0 - u0) * (1.0 - u0), from_above);
        float b = start + (end - start) * mix(u1 * u1, 1.0 - (1.0 - u1) * (1.0 - u1), from_above);
        float ds = b - a;
        float t = mix(a, b, dither < 0.0
            ? 0.35 + 0.30 * cloud_hash3(ray * 7919.0 + vec3(float(i) * 17.0))
            : fract(dither + float(i) * 0.61803399));
        vec3 point = origin + ray * t;
        float alpha = 1.0 - exp(-cloud_density(point) * cloud_extinction * ds * amount);
        if (alpha > 0.001) {
            float weight = transmission * alpha;
            vec3 solar = surface_cloud_solar(point, sun);
            float daylight = smoothstep(-0.16, 0.08, dot(normalize(point), sun));
            float direct_light = surface_cloud_shadow(point, sun);
            // Bounded diffuse closure: the lit crown receives more incident skylight
            // than the shadowed base. This is not a droplet scattering solver.
            float diffuse = (0.018 + 0.025 * direct_light) * daylight;
            vec3 sky_fill = 0.03 * (vec3(1.0) - exp(-surface_rayleigh_scattering * surface_rayleigh_height_m * 4.0));
            vec3 source = cloud_solar_visibility * surface_sun_illuminance
                * (solar * (direct_light * phase + diffuse) + sky_fill * daylight);
            radiance += source * weight;
            distance_weight += t * weight;
            transmission *= 1.0 - alpha;
        }
    }
    float opacity = 1.0 - transmission;
    mean_distance = distance_weight / max(opacity, 0.000001);
    return vec4(radiance, opacity);
}

// The clouds along a ray that ends at distance_m, seen through the air before them.
vec4 surface_cloud_layer(vec3 ray, float distance_m, vec3 sun, vec3 vertical_depth,
                         float visibility, float amount, float dither) {
    float cloud_distance;
    vec4 clouds = surface_cloud_radiance(ray, distance_m, sun, amount, dither, cloud_distance);
    if (clouds.a <= 0.000001) return vec4(0.0);
    return vec4(surface_aerial_radiance(clouds.rgb / clouds.a, ray, cloud_distance,
        sun, vertical_depth, visibility) * clouds.a, clouds.a);
}

vec3 surface_weather_radiance(vec3 ground, vec3 ray, float distance_m, vec3 sun,
                              vec3 vertical_depth, float visibility, float amount, vec2 screen_uv) {
    vec3 ground_radiance = surface_aerial_radiance(ground, ray, distance_m,
        sun, vertical_depth, visibility);
    vec4 clouds;
    if (cloud_layer_enabled && amount >= 1.0) clouds = cloud_layer_read(screen_uv);
    else clouds = surface_cloud_layer(ray, distance_m, sun, vertical_depth, visibility, amount, CLOUD_NO_DITHER);
    vec3 point = physical_camera_up * (physical_planet_radius_m + physical_camera_altitude_m) + ray * distance_m;
    return ground_radiance * (1.0 - clouds.a) + clouds.rgb
        + clouds.a * NIGHT_CLOUD_REFLECTANCE * night_share(normalize(point));
}
