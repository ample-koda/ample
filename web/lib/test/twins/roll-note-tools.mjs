import { chop } from '../../chop.mjs';
import { legato } from '../../roll-tools.mjs';
import { strum } from '../../strum.mjs';

const byPlace = (notes) => [...notes].sort((a, b) => a.at - b.at || a.pitch - b.pitch);

export default {
  chop: ({ note, division, ...options }) => chop(note, division, options),
  strum: ({ notes, ...options }) => byPlace(strum(notes, options)),
  legato: ({ notes }) => byPlace(legato(notes)),
};
