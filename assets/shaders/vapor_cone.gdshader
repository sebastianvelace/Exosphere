// Condensation around a vehicle at the speed of sound: a thin shell of cloud behind its shoulder.
// The mesh is an open cone one unit long, front end up. An optical proxy, not a flow solution.
shader_type spatial;
render_mode unshaded, blend_mix, cull_disabled, depth_draw_never, shadows_disabled;

uniform float opacity : hint_range(0.0, 1.0) = 0.0;
uniform float daylight : hint_range(0.0, 1.0) = 1.0;
// Sunlit cloud, on the scale of the pad steam.
uniform float sunlit_radiance = 1.2;
varying vec3 shell;

float hash(vec3 cell) {
	vec3 p = fract(cell * 0.1031);
	p += dot(p, p.yzx + 33.33);
	return fract((p.x + p.y) * p.z);
}

float noise(vec3 p) {
	vec3 c = floor(p);
	vec3 f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	vec2 e = vec2(0.0, 1.0);
	return mix(
		mix(mix(hash(c), hash(c + e.yxx), f.x), mix(hash(c + e.xyx), hash(c + e.yyx), f.x), f.y),
		mix(mix(hash(c + e.xxy), hash(c + e.yxy), f.x), mix(hash(c + e.xyy), hash(c + e.yyy), f.x), f.y), f.z);
}

void vertex() {
	shell = VERTEX;
}

void fragment() {
	float along = 0.5 - shell.y;
	vec3 stream = vec3(normalize(shell.xz) * 3.0, along * 2.2 - TIME * 5.0).xzy;
	float billow = 0.65 * noise(stream) + 0.35 * noise(stream * 2.7);
	// Dense just behind the shoulder, torn apart towards the rear.
	float body = smoothstep(0.0, 0.16, along) * (1.0 - smoothstep(0.30, 0.95, along + (billow - 0.5) * 0.7));
	// A thin shell is thicker along a grazing ray, but its outline has no edge.
	float facing = abs(dot(normalize(NORMAL), normalize(VIEW)));
	float depth = min(0.55 / max(facing, 0.10), 1.0) * smoothstep(0.0, 0.28, facing);
	ALBEDO = vec3(0.97, 0.98, 1.0) * sunlit_radiance * daylight * mix(0.72, 1.12, billow);
	// Nothing lights it at night.
	ALPHA = clamp(daylight * opacity * body * depth * mix(0.60, 1.40, billow), 0.0, 0.90);
}
