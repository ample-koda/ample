// The sound of a note in Remix: the triangle tone of the roll (lite-roll.js), and Play and Loop of the hover of a note in the code (the fallback tone of every front,
// preview-tone.mjs). Remix has no drum sound, so Play of a drum lane says so. @ample:remix

import { playPreviewTone } from '../lib/preview-tone.mjs';

let shared = null;
const context = () => (shared ??= new AudioContext());

/** A triangle tone on a context: pitch, start (seconds from now), length (seconds), velocity 1-127, into out (or the speakers). */
export function triangleTone(audio, pitch, when, length, velocity, out) {
  const osc = audio.createOscillator(), gain = audio.createGain(), start = audio.currentTime + when;
  osc.type = 'triangle';
  osc.frequency.value = 440 * 2 ** ((pitch - 69) / 12);
  gain.gain.setValueAtTime(0.0001, start);
  gain.gain.exponentialRampToValueAtTime(0.2 * (velocity / 127), start + 0.01);
  gain.gain.exponentialRampToValueAtTime(0.0001, start + Math.max(0.08, length));
  osc.connect(gain).connect(out ?? audio.destination);
  osc.start(start);
  osc.stop(start + Math.max(0.1, length) + 0.05);
}

/** The audition of the hover of a value in Remix: a note as the fallback tone of every front (preview-tone.mjs) at its own length; tempo() gives the song's tempo. */
export function liteAudition(tempo) {
  return {
    tempo,
    blocked: (play) => (play.kind === 'note' ? null : 'No drum sound in Remix'),
    async start(play, loop) {
      const audio = context();
      await audio.resume?.();
      const bus = audio.createGain();
      bus.connect(audio.destination);
      const seconds = play.beats * 60 / (tempo() || 120);
      const once = () => playPreviewTone(audio, bus, play.pitch, play.velocity, seconds);
      once();
      const timer = loop ? setInterval(once, seconds * 1000) : 0;
      return {
        stop() {
          clearInterval(timer);
          bus.gain.setTargetAtTime(0, audio.currentTime, 0.01);
          setTimeout(() => bus.disconnect(), 250);
        },
      };
    },
  };
}
