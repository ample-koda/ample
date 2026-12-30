// The colour of each group of a song in the three native themes: the twin of src/Ample.Serendipity/GroupColours.cs (spec-tests/twins/group-colours.json).
// A group takes its colour by its place in the song, so a song looks the same at every start.

// the first six are red, red-orange, orange, yellow, green and blue: a song that starts with its kick and its bass is marked as a mixing desk is
const HUES = [350, 8, 24, 40, 96, 196, 262, 140, 312, 170, 214, 286, 48, 238, 330, 120, 200];
const SATURATION = 0.68, LIGHT = 0.62;

function hslHex(hue, saturation, light) {
  const chroma = (1 - Math.abs((2 * light) - 1)) * saturation, x = chroma * (1 - Math.abs(((hue / 60) % 2) - 1)), low = light - (chroma / 2);
  const sectors = [[chroma, x, 0], [x, chroma, 0], [0, chroma, x], [0, x, chroma], [x, 0, chroma], [chroma, 0, x]];
  const byte = (part) => Math.round(Math.min(1, Math.max(0, part)) * 255).toString(16).padStart(2, '0');
  return `#${sectors[Math.floor(hue / 60) % 6].map((part) => byte(part + low)).join('')}`;
}

/** The colour of a group by its place, from 0; the eighteenth group starts again. */
export const groupColourAt = (index) => hslHex(HUES[((index % HUES.length) + HUES.length) % HUES.length], SATURATION, LIGHT);

/** The colours of the groups [{ id, members }] of a song: of a block (the first group that holds it) and of a group; null when it is in none. */
export function groupColours(groups) {
  const blocks = new Map(), own = new Map();
  groups.forEach((group, index) => {
    const colour = groupColourAt(index);
    if (!own.has(group.id)) own.set(group.id, colour);
    for (const block of group.members) if (!blocks.has(block)) blocks.set(block, colour);
  });
  return { ofBlock: (name) => blocks.get(name) ?? null, ofGroup: (id) => own.get(id) ?? null };
}

const FAMILIES = [
  [2, ['voice', 'speech', 'sing', 'vocal', 'choir', 'tts', 'flite']],
  [0, ['midi', 'sequencer', 'tracker', 'melody', 'chord', 'arp', 'drum', 'beat', 'note', 'bass', 'pad', 'synth', 'piano']],
  [3, ['ace', 'musicgen', 'gen']],
  [1, ['sample', 'audio', 'wav', 'loop', 'stem', 'record', 'clip']],
  [4, ['reverb', 'delay', 'eq', 'compress', 'duck', 'filter', 'gain', 'mix', 'bus', 'autotune', 'shift', 'join', 'fx', 'chorus', 'limit']],
];

/** The kind of a block type for a block that no group colours (the twin of TimelineView.FamilyOf): 5 for any other. */
export function familyOf(type) {
  const text = String(type).toLowerCase();
  return FAMILIES.find(([, words]) => words.some((word) => text.includes(word)))?.[0] ?? 5;
}

// the place in the palette of each family; the other blocks are grey
const FAMILY_PLACES = [0, 6, 1, 3, 8];

/** The colour of a clip of a block that is in no group. */
export function familyColour(type) {
  const place = FAMILY_PLACES[familyOf(type)];
  return place === undefined ? '#948ea0' : groupColourAt(place);
}
