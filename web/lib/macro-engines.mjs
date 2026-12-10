// The engines of the Plaits voice by index (PlaitsEngines.cs and Voice.Create of src/Ample.Audio/Mutable/Plaits).
import { VirtualAnalogVcfEngine, PhaseDistortionEngine, VirtualAnalogEngine, WaveshapingEngine, FmEngine } from './macro-engines-a.mjs';
import { GrainEngine, AdditiveEngine } from './macro-engines-b.mjs';
import { WavetableEngine, ChordEngine } from './macro-chords.mjs';
import { StringEngine } from './macro-engines-string.mjs';
import { SwarmEngine, NoiseEngine, ParticleEngine } from './macro-engines-c.mjs';
import { SpeechEngine } from './macro-speech.mjs';
import { WaveTerrainEngine, StringMachineEngine } from './macro-engines-e.mjs';
import { ChiptuneEngine } from './macro-chiptune.mjs';
import { SixOpEngine } from './macro-sixop.mjs';
import { ModalEngine, BassDrumEngine, SnareDrumEngine, HiHatEngine } from './macro-engines-d.mjs';

const MAKERS = {
  0: () => new VirtualAnalogVcfEngine(), 1: () => new PhaseDistortionEngine(), 2: () => new SixOpEngine(), 5: () => new WaveTerrainEngine(), 6: () => new StringMachineEngine(),
  7: () => new ChiptuneEngine(), 8: () => new VirtualAnalogEngine(), 9: () => new WaveshapingEngine(),
  10: () => new FmEngine(), 11: () => new GrainEngine(), 12: () => new AdditiveEngine(), 13: () => new WavetableEngine(), 14: () => new ChordEngine(),
  15: () => new SpeechEngine(), 16: () => new SwarmEngine(), 17: () => new NoiseEngine(), 18: () => new ParticleEngine(), 19: () => new StringEngine(),
  20: () => new ModalEngine(), 21: () => new BassDrumEngine(), 22: () => new SnareDrumEngine(), 23: () => new HiHatEngine(),
};

/** A new engine of an index, or null when it is not ported. */
export const createEngine = (index) => MAKERS[index]?.() ?? null;
