import { parseGmProgram } from '../../gm-programs.mjs';
import { activeChannels } from '../../seq-activity.mjs';
import * as seq from '../../seq-model.mjs';

const read = (text) => { const { seq: file, error } = seq.parseSeq(text); if (error) throw new Error(error); return file; };
/** What a file says, without its comments. */
const parts = (file) => ({
  channels: file.channels.map((c) => ({ name: c.name, type: c.type, settings: c.settings })),
  patterns: file.patterns.map((p) => ({ name: p.name, bars: p.bars, color: p.color, from: p.from, rows: p.rows })),
  clips: file.clips.map((c) => ({ pattern: c.pattern, track: c.track, at: c.at, bars: c.bars })),
  sections: file.sections.map((x) => ({ name: x.name, at: x.at, bars: x.bars, color: x.color })),
  markers: file.markers.map((m) => ({ name: m.name, at: m.at })),
  loop: file.loop ? [{ at: file.loop.at, bars: file.loop.bars }] : [],
});

export default {
  read: ({ text }) => { const { seq: file } = seq.parseSeq(text); return file ? parts(file) : null; },
  rows: ({ text }) => { const file = read(text); return file.patterns.map((p) => ({ name: p.name, rows: seq.rowsOf(file, p) })); },
  sourceBars: ({ text, bars }) => bars.map((bar) => seq.sourceBar(read(text), bar)),
  size: ({ text }) => ({ bars: seq.songBars(read(text)), tracks: seq.trackCount(read(text)) }),
  check: ({ text }) => seq.check(read(text)),
  barsOfRow: ({ row, bars, sixteenths }) => seq.barsOfRow(row, bars, sixteenths),
  activity: ({ text, position, beatsPerBar }) => [...activeChannels(read(text), position, beatsPerBar)].sort(),
  program: ({ text }) => parseGmProgram(text),
  lanes: ({ text, channels }) => seq.parseLanes(text, channels.map((name) => ({ name }))),
};
