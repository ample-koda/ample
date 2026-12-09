// The plain `synth` block (no sections, synth 1.x) in the browser: the offline render of the build preview (clientside-synth-worker.js) and the live AudioWorklet (synth-worklet.mjs)
// both play the integer voice of synth-one.mjs, the server's SynthVoice ported sample for sample. The settings are read when a note starts (as the render does). Pure: no Web Audio.

import { preRollBar, cutRange } from './pre-roll.mjs';
import { synthOneSettings, SynthOneVoice, renderSynthOne, addVoice, synthOneLongestRelease } from './synth-one.mjs';

/** The settings of a synth block at a sample rate, as the server reads them (synth-one.mjs synthOneSettings). */
export function synthSettings(params, rate) {
  return synthOneSettings(params ?? {}, rate);
}

/**
 * One live note: pitch (MIDI), velocity 1..127, held (samples the key is down), pan -100..100, fine (cents). It adds its integer samples into the sums of the worklet
 * (synth-one.mjs SynthOneOutput filters, clips and scales them); length is held + release.
 */
export class SynthVoice {
  constructor(settings, note) {
    this.voice = new SynthOneVoice({ start: 0, held: Math.max(1, Math.floor(note.held)), pitch: note.pitch, velocity: note.velocity, pan: note.pan || 0, fine: note.fine || 0 },
      null, settings, settings.rate);
  }

  get length() { return this.voice.total; }

  get done() { return this.voice.done; }

  /** Adds the next samples of the note to sumL[from..to) and sumR[from..to); stops by itself at the end of the tail. stereo: the take has a panned note (addVoice). */
  process(sumL, sumR, from, to, stereo = false) { addVoice(this.voice, sumL, sumR, from, to, stereo); }
}

/**
 * The offline render of a note list (what the build preview does): notes are { bar, beat, beats, pitch, velocity, pan, fine, ... }; returns [left, right] Float32Arrays of
 * bars * samplesPerBar, the build's 16-bit samples / 32768 (a mono take on both sides).
 */
export function renderSynthNotes(notes, params, rate, firstBar, bars, samplesPerBar, beatsPerBar = 4) {
  // a range starts early enough for the notes before it that still sound in it (pre-roll.mjs, #1813): the tail is the release of a voice
  // a release curve: the longest release it reaches sets the tail
  const settings = synthSettings(params, rate), tailFrames = settings.enabled ? synthOneLongestRelease(settings, params ?? {}, samplesPerBar) : 0;
  const from = preRollBar(notes, { firstBar, samplesPerBar, beatsPerBar, tailFrames });
  // the working set (synthWorkingSetBytes: two channels and two curves) of the render from `from` and the cut range, checked before the render (#2018 review)
  const budget = { bytes: (frames) => frames * 2 * 12, limit: 128 * 1024 * 1024, name: 'Synth preview' };
  // the take is stereo when any note of the song is panned (the server decides it over the whole take from bar 1)
  const stereo = (notes ?? []).some((n) => (n.pan ?? 0) !== 0);
  return cutRange(from, { firstBar, bars, samplesPerBar, budget }, (first, count) => {
    const out = renderSynthOne(notes, params, { rate, firstBar: first, bars: count, samplesPerBar, beatsPerBar, stereo });
    const left = Float32Array.from(out.left, (v) => v / 32768);
    return [left, out.right ? Float32Array.from(out.right, (v) => v / 32768) : left.slice()];
  });
}
