// Lunar-Lambert reflectance of regolith, 1 with the Sun behind the observer: McEwen (1991), Icarus 92, 298,
// with the phase term of USGS ISIS. The Moon has no dark limb at full phase and falls off fast towards the terminator.
float lunar_reflectance(float mu0, float mu, float cos_phase) {
    float g = degrees(acos(clamp(cos_phase, -1.0, 1.0)));
    float lommel = 1.0 - 0.019 * g + 0.242e-3 * g * g - 1.46e-6 * g * g * g;
    // The fit ends at zero at 104 degrees: meet it without an edge across the ground.
    lommel = min(0.5 * (lommel + sqrt(lommel * lommel + 0.01)), 1.0);
    mu0 = max(mu0, 0.0);
    return mu0 * (lommel * 2.0 / max(mu0 + max(mu, 0.0), 0.001) + 1.0 - lommel);
}
