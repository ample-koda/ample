import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import { BEHAVIOURS, WORKFLOWS, firstValue, knownWorkflow, valueOf, workflowFor } from '../workflow.mjs';
import { BEHAVIOUR_TEXTS, WORKFLOW_NOTE, WORKFLOW_SETTINGS_NOTE, WORKFLOW_TEXTS } from '../workflow-texts.mjs';

const shared = (name) => JSON.parse(fs.readFileSync(new URL(`../../../spec-tests/workflow/${name}.json`, import.meta.url), 'utf8'));

test('the table of behaviours is the shared one', () => {
  const { behaviours } = shared('behaviours');
  assert.deepEqual(Object.keys(BEHAVIOURS), Object.keys(behaviours));
  for (const [key, row] of Object.entries(behaviours)) assert.deepEqual({ ...BEHAVIOURS[key], values: [...BEHAVIOURS[key].values] }, row, key);
});

test('every behaviour has a title and a word for every value', () => {
  assert.deepEqual(Object.keys(BEHAVIOUR_TEXTS).sort(), Object.keys(BEHAVIOURS).sort());
  for (const [key, text] of Object.entries(BEHAVIOUR_TEXTS)) {
    assert.ok(text.title, key);
    assert.deepEqual(Object.keys(text.values).sort(), [...BEHAVIOURS[key].values].sort(), key);
    for (const value of Object.keys(text.web ?? {})) assert.ok(BEHAVIOURS[key].values.includes(value), `${key} ${value}`);
  }
});

test('the words are the shared ones, and none names another program', () => {
  const texts = JSON.stringify(shared('texts'));
  for (const { title, values, web = {} } of Object.values(BEHAVIOUR_TEXTS)) for (const word of [title, ...Object.values(values),
    ...Object.values(web)]) assert.ok(texts.includes(JSON.stringify(word)), word);
  assert.deepEqual({ ...WORKFLOW_TEXTS }, shared('texts').workflows);
  assert.deepEqual([WORKFLOW_NOTE, WORKFLOW_SETTINGS_NOTE], [shared('texts').note, shared('texts').settingsNote]);
  // the cards say what you work with; the keys are in the sheet of keys and in the manual
  for (const { line } of Object.values(WORKFLOW_TEXTS)) assert.doesNotMatch(line, /\bF\d|\bSpace\b|\bCtrl\b|[{}]/, line);
  const all = JSON.stringify([BEHAVIOUR_TEXTS, WORKFLOW_TEXTS, WORKFLOW_NOTE, WORKFLOW_SETTINGS_NOTE]);
  assert.doesNotMatch(all, /\bFL\b|Fruity|Ableton|Logic|Cubase|Image-Line/i);
});

test('a person who never chose gets the AMPLE value of everything', () => {
  for (const key of Object.keys(BEHAVIOURS)) assert.equal(valueOf(key, workflowFor({ person: null, project: null })), BEHAVIOURS[key].ample, key);
});

test('an own value wins, and one that is not known counts as none', () => {
  assert.equal(valueOf('block.open', 'nectar', { 'block.open': 'source' }), 'source');
  assert.equal(valueOf('block.open', 'nectar', { 'block.open': 'sideways' }), 'editor');
  assert.throws(() => firstValue('no.such', 'ample'), RangeError);
});

test('a project chooses only while the person lets it', () => {
  assert.equal(workflowFor({ person: 'ample', project: 'nectar' }), 'nectar');
  assert.equal(workflowFor({ person: 'ample', project: 'nectar', projectsChoose: false }), 'ample');
  assert.equal(workflowFor({ person: 'nectar', project: 'other' }), 'nectar');
  assert.equal(knownWorkflow('other'), WORKFLOWS[0]);
});
