import { editRange } from '../../take-range.mjs';
import { barAt, selectRows, takeBars } from '../../virtual-keys.mjs';
import { setBarBeats } from '../../meter.mjs';

const PPQ = 960;
const rows = (notes) => notes.map((n) => ({ at: n.at * PPQ, length: n.length * PPQ, pitch: n.pitch }));
const inBar = (beats, run) => { setBarBeats(beats); try { return run(); } finally { setBarBeats(4); } };

export default {
  bars: ({ notes, beatsPerBar }) => inBar(beatsPerBar, () => takeBars(rows(notes), PPQ)),
  select: ({ notes, from, to, beatsPerBar }) => inBar(beatsPerBar, () => {
    const chosen = selectRows(rows(notes), from, to, PPQ);
    return { bars: chosen.bars, notes: chosen.rows.map((n) => ({ at: n.at / PPQ, length: n.length / PPQ, pitch: n.pitch })) };
  }),
  barAt: ({ x, width, bars }) => barAt(x, width, bars),
  editRange: ({ which, text, current, bars }) => editRange(which, text, current, bars),
};
