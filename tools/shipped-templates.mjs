// The block templates this tree ships: spec/templates/*.json without the ones that release-paths.txt marks with a "!" line (a block that stays private is in the
// tree but not in the public one, the help or the tables of the public files). The tests that walk the templates and the generators use this one rule.
import { existsSync, readFileSync, readdirSync } from 'node:fs';
import { fileURLToPath } from 'node:url';

const root = fileURLToPath(new URL('..', import.meta.url));

/** The relative paths ("spec/templates/x.json") the tree marks as not shipped. */
const notShipped = () => (existsSync(`${root}release-paths.txt`) ? readFileSync(`${root}release-paths.txt`, 'utf8').split(/\r?\n/) : [])
  .map((l) => l.trim()).filter((l) => l.startsWith('!')).map((l) => l.slice(1));

/** Whether a file of the tree is shipped. */
export const isShipped = (rel) => !notShipped().some((p) => (p.endsWith('/') ? rel.startsWith(p) : rel === p));

/** The ids of the shipped block templates, sorted. */
export const shippedTemplateIds = () => readdirSync(`${root}spec/templates/`).filter((f) => f.endsWith('.json') && isShipped(`spec/templates/${f}`)).map((f) => f.slice(0, -5)).sort();
