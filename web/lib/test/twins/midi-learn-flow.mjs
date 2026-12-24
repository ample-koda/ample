import { createLearnFlow } from '../../learn-flow.mjs';

// a story: after every step "phase|text|what is saved"; what is saved changes the bindings of the story
export default {
  flow({ targets, controls, bindings, steps }) {
    let clock = 0;
    const map = { project: { ...bindings?.project }, global: { ...bindings?.global } };
    const target = (key) => ({ key, name: targets[key][0], shape: targets[key][1] });
    const flow = createLearnFlow({ now: () => clock, holds: (scope, control) => (map[scope][control] ? target(map[scope][control]) : null) });
    const does = {
      learn: (key) => flow.learn(target(key)),
      hear: (key, value) => flow.hear({ key, name: controls[key][0], label: controls[key][1] }, value),
      at: (ms) => { clock = ms; return flow.tick(); },
      replace: () => flow.replace(), cancel: () => flow.cancel(), undo: () => flow.undo(),
    };
    return steps.map(([what, ...a]) => {
      const acts = does[what](...a).map((act) => {
        if (act.do === 'remove') delete map[act.scope][act.control]; else map[act.scope][act.control] = act.target.key;
        return [act.do, act.scope, act.control, act.target?.key, act.encoding ?? act.press].filter(Boolean).join(' ');
      });
      return `${flow.phase}|${flow.text}|${acts.join(';')}`;
    });
  },
};
