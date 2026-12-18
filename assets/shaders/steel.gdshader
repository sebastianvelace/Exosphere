// Mill 304L analog for Starship / Super Heavy.
//
// The hull participates in Godot's metallic PBR path so the procedural sky,
// directional light, shadows and Forward+ reflections shape the vehicle. A tiny
// emission floor preserves silhouette readability without replacing real light.
shader_type spatial;
render_mode cull_back, diffuse_burley, specular_schlick_ggx;

uniform vec3  base_tint    : source_color = vec3(0.66, 0.66, 0.68);
uniform float metallic_val : hint_range(0.0, 1.0) = 0.86;
uniform float rough_val    : hint_range(0.0, 1.0) = 0.28;
uniform float spec_val     : hint_range(0.0, 1.0) = 0.62;

uniform float weld_spacing : hint_range(0.1, 8.0)  = 1.6;
uniform float weld_depth   : hint_range(0.0, 0.5)  = 0.14;
uniform float brush_amt    : hint_range(0.0, 0.5)  = 0.16;

uniform float soot_y0      = -1000.0;
uniform float soot_y1      = -1000.0;
uniform vec3  soot_color   : source_color = vec3(0.16, 0.15, 0.15);

uniform float fill_strength : hint_range(0.0, 0.12) = 0.028;
uniform vec3  rim_color : source_color = vec3(0.55, 0.72, 1.0);
uniform float rim_strength : hint_range(0.0, 0.45) = 0.28;
uniform float sky_bounce : hint_range(0.0, 8.0) = 0.92;

uniform vec3  emit_color   : source_color = vec3(1.0, 0.35, 0.0);
uniform float emit_strength : hint_range(0.0, 4.0) = 0.0;

varying vec3 v_local;

float hash11(float p) {
    p = fract(p * 0.1031);
    p *= p + 33.33;
    p *= p + p;
    return fract(p);
}

void vertex() {
    v_local = VERTEX;
}

void fragment() {
    float band   = v_local.y / max(weld_spacing, 0.001);
    float bandId = floor(band);
    // A rolled ring has a narrow weld and a broader heat-affected strip.
    // Filter in unwrapped coordinates so crossing the joint never spikes
    // the footprint. Unresolved seams converge to their average coverage.
    float width = max(fwidth(band), 0.001);
    float joint = abs(fract(band + 0.5) - 0.5);
    float resolved = 1.0 - smoothstep(0.18, 0.75, width);
    float seam = mix(0.035, 1.0 - smoothstep(0.0, 0.035 + width, joint), resolved);
    float bandVar = (hash11(bandId) - 0.5) * resolved;

    // Use a fine circumferential finish instead of angular stripes. The
    // reflection changes across rolled sheets even where albedo is uniform.
    float grain = (hash11(floor(band * 96.0)) - 0.5)
        * (1.0 - smoothstep(0.002, 0.012, width));
    vec3 col = base_tint * (1.0 + bandVar * 0.045);
    col *= 1.0 - seam * min(weld_depth, 0.10);

    // SteelMat supplies the clean/sooty limits in either order. Normalize them
    // here before smoothstep; clamping a negative interval to 0.001 collapses
    // the intended gradient into a hard, nearly full-height soot cutoff.
    float soot = 0.0;
    if (soot_y0 > -999.0 && soot_y1 > -999.0) {
        float sootLow = min(soot_y0, soot_y1);
        float sootHigh = max(soot_y0, soot_y1);
        soot = 1.0 - smoothstep(sootLow, max(sootHigh, sootLow + 0.001), v_local.y);
    }
    col = mix(col, soot_color, soot * 0.85);

    vec3 n = normalize(NORMAL);
    vec3 v = normalize(VIEW);
    float nDotV = clamp(dot(n, v), 0.0, 1.0);
    float rim = (1.0 - nDotV) * (1.0 - nDotV) * rim_strength;

    float skyFloor = clamp(sky_bounce / 1.10, 0.0, 1.0);
    vec3 emission = col * fill_strength * mix(0.55, 1.0, skyFloor);
    emission += rim_color * rim * 0.12;
    // Engine-bay OmniLights already illuminate surfaces with distance falloff.
    // A whole-hull orange emission made the booster look copper during ascent.
    if (emit_strength > 0.001) {
        emission += emit_color * emit_strength;
    }

    ALBEDO = col;
    METALLIC = metallic_val;
    ROUGHNESS = clamp(rough_val + seam * weld_depth + brush_amt * (bandVar + grain), 0.08, 0.96);
    SPECULAR = spec_val;
    EMISSION = emission;
    // Do not write ALPHA: even 1.0 routes this opaque hull through transparency,
    // excluding it from depth-based reflections and ambient occlusion.
}
