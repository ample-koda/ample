import * as model from '../../midi-learn-model.mjs';

const target = (key) => (key.startsWith('command:') ? { command: key.slice(8) } : { block: key.split('.')[0], name: key.split('.')[1] });

// every step of a story, with what it gave and the bindings after it
const play = ({ saved, steps }) => {
  const state = model.createLearnState(saved);
  const does = {
    listen: (key) => state.listen(target(key)), cancel: () => state.cancel(), clear: (key) => state.clear(target(key)),
    hear: (...a) => state.hear(...a), lookup: (...a) => state.lookup(...a),
  };
  const seen = steps.map(([what, ...a]) => {
    const got = does[what](...a);
    return got ? model.targetKey(got) : null;
  });
  const bindings = Object.fromEntries([...state.bindings].map(([key, t]) => [key, model.targetKey(t)]));
  return { seen, waiting: state.waiting && model.targetKey(state.waiting), bindings };
};

// a target waits, a controller sends these values, then maybe a choice by hand: what is saved
const learned = ({ target: key, channel, cc, values, choose }) => {
  const state = model.createLearnState('{}');
  state.listen(target(key));
  state.hear(channel, cc);
  for (const value of values) state.note(channel, cc, value);
  if (choose) state.change(model.ccKey(channel, cc), choose);
  return JSON.parse(state.serialize());
};

// ["cc", value] moves the controller, ["mouse", place] moves the parameter by something else; what the parameter is after each step (`snap`: it has that many steps)
const takeover = ({ encoding, takeover: rule, current, snap, steps }) => {
  const over = model.createTakeover(encoding, rule);
  let now = current;
  return steps.map(([what, value]) => {
    if (what === 'mouse') { now = value; return now; }
    const next = over.move(value, now);
    if (next !== null) { now = snap ? Math.round(next * snap) / snap : next; over.settled(now); }
    return now;
  });
};

export default {
  play,
  learned,
  takeover,
  saved: ({ text }) => JSON.parse(model.createLearnState(text).serialize()),
  range: ({ mapping, place }) => model.toParameter(mapping, place),
  back: ({ mapping, value }) => model.toControl(mapping, value),
  steps: ({ value, encoding }) => model.stepsOf(value, encoding),
  guess({ values }) { const guess = model.createEncodingGuess(); return values.map((v) => guess.see(v)).at(-1); },
  press({ values }) { const press = model.createPress(); return values.map(press); },
  label: ({ key }) => model.ccLabel(key),
  norm: ({ value }) => model.ccToNorm(value),
};
