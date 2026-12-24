// The options inside the sections of a block as parameters with a path (filter1.cutoff), for what reads the parameters of a node: the menu and the curve of a control, a knob that is held or recorded.
import { S } from './store.js';
import { blockSectionsAsRead } from '../lib/synth-editing.mjs';

/** The parameters of a node, with the option that a path names when the song writes it; a plain name gives the parameters as they are. */
export function paramsWith(node, name) {
  if (!String(name ?? '').includes('.')) return node?.params;
  const header = S.doc?.blocks?.find((b) => b.name === node?.id)?.line;
  if (header === undefined) return node?.params;
  const [path, option] = name.split('.'), section = blockSectionsAsRead(String(S.doc.text ?? '').split(/\r?\n/), header).find((s) => s.path === path);
  const written = section?.params.findLast((p) => p.name === option)?.value;
  return written === undefined ? node.params : { ...node.params, [name]: written };
}
