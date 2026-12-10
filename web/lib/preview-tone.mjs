// The fallback sound of a note that no instrument plays, the same on every front: the tone of the Studio's note preview (NotePreview.Tone in
// src/Ample.Serendipity/NotePreview.cs): a sine with a quarter of its octave, a 5 ms attack and a squared decay to silence at the end, level 0.18 × velocity / 127.
// @ample:value-hover

/** The samples of the tone (mono). */
export function previewToneSamples(pitch, velocity, seconds, rate) {
  const frequency = 440 * 2 ** ((Math.min(127, Math.max(0, pitch)) - 69) / 12);
  const level = 0.18 * Math.min(127, Math.max(1, velocity)) / 127;
  const length = Math.max(1, Math.floor(Math.min(30, Math.max(0.05, seconds)) * rate)), attack = Math.max(1, Math.floor(rate / 200));
  const step = 2 * Math.PI * frequency / rate, out = new Float32Array(length);
  let phase = 0;
  for (let at = 0; at < length; at++) {
    const fall = 1 - (at - attack) / Math.max(1, length - attack);
    const envelope = at < attack ? at / attack : fall * fall;
    out[at] = level * envelope * (Math.sin(phase) + 0.25 * Math.sin(2 * phase));
    phase += step;
    if (phase > 2 * Math.PI) phase -= 2 * Math.PI;
  }
  return out;
}

/** Plays the tone on an audio context into out; gives the source node. */
export function playPreviewTone(ctx, out, pitch, velocity, seconds) {
  const samples = previewToneSamples(pitch, velocity, seconds, ctx.sampleRate);
  const buffer = ctx.createBuffer(1, samples.length, ctx.sampleRate);
  buffer.copyToChannel(samples, 0);
  const source = ctx.createBufferSource();
  source.buffer = buffer;
  source.connect(out);
  source.start();
  return source;
}
