import * as law from '../../live-expression.mjs';

export default {
  vibratoDepth: ({ value }) => law.vibratoDepth(value),
  vibrato: ({ depth, phase }) => law.vibrato(depth, phase),
  pressureGain: ({ value }) => law.pressureGain(value),
  pressureBend: ({ value }) => law.pressureBend(value),
  pressureBrightness: ({ value }) => law.pressureBrightness(value),
  pressureLowPass: ({ value }) => law.pressureLowPass(value),
  ratio: ({ semitones }) => law.bendRatio(semitones),
  bend: ({ semitones }) => law.heldBend(semitones),
};
