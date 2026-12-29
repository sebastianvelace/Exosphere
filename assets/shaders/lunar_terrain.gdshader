// Ground of the Moon around the vehicle, drawn over the globe's map: LunarTerrainController.cs.
shader_type spatial;
render_mode ambient_light_disabled, specular_disabled;
#include "res://assets/shaders/lunar_photometry.gdshaderinc"

const int LEVELS = 4;
// Metres per texel of each level, and width of the repeating square in texels of the level it refines.
const float TEXEL_M[LEVELS] = float[LEVELS](1.0, 4.0, 32.0, 256.0);
const float TILE_TEXELS = 256.0;

uniform sampler2D map_tex : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
// Slopes along the two axes of the level, light that reaches the ground, brightness against the map.
uniform sampler2DArray level_field : filter_linear_mipmap_anisotropic, repeat_disable;
uniform sampler2DArray level_height : filter_linear, repeat_disable;
uniform sampler2D tile_field : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D tile_height : filter_linear, repeat_enable;
// Position of the node (m) to texture coordinates of each level.
uniform vec4 level_u[LEVELS];
uniform vec4 level_v[LEVELS];
uniform vec2 tile_offset[LEVELS];
uniform float level_ready[LEVELS];

uniform float body_radius_m = 1737400.0;
uniform float near_m = 1.5;
uniform float reach_m = 5000.0;
uniform mat3 node_to_body;
uniform vec2 touchdown_m = vec2(0.0);
uniform float clear_radius_m = 7.0;
uniform float day_gain = 1.0;
uniform float solar_visibility = 1.0;
uniform vec3 earth_dir = vec3(0.0, 1.0, 0.0);
uniform float earth_share = 0.0;

varying vec3 ground_m;
varying float sunlit;

vec2 level_uv(int level, vec3 p) {
    return vec2(dot(level_u[level], vec4(p, 1.0)), dot(level_v[level], vec4(p, 1.0)));
}

float level_weight(int level, vec2 uv) {
    vec2 from_centre = abs(uv - 0.5) * 2.0;
    return level_ready[level] * (1.0 - smoothstep(0.72, 0.96, max(from_centre.x, from_centre.y)));
}

// The physics stands the vehicle on the sphere, so the smallest craters also end around its feet.
float outside_touchdown(vec3 p) {
    return smoothstep(clear_radius_m, clear_radius_m + 4.0, distance(p.xz, touchdown_m));
}

void vertex() {
    // VERTEX carries the bearing and, in y, the ring from 0 to 1.
    float r = near_m * (exp(VERTEX.y * log(1.0 + reach_m / near_m)) - 1.0);
    vec3 p = vec3(VERTEX.x * r, -r * r / (body_radius_m + sqrt(max(body_radius_m * body_radius_m - r * r, 0.0))), VERTEX.z * r);
    float height = 0.0;
    float left = 1.0;
    for (int i = 0; i < LEVELS && left > 0.001; i++) {
        vec2 uv = level_uv(i, p);
        float weight = left * level_weight(i, uv);
        if (weight <= 0.0) continue;
        float h = textureLod(level_height, vec3(uv, float(i)), 0.0).r;
        if (i == 0)
            h += textureLod(tile_height, uv * float(textureSize(level_height, 0).x) / TILE_TEXELS + tile_offset[0], 0.0).r
                * outside_touchdown(p) * (1.0 - smoothstep(60.0, 180.0, r));
        height += weight * h;
        left -= weight;
    }
    ground_m = p;
    VERTEX = p + normalize(p + vec3(0.0, body_radius_m, 0.0)) * height;
}

void fragment() {
    vec3 up = normalize(ground_m + vec3(0.0, body_radius_m, 0.0));
    vec3 along_x = dFdx(ground_m), along_y = dFdy(ground_m);
    float tiles = float(textureSize(level_field, 0).x) / TILE_TEXELS;
    vec3 slope = vec3(0.0);
    float light = 0.0;
    float brightness = 0.0;
    float left = 1.0;
    // Two or four texture reads: one level and its square, two where levels meet.
    for (int i = 0; i < LEVELS && left > 0.001; i++) {
        vec2 uv = level_uv(i, ground_m);
        float weight = left * level_weight(i, uv);
        if (weight <= 0.0) continue;
        vec2 uv_x = vec2(dot(level_u[i].xyz, along_x), dot(level_v[i].xyz, along_x));
        vec2 uv_y = vec2(dot(level_u[i].xyz, along_y), dot(level_v[i].xyz, along_y));
        vec4 field = textureGrad(level_field, vec3(uv, float(i)), uv_x, uv_y);
        vec4 small = textureGrad(tile_field, uv * tiles + tile_offset[i], uv_x * tiles, uv_y * tiles);
        if (i == 0) small = mix(vec4(0.0, 0.0, 1.0, 1.0), small, outside_touchdown(ground_m));
        float width_m = TEXEL_M[i] * float(textureSize(level_field, 0).x);
        vec2 rise = field.xy + small.xy;
        slope += weight * width_m * (level_u[i].xyz * rise.x + level_v[i].xyz * rise.y);
        light += weight * field.z * small.z;
        brightness += weight * field.w * small.w;
        left -= weight;
    }
    sunlit = (light + left) * solar_visibility;
    vec3 normal = normalize(up - slope);

    vec3 b = node_to_body * up;
    vec2 map_uv = vec2(atan(b.z, b.x) / TAU + 0.5, 0.5 - asin(clamp(b.y, -1.0, 1.0)) / PI);
    vec2 map_x = dFdx(map_uv), map_y = dFdy(map_uv);
    map_x.x -= round(map_x.x);
    map_y.x -= round(map_y.x);
    ALBEDO = textureGrad(map_tex, map_uv, map_x, map_y).rgb * (brightness + left);
    EMISSION = ALBEDO * earth_share * max(dot(normal, earth_dir), 0.0);
    NORMAL = normalize((VIEW_MATRIX * MODEL_MATRIX * vec4(normal, 0.0)).xyz);
    ROUGHNESS = 1.0;
}

void light() {
    if (LIGHT_IS_DIRECTIONAL)
        DIFFUSE_LIGHT += vec3(day_gain * sunlit * ATTENUATION
            * lunar_reflectance(dot(NORMAL, LIGHT), dot(NORMAL, VIEW), dot(LIGHT, VIEW)));
    else
        DIFFUSE_LIGHT += LIGHT_COLOR * ATTENUATION * max(dot(NORMAL, LIGHT), 0.0) / PI;
}
