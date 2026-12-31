import { readFileSync } from 'node:fs';
import { encoderPage } from '../../launchkey-pages.mjs';
import { blockParameters } from '../../launchkey-parameters.mjs';
import { homeOf } from '../../launchkey-sections.mjs';
import { blockSections } from '../../synth-editing.mjs';

const template = (id) => JSON.parse(readFileSync(new URL(`../../../../spec/templates/${id}.json`, import.meta.url), 'utf8'));
const block = (type, body) => ({ id: 'x', tpl: type, params: {}, hasSections: true, sections: blockSections([`${type} x {`, ...body.split('\n'), '}'], 0) });

/** The first eight of a block with sections: the path and what the encoder shows. */
const page = ({ type, body }) => encoderPage(type, blockParameters(block(type, body), template(type))).slice(0, 8).map((p) => [p.key.split('\n').at(-1), p.text]);
/** What a turn of an encoder to a place writes into the song. */
const turn = ({ type, body, name, norm }) =>
  blockParameters(block(type, body), template(type)).find((p) => p.key.split('\n').at(-1) === name).at(norm).write.value;
const home = ({ type, body, name }) => homeOf(block(type, body), template(type), name);

export default { page, home, turn };
