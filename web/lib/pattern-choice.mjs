// Which pattern PAT plays (issues 13, 62): the block that is chosen, else the one that was chosen last, else the first with a pattern in the song, so a new Beat plays at once. And how many bars its
// pattern has. Pure; the Studio has the same in PatternChoice.cs, the shared cases are spec-tests/nectar/pattern-choice.json.

const PATTERNED = new Set(['drums', 'guitar', 'sequencer']);
export const hasPattern = (node) => PATTERNED.has(node?.tpl) && String(node.params?.enabled ?? 'on').replace(/"/g, '') !== 'off';

/** The id of the block PAT plays, or null when the song has none. nodes: [{ id, tpl, params }] in the order of the song; chosen, last: ids or null. */
export function patternBlock(nodes, chosen = null, last = null) {
  const able = nodes.filter(hasPattern), named = (id) => able.find((n) => n.id === id)?.id;
  return named(chosen) ?? named(last) ?? able.find((n) => n.tpl !== 'guitar')?.id ?? able[0]?.id ?? null;
}

/**
 * The song line that plays one pattern of a drums or guitar block and no other; null when the block plays that pattern already. shown: the pattern
 * that is open; `main` (the rack), `pattern` or null is
 * the plain one.
 */
export function patternSong(node, shown, bars) {
  const name = !shown || shown === 'main' ? 'pattern' : shown, ordered = String(node.params?.song ?? '').replace(/^"|"$/g, '').trim() !== '';
  return !ordered && name === 'pattern' ? null : `"${name}${bars > 1 ? `*${bars}` : ''}"`;
}

/** The bars of the pattern of a block of steps: a drum pattern is one bar; a strum has as many as it writes, separated by | or spaces. */
export function patternBars(node) {
  if (node.tpl !== 'guitar') return 1;
  return Math.max(1, String(node.params?.strum ?? '').replace(/^"|"$/g, '').split(/[\s|]+/).filter(Boolean).length);
}
