import { blockSpan, notesLines, playbackMarks, soundingTokens } from '../../listen-highlight.mjs';
import { barsLoop, barSeconds } from '../../listen-segments.mjs';
import { audibleBlock } from '../../listen-timing.mjs';
import { graphOf } from '../twin-graph.mjs';

const range = ({ from, to }) => ({ from, to });
// the marks that both sides make: what sounds now (its text), not the lines and drum steps that only the web marks
const sounding = (text, block, songBar, clipFirstBar, quartersPerBar) => playbackMarks({
  text, target: block, songBar, clipFirstBar: () => clipFirstBar, quartersPerBar, frame: () => ({ first: 1, offset: clipFirstBar - 1 }),
}).filter((m) => m.cls === 'lp-now').sort((a, b) => a.from - b.from);

export default {
  audible: ({ song, block }) => audibleBlock(block, graphOf(song)),
  span: ({ text, block }) => { const s = blockSpan(text, block); return s && { from: s.from, to: s.to, open: s.open, type: s.type }; },
  notesLines: ({ text, block }) => notesLines(text, blockSpan(text, block)).map((l) => ({ ...range(l), literal: l.literal })),
  tokens: ({ text, bar, clipFirstBar, quartersPerBar }) =>
    soundingTokens(text, { from: 0, to: text.length }, bar, { clipFirstBar, quartersPerBar }).map((m) => text.slice(m.from, m.to)),
  marks: ({ text, block, bar, clipFirstBar = 1, quartersPerBar = 4 }) =>
    sounding(text, block, bar, clipFirstBar, quartersPerBar).map((m) => ({ ...range(m), text: text.slice(m.from, m.to) })),
  loop: ({ first, last, tempo, beatsPerBar }) => barsLoop({ firstBar: first, bars: last - first + 1 }, barSeconds(tempo, beatsPerBar)),
};
