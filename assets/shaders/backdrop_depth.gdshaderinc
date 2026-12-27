// Depth of a surface traced in the shader, in the order of the rasterized scene around it.
// The projection loses its far plane to rounding: near/far is about 1e-6 there, next to a term of
// order one, so far surfaces came out behind the far plane and the sky covered them. Keep the
// depth that rasterized geometry gets over most of the range, and past nine tenths of it follow a
// tenth of the near term instead: that one only falls with distance and never reaches the sky.
float physical_backdrop_depth(vec3 physical_view, mat4 projection) {
    vec4 clip = projection * vec4(physical_view, 1.0);
    float range = 1.0 - CLIP_SPACE_FAR;
    float ndc = clip.z / clip.w;
    float depth = max(ndc - CLIP_SPACE_FAR, 0.1 * projection[3][2] / clip.w) / range;
#if CURRENT_RENDERER == RENDERER_COMPATIBILITY
    // Two steps of the 24-bit buffer: any less rounds to the sky.
    depth = max(depth, 2.0 / 16777216.0);
#endif
    return clamp(depth, 0.0, 1.0);
}
