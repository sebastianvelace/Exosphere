// Light of the night side as shares of direct sunlight, from Visual/NightIllumination.cs.
uniform vec3 moon_dir = vec3(0.0, 1.0, 0.0);
uniform float moon_share : hint_range(0.0, 0.01) = 0.0;
uniform float night_sky_share : hint_range(0.0, 0.001) = 0.0;
// Thick cloud returns about six tenths of the light that falls on it.
const float NIGHT_CLOUD_REFLECTANCE = 0.6;

float night_share(vec3 normal) {
    return night_sky_share + moon_share * max(dot(normal, moon_dir), 0.0);
}
