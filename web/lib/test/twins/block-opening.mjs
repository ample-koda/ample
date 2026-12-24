import { readFileSync } from 'node:fs';
import { editorOf } from '../../block-editor.mjs';

const template = (type) => JSON.parse(readFileSync(new URL(`../../../../spec/templates/${type}.json`, import.meta.url), 'utf8'));

export default {
  editor: ({ type, writes = [] }) => editorOf({ tpl: type, params: Object.fromEntries(writes.map((name) => [name, '1'])) }, template(type)),
};
