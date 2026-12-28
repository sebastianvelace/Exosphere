// Exosphere physical atmosphere sky — spherical scattering with LUT solar transport.
// Integrates wavelength-banded Rayleigh + aerosol Mie scattering, Mie/ozone absorption,
// planet shadow and stellar extinction from the observer altitude to the atmosphere edge.
shader_type sky;
// Vulkan sky cloud transport uses 1/16 of the screen pixels, including traversal.
// Retain the shared density field with bounded camera and lighting quadrature.
// Stars, the solar disc and the spherical atmosphere remain at full resolution.
#if CURRENT_RENDERER != RENDERER_COMPATIBILITY
render_mode use_quarter_res_pass;
#endif

uniform sampler2D star_tex : source_color, filter_linear_mipmap, repeat_enable;
// Simulation frame (J2000 ecliptic) to galactic axes, from Visual/StarMap.cs.
uniform mat3 world_to_galactic;
uniform vec3 sun_dir = vec3(0.4, 0.5, 0.8);
uniform vec3 local_up = vec3(0.0, 1.0, 0.0);
uniform float planet_radius = 6371000.0;
uniform float atmosphere_height = 140000.0;
uniform float observer_altitude = 2.0;
// Height, in metres, of the body's air packed at its surface density: P0 / (rho0 g).
// Zero where the body has no optical atmosphere, and then nothing below may add sky light.
uniform float surface_air_column = 8434.5;
// One where the sky is a clear molecular one like the pad sky that calibrates it, zero where dust
// makes the sky and the scattering integral alone has its colours.
uniform float clear_sky_gain : hint_range(0.0, 1.0) = 1.0;
// CPU-built one-dimensional density profile.  The profile is packed into a one-row
// texture because Godot's sky shader exposes sampled profiles as sampler2D; x is the
// normalised altitude coordinate and the three channels are Rayleigh, Mie and ozone.
// Keep the switch explicit so a missing/unbound profile never changes the established
// exponential renderer behaviour during startup or for bodies without a model LUT.
uniform sampler2D density_lut : hint_default_black, filter_linear;
uniform bool density_lut_enabled = false;
uniform float density_lut_top_altitude = 140000.0;
// CPU-built spherical transmittance LUT.  Its x coordinate is warped altitude
// (u²) and y is warped sine solar elevation (v²); see AtmosphereTransmittanceLut.
uniform sampler2D transmittance_lut : filter_linear;
uniform bool transmittance_lut_enabled = false;
uniform float transmittance_lut_min_solar_sin = -0.04;
uniform float transmittance_lut_height = 96.0;
// Global order-two radiance, built from the same C# profile as the transmittance LUT.
uniform sampler2D multiple_scattering_lut : filter_linear, repeat_disable;
uniform bool multiple_scattering_lut_enabled = false;
// The 4D angular LUT is packed as [mu][view][solar] rows in the same 2D texture.
// Dimensions are uniforms so a diagnostic build can use a smaller atlas without
// changing shader source.
uniform float multiple_scattering_solar_layers = 20.0;
uniform float multiple_scattering_view_layers = 12.0;
uniform float multiple_scattering_mu_layers = 12.0;

uniform vec3 rayleigh_scattering = vec3(5.802e-6, 13.558e-6, 33.100e-6);
uniform vec3 mie_scattering = vec3(3.996e-6);
uniform vec3 mie_absorption = vec3(0.444e-6);
uniform vec3 ozone_absorption = vec3(0.650e-6, 1.881e-6, 0.085e-6);
uniform float rayleigh_scale_height = 8000.0;
uniform float mie_scale_height = 1200.0;
uniform float ozone_center_altitude = 25000.0;
uniform float ozone_half_width = 15000.0;
uniform vec3 airglow_emission = vec3(0.060e-8, 0.144e-8, 0.044e-8);
uniform float airglow_center_altitude = 97000.0;
uniform float airglow_scale_height = 6000.0;
uniform vec3 airglow_secondary_emission = vec3(0.0);
uniform float airglow_secondary_center_altitude = 87000.0;
uniform float airglow_secondary_scale_height = 4000.0;
uniform float airglow_daylight_fraction : hint_range(0.0, 1.0) = 0.0;
// Aerosol phase function per colour: this fraction of the light goes to the forward lobe and the
// rest to the wide one. Bodies with a single lobe leave the fraction at one.
uniform vec3 mie_forward_g = vec3(0.80);
uniform vec3 mie_wide_g = vec3(0.80);
uniform vec3 mie_forward_fraction = vec3(1.0);
uniform float sun_illuminance = 20.0;
uniform float surface_refractivity = 0.000277;
uniform float refractive_scale_height = 8000.0;
uniform float star_energy = 0.9;
uniform float eye_star_gain = 0.0;
uniform float low_order_diffuse_strength : hint_range(0.0, 0.5) = 0.25;
#include "res://assets/shaders/cloud_field.gdshaderinc"
uniform float sun_angular_radius = 0.00465;
uniform float sun_disc_radiance = 12.0;
uniform float solar_visibility : hint_range(0.0, 1.0) = 1.0;
uniform float atmospheric_solar_visibility : hint_range(0.0, 1.0) = 1.0;
// Interactive quadrature quality. The CPU/LUT oracle and the official order-4
// transport remain unchanged; this only bounds the realtime view integration.
// 0 keeps the minimum stable sample count, 1 uses the reference shader counts.
uniform float atmosphere_quality : hint_range(0.0, 1.0) = 0.60;
uniform bool solar_occluder_enabled = false;
uniform vec3 solar_occluder_dir = vec3(0.0, -1.0, 0.0);
uniform float solar_occluder_angular_radius = 0.0;

uniform vec3 ground_horizon : source_color = vec3(0.30, 0.55, 0.90);
uniform vec3 ground_bottom : source_color = vec3(0.18, 0.30, 0.50);
// 1 on the pad (sky may fill rays that hit the spherical ground). Fades out as
// the scaled-space Earth mesh takes over the disc so a toy-blue sky ground cannot
// show through a semi-transparent globe during the 40–75 km handoff.
uniform float ground_fill_strength : hint_range(0.0, 1.0) = 1.0;

// The old 16/8 integration visibly banded the blue limb into radial spokes on
// llvmpipe and on lower-end GPUs. These counts keep the spherical model stable
// through the long tangent path without introducing a second artistic halo.
const int VIEW_STEPS = 28;
const int LIGHT_STEPS = 14;
const int CLOUD_VIEW_STEPS = 24;
// Keep the local view/light product bounded alongside the terrain cloud pass.
// Cover the complete shell with bounded quadrature,
// rather than accumulating fixed 80 m steps that can stop before the ray ends.
const int CLOUD_LOCAL_VIEW_STEPS = 32;
// Keep the light integral cheaper than the camera integral, but sample the same
// volumetric field in both directions.  Five warped samples are enough to resolve
// the compact cloud shell while avoiding the old base-mask shortcut that made the
// projected shadow disagree with the billows visible to the camera.
const int CLOUD_LIGHT_STEPS = 5;
// Wider, deterministic in-segment jitter disperses the finite shell samples
// that otherwise line up as horizontal cloud bands near the tangent horizon.
// Once the phase selects its 24-sample loop, this jitter only redistributes the
// existing samples; it does not add another pass or change the shader budget.
const float CLOUD_VIEW_JITTER = 0.40;
// The finite ray integral under-resolves the very thin, sunlit limb at a
// surface observer.  This bounded Chapman closure is a pre-exposure radiance
// gain (not a post-tonemap colour): the calibrated solar irradiance and the
// wavelength-dependent twilight tint remain in the expression below.
const float TWILIGHT_LUMINANCE_GAIN = 0.060;

float render_step_count(float minimum_steps, float maximum_steps) {
	return mix(minimum_steps, maximum_steps,
		clamp(atmosphere_quality, 0.0, 1.0));
}

// Fractional quality values select an integer number of samples. Keep the
// normalized interval denominator identical to that integer count so the last
// segment always ends at u=1 rather than overshooting the ray boundary.
float effective_step_count(float requested_steps) {
	return max(ceil(requested_steps), 1.0);
}

vec2 ray_sphere(vec3 origin, vec3 direction, float radius) {
	float b = dot(origin, direction);
	float c = dot(origin, origin) - radius * radius;
	float h = b * b - c;
	if (h < 0.0) return vec2(1e20, -1e20);
	h = sqrt(h);
	return vec2(-b - h, -b + h);
}

// Density changes by orders of magnitude close to the ray's tangent altitude. Uniform
// steps can jump over the complete troposphere on long ground-horizon or orbital-limb
// rays. This warp spends samples around the closest approach while retaining both ends.
float tangent_warped_boundary(
	float u, float interval_start, float interval_end, float closest_distance) {
	float span = max(interval_end - interval_start, 1e-3);
	float closest = clamp((closest_distance - interval_start) / span, 0.0, 1.0);
	if (closest <= 0.04) return interval_start + span * u * u;
	if (closest >= 0.96) {
		float reverse = 1.0 - u;
		return interval_end - span * reverse * reverse;
	}
	if (u < 0.5) {
		float q = u * 2.0;
		float toward_tangent = 1.0 - (1.0 - q) * (1.0 - q);
		return mix(interval_start, interval_start + span * closest, toward_tangent);
	}
	float q = (u - 0.5) * 2.0;
	return mix(interval_start + span * closest, interval_end, q * q);
}

vec3 density_at_height(float height) {
	float h = max(height, 0.0);
	if (density_lut_enabled) {
		// The CPU profile uses x² altitude packing; invert that warp before sampling.
		float altitude_fraction = clamp(h / max(density_lut_top_altitude, 1.0), 0.0, 1.0);
		float altitude_u = sqrt(altitude_fraction);
		return max(textureLod(density_lut, vec2(altitude_u, 0.5), 0.0).rgb, vec3(0.0));
	}
	float rayleigh = exp(-h / max(rayleigh_scale_height, 1.0));
	float mie = exp(-h / max(mie_scale_height, 1.0));
	float ozone = ozone_half_width > 0.0
		? max(0.0, 1.0 - abs(h - ozone_center_altitude) / ozone_half_width)
		: 0.0;
	return vec3(rayleigh, mie, ozone);
}

float airglow_density_at_height(float height) {
	float sigma = max(airglow_scale_height, 1.0);
	float z = (height - airglow_center_altitude) / sigma;
	return exp(-0.5 * z * z);
}

float airglow_secondary_density_at_height(float height) {
	float sigma = max(airglow_secondary_scale_height, 1.0);
	float z = (height - airglow_secondary_center_altitude) / sigma;
	return exp(-0.5 * z * z);
}

vec3 extinction(vec3 density) {
	return rayleigh_scattering * density.x
		+ (mie_scattering + mie_absorption) * density.y
		+ ozone_absorption * density.z;
}

vec3 transmittance(vec3 optical_depth) {
	return exp(-clamp(optical_depth, vec3(0.0), vec3(80.0)));
}

float horizon_refraction(float altitude) {
	float density = exp(-max(altitude, 0.0) / max(refractive_scale_height, 1.0));
	float spherical_gradient = sqrt(2.0 * PI * planet_radius
		/ max(refractive_scale_height, 1.0));
	// Exponential spherical-gradient integral, reduced for the finite lapse profile.
	return clamp(0.5 * max(surface_refractivity, 0.0) * density
		* spherical_gradient, 0.0, 0.035);
}

vec3 refracted_sun_direction(vec3 geometric_sun, vec3 up, float altitude) {
	float geometric_elevation = asin(clamp(dot(up, geometric_sun), -1.0, 1.0));
	float horizon_lift = horizon_refraction(altitude)
		* exp(-abs(geometric_elevation) / 0.30);
	float apparent_elevation = geometric_elevation + horizon_lift;
	vec3 horizontal = geometric_sun - up * sin(geometric_elevation);
	float horizontal_length = length(horizontal);
	if (horizontal_length < 1e-5) return geometric_sun;
	horizontal /= horizontal_length;
	return normalize(horizontal * cos(apparent_elevation) + up * sin(apparent_elevation));
}

// A stable, view-dependent dither breaks the radial spokes produced by a fixed
// midpoint quadrature without introducing temporal shimmer.  The jitter is
// applied inside each segment, so the numerical path still covers the complete
// spherical ray and never leaves gaps between samples.
float stable_jitter(vec3 value) {
	return fract(sin(dot(value, vec3(12.9898, 78.233, 37.719))) * 43758.5453) - 0.5;
}

vec3 optical_depth_to_sun(vec3 position, vec3 direction, float outer_radius) {
    vec3 ray_up = normalize(position);
	float local_altitude = max(length(position) - planet_radius, 0.0);
	vec3 apparent_direction = refracted_sun_direction(direction, ray_up, local_altitude);
	vec2 ground_hit = ray_sphere(position, apparent_direction, planet_radius);
	if (ground_hit.x > 0.0) return vec3(1e6);
	vec2 atmosphere_hit = ray_sphere(position, apparent_direction, outer_radius);
	float distance_to_space = max(atmosphere_hit.y, 0.0);
	float closest = max(-dot(position, apparent_direction), 0.0);
	vec3 depth = vec3(0.0);
	float light_steps = effective_step_count(
		render_step_count(8.0, float(LIGHT_STEPS)));
	for (int i = 0; i < LIGHT_STEPS; i++) {
		if (float(i) >= light_steps) break;
		float segment_start = tangent_warped_boundary(
			float(i) / light_steps, 0.0, distance_to_space, closest);
		float segment_end = tangent_warped_boundary(
			float(i + 1) / light_steps, 0.0, distance_to_space, closest);
		float step_length = max(segment_end - segment_start, 0.0);
		float jitter = stable_jitter(position + apparent_direction * float(i) * 17.0);
		float t = mix(segment_start, segment_end, clamp(0.5 + jitter * 0.18, 0.22, 0.78));
		float height = length(position + apparent_direction * t) - planet_radius;
		depth += extinction(density_at_height(height)) * step_length;
	}
	return depth;
}

bool sun_is_occluded(vec3 position, vec3 direction) {
	vec3 apparent_direction = refracted_sun_direction(
		direction, normalize(position), max(length(position) - planet_radius, 0.0));
	vec2 ground_hit = ray_sphere(position, apparent_direction, planet_radius);
	return ground_hit.x > 0.0;
}

vec3 solar_transmittance(vec3 position, vec3 direction, float outer_radius) {
	if (sun_is_occluded(position, direction)) return vec3(0.0);
	float solar_sin = dot(normalize(position), direction);
	if (solar_sin < transmittance_lut_min_solar_sin) return vec3(0.0);
	if (transmittance_lut_enabled) {
		float altitude = max(length(position) - planet_radius, 0.0);
		float altitude_u = sqrt(clamp(altitude / max(atmosphere_height, 1.0), 0.0, 1.0));
		float solar_normalized = (clamp(solar_sin,
			transmittance_lut_min_solar_sin, 1.0) - transmittance_lut_min_solar_sin)
			/ max(1.0 - transmittance_lut_min_solar_sin, 1e-4);
		float solar_v = sqrt(clamp(solar_normalized, 0.0, 1.0));
		vec2 lut_uv = vec2(altitude_u, solar_v);
		// Horizon texels carry the steepest solar-airmass gradient. A three-tap
		// symmetric filter removes residual row quantisation from the packed CPU LUT
		// without blurring the high-elevation sun path or adding temporal noise.
		if (solar_v < 0.35) {
			float texel = 1.0 / max(transmittance_lut_height - 1.0, 2.0);
			vec3 lower = textureLod(transmittance_lut,
				vec2(altitude_u, max(solar_v - texel, 0.0)), 0.0).rgb;
			vec3 center = textureLod(transmittance_lut, lut_uv, 0.0).rgb;
			vec3 upper = textureLod(transmittance_lut,
				vec2(altitude_u, min(solar_v + texel, 1.0)), 0.0).rgb;
			return clamp((lower + 2.0 * center + upper) * 0.25,
				vec3(0.0), vec3(1.0));
		}
		return clamp(textureLod(transmittance_lut, lut_uv, 0.0).rgb,
			vec3(0.0), vec3(1.0));
	}
	return transmittance(optical_depth_to_sun(position, direction, outer_radius));
}

vec3 angular_multiple_scattering_slice(
	float altitude_u, float solar_v, float view_index, float mu_index) {
	float row = (mu_index * multiple_scattering_view_layers + view_index)
		* multiple_scattering_solar_layers
		+ solar_v * (multiple_scattering_solar_layers - 1.0) + 0.5;
	float packed_height = multiple_scattering_solar_layers
		* multiple_scattering_view_layers * multiple_scattering_mu_layers;
	// The ground and the top of the air are the centres of the first and last columns.
	float columns = float(textureSize(multiple_scattering_lut, 0).x);
	return max(textureLod(multiple_scattering_lut,
		vec2((altitude_u * (columns - 1.0) + 0.5) / columns, row / max(packed_height, 1.0)),
		0.0).rgb, vec3(0.0));
}

vec3 angular_multiple_scattering_radiance(
	float altitude, float solar_sin, float view_cosine, float view_sun_cosine) {
	if (!multiple_scattering_lut_enabled
		|| solar_sin < transmittance_lut_min_solar_sin || view_cosine <= 0.0)
		return vec3(0.0);
	float altitude_u = sqrt(clamp(altitude / max(atmosphere_height, 1.0), 0.0, 1.0));
	float solar_normalized = (clamp(solar_sin,
		transmittance_lut_min_solar_sin, 1.0) - transmittance_lut_min_solar_sin)
		/ max(1.0 - transmittance_lut_min_solar_sin, 1e-4);
	float solar_v = sqrt(clamp(solar_normalized, 0.0, 1.0));
	float view_t = clamp(view_cosine, -1.0, 1.0) * 0.5 + 0.5;
	float view_u = view_t <= 0.5
		? sqrt(view_t * 0.5)
		: 1.0 - sqrt((1.0 - view_t) * 0.5);
	float mu_t = clamp(view_sun_cosine, -1.0, 1.0) * 0.5 + 0.5;
	float mu_u = 1.0 - sqrt(1.0 - mu_t);
	float view_v = view_u * (multiple_scattering_view_layers - 1.0);
	float mu_v = mu_u * (multiple_scattering_mu_layers - 1.0);
	float view0 = floor(view_v);
	float mu0 = floor(mu_v);
	float view1 = min(view0 + 1.0, multiple_scattering_view_layers - 1.0);
	float mu1 = min(mu0 + 1.0, multiple_scattering_mu_layers - 1.0);
	float tv = view_v - view0;
	float tm = mu_v - mu0;
	vec3 c00 = angular_multiple_scattering_slice(altitude_u, solar_v, view0, mu0);
	vec3 c10 = angular_multiple_scattering_slice(altitude_u, solar_v, view1, mu0);
	vec3 c01 = angular_multiple_scattering_slice(altitude_u, solar_v, view0, mu1);
	vec3 c11 = angular_multiple_scattering_slice(altitude_u, solar_v, view1, mu1);
	return mix(mix(c00, c10, tv), mix(c01, c11, tv), tm);
}

// The photograph is a galactic map with the centre in the middle, longitude to the left and south on top.
vec3 star_map(vec3 direction) {
	vec3 g = world_to_galactic * direction;
	vec2 star_uv = vec2(0.5 - atan(g.y, g.x) / (2.0 * PI),
		0.5 + asin(clamp(g.z, -1.0, 1.0)) / PI);
	vec2 along_x = dFdx(star_uv), along_y = dFdy(star_uv);
	// Longitude jumps a whole turn at the anticentre.
	along_x.x -= round(along_x.x);
	along_y.x -= round(along_y.x);
	return textureGrad(star_tex, star_uv, along_x, along_y).rgb;
}

// Finite foreground path to the nearest cloud shell. Clouds must be seen through
// the same RGB molecular/aerosol extinction as the rest of the scene; unattenuated
// cloud emission otherwise draws a pale seam across a long tangent view.
vec3 cloud_foreground_air_depth(vec3 origin, vec3 direction,
        float start, float end, float closest) {
    vec3 depth = vec3(0.0);
    for (int j = 0; j < 4; j++) {
        float a = tangent_warped_boundary(float(j) / 4.0, start, end, closest);
        float b = tangent_warped_boundary(float(j + 1) / 4.0, start, end, closest);
        vec3 p = origin + direction * (0.5 * (a + b));
        depth += extinction(density_at_height(length(p) - planet_radius)) * max(b - a, 0.0);
    }
    return depth;
}

float cloud_sun_transmittance(vec3 position, vec3 to_sun) {
	if (sun_is_occluded(position, to_sun)) return 0.0;
	vec2 outer_hit = ray_sphere(position, to_sun, planet_radius + cloud_top_altitude);
	float distance_to_edge = max(outer_hit.y, 0.0);
    if (cloud_in_local_core(position) && cloud_in_local_core(position + to_sun * distance_to_edge))
        distance_to_edge = max(ray_sphere(position, to_sun, planet_radius + cloud_local_top_m).y, 0.0);
    if (cloud_in_local_core(position) && cloud_in_local_core(position + to_sun * distance_to_edge))
        return cloud_local_sun_transmission_samples(position, to_sun, distance_to_edge,
            clamp(cloud_light_sample_budget, 2, 4));
	float closest = max(-dot(position, to_sun), 0.0);
	float optical_depth = 0.0;
	float cloud_light_steps = effective_step_count(
		render_step_count(3.0, float(CLOUD_LIGHT_STEPS)));
	if (cloud_light_sample_budget <= 2) cloud_light_steps = 2.0;
	for (int i = 0; i < CLOUD_LIGHT_STEPS; i++) {
		if (float(i) >= cloud_light_steps) break;
		float segment_start = tangent_warped_boundary(float(i) / cloud_light_steps,
			0.0, distance_to_edge, closest);
		float segment_end = tangent_warped_boundary(float(i + 1) / cloud_light_steps,
			0.0, distance_to_edge, closest);
		float step_length = max(segment_end - segment_start, 0.0);
		vec3 p = position + to_sun * (0.5 * (segment_start + segment_end));
		// Use the identical weather + erosion + 3D billow field as the camera
		// integral.  A base-only mask was visibly inconsistent: a billow could be
		// bright on its lit face while casting no corresponding shadow.  Beer-Lambert
		// integration is now reciprocal in view and solar directions; the reduced
		// five-sample light quadrature keeps the incremental sky affordable.
		optical_depth += cloud_density(p) * cloud_extinction * step_length;
	}
	return exp(-min(optical_depth, 80.0));
}

float hg_phase(float mu, float g) {
	float g2 = g * g;
	return (1.0 - g2) / (4.0 * PI
		* pow(max(1.0 + g2 - 2.0 * g * mu, 1e-3), 1.5));
}

// The filtered subpass carries linear cloud radiance in RGB and Beer-Lambert
// transmission in alpha (1 means clear air). It uses the unchanged shared density
// field, so terrain shadows and foreground vessel extinction remain reciprocal.
vec4 integrate_clouds(vec3 view_dir) {
	vec3 up = normalize(local_up);
	vec3 to_sun = normalize(sun_dir);
	float outer_radius = planet_radius + atmosphere_height;
	vec3 origin = up * (planet_radius + max(observer_altitude, 1.0));
	vec2 atmosphere_hit = ray_sphere(origin, view_dir, outer_radius);
	float ray_start = max(atmosphere_hit.x, 0.0);
	vec2 ground_hit = ray_sphere(origin, view_dir, planet_radius);
	// Exact nearest interval through the spherical cloud shell. This remains geometric
	// from below the base through orbit; no altitude colour fade is involved.
	vec3 cloud_radiance = vec3(0.0);
	float cloud_transmittance = 1.0;
	// The opaque globe hides the sky below the horizon and carries its own clouds. The margin
	// keeps the texels that the filter blends into the visible limb.
	float limb_ratio = planet_radius / length(origin);
	bool behind_globe = ground_hit.x > ray_start
		&& dot(view_dir, up) < -sqrt(max(1.0 - limb_ratio * limb_ratio, 0.0)) - 0.025;
	if (cloud_enabled && !behind_globe && cloud_top_altitude > cloud_base_altitude) {
		vec2 outer_cloud = ray_sphere(origin, view_dir, planet_radius + cloud_top_altitude);
		vec2 inner_cloud = ray_sphere(origin, view_dir, planet_radius + cloud_base_altitude);
		float cloud_start = max(outer_cloud.x, 0.0);
		float cloud_end = outer_cloud.y;
		float origin_radius = length(origin);
		if (origin_radius < planet_radius + cloud_base_altitude && inner_cloud.y > cloud_start)
			cloud_start = inner_cloud.y;
		else if (inner_cloud.x > cloud_start && inner_cloud.x < cloud_end)
			cloud_end = inner_cloud.x;
		if (ground_hit.x > cloud_start && ground_hit.x < cloud_end)
			cloud_end = ground_hit.x;

        vec2 local_hit = ray_sphere(origin, view_dir, planet_radius + cloud_local_top_m);
        bool local_interval = cloud_in_local_core(origin + view_dir * max(cloud_start, local_hit.x))
                && cloud_in_local_core(origin + view_dir * min(cloud_end, local_hit.y));
        if (local_interval) {
            cloud_start = max(cloud_start, local_hit.x);
            cloud_end = min(cloud_end, local_hit.y);
        }
		if (cloud_end > cloud_start) {
			float cloud_closest = max(-dot(origin, view_dir), 0.0);
			float mu_cloud = dot(view_dir, to_sun);
			float phase_cloud = 0.82 * hg_phase(mu_cloud, 0.82)
				+ 0.18 * hg_phase(mu_cloud, -0.20);
			float cloud_view_steps = effective_step_count(
				local_interval ? float(CLOUD_LOCAL_VIEW_STEPS)
				: render_step_count(8.0, float(CLOUD_VIEW_STEPS)));
			float previous_cloud_density = 0.0;
			vec3 cloud_air_depth = cloud_foreground_air_depth(origin, view_dir,
				max(ray_start, 0.0), max(cloud_start, ray_start), cloud_closest);
			for (int i = 0; i < CLOUD_LOCAL_VIEW_STEPS; i++) {
				if (float(i) >= cloud_view_steps || cloud_transmittance < 0.005) break;
				float segment_start = tangent_warped_boundary(
					float(i) / cloud_view_steps, cloud_start, cloud_end, cloud_closest);
				float segment_end = tangent_warped_boundary(
					float(i + 1) / cloud_view_steps, cloud_start, cloud_end, cloud_closest);
				float cloud_step = max(segment_end - segment_start, 0.0);
				float jitter = stable_jitter(view_dir + up * 11.0 + float(i) * vec3(0.29, 0.53, 0.71));
                float t = mix(segment_start, segment_end,
					clamp(0.5 + jitter * (local_interval ? 0.04 : CLOUD_VIEW_JITTER), 0.14, 0.86));
				vec3 p = origin + view_dir * t;
				vec3 air_segment_depth = extinction(density_at_height(
                    length(p) - planet_radius)) * cloud_step;
				vec3 cloud_view_throughput = transmittance(
                    cloud_air_depth + air_segment_depth * 0.5);
				cloud_air_depth += air_segment_depth;
				float rho = cloud_density(p);
				// Trapezoidal density smoothing reuses the previous quadrature
				// sample instead of adding a second lookup. It removes visible
				// shell-step bands while preserving the same bounded integral.
				float smoothed_rho = local_interval || i == 0
					? rho : 0.5 * (previous_cloud_density + rho);
				previous_cloud_density = rho;
				if (smoothed_rho > 0.001) {
					float segment_alpha = 1.0
						- exp(-smoothed_rho * cloud_extinction * cloud_step);
					float direct_light = cloud_sun_transmittance(p, to_sun);
					vec3 atmospheric_sun = solar_transmittance(p, to_sun, outer_radius);
                    float daylight = smoothstep(-0.16, 0.08, dot(normalize(p), to_sun));
                    float diffuse = (0.018 + 0.025 * direct_light) * daylight;
                    vec3 sky_fill = 0.03 * (vec3(1.0)
                        - exp(-rayleigh_scattering * rayleigh_scale_height * 4.0));
                    vec3 source = atmospheric_solar_visibility
                        * (atmospheric_sun * (direct_light * phase_cloud + diffuse) + sky_fill * daylight);
					cloud_radiance += cloud_view_throughput * cloud_transmittance * source * segment_alpha;
					cloud_transmittance *= 1.0 - segment_alpha;
				}
			}
		}
	}
	// Near the surface the first visible cloud samples sit exactly on the
	// geometric horizon. Keep the cloud bank volumetric above that edge, but fade
	// the tangent silhouette over a small angular interval so the shell does not
	// become a one-pixel white seam against the ground. Orbital views are untouched.
	float low_altitude_cloud_fade = 1.0 - smoothstep(6000.0, 45000.0,
		max(observer_altitude, 0.0));
	float horizon_cloud_fade = smoothstep(-0.01, 0.10, dot(view_dir, up));
	cloud_radiance *= mix(1.0, horizon_cloud_fade, low_altitude_cloud_fade);

	return vec4(cloud_radiance, cloud_transmittance);
}

vec3 mie_lobe(vec3 g, float mu) {
	vec3 g2 = g * g;
	return 3.0 * (1.0 - g2) * (1.0 + mu * mu) / (8.0 * PI * (2.0 + g2)
		* pow(max(1.0 + g2 - 2.0 * g * mu, vec3(1e-3)), vec3(1.5)));
}

vec3 integrate_atmosphere(vec3 view_dir, bool lighting_pass, vec4 clouds) {
	vec3 up = normalize(local_up);
	vec3 to_sun = normalize(sun_dir);
	vec3 apparent_sun = refracted_sun_direction(to_sun, up, observer_altitude);
	float outer_radius = planet_radius + atmosphere_height;
	vec3 origin = up * (planet_radius + max(observer_altitude, 1.0));

	vec2 atmosphere_hit = ray_sphere(origin, view_dir, outer_radius);
	float ray_start = max(atmosphere_hit.x, 0.0);
	float ray_end = atmosphere_hit.y;
	bool crosses_atmosphere = ray_end > ray_start;
	bool hits_ground = false;

	vec2 ground_hit = ray_sphere(origin, view_dir, planet_radius);
	if (ground_hit.x > ray_start && ground_hit.x < ray_end) {
		ray_end = ground_hit.x;
		hits_ground = true;
	}

	vec3 optical_depth = vec3(0.0);
	vec3 in_scatter = vec3(0.0);
	vec3 diffuse_scatter = vec3(0.0);
	vec3 airglow_radiance = vec3(0.0);
	float air_column = 0.0;
	vec3 twilight_radiance = vec3(0.0);
	if (crosses_atmosphere && ray_end > ray_start) {
		float closest = max(-dot(origin, view_dir), 0.0);
		float mu = dot(view_dir, to_sun);
		float mu2 = mu * mu;
		float rayleigh_phase = 3.0 * (1.0 + mu2) / (16.0 * PI);
		vec3 mie_phase = mix(mie_lobe(mie_wide_g, mu), mie_lobe(mie_forward_g, mu),
			mie_forward_fraction);

		float view_steps = effective_step_count(
			// Lighting is a low-frequency integral over six cubemap faces. Keep the
			// same spherical transport and LUTs, but reserve fine quadrature for the
			// camera; startup must also stay bounded before the LUT worker completes.
			lighting_pass ? 6.0 : render_step_count(12.0, float(VIEW_STEPS)));
		for (int i = 0; i < VIEW_STEPS; i++) {
			if (float(i) >= view_steps) break;
			float segment_start = tangent_warped_boundary(float(i) / view_steps,
				ray_start, ray_end, closest);
			float segment_end = tangent_warped_boundary(float(i + 1) / view_steps,
				ray_start, ray_end, closest);
			float step_length = max(segment_end - segment_start, 0.0);
			float jitter = stable_jitter(view_dir + up * 3.7 + float(i) * vec3(0.17, 0.41, 0.83));
			float t = mix(segment_start, segment_end, clamp(0.5 + jitter * 0.18, 0.22, 0.78));
			vec3 sample_position = origin + view_dir * t;
			float height = length(sample_position) - planet_radius;
			vec3 density = density_at_height(height);
			air_column += density.x * step_length;
			vec3 sample_extinction = extinction(density);
			vec3 segment_depth = sample_extinction * step_length;
			vec3 view_throughput = transmittance(optical_depth + segment_depth * 0.5);
			vec3 sun_throughput = solar_transmittance(sample_position, to_sun, outer_radius);
			vec3 throughput = view_throughput * sun_throughput;
			vec3 scattering = rayleigh_scattering * density.x * rayleigh_phase
				+ mie_scattering * density.y * mie_phase;
			in_scatter += throughput * scattering * step_length;

			// Conservative local order-2 closure: redistribute a bounded fraction of
			// direct-beam losses isotropically. Planet shadow is kept at zero explicitly.
			if (!multiple_scattering_lut_enabled && !sun_is_occluded(sample_position, to_sun)) {
				vec3 beta_s = rayleigh_scattering * density.x + mie_scattering * density.y;
				vec3 omega = clamp(beta_s / max(sample_extinction, vec3(1e-12)), vec3(0.0), vec3(1.0));
				vec3 removed = clamp(vec3(1.0) - sun_throughput, vec3(0.0), vec3(1.0));
				vec3 source_2 = beta_s * omega * removed
					* (low_order_diffuse_strength / (4.0 * PI));
				diffuse_scatter += view_throughput * source_2 * step_length;
			}

			// Nightglow is emission, not reflected sunlight. Fade it only where daylight
			// overwhelms the tenuous 95–100 km O/OH layer; view extinction still applies.
			float local_solar_elevation = dot(normalize(sample_position), to_sun);
			float night_visibility = 1.0 - smoothstep(-0.10, 0.08, local_solar_elevation);
			float airglow_visibility = mix(
				clamp(airglow_daylight_fraction, 0.0, 1.0), 1.0, night_visibility);
			vec3 airglow_source = airglow_emission * airglow_density_at_height(height)
				+ airglow_secondary_emission
				* airglow_secondary_density_at_height(height);
			airglow_radiance += view_throughput * airglow_source
				* airglow_visibility * step_length;

			// Twilight is sunlight scattered by the rarefied upper atmosphere while the
			// observer is already in the planet's shadow.  The direct beam is correctly
			// zero below the horizon, but a finite spherical atmosphere still has a
			// sunlit limb above it.  The analytic depression term closes the last few
			// kilometres that a finite view-ray quadrature cannot resolve and fades out
			// exponentially through astronomical night.
			float observer_solar_elevation = dot(up, to_sun);
			float twilight_depression = exp(-max(-observer_solar_elevation, 0.0) / 0.095);
			float twilight_band = 1.0 - smoothstep(0.0, 0.10, observer_solar_elevation);
			float upper_layer = smoothstep(32000.0, 118000.0, height);
			float local_limb_light = smoothstep(-0.035, 0.08, local_solar_elevation);
			float sunlit_limb = max(local_limb_light, 0.08);
			vec3 twilight_beta = rayleigh_scattering * density.x * rayleigh_phase * 0.72
				+ mie_scattering * density.y * mie_phase * 1.28;
			twilight_radiance += view_throughput * twilight_beta
				* (twilight_depression * twilight_band * upper_layer * sunlit_limb * 24.0)
				* step_length;
			optical_depth += segment_depth;
		}
	}

	// The radiance cubemap needs broad atmospheric lighting, not a repeated
	// nested coastal-cloud march. The camera samples the filtered cloud subpass.
	vec3 cloud_radiance = clouds.rgb;
	float cloud_transmittance = clamp(clouds.a, 0.0, 1.0);

	vec3 stars = star_map(view_dir) * star_energy;
	vec3 star_transmittance = crosses_atmosphere ? transmittance(optical_depth) : vec3(1.0);
	if (hits_ground) stars = vec3(0.0);
	// Air ahead of this ray, in vertical columns of the whole atmosphere: one at the zenith from
	// the ground, some 35 at the horizon, and next to none looking up from 60 km.
	float airmass = surface_air_column > 0.0 ? air_column / surface_air_column : 0.0;
	float air = min(airmass, 1.0);
	// Sunlight reaches the air of this ray where the ray passes closest to the ground, which from
	// orbit can be on the other side of the terminator.
	vec3 closest_up = normalize(origin + view_dir * max(-dot(origin, view_dir), 0.0));
	float sun_up = smoothstep(-0.06, 0.10, dot(closest_up, to_sun));
	// Play-camera daylight: the starmap must not punch through the air ahead even if exposure
	// still thinks the scene is dark (T=0 pad, 19 km ascent).
	stars *= 1.0 - sun_up * air;

	// Return one linear HDR radiance domain. Godot's environment applies exposure and
	// tonemapping exactly once; compressing here previously clipped the limb before the
	// camera model could adapt and made the photosphere incomparable with the sky.
	// Observer-level visibility includes the planet below the horizon. The separate
	// atmospheric value excludes that local planet, because samples above the observer can
	// still see the Sun and produce twilight. It retains external occultations (Moon, etc.).
	vec3 atmosphere = ((in_scatter + diffuse_scatter + twilight_radiance)
		* atmospheric_solar_visibility
		+ cloud_radiance) * sun_illuminance;
	// The angular LUT transports orders two/three through the complete column and
	// resolves the view zenith and view/sun phase coordinates. Rays into the ground are
	// rejected by the LUT itself, so a planet cannot leak atmospheric fill through its
	// opaque surface; from altitude, those that pass between the local horizontal and the
	// limb keep the light of the horizontal instead of a dark band.
	float observer_solar_sin = dot(up, to_sun);
	float observer_view_cosine = hits_ground ? dot(view_dir, up) : max(dot(view_dir, up), 1e-4);
	float observer_view_sun_cosine = dot(view_dir, to_sun);
	vec3 global_multiple = angular_multiple_scattering_radiance(
		max(observer_altitude, 0.0), observer_solar_sin,
		observer_view_cosine, observer_view_sun_cosine);
	atmosphere += global_multiple
		* atmospheric_solar_visibility * sun_illuminance;
	// Chapman-style closure for the visible twilight dome.  At a grazing solar
	// elevation the line of sight is tangent below the high layer, so a pure
	// finite ray quadrature can return an incorrectly black horizon.  This term
	// uses the same exponential density falloff and fades with observer altitude;
	// the bounded gain is applied before the calibrated solar radiance scale.
	float observer_solar_elevation = dot(up, to_sun);
	float twilight_depression = exp(-abs(observer_solar_elevation) / 0.095);
	float twilight_band = twilight_depression;
	float sky_elevation = dot(view_dir, up);
	// EYEDIR is a view ray, so the same symmetric band works for either side of
	// the mathematical horizon; ground-hit rays are removed below.  This avoids
	// a one-sided sunrise/sunset discontinuity when the camera is exactly level.
	float twilight_horizon = exp(-abs(sky_elevation) / 0.32);
	vec3 sun_horizontal_raw = to_sun - up * observer_solar_elevation;
	vec3 sun_horizontal = length(sun_horizontal_raw) > 1e-4
		? normalize(sun_horizontal_raw) : vec3(1.0, 0.0, 0.0);
	float sun_facing = 0.68 + 0.32 * max(dot(view_dir, sun_horizontal), 0.0);
	float twilight_column = exp(-max(observer_altitude, 0.0) / 55000.0);
	float twilight_warmth = 0.5 + 0.5 * max(dot(view_dir, sun_horizontal), 0.0);
	vec3 twilight_tint = mix(vec3(0.11, 0.18, 0.38),
		vec3(0.60, 0.20, 0.055), twilight_warmth);
	atmosphere += twilight_tint * (TWILIGHT_LUMINANCE_GAIN * twilight_depression
		* twilight_band * twilight_horizon * sun_facing * twilight_column
		* (hits_ground ? 0.0 : air * clear_sky_gain))
		* atmospheric_solar_visibility * sun_illuminance;
	// Clear daylight sky calibrated on the pad, where the finite integral under-fills the play
	// camera. It is a function of the air ahead of the ray and of nothing else: a ray from any
	// height gets the pad sky seen through the same airmass, and below one airmass the thin
	// limit, brightness in proportion to the air. So it runs from the zenith down to the limb
	// without a band, and goes black with the air.
	if (airmass > 0.0) {
		// Airmass of a spherical shell inverted to the sine of the elevation that has it.
		float horizon_airmass_sq = 0.5 * PI * planet_radius / surface_air_column;
		float cosecant = 1.0 / max(airmass, 1.0);
		float h = hits_ground ? 0.0
			: clamp(cosecant - 1.0 / (horizon_airmass_sq * cosecant), 0.0, 1.0);
		vec3 dome = mix(vec3(0.58, 0.74, 0.94), vec3(0.08, 0.28, 0.72), pow(h, 0.38));
		float sun_glare = 0.08 * max(dot(view_dir, to_sun), 0.0);
		dome += vec3(sun_glare, sun_glare * 0.85, sun_glare * 0.55);
		// Rays into the ground keep the horizon haze over the first degrees of the pad view.
		dome *= hits_ground ? 1.0 : air;
		float dome_weight = clear_sky_gain * sun_up * atmospheric_solar_visibility
			* (hits_ground ? smoothstep(-0.045, 0.050, dot(view_dir, up)) : 1.0);
		// Low down, the limb starts at the radiance of the EarthGround horizon; the integral
		// comes back over a finite elevation interval, and everywhere once that ground is gone.
		float preserve_integrated = max(smoothstep(0.035, 0.18, h),
			smoothstep(8000.0, 40000.0, observer_altitude));
		vec3 daylight_floor = mix(dome, max(atmosphere, dome), preserve_integrated);
		atmosphere = mix(atmosphere, daylight_floor, dome_weight);
	}
	vec3 airglow = airglow_radiance * sun_illuminance;
	float sky_luminance = dot(atmosphere, vec3(0.2126, 0.7152, 0.0722));
	float eye_star_visibility = 1.0 - smoothstep(0.002, 0.035, sky_luminance);
	vec3 color = atmosphere + airglow + stars * star_transmittance * cloud_transmittance
		* eye_star_visibility * eye_star_gain;

	// Resolved solar photosphere. The radial term approximates visible-band limb
	// darkening; an angular occulting disc produces partial, total and annular eclipses.
	float sun_chord = length(view_dir - apparent_sun);
	float sun_radius_chord = 2.0 * sin(0.5 * sun_angular_radius);
	float sun_edge = max(sun_radius_chord * 0.08, 0.00025);
	float solar_disc = 1.0 - smoothstep(sun_radius_chord - sun_edge,
		sun_radius_chord + sun_edge, sun_chord);
	float radial = clamp(sun_chord / max(sun_radius_chord, 1e-6), 0.0, 1.0);
	float mu_limb = sqrt(max(1.0 - radial * radial, 0.0));
	float limb_darkening = (0.40 + 0.60 * mu_limb) / 0.80;
	float occultation = 1.0;
	if (solar_occluder_enabled) {
		float occ_chord = length(view_dir - normalize(solar_occluder_dir));
		float occ_radius_chord = 2.0 * sin(0.5 * solar_occluder_angular_radius);
		float occ_edge = max(occ_radius_chord * 0.015, 0.00015);
		occultation = smoothstep(occ_radius_chord - occ_edge,
			occ_radius_chord + occ_edge, occ_chord);
	}
	if (hits_ground) solar_disc = 0.0;
	vec3 solar_color = vec3(1.0, 0.985, 0.94) * star_transmittance;
	color += solar_color * sun_disc_radiance * solar_disc
		* limb_darkening * occultation * cloud_transmittance;

	if (hits_ground) {
		float nadir = clamp(-dot(view_dir, up), 0.0, 1.0);
		vec3 ground = mix(ground_horizon, ground_bottom, sqrt(nadir));
		vec3 ground_position = origin + view_dir * ray_end;
		float ground_sun = max(dot(normalize(ground_position), to_sun), 0.0);
		vec3 ground_direct = solar_transmittance(ground_position, to_sun, outer_radius);
		// Soften the geometric planet edge so pad play-camera horizon is haze,
		// not a one-pixel black seam against the daylight dome.
		float ground_mix = smoothstep(-0.018, 0.040, -dot(view_dir, up));
		color += ground * transmittance(optical_depth)
			* (0.012 + 0.24 * ground_sun * ground_direct * solar_visibility)
			* clamp(ground_fill_strength, 0.0, 1.0) * ground_mix;
	}

	// The sky is finally quantised by the framebuffer/tonemapper. A tiny deterministic
	// blue-noise-like offset prevents 8-bit twilight gradients from forming horizontal
	// contour bands; it is view-stable (unlike TIME noise) and far below visible radiance.
	// It never exceeds the radiance itself: clipping at zero would add light to a black sky.
	return color + min(vec3(0.0015), 2.0 * color)
		* stable_jitter(view_dir * 4096.0 + up * 13.0);
}

void sky() {
#if CURRENT_RENDERER == RENDERER_COMPATIBILITY
	// Godot 4.6.3's GLES sky subpass lookup emits Vulkan-style sampler
	// constructors, which fail GLSL compilation. Retain the bounded integral
	// directly for camera rays; keep cloud transport out of lighting cubemaps.
	vec4 clouds = vec4(0.0, 0.0, 0.0, 1.0);
	if (!AT_CUBEMAP_PASS && cloud_enabled) clouds = integrate_clouds(normalize(EYEDIR));
	COLOR = integrate_atmosphere(normalize(EYEDIR), AT_CUBEMAP_PASS, clouds);
#else
	if (AT_QUARTER_RES_PASS) {
		if (AT_CUBEMAP_PASS || !cloud_enabled) {
			COLOR = vec3(0.0);
			ALPHA = 1.0;
		} else {
			vec4 clouds = integrate_clouds(normalize(EYEDIR));
			COLOR = clouds.rgb;
			ALPHA = clouds.a;
		}
	} else {
		vec4 clouds = AT_CUBEMAP_PASS ? vec4(0.0, 0.0, 0.0, 1.0) : QUARTER_RES_COLOR;
		COLOR = integrate_atmosphere(normalize(EYEDIR), AT_CUBEMAP_PASS, clouds);
	}
#endif
}
