namespace Ample.Audio.Mutable.Plaits;

/// <summary>The engines of Plaits that are ported beyond the first four, by index (the order of Voice::Init in the source).</summary>
internal static class PlaitsEngines
{
    /// <summary>Makes the engine of an index, or null when it is not ported.</summary>
    public static Engine? CreateMore(int index) => index switch
    {
        9 => new WaveshapingEngine(),
        11 => new GrainEngine(),
        12 => new AdditiveEngine(),
        13 => new WavetableEngine(),
        14 => new ChordEngine(),
        16 => new SwarmEngine(),
        17 => new NoiseEngine(),
        18 => new ParticleEngine(),
        20 => new ModalEngine(),
        21 => new BassDrumEngine(),
        22 => new SnareDrumEngine(),
        23 => new HiHatEngine(),
        0 => new VirtualAnalogVcfEngine(),
        1 => new PhaseDistortionEngine(),
        2 or 3 or 4 => new SixOpEngine(),
        5 => new WaveTerrainEngine(),
        6 => new StringMachineEngine(),
        7 => new ChiptuneEngine(),
        _ => null,
    };
}
