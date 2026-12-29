// Dust sheet an engine blows off an airless ground: grains in ballistic flight, flat, radial, never billowing.
// The mesh is a box standing on the ground; positions are metres from the foot of the plume.
shader_type spatial;
render_mode unshaded, blend_mix, cull_front, depth_draw_never, depth_test_disabled, shadows_disabled;

#include "res://assets/shaders/lunar_photometry.gdshaderinc"

uniform sampler2D scene_depth : hint_depth_texture, repeat_disable, filter_nearest;
uniform sampler2D surface_tex : source_color, hint_default_white, filter_linear_mipmap;
uniform vec3 surface_tint : source_color = vec3(0.5);
uniform float tex_amount = 0.0;
uniform vec2 surface_uv = vec2(0.5); // the place on the map of the globe
uniform vec3 sun_dir = vec3(0.0, 1.0, 0.0); // from the foot, in the axes of the sheet
uniform float solar_visibility = 1.0;
uniform float dust_gain = 2.0;       // sunlit dust over the ground it came from
uniform float sheet_slope = 0.0524;
uniform float reach_m = 180.0;
uniform float extinction = 0.0;      // per metre, over the eroding ground
uniform float erosion_radius_m = 5.0;
uniform float clear_radius_m = 0.0;  // the last grains have gone this far
uniform float streak_phase = 0.0;    // streak lengths travelled, wraps at 256
varying vec3 eye;
varying vec3 surface;

// The box has its origin at half its height.
vec3 from_foot(vec3 model) {
	return model + vec3(0.0, 0.5 * reach_m * sheet_slope, 0.0);
}

void vertex() {
	eye = from_foot((inverse(MODEL_MATRIX) * INV_VIEW_MATRIX[3]).xyz);
	surface = from_foot(VERTEX);
}

float hash(vec2 cell) {
	vec3 p = fract(vec3(cell.xyx) * 0.1031);
	p += dot(p, p.yzx + 33.33);
	return fract((p.x + p.y) * p.z);
}

// Value noise that closes on itself: round the circle in x, with the phase in y.
float noise(vec2 p, vec2 period) {
	vec2 c = floor(p);
	vec2 f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	vec2 a = mod(c, period);
	vec2 b = mod(c + 1.0, period);
	return mix(mix(hash(a), hash(vec2(b.x, a.y)), f.x), mix(hash(vec2(a.x, b.y)), hash(b), f.x), f.y);
}

float density(vec3 p) {
	float r = length(p.xz);
	float height = p.y / max(r * sheet_slope, 1e-4);
	float spread = min(1.0, erosion_radius_m * erosion_radius_m / max(r * r, 1e-4));
	float round_angle = atan(p.z, p.x) / TAU + 0.5;
	float streaks = 0.6 * noise(vec2(round_angle * 90.0, r / 50.0 - streak_phase), vec2(90.0, 256.0))
		+ 0.4 * noise(vec2(round_angle * 260.0, r / 25.0 - streak_phase * 2.0), vec2(260.0, 256.0));
	// The soft top of the sheet holds back what 1.18 restores to the column.
	return extinction * spread * (0.2 + 1.6 * smoothstep(0.2, 0.8, streaks))
		* 1.18 * (1.0 - smoothstep(0.7, 1.0, height))
		* smoothstep(clear_radius_m, clear_radius_m * 1.15 + 0.01, r)
		* (1.0 - smoothstep(0.5 * reach_m, reach_m, r));
}

void fragment() {
	vec3 ray = normalize(surface - eye);
	vec3 inverse_ray = 1.0 / (ray + vec3(1e-7));
	vec3 half_box = vec3(reach_m, reach_m * sheet_slope, reach_m);
	vec3 ta = (vec3(-reach_m, 0.0, -reach_m) - eye) * inverse_ray;
	vec3 tb = (half_box - eye) * inverse_ray;
	vec3 lo = min(ta, tb);
	vec3 hi = max(ta, tb);
	float start = max(max(lo.x, lo.y), max(lo.z, 0.0));
	float end = min(min(hi.x, hi.y), hi.z);
	bool on_ground = ray.y < 0.0 && end >= ta.y - 0.001;
	float z = texture(scene_depth, SCREEN_UV).r;
	if (z > 0.0000001) {
		vec3 ndc = vec3(SCREEN_UV * 2.0 - 1.0, z);
		#if CURRENT_RENDERER == RENDERER_COMPATIBILITY
			ndc.z = z * 2.0 - 1.0;
		#endif
		vec4 view_point = INV_PROJECTION_MATRIX * vec4(ndc, 1.0);
		if (abs(view_point.w) > 0.0000000001) {
			vec3 opaque = from_foot((inverse(MODEL_MATRIX) * INV_VIEW_MATRIX * (view_point / view_point.w)).xyz);
			float hull = dot(opaque - eye, ray);
			if (hull < end) { end = hull; on_ground = false; }
		}
	}
	if (end <= start) { discard; }

	// The ray crosses the cone that tops the sheet at most twice.
	float k = sheet_slope * sheet_slope;
	float a = ray.y * ray.y - k * dot(ray.xz, ray.xz);
	float b = eye.y * ray.y - k * dot(eye.xz, ray.xz);
	float c = eye.y * eye.y - k * dot(eye.xz, eye.xz);
	float root = b * b - a * c;
	vec2 crossing = vec2(start);
	if (root > 0.0 && abs(a) > 1e-9) {
		vec2 t = vec2(-b - sqrt(root), -b + sqrt(root)) / a;
		crossing = clamp(vec2(min(t.x, t.y), max(t.x, t.y)), start, end);
	}
	float stops[4] = { start, crossing.x, crossing.y, end };
	// Even steps in the angle about the foot of the plume: the dust thins with the square of the distance.
	float middle = -dot(eye.xz, ray.xz) / max(dot(ray.xz, ray.xz), 1e-6);
	float closest = max(length(eye.xz + ray.xz * middle), 0.5);
	float depth = 0.0;
	for (int s = 0; s < 3; s++) {
		float length_m = stops[s + 1] - stops[s];
		if (length_m < 1e-4) { continue; }
		vec3 inside = eye + ray * (stops[s] + 0.5 * length_m);
		if (inside.y > length(inside.xz) * sheet_slope) { continue; }
		float from = atan((stops[s] - middle) / closest);
		float step_angle = (atan((stops[s + 1] - middle) / closest) - from) / 6.0;
		for (int i = 0; i < 6; i++) {
			float angle = from + (float(i) + 0.5) * step_angle;
			float t = middle + closest * tan(angle);
			depth += density(eye + ray * t) * closest * step_angle / (cos(angle) * cos(angle));
		}
	}

	// Picture model of the film analysis: the ground is seen by light that crossed the dust twice.
	float clear = exp(-depth);
	float cover = 1.0 - (on_ground ? clear * clear : clear);
	if (cover < 0.004) { discard; }
	vec3 ground = mix(surface_tint, textureLod(surface_tex, surface_uv, 0.0).rgb, tex_amount);
	float sunlight = solar_visibility * lunar_reflectance(sun_dir.y, abs(ray.y), dot(sun_dir, -ray));
	ALBEDO = ground * sunlight * dust_gain * (1.0 - clear) / cover;
	ALPHA = cover;
}
