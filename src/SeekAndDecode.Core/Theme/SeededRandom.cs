namespace SeekAndDecode.Core.Theme;

/// <summary>
/// Small deterministic PRNG (SplitMix64). Unlike <see cref="Random"/>, its sequence is fixed by this code and never changes
/// with the runtime version, so a seed always gives the same composition.
/// </summary>
public sealed class SeededRandom(ulong seed)
{
    private ulong _state = seed;

    /// <summary>Derives an independent seed from a base seed and a stream index (e.g. a band number).</summary>
    public static ulong Derive(ulong seed, long stream) => Finalize(seed ^ Finalize(unchecked((ulong)stream + 0x9E3779B97F4A7C15UL)));

    public ulong NextUInt64()
    {
        _state = unchecked(_state + 0x9E3779B97F4A7C15UL);
        return Finalize(_state);
    }

    /// <summary>Uniform in [0, 1).</summary>
    public double NextDouble() => (NextUInt64() >> 11) * (1.0 / (1UL << 53));

    /// <summary>Uniform in [min, max).</summary>
    public double Range(double min, double max) => min + ((max - min) * NextDouble());

    /// <summary>Uniform integer in [min, max).</summary>
    public int Next(int min, int max) => min + (int)(NextDouble() * (max - min));

    public bool Chance(double probability) => NextDouble() < probability;

    private static ulong Finalize(ulong z)
    {
        z = unchecked((z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL);
        z = unchecked((z ^ (z >> 27)) * 0x94D049BB133111EBUL);
        return z ^ (z >> 31);
    }
}
