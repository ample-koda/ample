import { readFileSync } from 'node:fs';
import { learnCurveTargets } from '../../automation-model.mjs';
import { knobEdits, knobLanes } from '../../knob-take-writer.mjs';

const synth = JSON.parse(readFileSync(new URL('../../../../spec/templates/synth.json', import.meta.url), 'utf8'));
learnCurveTargets([synth]);
const turnsOf = (turns) => turns.map(({ at, value, name = 'cutoff', from = null }) => ({ block: 'pad', name, ms: at, value, from }));

export default {
  // a turn at `at` is heard at beat at / 250 (240 beats a minute), growing over the laps
  lanes: ({ turns, first = 0, last = 1e9, loopFrom = 0, loopTo = 0 }) => knobLanes(turnsOf(turns), (ms) => ms / 250, { first, last, loopFrom, loopTo })
    .map(({ name, points }) => ({ name, points })),
  // a synth `pad` in 4/4 that writes `had` on its cutoff, or nothing; before: what this take wrote the time before
  written: ({ turns, had = null, before = null }) => {
    const song = { nodes: [{ id: 'pad', tpl: 'synth', params: had === null ? {} : { cutoff: had } }], links: [], blocks: [{ name: 'pad', type: 'synth', parts: [], froms: [] }],
      template: () => synth, barsOfQuarters: (beats) => 1 + beats / 4 };
    const kept = before ? [{ block: 'pad', name: 'cutoff', before: before.before ?? null, written: before.written }] : [];
    const made = knobEdits(knobLanes(turnsOf(turns), (ms) => ms / 250), song, kept);
    const set = made.edits.findLast((edit) => edit.type === 'setParameter');
    return { value: set?.value ?? had, kept: made.kept, remarks: made.remarks };
  },
};
