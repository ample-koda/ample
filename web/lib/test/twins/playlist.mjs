import { derivePlaylist, kindOf } from '../../playlist-model.mjs';
import { documentOf, templateOf, templates } from '../twin-graph.mjs';

const wire = (kind, from, to, fromLine, toLine) => ({ kind, from, to: to ?? null, fromLine: fromLine ?? null, toLine: toLine ?? null });

export default {
  kind: ({ type }) => kindOf(type, templateOf(type)),
  lines: ({ song, names = {}, order = [], groups = [] }) => {
    const boxes = Object.fromEntries(groups.map((g) => [g.id, g]));
    const p = derivePlaylist(documentOf(song), templates, { lineNames: names, order, groups: boxes });
    return {
      lines: p.lines.map((l) => ({
        id: l.id, name: l.name, custom: l.customName, terminal: l.terminal, port: l.port, chain: l.chain, sources: l.sources, noteSides: l.noteSides, lanes: l.lanes,
        group: l.group, shared: l.sharedNotes,
        clips: l.clips.map((c) => ({ block: c.block, index: c.index, at: c.at, length: c.length, name: c.name, implicit: !!c.implicit,
          ...(c.silent.length ? { silent: c.silent } : {}) })),
      })),
      tail: p.tail.map((t) => t.block),
      terminals: p.terminals,
      loose: p.loose,
      groups: p.groups.map((g) => ({ title: g.title, custom: g.custom, partial: g.partial, lines: g.lines })),
      links: [
        ...p.links.keys.map((k) => wire('key', k.fromBlock, k.toBlock, k.fromLine, k.toLine)),
        ...p.links.sends.map((s) => wire('send', s.from, s.to, s.fromLine, s.toLine)),
        ...p.links.sides.map((s) => wire('side', s.from, s.to, s.fromLine, s.toLine)),
      ],
    };
  },
};
