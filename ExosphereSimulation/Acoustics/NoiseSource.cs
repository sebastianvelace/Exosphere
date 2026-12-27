namespace Exosphere.Simulation.Acoustics;

/// <summary>White noise for the audio fills: a xorshift generator that costs a few instructions a sample.</summary>
public struct NoiseSource
{
    private uint _state;

    public NoiseSource(uint seed) => _state = seed == 0 ? 0x9E3779B9u : seed;

    /// <summary>Uniform in [-1, 1).</summary>
    public float Next()
    {
        _state ^= _state << 13;
        _state ^= _state >> 17;
        _state ^= _state << 5;
        return (int)_state * (1f / 2147483648f);
    }

    /// <summary>Exponential with unit mean: the wait between independent events, or their size.</summary>
    public float NextExponential() => -System.MathF.Log(1f - 0.5f * (Next() + 1f) + 1e-9f);
}
