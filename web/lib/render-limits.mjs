// The limit on the length a block works out from its own settings: the twin of RenderLimits.CheckLength (security finding 207).

/** The most samples one block may be long: 2^28, about 100 minutes at 44.1 kHz (RenderLimits.MaxRenderSamples). */
export const MAX_RENDER_SAMPLES = 2 ** 28;

/** The length, or an error before the array is made. */
export function renderLength(samples, block) {
  if (samples >= 0 && samples <= MAX_RENDER_SAMPLES) return samples;
  throw new RangeError(`The ${block} is too long to render: ${samples} samples are more than ${MAX_RENDER_SAMPLES} samples (about 100 minutes).`);
}
