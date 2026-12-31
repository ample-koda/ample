// A small song as the shared vectors write it, `{ version?, blocks: [{ name, type, params?, parts?, flags?, freeze?, from?: ['kick.audio -> audio1'] }] }`,
// for the pure functions that take the graph of the web (nodes and links) and give edits: `graphOf` makes the graph, `applyOps` does the edits the way the server does them.
import { existsSync, readFileSync, readdirSync } from 'node:fs';

// A port has the name that a song writes (`audio1`) and the name that the page gets (`in1`): the server sends its internal names in the templates, the blocks
// and the cables, so the functions of the web get those here too. The vectors hold the written names.
const read = new Map();
const LISTS = ['inputs', 'outputs', 'controlInputs'];
const asSent = (port) => ({ ...port, name: port.internalName ?? port.name, written: port.name });
export const templateOf = (type) => {
  const file = new URL(`../../../spec/templates/${type}.json`, import.meta.url);
  if (!read.has(type)) {
    const t = existsSync(file) ? JSON.parse(readFileSync(file, 'utf8')) : undefined;
    read.set(type, t && { ...t, ...Object.fromEntries(LISTS.filter((k) => t[k]).map((k) => [k, t[k].map(asSent)])) });
  }
  return read.get(type);
};
const sent = (type, side, name) => templateOf(type)?.[side]?.find((p) => p.written === name || p.name === name)?.name ?? name;
const written = (type, side, name) => templateOf(type)?.[side]?.find((p) => p.written === name || p.name === name)?.written ?? name;
export const templates = new Proxy({}, { get: (_, type) => (typeof type === 'string' ? templateOf(type) : undefined) });

// the values as the page gets them: quotes that only group are gone
const values = (b) => Object.fromEntries(Object.entries(b.params ?? {}).map(([name, value]) => [name, value.replace(/^"(.*)"$/, '$1')]));
const defaults = (type) => Object.fromEntries(templateOf(type).parameters.filter((p) => String(p.default ?? '') !== '').map((p) => [p.name, String(p.default)]));
const wire = (line) => {
  const [, from, outName, inName, off] = /^(\S+)\.(\S+) -> (\S+)( disabled)?$/.exec(line);
  return { from, outName, inName, disabled: !!off };
};
const ports = (list) => list.map((p) => [p.name, p.type]);

export function graphOf({ blocks }) {
  const nodes = blocks.map((b) => {
    const t = templateOf(b.type), params = values(b), many = /^audio\d+$/.test(t.inputs[1]?.written ?? '');
    const shown = many && b.type !== 'send' ? t.inputs.slice(0, Number(params.inputs ?? 4)) : t.inputs;
    return { id: b.name, title: b.name, tpl: b.type, params, flags: b.flags ?? [], ins: ports(shown), outs: ports(t.outputs) };
  });
  const byId = new Map(nodes.map((n) => [n.id, n]));
  const links = blocks.flatMap((b) => (b.from ?? []).map(wire).flatMap((line) => {
    const from = byId.get(line.from), to = byId.get(b.name);
    if (!from) return [];
    const w = { ...line, outName: sent(from.tpl, 'outputs', line.outName), inName: sent(b.type, 'inputs', line.inName) };
    const out = from.outs.findIndex(([name]) => name === w.outName), inp = to.ins.findIndex(([name]) => name === w.inName);
    return out < 0 || inp < 0 ? [] : [{ ...w, to: to.id, out, inp, type: from.outs[out][1] }];
  }));
  // a value that reads the output of a block (gain -6 dB + 3 * env.level) is a link too, as on the page
  const reads = blocks.flatMap((b) => Object.entries(b.params ?? {}).flatMap(([name, value]) => [...value.matchAll(/([\w-]+)\.level\b/g)]
    .map(([, from]) => ({ from, outName: 'level', to: b.name, inName: name, out: 0, inp: -1, type: 'control', disabled: false, expression: true }))));
  return { nodes, links: [...links, ...reads] };
}

/** The name that a song writes for an input of a block of the graph: `{ to, input }`. */
export const writtenInput = (graph, { to, input }) => written(graph.nodes.find((n) => n.id === to).tpl, 'inputs', input);

/** The song after the edits: `{ name: { type, params, from } }`, with the connections of a block in order. It throws where the server refuses an edit. */
export function applyOps(song, ops) {
  const blocks = new Map(song.blocks.map((b) => [b.name, { type: b.type, params: values(b), from: [...(b.from ?? [])], parts: b.parts, flags: b.flags, freeze: b.freeze }]));
  const block = (name) => { if (!blocks.has(name)) throw new Error(`no block ${name}`); return blocks.get(name); };
  const run = {
    addBlock: (op) => blocks.set(op.name, { type: op.blockType, params: defaults(op.blockType), from: [] }),
    removeBlock: (op) => {
      blocks.delete(op.block);
      for (const [name, b] of blocks) if (b.from.some((line) => wire(line).from === op.block)) throw new Error(`Block "${name}" still reads from "${op.block}".`);
    },
    setParameter: (op) => { block(op.block).params[op.name] = op.value.replace(/^"|"$/g, ''); },
    setParts: (op) => { block(op.block).parts = op.parts; },
    removeParameter: (op) => { delete block(op.block).params[op.name]; },
    disconnect: (op) => {
      // the server finds a cable by the internal name only (Edits.Disconnect)
      const b = block(op.to), at = b.from.findIndex((line) => sent(b.type, 'inputs', wire(line).inName) === op.input);
      if (at < 0) throw new Error(`${op.to}.${op.input} has no connection`);
      b.from.splice(at, 1);
    },
    connect: (op) => {
      const b = block(op.to), input = written(b.type, 'inputs', op.input), output = written(block(op.from).type, 'outputs', op.output);
      if (b.from.some((line) => wire(line).inName === input)) throw new Error(`${op.to}.${input} has a connection`);
      b.from.push(`${op.from}.${output} -> ${input}`);
    },
  };
  for (const op of ops) run[op.type](op);
  return Object.fromEntries([...blocks].map(([name, { parts, flags, ...b }]) => [name, {
    ...b, from: b.from.sort(), ...(parts?.length ? { parts: parts.map((p) => [p.at, p.length]) } : {}), ...(flags?.length ? { flags: [...flags].sort() } : {}),
  }]));
}

/** What the page gets of a song: the blocks with their cables, their places and the control outputs that their values read. */
export const documentOf = ({ blocks, version }) => ({
  ...(version ? { project: { ample: version } } : {}),
  blocks: blocks.map((b) => ({
    name: b.name,
    type: b.type,
    flags: b.flags ?? [],
    parts: b.parts ?? [],
    parameters: Object.entries(b.params ?? {}).map(([name, value]) => ({ name, value })),
    controlRefs: Object.values(b.params ?? {}).flatMap((value) => [...value.matchAll(/([\w-]+)\.level\b/g)].map(([, block]) => ({ block, output: 'level' }))),
    froms: (b.from ?? []).map((line) => {
      const { from: block, outName, inName, disabled } = wire(line);
      return { block, output: sent(blocks.find((x) => x.name === block)?.type, 'outputs', outName), input: sent(b.type, 'inputs', inName), disabled };
    }),
  })),
});

/** Every block template. */
export const allTemplates = () => readdirSync(new URL('../../../spec/templates/', import.meta.url)).filter((f) => f.endsWith('.json')).map((f) => templateOf(f.slice(0, -5)));
