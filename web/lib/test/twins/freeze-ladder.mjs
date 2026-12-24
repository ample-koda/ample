import * as ladder from '../../freeze-ladder.mjs';

const apply = (state, op) => {
  if (op.type === 'addFlag') return { ...state, baked: true };
  if (op.type === 'removeFlag') return { ...state, baked: false };
  return { ...state, freeze: op.level === 'free' ? null : op.level };
};

export default {
  levels: () => ladder.FREEZE,
  level: ({ flags, freeze }) => ladder.freezeLevel(flags, freeze),
  change: ({ flags, freeze, level }) =>
    ladder.freezeOps('song', flags, level).reduce(apply, { baked: flags.includes('bake'), freeze: freeze ?? null }),
  seedLabel: ({ name }) => ladder.seedLabel(name),
  outcomeLabel: ({ outcome }) => ladder.outcomeLabel(outcome),
  seedWarning: ({ level }) => ladder.seedWarnText(level),
  parseSeed: ({ text }) => ladder.parseSeed(text),
};
