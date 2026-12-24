// The bend step of the song twins (twin of PitchBend.Apply after the renderer of a block, BuildEngine): the take of the block 'fx' of a song, bent by the
// bend of the midi-clip it plays, in the maths of that block (its math line, else its song version). The sequencer bends its own notes (Sequencer.cs).
import { blockVersion } from './drum-grid.mjs';
import { songVersionOf } from './statements.mjs';
import { mathOf } from './sample-math.mjs';
import { bendTake, clipBends } from './pitch-bend.mjs';
import { stepParams } from './ample-steps.mjs';

/** The settings of a block written one to a line (the lines of its body outside any section), quotes taken off: { name: text }. */
export function settingsOf(lines, header) {
  const params = {};
  let depth = 0;
  for (let i = header + 1; i < lines.length; i++) {
    const text = lines[i].trim();
    if (text.startsWith('}') && depth === 0) break;
    const m = depth === 0 && !text.includes('{') ? /^([a-z][a-z_-]*)\s+(.*)$/.exec(text) : null;
    if (m) params[m[1]] = m[2].trim().replace(/^"|"$/g, '');
    depth += (text.match(/\{/g) ?? []).length - (text.match(/\}/g) ?? []).length;
  }
  return params;
}

/** The take of block 'fx' of type `kind` bent by its midi-clip (the clip its `from <clip>.notes` names), or the take itself when nothing bends. */
export function bendSongTake(song, kind, take) {
  const lines = song.split(/\r?\n/), header = lines.findIndex((l) => new RegExp(`^${kind} fx\\b.*\\{`).test(l));
  if (header < 0 || !take?.channels?.length) return take;
  const params = settingsOf(lines, header), source = /^([\w-]+)\.notes\b/.exec(String(params.from ?? ''))?.[1];
  const clipHeader = source ? lines.findIndex((l) => new RegExp(`^midi-clip ${source}\\b.*\\{`).test(l)) : -1;
  if (clipHeader < 0) return take;
  const clip = stepParams('midi-clip', settingsOf(lines, clipHeader), { version: songVersionOf(lines) });
  if (!clipBends(clip)) return take;
  const samplesPerBar = Math.floor(4 * 60 * take.sampleRate * 1000 / Math.round(Number(/tempo (\d+(\.\d+)?)/.exec(song)?.[1] ?? 120) * 1000));
  return bendTake(take, clip, samplesPerBar, 1, mathOf(params, blockVersion({ tpl: kind }, songVersionOf(lines))));   // the block 'fx' of a twin song is rendered from bar 1
}
