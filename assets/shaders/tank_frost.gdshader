// Frost on the skin of a cryogenic tank, drawn as a shell just proud of the hull.
//
// The mesh is authored in metres in the part frame. The frost covers the skin from the bulkhead up
// to the liquid level; where coverage is below one it breaks into patches that show the paint.
// Gaps are discarded, not blended, so the shell stays in the opaque pass.
shader_type spatial;
render_mode cull_back, diffuse_burley, specular_schlick_ggx;

uniform float bottom;
uniform float level;
uniform float thin_top = 0.3;
uniform float coverage : hint_range(0.0, 1.0) = 1.0;

varying vec3 skin;

float hash(vec3 p) {
    p = fract(p * 0.1031);
    p += dot(p, p.zyx + 31.32);
    return fract((p.x + p.y) * p.z);
}

float noise(vec3 p) {
    vec3 i = floor(p);
    vec3 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    return mix(
        mix(mix(hash(i), hash(i + vec3(1, 0, 0)), f.x),
            mix(hash(i + vec3(0, 1, 0)), hash(i + vec3(1, 1, 0)), f.x), f.y),
        mix(mix(hash(i + vec3(0, 0, 1)), hash(i + vec3(1, 0, 1)), f.x),
            mix(hash(i + vec3(0, 1, 1)), hash(i + vec3(1, 1, 1)), f.x), f.y), f.z);
}

void vertex() {
    skin = VERTEX + vec3(40.0);
}

void fragment() {
    float y = skin.y - 40.0;
    // Patches are taller than wide: the ice builds along the path of the running condensation.
    float patches = 0.5 * noise(skin * vec3(1.6, 0.35, 1.6)) + 0.5 * noise(skin * vec3(4.5, 0.8, 4.5));
    float here = coverage * (1.0 - 0.55 * smoothstep(level - thin_top, level, y));
    float limit = mix(0.24, 0.76, here) + max(0.0, here - 0.9) * 3.0;
    if (patches > limit || y > level - 0.12 * patches || y < bottom + 0.10 * patches) {
        discard;
    }
    ALBEDO = mix(vec3(0.78, 0.82, 0.85), vec3(0.93, 0.95, 0.96), noise(skin * vec3(5.0, 1.6, 5.0)));
    ROUGHNESS = 0.92;
    SPECULAR = 0.3;
}
