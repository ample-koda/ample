using Ample.Audio.Engine;
using Ample.Audio.Midi;

namespace Ample.Audio.Streaming;

/// <summary>The module MIDI of a SoundFont block as the build gives it to the renderer (the PPQ, the tempo map and the controller and bend events), so the live twin plays the same (Z83).</summary>
/// <param name="Ppq">Ticks per quarter note of the source.</param>
/// <param name="Tempos">The tempo map.</param>
/// <param name="Events">The performance events at the sample positions of the twin.</param>
public sealed record ModuleMidiTwin(int Ppq, IReadOnlyList<SmfTempo> Tempos, IReadOnlyList<MidiPerformanceEvent> Events);
