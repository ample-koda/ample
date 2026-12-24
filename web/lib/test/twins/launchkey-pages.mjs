import { readFileSync } from 'node:fs';
import { encoderPage, neverOnAnEncoder } from '../../launchkey-pages.mjs';
import { backTo, kitParameter, nextOf, nextProgram, ownKnobs, turnedProgram } from '../../launchkey-sounds.mjs';
import { blockParameters } from '../../launchkey-parameters.mjs';

const template = (id) => JSON.parse(readFileSync(new URL(`../../../../spec/templates/${id}.json`, import.meta.url), 'utf8'));

/** The first eight of a block of which nothing is written. */
const page = ({ type }) => encoderPage(type, blockParameters({ id: 'x', tpl: type, params: {} }, template(type))).slice(0, 8).map((p) => p.key.split('\n').at(-1));

const six = (value) => Math.round(value * 1e6) / 1e6;
const own = ({ program }) => ownKnobs(program).map((k) => [k.key, k.title, k.name, six(k.norm), k.text, k.steps]);
function kit({ type, kit: name }) {
  const made = kitParameter({ id: 'x', tpl: type, params: name ? { kit: name } : {} });
  return made && [made.key, made.text, six(made.norm), made.steps, [0, 0.34, 0.67, 1].map((norm) => made.at(norm).write.value)];
}

export default {
  nextProgram: ({ now, step }) => nextProgram(now, step), nextOf: ({ names, now, step }) => nextOf(names, now, step), backTo: ({ names, last }) => backTo(names, last),
  page, own, turned: ({ key, norm, program }) => turnedProgram(key, norm, program), kit, never: ({ type, name }) => neverOnAnEncoder(type, name) };
