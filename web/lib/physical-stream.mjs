// The live physical block of the browser: the twin player of the build (stk/stk-models.mjs) with no notes of its own, playing the notes sent to it at a
// time on the clock of the audio context. No browser objects in here (physical-worklet.mjs hands it blocks of samples). @ample:physical
import { exp10 } from './deterministic-math.mjs';
import { SOUND_LEGACY } from './sound-words.mjs';
import { numberOf, tuningExact, TUNING_EXACT, TUNING_LEGACY } from './stk/stk-core.mjs';
import { knobsOf, PhysicalPlayer } from './stk/stk-models.mjs';

/** The defaults of spec/templates/physical.json (physical-live.test.mjs keeps them equal). */
export const PHYSICAL_DEFAULTS = {
  enabled: 'on', model: 'clarinet', voices: 'auto', release: '50 %', pressure: 'velocity', reed: 'auto', noise: 'auto', vibrato: 'auto', 'vibrato-rate': 'auto',
  pickup: '40 %', sustain: '83.3 %', stiffness: '0 %', jet: 'auto',
  'jet-reflection': 'auto', 'end-reflection': 'auto', 'breath-sustain': 'auto', legato: 'auto', glide: 'auto', 'breath-attack': 'auto', 'noise-delay': 'auto', 'noise-fade': 'auto',
  aperture: '50 %', 'blow-position': '20 %', lip: '50 %', slide: '50 %', softness: '50 %',
  'breath-cutoff': '500 Hz', tonehole: '100 %', vent: '0 %', 'fipple-pitch': '50 %', 'fipple-gain': '50 %', 'blow-pitch': '50 %', 'bow-pressure': '50 %',
  'bow-position': '12.7236 %', body: '50 %', detune: '5 %', mic: '1', coupling: '66.7 %', instrument: 'maracas', energy: '100 %', decay: '50 %', objects: 'auto',
  tune: '50 %', modulation: 'auto', crossfade: 'auto', vowel: 'auto', preset: 'auto', hardness: 'auto', position: 'auto', stick: 'auto', size: 'auto',
  resonance: 'auto', gain: '0 dB', tuning: 'exact', 'high-notes': 'held',
};

/**
 * The written options of a physical block with its tuning decided (tuningExact): every caller that plays a block (the song twin, the keys, the roll
 * preview) hands the models the word, so a block of an ample 1 or 2 song that says nothing plays the lengths of STK. blockVersion: drum-grid.mjs blockVersion.
 */
export const withTuning = (params, blockVersion) => ({
  ...params,
  tuning: tuningExact(params?.tuning, blockVersion) ? TUNING_EXACT : TUNING_LEGACY,
  ...(params?.['high-notes'] === undefined && blockVersion < 4 ? { 'high-notes': SOUND_LEGACY } : {}),   // the flutes of ample 3 (HighNotes)
});

/** The text of a block: the written value (quotes off) or the default. */
export function blockText(written, defaults = PHYSICAL_DEFAULTS) {
  return (name) => {
    const v = String(written[name] ?? '').trim().replace(/^"+|"+$/g, '');
    return v.length > 0 ? v : defaults[name] ?? '';
  };
}

/** The gain of the block as a factor on -1..1 (DeterministicMath.Exp10 of the dB, times 32768). */
export const gainOf = (text) => exp10(Math.min(24, Math.max(-36, numberOf(text('gain'), 0))) / 20) * 32768;

/** The live block: settings(params) when an option changes, noteOn/noteOff at a time (seconds on the audio clock), render() per block. */
export class PhysicalLive {
  constructor(rate) {
    this.rate = rate;
    this.player = null;
    this.key = '';
    this.events = [];   // [at, pitch, velocity, fine], velocity 0 is a note-off
  }

  /** The written options of the block (a curve of pressure plays as the template's default here: there is no song time). */
  settings(params = {}, seed = 1n) {
    const key = JSON.stringify(params) + '|' + seed;
    if (key === this.key) return;
    this.key = key;
    const text = blockText(params);
    this.player = text('enabled') === 'off' ? null
      : new PhysicalPlayer(knobsOf(text), text, [], this.rate, seed, Number.POSITIVE_INFINITY, null, gainOf(text) / 32768);
  }

  noteOn(pitch, velocity = 96, at = 0, fine = 0) { this.events.push([at, pitch, Math.max(1, velocity), fine]); }
  noteOff(pitch, at = 0) { this.events.push([at, pitch, 0, 0]); }
  allOff() { this.events.length = 0; this.player?.allOff(); this.player?.takeLive(); }

  /** Fills n samples of left and right (the same signal) from the time `time` of the audio clock. */
  render(left, right, n, time) {
    const p = this.player;
    if (!p) { left.fill(0, 0, n); if (right !== left) right.fill(0, 0, n); this.events.length = 0; return; }
    if (this.events.length > 1) this.events.sort((a, b) => a[0] - b[0]);
    // a time becomes a sample of the audio clock (rounded), so a note-off at the end of a block is not a sample late by a rounding of seconds
    const first = Math.round(time * this.rate);
    for (let i = 0; i < n; i++) {
      let taken = false;
      while (this.events.length > 0 && Math.round(this.events[0][0] * this.rate) <= first + i) {
        const [, pitch, velocity, fine] = this.events.shift();
        if (velocity > 0) p.liveNoteOn(pitch, velocity, fine); else p.liveNoteOff(pitch);
        taken = true;
      }
      if (taken) p.takeLive();
      p.run();
      const v = p.out;
      left[i] = v;
      if (right !== left) right[i] = v;
    }
  }
}
