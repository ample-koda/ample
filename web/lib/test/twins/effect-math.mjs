import * as math from '../../studio-math.js';

const scale = (log) => (log ? 'log' : 'linear');

export default {
  normalize: ({ value, min, max, log }) => math.normalize(value, min, max, scale(log)),
  denormalize: ({ position, min, max, log }) => math.denormalize(position, min, max, scale(log)),
  compressorOutput: ({ input, threshold, ratio }) => math.compressorOutput(input, threshold, ratio),
  biquad: ({ type, frequency, cutoff, q, gain, rate }) => math.biquadMagnitude(type, frequency, cutoff, q, gain, rate),
  filterPasses: ({ slope }) => math.filterPasses(slope),
  equalizer: ({ frequency, values }) => math.equalizerResponse(frequency, values),
  band: ({ values, index }) => math.bandOf(values, index),
  peq: ({ frequency, values }) => math.peqResponse(frequency, values),
  duckGain: ({ step, pattern, depth, release }) => math.duckGain(step, pattern, depth, release),
  releaseInSteps: ({ release, tempo, beatsPerBar, steps }) => math.releaseInSteps(release, tempo, beatsPerBar, steps),
  distortion: ({ input, drive, mode }) => math.distortionSample(input, drive, mode),
  delayTap: ({ feedback, tap }) => math.delayTapGain(feedback, tap),
  estimatedRt60: ({ size, decay }) => math.estimatedRt60(size, decay),
};
