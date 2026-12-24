// Measures how loud a sound of the page was heard against the same notes of a gm block: the first is rendered here as the page plays it, the second is an audition of the server at the level of
// the font. What is compared: web/lib/heard-level.mjs. @ample:virtual-keyboard
import { api } from './api.js';
import { HEARD_SECONDS, auditionNotes, gainBetween, heardNotes } from '../lib/heard-level.mjs';

const RATE = 44100, OFF = 0.06;   // the time constant of a key that goes up

/**
 * notes: { at, length, pitch, velocity } in seconds; sound: { file, bank, program, channel } of the font; bufferOf(note) -> Promise of what the page plays, peakOf(note) its gain;
 * chain(ctx, to) -> where the notes go. Null when nothing can be measured (no server, no font, silence).
 */
export async function measuredGain(notes, sound, bufferOf, peakOf, chain) {
  if (!notes.length) return null;
  try {
    const some = heardNotes(notes), ctx = new OfflineAudioContext(2, HEARD_SECONDS * RATE, RATE), to = chain(ctx, ctx.destination);
    const [buffers, answer] = await Promise.all([
      Promise.all(some.map(bufferOf)), api.gmAudition({ ...sound, gain: 0, limiter: 'off', level: 'raw', notes: auditionNotes(some) }),
    ]);
    some.forEach((n, i) => {
      if (!buffers[i]) return;
      const source = ctx.createBufferSource(), gain = ctx.createGain(), end = n.at + n.length;
      source.buffer = buffers[i]; gain.gain.setValueAtTime(peakOf(n), n.at); gain.gain.setTargetAtTime(0, end, OFF);
      source.connect(gain).connect(to); source.start(n.at); source.stop(end + 0.4);
    });
    const [heard, raw] = await Promise.all([ctx.startRendering(), new OfflineAudioContext(1, 1, RATE).decodeAudioData(await answer.blob.arrayBuffer())]);
    // as long as the page heard them: what the audition holds after it is silence
    const cut = (buffer) => Array.from({ length: buffer.numberOfChannels }, (_, c) => buffer.getChannelData(c).subarray(0, heard.length));
    return gainBetween(cut(heard), cut(raw));
  } catch { return null; }
}
