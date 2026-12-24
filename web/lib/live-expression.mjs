// The pitch of everything that is played live, as one signal in cents (M25, LK5): the wheel, and a vibrato that the modulation strip and the pressure on the
// keys open. Every live source follows it through its `detune`; a source that ends lets go by itself. Works on any audio context (the tests give a stand-in).

// The laws are the twin of src/Ample.Audio/Live/LiveExpression.cs; spec-tests/twins/live-expression.json holds both.

export const VIBRATO_CENTS = 50, VIBRATO_HZ = 5, PRESSURE_SEMITONES = 2, MOST_BEND = 96;
const GLIDE = 0.008;   // seconds: no steps between two positions of a wheel
const seven = (value) => Math.max(0, Math.min(127, Number(value) || 0));
/** How deep the vibrato of a wheel (controller 1, 0 to 127) is, in semitones either way. */
export const vibratoDepth = (wheel) => ((seven(wheel) / 127) * VIBRATO_CENTS) / 100;
/** The bend of a vibrato at a moment, in semitones: phase is where in its wave it is, 0 to 1. */
// sample-math-ok: the vibrato of a key that is played now, never a take or a render
export const vibrato = (depth, phase) => (depth === 0 ? 0 : depth * Math.sin(2 * Math.PI * phase));
/** The gain of pressure on the volume: twice at full pressure. */
export const pressureGain = (pressure) => 1 + seven(pressure) / 127;
/** The bend of pressure on the pitch, in semitones. */
export const pressureBend = (pressure) => (seven(pressure) * PRESSURE_SEMITONES) / 127;
/** The brightness of pressure on the filter, in the values of controller 74: 64 (open) down to 1. */
export const pressureBrightness = (pressure) => 64 - Math.trunc(seven(pressure) / 2);
/** The coefficient of a one-pole low pass for that brightness: 1 (open) down to nearly 0. */
export const pressureLowPass = (pressure) => (pressureBrightness(pressure) / 64) ** 2;
/** A bend held to what a live note takes, and the pitch ratio of a bend. */
export const heldBend = (semitones) => (Number.isFinite(semitones) ? Math.max(-MOST_BEND, Math.min(MOST_BEND, semitones)) : 0);
// sample-math-ok: the bend of a key that is played now, never a take or a render
export const bendRatio = (semitones) => (semitones === 0 ? 1 : 2 ** (semitones / 12));

export function createLiveExpression(ctx) {
  const sum = ctx.createGain(), wheel = ctx.createConstantSource(), wave = ctx.createOscillator(), depth = ctx.createGain();
  wheel.offset.value = 0; wave.frequency.value = VIBRATO_HZ; depth.gain.value = 0;
  wheel.connect(sum); wave.connect(depth).connect(sum);
  wheel.start(); wave.start();
  const following = new Set(), voices = new Set();   // voices: instruments with a wheel and a vibrato of their own (the Delay Llama)
  let modulation = 0, pressure = 0, bent = 0;
  const go = (param, value) => param.setTargetAtTime(value, ctx.currentTime, GLIDE);
  const open = () => { const most = Math.max(modulation, pressure); go(depth.gain, vibratoDepth(most) * 100); for (const voice of voices) voice.modulate(most); };
  const bend = (semitones) => { bent = heldBend(semitones); go(wheel.offset, bent * 100); for (const voice of voices) voice.bend(bent); };
  return {
    bend,
    /** Lets an instrument with a wheel of its own, { bend(semitones), modulate(0 to 127) }, follow for good. */
    join(voice) { if (voices.has(voice)) return; voices.add(voice); voice.bend(bent); voice.modulate(Math.max(modulation, pressure)); },
    /** The modulation strip, 0 to 127. */
    modulate(value) { modulation = seven(value); open(); },
    /** The pressure on the keys, 0 to 127; the strongest of the two counts. */
    press(value) { pressure = seven(value); open(); },
    /** Lets a `detune` parameter follow; `source` is the node that ends (none: it follows for good). A browser without the parameter plays unbent. */
    follow(param, source = null) {
      if (!param || following.has(param)) return;
      following.add(param);
      sum.connect(param);
      source?.addEventListener('ended', () => { following.delete(param); sum.disconnect(param); }, { once: true });
    },
    rest() { modulation = 0; pressure = 0; open(); bend(0); },
    get following() { return following.size; },
  };
}
