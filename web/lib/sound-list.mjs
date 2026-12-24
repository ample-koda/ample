// The list of the sound browser as rows: which folders are open, what a search finds, and what the arrow keys reach. Pure: no DOM. @ample:sounds

export const SOUND = /\.(wav|mp3|flac|ogg|aif|aiff)$/i;
/** The most sounds of one folder, or of one search, that are drawn: the rest is one line that says how many there are. */
export const MOST = 400;

/** The names of the packs as folders of folders: pack:kit/kick and pack:kit/soft/kick become a tree. */
export function packTree(names) {
  const root = { path: 'pack:', name: 'Packs', isDir: true, children: [] };
  for (const name of names) {
    const parts = name.replace(/^pack:/, '').split('/');
    let at = root;
    parts.forEach((part, i) => {
      const last = i === parts.length - 1, path = `pack:${parts.slice(0, i + 1).join('/')}${last ? '.wav' : ''}`;
      let next = at.children.find((x) => x.path === path);
      if (!next) { next = last ? { path, name: `${part}.wav`, isDir: false } : { path, name: part, isDir: true, children: [] }; at.children.push(next); }
      at = next;
    });
  }
  return root;
}

const order = (a, b) => Number(b.isDir) - Number(a.isDir) || a.name.localeCompare(b.name, 'en', { sensitivity: 'base', numeric: true });

/**
 * The rows to draw.
 * @param {{ path: string, name: string, isDir: boolean, children?: object[] }[]} roots the sections; a folder that was not opened yet has no children
 * @param {Set<string>} open the paths of the open folders
 * @param {string} query what is searched: then every folder that was read is looked through, open or not
 * @returns {{ item: object, depth: number, more?: number }[]}
 */
export function soundRows(roots, open, query = '') {
  const words = query.trim().toLowerCase().split(/\s+/).filter(Boolean);
  const rows = [];
  if (words.length) {
    let found = 0;
    const seen = new Set();
    const look = (items) => {
      for (const item of items) {
        if (item.isDir) { look(item.children ?? []); continue; }
        if (seen.has(item.path) || !words.every((w) => item.path.toLowerCase().includes(w))) continue;
        seen.add(item.path);
        if (++found <= MOST) rows.push({ item, depth: 0 });
      }
    };
    look(roots);
    if (found > MOST) rows.push({ item: null, depth: 0, more: found - MOST });
    return rows;
  }
  const walk = (items, depth) => {
    let drawn = 0;
    const sorted = depth ? items.filter((x) => x.isDir || x.block || SOUND.test(x.name)).sort(order) : items;
    for (const item of sorted) {
      if (!item.isDir && ++drawn > MOST) continue;
      rows.push({ item, depth });
      if (item.isDir && open.has(item.path)) walk(item.children ?? [], depth + 1);
    }
    if (drawn > MOST) rows.push({ item: null, depth, more: drawn - MOST });
  };
  walk(roots, 0);
  return rows;
}

/** The next row up or down that can be chosen, from a path; the first one when nothing is chosen. */
export function neighbour(rows, path, by) {
  const real = rows.filter((r) => r.item), at = real.findIndex((r) => r.item.path === path);
  if (!real.length) return null;
  return real[at < 0 ? 0 : Math.max(0, Math.min(real.length - 1, at + by))].item;
}
