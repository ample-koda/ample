// The pads of a keyboard as drums (M25, LK3): which block they play, which voice a General MIDI note is, and which sounds cut each other. Pure.

/** The lane of a drums block for a General MIDI drum note (the names that DrumKits.Classify knows). */
const LANES = {
  35: 'kick', 36: 'kick', 37: 'rim', 38: 'snare', 39: 'clap', 40: 'snare', 41: 'tom-low', 43: 'tom-low', 45: 'tom', 47: 'tom', 48: 'tom-hi', 50: 'tom-hi',
  42: 'hat', 44: 'hat', 46: 'hat-open', 49: 'crash', 57: 'crash', 51: 'ride', 59: 'ride',
};
export const laneOfNote = (note) => LANES[note] ?? null;
/** The voice of a drums block that a note plays: a sound file of its own (note-100 in the map), else the lane of its General MIDI drum. */
export function voiceOfNote(node, note) {
  const own = `note-${note}`, map = String(node?.params?.map ?? '').replace(/"/g, '');
  return note <= 81 ? laneOfNote(note) : map.split(';').some((entry) => entry.split(':')[0].trim() === own) ? own : null;   // no drum of General MIDI lies above it
}

/** The drums block that the pads play: the chosen one, else the first of the song, else null (the General MIDI kit). */
export function drumsTarget(nodes, chosen) {
  const drums = nodes.filter((node) => node.tpl === 'drums' && String(node.params?.enabled ?? 'on').replace(/"/g, '') !== 'off');
  return drums.find((node) => node.id === chosen) ?? drums[0] ?? null;
}

/** The notes that a note cuts short: a hat has one pair of cymbals (closed 42, pedal 44, open 46). */
const HATS = [42, 44, 46];
export const cutsOf = (note) => (HATS.includes(note) ? HATS : [note]);

/** The gain of a hit: a soft hit is still heard, as the own sound of the keyboard. */
export const hitGain = (velocity) => 0.25 + 0.75 * (Math.max(1, Math.min(127, velocity)) / 127);
