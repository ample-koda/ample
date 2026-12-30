// The two ways of working with AMPLE. A workflow is only a list of first values for settings that each stay a setting of their own: choosing one fills them in once.
// It is never part of a song, of a build or of the identity of a take. The Studio has the same table (src/Ample.Serendipity/Workflow.cs); spec-tests/workflow/behaviours.json
// holds what both must say. Code asks for a behaviour ("what does a double click open?"), never for the name of the workflow.

/** The workflows a person can choose. A new one is a new row in the tables below. */
export const WORKFLOWS = Object.freeze(['ample', 'nectar']);
export const DEFAULT_WORKFLOW = 'ample';

/** Every behaviour: the values it can have, and its value in each workflow. The value under `ample` is what AMPLE did before there were workflows. */
export const BEHAVIOURS = Object.freeze({
  'keys.profile': { values: ['ample', 'nectar'], ample: 'ample', nectar: 'nectar' },
  'mouse.scheme': { values: ['ample', 'nectar'], ample: 'ample', nectar: 'nectar' },
  'block.open': { values: ['source', 'editor'], ample: 'source', nectar: 'editor' },
  'layout': { values: ['ample', 'nectar'], ample: 'ample', nectar: 'nectar' },
  'rack.open': { values: ['ask', 'make'], ample: 'ask', nectar: 'make' },
  'clip.place': { values: ['continue', 'repeat'], ample: 'continue', nectar: 'repeat' },
  'song.new': { values: ['form', 'at-once'], ample: 'form', nectar: 'at-once' },
  'song.template': { values: ['loop', 'beat'], ample: 'loop', nectar: 'beat' },
  'transport.modes': { values: ['engines', 'pattern-song'], ample: 'engines', nectar: 'pattern-song' },
  'transport.start': { values: ['last', 'build', 'fuse', 'pulse'], ample: 'last', nectar: 'pulse' },
  'notes.names': { values: ['c4', 'c5'], ample: 'c4', nectar: 'c5' },
  'typing.layout': { values: ['one-row', 'two-rows'], ample: 'one-row', nectar: 'two-rows' },
  'roll.ghosts': { values: ['off', 'on'], ample: 'off', nectar: 'on' },
  'roll.scale': { values: ['off', 'on'], ample: 'off', nectar: 'on' },
  'knob.wheel': { values: ['focus', 'hover'], ample: 'focus', nectar: 'hover' },
  'remix.start': { values: ['code', 'rack'], ample: 'code', nectar: 'rack' },
  'panels.swipe': { values: ['on', 'off'], ample: 'on', nectar: 'on' },
  'keys.typing': { values: ['off', 'on'], ample: 'off', nectar: 'on' },
  'take.connect': { values: ['auto', 'ask', 'off'], ample: 'auto', nectar: 'auto' },
  'roll.letters': { values: ['all', 'selection'], ample: 'all', nectar: 'selection' },
  'roll.gestures': { values: ['plain', 'full'], ample: 'full', nectar: 'full' },
  'sound.connect': { values: ['on', 'files', 'off'], ample: 'files', nectar: 'on' },
  'sound.play': { values: ['on', 'off', 'window'], ample: 'window', nectar: 'on' },
  'mixer.mute-right': { values: ['menu', 'solo'], ample: 'menu', nectar: 'solo' },
  'playlist.view': { values: ['lines', 'tracks'], ample: 'lines', nectar: 'tracks' },
});

export const knownWorkflow = (id) => (WORKFLOWS.includes(id) ? id : DEFAULT_WORKFLOW);
/** The first value of a behaviour in a workflow. An unknown key is a mistake in the code, so it throws. */
export function firstValue(key, workflow) {
  const row = BEHAVIOURS[key];
  if (!row) throw new RangeError(`There is no behaviour ${key}.`);
  return row[knownWorkflow(workflow)];
}
/** What holds now: the person's own value, else that of the workflow. A stored value that is not known counts as none. */
export function valueOf(key, workflow, own = {}) {
  const first = firstValue(key, workflow), mine = Object.hasOwn(own, key) ? own[key] : undefined;
  return BEHAVIOURS[key].values.includes(mine) ? mine : first;
}
/** The workflow that holds: what the project prefers when the person lets projects choose, else the person's own. */
export const workflowFor = ({ person, project, projectsChoose = true } = {}) => (projectsChoose && WORKFLOWS.includes(project) ? project : knownWorkflow(person));
