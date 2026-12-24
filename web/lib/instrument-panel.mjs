// How the window of an instrument shows its controls (issue 79): the sound first, then the envelope in its own order, the technical choices folded away; and the sounds a plain synth can start from.
// Pure. The Studio has the same in InstrumentPanel.cs; spec-tests/nectar/instrument-panel.json holds both to it.

const ORDER = ['file', 'root', 'mode', 'wave', 'cutoff', 'detune', 'gain', 'attack', 'decay', 'sustain', 'release'];
export const GROUP_NAMES = Object.freeze({ sound: 'Sound', envelope: 'Envelope', advanced: 'Advanced' });
const placeOf = (name) => { const at = ORDER.indexOf(name); return at < 0 ? ORDER.length : at; };

/**
 * The controls of a block in groups: [{ group, definitions, written }], or null when its template names no groups (then everything stands as it
 * always did). A parameter without a group stands with the
 * sound, curve-calls with the technical ones. written: the advanced ones the song says itself, for the line that folds them.
 */
export function controlGroups(definitions, params = {}) {
  if (!definitions.some((d) => d.group)) return null;
  const groupOf = (d) => (GROUP_NAMES[d.group] ? d.group : d.name === 'curve-calls' ? 'advanced' : 'sound');
  return Object.keys(GROUP_NAMES).map((group) => {
    const own = definitions.filter((d) => d.name !== 'enabled' && groupOf(d) === group).sort((a, b) => placeOf(a.name) - placeOf(b.name));
    return { group, definitions: own, written: own.filter((d) => params[d.name] !== undefined).map((d) => d.name) };
  }).filter((g) => g.definitions.length);
}

const sound = (name, wave, attack, decay, sustain, release, detune, cutoff, gain) => Object.freeze({
  name, values: Object.freeze({ wave, attack: `${attack} ms`, decay: `${decay} ms`, sustain: String(sustain), release: `${release} ms`, detune: String(detune),
    cutoff: `${cutoff} Hz`, gain: `${gain} dB` }),
});
/** The sounds by block type; a synth with sections has presets of its own (panels/synth.js), and none of these makes sections. */
export const SOUNDS = Object.freeze({ synth: Object.freeze([
  sound('Warm pad', 'saw', 300, 400, 70, 900, 12, 1800, -10.5),
  sound('Soft strings', 'saw', 180, 300, 80, 700, 18, 3200, -11.5),
  sound('Pluck', 'saw', 2, 220, 0, 180, 0, 5200, -7),
  sound('Bright lead', 'square', 5, 120, 75, 160, 8, 9000, -12),
  sound('Sine bass', 'sine', 4, 160, 80, 120, 0, 2000, -11.5),
  sound('Square bass', 'square', 3, 200, 55, 120, 0, 900, -8),
  sound('Bell', 'triangle', 1, 1400, 0, 1200, 4, 12000, -10.5),
  sound('Organ', 'triangle', 8, 50, 100, 80, 6, 6000, -13),
  sound('Noise hit', 'noise', 1, 90, 0, 60, 0, 9000, 4.5),
]) });

const plain = (text) => String(text ?? '').replace(/^"|"$/g, '').replace(/\s+/g, '').toLowerCase();
/** Which sound the values of a block are: its name, or null when they are none of the list. defaults: the values the song does not write. */
export function soundOf(sounds, params, defaults = {}) {
  return sounds.find(({ values }) => Object.entries(values).every(([name, value]) => plain(params[name] ?? defaults[name]) === plain(value)))?.name ?? null;
}
/** The sound before (-1) or after (1) one, around the list; without one the first or the last. */
export function nextSound(sounds, name, by) {
  if (!sounds.length) return null;
  const at = sounds.findIndex((s) => s.name === name);
  return sounds[at < 0 ? (by > 0 ? 0 : sounds.length - 1) : (at + by + sounds.length) % sounds.length];
}
