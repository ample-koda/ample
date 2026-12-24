// The shared vectors of the C#/JavaScript twins (spec-tests/twins/README.md): reads a topic, runs its cases through the
// adapter of this side (<topic>.mjs next to this file) and compares. The C# side is tests/Ample.Testing/Linked/TwinVectors.cs.
import { existsSync, readFileSync, readdirSync } from 'node:fs';

export const vectorFolder = new URL('../../../../spec-tests/twins/', import.meta.url);

/** The names of the vector files, without .json. */
export const topics = () => readdirSync(vectorFolder).filter((f) => f.endsWith('.json')).map((f) => f.slice(0, -5)).sort();

/** The names of the adapters of this side. */
export const adapters = () => readdirSync(new URL('./', import.meta.url))
  .filter((f) => f.endsWith('.mjs') && f !== 'runner.mjs').map((f) => f.slice(0, -4)).sort();

export const readTopic = (topic) => JSON.parse(readFileSync(new URL(`${topic}.json`, vectorFolder), 'utf8'));

/** The functions of a topic on this side: `{ name: (arguments) => value }`. */
export async function functionsOf(topic) {
  const file = new URL(`./${topic}.mjs`, import.meta.url);
  if (!existsSync(file)) throw new Error(`web/lib/test/twins/${topic}.mjs is missing: spec-tests/twins/${topic}.json has no JavaScript adapter`);
  return (await import(file)).default;
}

/** A value as the vectors keep it: maps are objects, sets are lists, NaN and the infinities are words, a null or missing field is left out. */
export function plain(value) {
  if (value === undefined || value === null) return null;
  if (typeof value === 'number') return Number.isFinite(value) ? value + 0 : String(value);
  if (typeof value !== 'object') return value;
  if (value instanceof Map) return plain(Object.fromEntries(value));
  if (value instanceof Set) return plain([...value]);
  if (Array.isArray(value) || ArrayBuffer.isView(value)) return Array.from(value, plain);
  return Object.fromEntries(Object.entries(value).map(([k, v]) => [k, plain(v)]).filter(([, v]) => v !== null));
}

/** The first place where two plain values differ, or null. */
export function difference(want, got, tolerance = 0, path = 'out') {
  if (typeof want === 'number' && typeof got === 'number')
    return Math.abs(want - got) <= tolerance ? null : `${path}: expected ${want}, got ${got}`;
  if (want === null || got === null || typeof want !== 'object' || typeof got !== 'object' || Array.isArray(want) !== Array.isArray(got)) {
    return want === got ? null : `${path}: expected ${JSON.stringify(want)}, got ${JSON.stringify(got)}`;
  }
  if (Array.isArray(want) && want.length !== got.length) {
    return `${path}: expected ${want.length} items, got ${got.length}: ${JSON.stringify(got).slice(0, 300)}`;
  }
  for (const key of new Set([...Object.keys(want), ...Object.keys(got)])) {
    const at = Array.isArray(want) ? `${path}[${key}]` : `${path}.${key}`;
    if (!Object.hasOwn(got, key)) return `${at}: expected ${JSON.stringify(want[key])}, got nothing`;
    if (!Object.hasOwn(want, key)) return `${at}: expected nothing, got ${JSON.stringify(got[key])}`;
    const found = difference(want[key], got[key], tolerance, at);
    if (found) return found;
  }
  return null;
}

/** What is wrong with a case that says what each side gives (`csharp`, `js` and the reason in `why`), or null; a case with one `out` is fine. */
export function expectedApart(c) {
  const sides = ['csharp', 'js', 'why'].filter((k) => Object.hasOwn(c, k));
  if (!sides.length) return null;
  if (sides.length < 3 || Object.hasOwn(c, 'out')) return 'a difference on purpose has "csharp", "js" and "why", and no "out"';
  if (String(c.why).trim().length < 10) return '"why" says why the two sides differ';
  return difference(plain(c.csharp), plain(c.js)) ? null : 'both sides give the same: write it as "out"';
}

// a null field of an object: it counts as a missing one, so a case that writes it would say nothing (a null in a list, or the whole value, does count)
const nullField = (value) => value !== null && typeof value === 'object'
  && Object.values(value).some((v) => (v === null ? !Array.isArray(value) : nullField(v)));

/** What is wrong with how a case says its expected value, or null: a value that --fill wrote and nobody explained yet, or a null field that is never compared. */
export function unproven(c) {
  if (Object.hasOwn(c, 'rule') && String(c.rule).trim().length < 10)
    return '"rule" is empty: check the value against the language, the engine or a formula and say there where it comes from';
  if ([c.out, c.js, c.csharp].some((v) => v !== undefined && nullField(v))) return 'a null field counts as a missing one: leave it out';
  return null;
}

/** Runs every case of a topic; the list says what is wrong (empty: this side does what the vectors say). */
export async function problemsOf(topic, file = readTopic(topic)) {
  const functions = await functionsOf(topic);
  const wrong = [];
  const used = new Set();
  const names = new Set();
  if (!file.cases?.length) wrong.push('there are no cases');
  for (const c of file.cases ?? []) {
    const label = `${c.fn}: ${c.name}`;
    if (names.has(label)) wrong.push(`${label}: two cases have this name`);
    names.add(label);
    used.add(c.fn);
    const apart = expectedApart(c);   // the two sides differ on purpose
    if (apart) wrong.push(`${label}: ${apart}`);
    const open = unproven(c);
    if (open) wrong.push(`${label}: ${open}`);
    if (!Object.hasOwn(c, 'out') && !Object.hasOwn(c, 'js')) { wrong.push(`${label}: the case has no "out" (node tools/twin-vectors.mjs --fill ${topic})`); continue; }
    const run = functions[c.fn];
    if (!run) { wrong.push(`${label}: the JavaScript adapter has no function ${c.fn}`); continue; }
    const found = difference(plain(Object.hasOwn(c, 'js') ? c.js : c.out), plain(run(structuredClone(c.in))), file.tolerance ?? 0);
    if (found) wrong.push(`${label}: ${found}`);
  }
  for (const name of Object.keys(functions)) if (!used.has(name)) wrong.push(`${name}: the adapter has this function but no case calls it`);
  return wrong;
}
