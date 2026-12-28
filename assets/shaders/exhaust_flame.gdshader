// Exhaust of one engine, or of a cluster that burns as one: an axisymmetric volume of glowing gas. The mesh
// is only an envelope that decides which pixels to shade, once each. Every pixel follows its ray to
// the point nearest the axis and takes the light of the chord through the gas there, so the flame
// has no polygon edges and looks the same from every side. ExhaustFlame (C#) sets sizes and density.
shader_type spatial;
#include "res://assets/shaders/cloud_foreground_transmission.gdshaderinc"
render_mode unshaded, blend_mix, cull_disabled, depth_draw_never, shadows_disabled;

// Metres. The mesh is a unit cylinder with its axis on Y; the nozzle exit is at the origin, the tip at -Y.
uniform float flame_length = 30.0;
uniform float drawn_length = 30.0;      // shorter where the flame of the whole cluster takes over
uniform float start_radius = 0.5;
uniform float full_radius = 2.0;
uniform float growth = 10.0;
uniform float optical_depth = 1.0;
uniform float glow : hint_range(0.0, 1.0) = 1.0;
// Dark, fuel-rich gas between the nozzle and the flame front.
uniform float front_offset = 0.0;
// A cluster becomes one flame between these distances; before them each engine has its own.
uniform vec2 merge_range = vec2(-1.0, 0.0);
uniform vec2 handover_range = vec2(1e6, 2e6);   // where an engine's own flame gives way to that one
uniform float shock_cell = 0.0;
uniform float shock_contrast : hint_range(0.0, 1.0) = 0.0;
uniform vec3 core_color = vec3(1.0);
uniform vec3 edge_color = vec3(1.0);
uniform vec3 tail_color = vec3(1.0);
uniform vec3 thin_color = vec3(0.5);
uniform vec3 ground_up = vec3(0.0, 1.0, 0.0);
uniform float ground_height = 1e6;      // of the nozzle exit
uniform float flow = 0.0;               // eddy lengths the gas has moved

const vec3 UNBURNT = vec3(0.045, 0.030, 0.022);

varying vec3 v_point;
varying vec3 v_camera;
varying float v_cloud;       // light left after the cloud in front: too smooth to integrate at every pixel

float radius_at(float x) { return start_radius + (full_radius - start_radius) * (1.0 - exp(-x / growth)); }
// The envelope leaves room for the eddies, none at the nozzle, and holds the circle its polygon cuts.
float envelope_at(float x) { return radius_at(x) * (1.015 + 0.22 * smoothstep(0.0, 6.0 * start_radius, x)); }

void vertex() {
	float along = 0.5 - VERTEX.y;
	float x = drawn_length * along * along;     // more rings where the gas opens fastest
	VERTEX = vec3(VERTEX.x * 2.0 * envelope_at(x), -x, VERTEX.z * 2.0 * envelope_at(x));
	v_point = VERTEX;
	v_camera = (inverse(MODEL_MATRIX) * vec4(CAMERA_POSITION_WORLD, 1.0)).xyz;
	v_cloud = foreground_cloud_transmission((MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz - CAMERA_POSITION_WORLD);
}

float hash(float n) { return fract(sin(n) * 43758.5453123); }
float noise3(vec3 p) {
	vec3 i = floor(p);
	vec3 f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	float n = dot(i, vec3(1.0, 57.0, 113.0));
	return mix(mix(mix(hash(n), hash(n + 1.0), f.x), mix(hash(n + 57.0), hash(n + 58.0), f.x), f.y),
		mix(mix(hash(n + 113.0), hash(n + 114.0), f.x), mix(hash(n + 170.0), hash(n + 171.0), f.x), f.y), f.z);
}

void fragment() {
	// One layer per pixel: the near wall from outside, the far wall from inside.
	bool inside = v_camera.y < 0.0 && v_camera.y > -drawn_length
		&& length(v_camera.xz) < envelope_at(-v_camera.y);
	if (FRONT_FACING == inside) discard;
	vec3 ray = normalize(v_point - v_camera);
	vec3 from = inside ? v_camera : v_point;
	float height = ground_height + dot(from, ground_up);
	if (height <= 0.0) discard;

	// Nearest point to the axis, kept between nozzle, tip and ground.
	float across = dot(ray.xz, ray.xz);
	float t = -dot(from.xz, ray.xz) / max(across, 1e-5);
	if (abs(ray.y) > 1e-4) {
		float exit = -from.y / ray.y;
		float tip = (-drawn_length - from.y) / ray.y;
		t = clamp(t, min(exit, tip), max(exit, tip));
	}
	float fall = -dot(ray, ground_up);
	if (fall > 1e-4) t = min(t, height / fall);
	vec3 point = from + ray * max(t, 0.0);
	float x = max(-point.y, 0.0);
	float radius = radius_at(x);

	// Eddies shed at the edge ride down the flame and eat into its core within a few radii.
	float mixed = smoothstep(0.0, 6.0 * start_radius, x);
	vec2 around = normalize(v_point.xz + vec2(1e-4));
	float along = x / full_radius;
	float eddies = 0.62 * noise3(vec3(around * 1.7, along * 1.1 - flow))
		+ 0.38 * noise3(vec3(around * 4.3, along * 2.9 - flow * 1.7));
	float q = length(point.xz) / radius * (1.0 + 0.44 * (eddies - 0.5) * mixed);
	float chord = pow(max(1.0 - q * q, 0.0), mix(0.5, 1.3, mixed));

	float reach = x / flame_length + 0.30 * (eddies - 0.5) * mixed;
	float body = 1.0 - smoothstep(0.45, 1.0, reach);
	float gathered = smoothstep(merge_range.x, merge_range.y, x)
		* (1.0 - smoothstep(handover_range.x, handover_range.y, x));
	float thinning = mix(start_radius / radius, 1.0, glow);
	float depth = optical_depth * chord * body * gathered * thinning / max(sqrt(across), 0.35);

	float heat = clamp(chord * (1.15 - 0.55 * reach) + 0.55 * (eddies - 0.5) * mixed, 0.0, 1.0);
	vec3 color = mix(edge_color, core_color, smoothstep(0.25, 0.85, heat));
	color = mix(color, tail_color, smoothstep(0.30, 0.95, reach)) * (0.72 + 0.56 * eddies);
	color = mix(thin_color, color, glow);

	if (shock_cell > 0.0) {
		float node = pow(max(-cos(TAU * x / shock_cell), 0.0), 6.0) * exp(-4.5 * q * q)
			* (1.0 - smoothstep(0.0, 6.0 * shock_cell, x)) * shock_contrast;
		depth *= 1.0 + 1.5 * node;
		color = mix(color, core_color * 1.35, node);
	}
	if (front_offset > 0.0) {
		float lit = smoothstep(0.86, 1.14, x / front_offset + 0.5 * (eddies - 0.5));
		color = mix(UNBURNT, color, mix(1.0, lit, glow));
	}

	ALBEDO = color;
	ALPHA = (1.0 - exp(-depth)) * v_cloud;
}
