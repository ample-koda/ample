// What the command palette finds. No DOM.

const plain = (text) => String(text ?? '').toLowerCase().normalize('NFD').replace(/\p{M}/gu, '');

// whether a word of the text begins with this: 'rack' begins one in 'channel rack', and is only inside 'tracker'
const begins = (text, part) => text.split(/[^\p{L}\p{N}]+/u).some((word) => word.startsWith(part));

/**
 * The entries that match a search, the best first (a word that begins with the search before one that only has it inside): every word has to be in the label, in one of
 * the other names (`words`) or in the hint. An entry that is found by another name carries it as `found`, so the list can say why it is there. An empty search gives
 * every entry in its own order.
 */
export function findEntries(entries, query) {
  const wanted = plain(query).split(/\s+/).filter(Boolean);
  if (!wanted.length) return entries.map((entry) => ({ ...entry, found: null }));
  const ranked = [];
  entries.forEach((entry, order) => {
    const label = plain(entry.label), hint = plain(entry.hint), words = entry.words ?? [];
    const whole = [label, hint, ...words.map(plain)].join('\n');
    if (!wanted.every((word) => whole.includes(word))) return;
    const inLabel = wanted.every((word) => label.includes(word));
    const by = inLabel ? null : words.find((word) => wanted.some((w) => plain(word).includes(w) && !label.includes(w))) ?? null;
    const rank = label.startsWith(wanted[0]) ? 0
      : inLabel && wanted.every((word) => begins(label, word)) ? 1
        : by && wanted.some((word) => begins(plain(by), word)) ? 2 : inLabel ? 3 : by ? 4 : 5;
    ranked.push({ entry: { ...entry, found: by }, rank, order });
  });
  return ranked.sort((a, b) => a.rank - b.rank || a.order - b.order).map((r) => r.entry);
}

/** What the palette says when nothing matches. */
export const emptyText = (typed) => `No command or block is called ‘${typed}’.`;
