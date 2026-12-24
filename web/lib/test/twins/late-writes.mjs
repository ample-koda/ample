import { LateWrites } from '../../late-writes.mjs';

export default {
  run: ({ steps }) => {
    const late = new LateWrites(), answers = [];
    for (const { ended, moved, drops, clear } of steps) {
      if (ended) late.ended(ended.map(({ knob, value }) => [knob, value]));
      if (moved) late.moved(moved);
      if (clear) late.clear();
      if (drops) answers.push(late.drops(drops.knob, drops.value));
    }
    return answers;
  },
};
