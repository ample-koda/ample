// The graph the canvas draws, derived from the server's document view. Pure functions, no DOM.
// @ample:groups @ample:ports-links

import { MOST_INPUTS } from '../lib/mix-channels.mjs';
import { autoLayout } from './geometry.js';
import { tieGroups } from '../lib/midi-events.js';
import { hasVoiceOptions } from '../lib/drum-grid.mjs';

// a block pinned at 1.0 sounds as version 1.0 (server: Envelopes and Rounding); a written envelope or rounding line wins
const OLD_LINE = { compressor: 'envelope', gate: 'envelope', deesser: 'envelope', reverb: 'rounding' };
const withEnvelope = (b, params) => (b.class === 'pinned' && /^1(\.0)?$/.test(b.version || '') && OLD_LINE[b.type]
  && !params[OLD_LINE[b.type]] ? { ...params, [OLD_LINE[b.type]]: 'legacy' } : params);
const BUILTIN_EFFECT_TYPES = new Set(['eq', 'filter', 'compressor', 'duck', 'distortion', 'delay', 'reverb', 'volume']);

/**
 * Builds the flat graph (every block, every connection) from a document view and the templates.
 * Link: { from, out (index), to, inp (index), type, outName, inName }.
 */
/** The index of an output by name; "out" is the one name for the sound of a block, so it finds the first audio output when the block has no port of that name. */
function outIndex(block, name) {
  let i = block.outs.findIndex((q) => q[0] === name);
  if (i < 0 && name === 'out') i = block.outs.findIndex((q) => q[1] === 'audio');
  return i;
}

/** While a region line is being dragged, the effects show their region input too (otherwise it shows only when a region is connected). */
export const regionReveal = { on: false, control: false };   // on: a region is dragged (the loop seam ports show); control: a control is dragged (the control inputs of the parameters show)

import { templateForVersion } from '../lib/component-versions.mjs';

export function flatGraph(doc, templates) {
  const blocks = doc.blocks;
  const disabled = new Map(blocks.filter((b) => b.flags.includes('disabled')).map((b) => [b.name, b.name]));
  for (let changed = true; changed;) {
    changed = false;
    for (const b of blocks) {
      if (disabled.has(b.name)) continue;
      const template = templateForVersion(templates[b.type], b.version);
      if ((b.type === 'mixer' || b.type === 'bus') && b.froms.every((f) => f.disabled || disabled.has(f.block))) { disabled.set(b.name, b.froms[0]?.block || b.name); changed = true; continue; }
      const input = b.froms.find((f) => (f.disabled || disabled.has(f.block)) && (template?.inputs.some((p) => p.name === f.input && p.required) || BUILTIN_EFFECT_TYPES.has(b.type) && ['in', 'render_in'].includes(f.input)));
      if (input) { disabled.set(b.name, input.block); changed = true; }
    }
  }
  // a rewind whose Scratches output nothing uses yet: the effects show their region input at once, so there is a place to drop it
  const freeScratches = blocks.some((r) => r.type === 'rewind' && !blocks.some((x) => x.froms.some((f) => f.block === r.name && f.output === 'region')));
  const auto = autoLayout(blocks, templates);
  const nodes = blocks.map((b) => {
    const t = templateForVersion(templates[b.type], b.version);
    const p = b.layout || auto.get(b.name) || { x: 20, y: 20 };
    return {
      id: b.name,
      title: b.name,
      tpl: b.type,
      cls: b.class || (t ? t.class : 'stable'),
      ver: b.version || (t ? t.version : ''),
      dyn: !!(t && t.dynamic),
      plugin: t ? t.plugin : null,
      params: withEnvelope(b, Object.fromEntries(b.parameters.map((q) => [q.name, q.value]))),
      // the notes with a note over a bar line in one piece, for the chains that read the clip; `of` is the notes value it belongs to (pipelineSources)
      untied: b.untied ? { of: b.parameters.find((q) => q.name === 'notes')?.value, notes: b.untied } : null,
      hasSections: Array.isArray(b.sections) && b.sections.length > 0,   // a synth 2.0: the browser preview of the 1.x synth is not its sound
      hasVoiceOptions: hasVoiceOptions(b.type, b.sections),   // new-note, sustain-loop, tuning and the like: the block reads as ample 4
      ampleVersion: b.ampleVersion ?? null,   // a block written in a module or component file: that file's ample version
      openBars: b.openBars ?? null,   // OpenLength: the bars of a clip or a drum song without a length, when that is more than 8
      saturationModel: b.saturationModel ?? null,   // a distortion's saturation model (DistortionVersions.ModelOf): the 2 -> 3 step leaves it as it is
      flags: b.flags,
      disabledBy: disabled.get(b.name) || null,
      freeze: b.freeze,
      line: b.line,
      parts: b.parts,
      placed: !!b.layout,
      known: !!t,
      cardHeight: t?.cardHeight || 0,   // the controls a component shows on its card (its card layout)
      x: p.x,
      y: p.y,
      // an effect shows its loop seam ports only when they are in use (a region comes in, or its region goes on); a dragged region line reveals the inputs
      ins: t ? visibleInputs(b, t).filter((q) => q.name !== 'region_in' || regionReveal.on || freeScratches || b.froms.some((f) => f.input === 'region_in')).map((q) => [q.name, q.type]) : [],
      outs: t ? t.outputs.filter((q) => (b.type !== 'volume' || q.name !== 'out') && (q.type !== 'region' || !t.inputs.some((i) => i.name === 'region_in') || b.froms.some((f) => f.input === 'region_in') || blocks.some((x) => x.froms.some((f) => f.block === b.name && f.output === q.name)))).map((q) => [q.name, q.type]) : [],
    };
  });
  const modules = (doc.uses || []).map((u, i) => ({
    id: u.instance, title: u.instance, tpl: 'module', cls: 'stable', ver: u.version || '', dyn: false, plugin: null,
    params: Object.fromEntries((u.parameters || []).map((p) => [p.name, p.value])), flags: [], freeze: null, line: u.line, isMidiModule: !!u.isMidi,
    parts: [], placed: true, known: true, isModule: true, moduleName: u.module,
    x: 500, y: 100 + i * 170, ins: (u.inputs || []).map((p) => [p.name, p.type]), outs: (u.outputs || []).map((p) => [p.name, p.type]),
  }));
  nodes.push(...modules);
  const eventCounts = new Map();
  for (const line of (doc.text || '').split('\n')) {
    const event = /^\s*# source-event track=(\d+)\s/.exec(line);
    if (event) eventCounts.set(Number(event[1]), (eventCounts.get(Number(event[1])) || 0) + 1);
  }
  blocks.filter((block) => block.type === 'midi-clip').forEach((block, index) => {
    const namedTrack = /^track-(\d+)$/i.exec(block.name);
    const track = namedTrack ? Number(namedTrack[1]) - 1 : index;
    const count = eventCounts.get(track) || 0;
    const clip = nodes.find((node) => node.id === block.name);
    const ties = tieGroups(clip?.params?.notes).length;
    if (clip && (count || ties)) clip.midiEvents = { track, count, ties };   // shown in the properties of the clip (button MIDI events), not as a second card on the canvas
  });
  const byId = new Map(nodes.map((n) => [n.id, n]));
  const links = [];
  for (const b of blocks) {
    const to = byId.get(b.name);
    for (const f of b.froms) {
      const from = byId.get(f.block);
      if (!from || !to) continue;
      const out = outIndex(from, f.output);
      const inp = to.ins.findIndex((q) => q[0] === f.input);
      if (out < 0 || inp < 0) continue;
      links.push({ from: from.id, out, to: to.id, inp, type: from.outs[out][1], outName: f.output, inName: f.input, disabled: !!f.disabled });
    }
  }
  // the controls that a parameter reads in its text (cutoff 600 + 3000 * traffic.level) are links to the port of that parameter too
  for (const b of blocks) {
    const to = byId.get(b.name);
    for (const c of b.controlRefs || []) {
      const from = byId.get(c.block);
      if (!from || !to) continue;
      const out = outIndex(from, c.output);
      const inp = to.ins.findIndex((q) => q[0] === c.parameter);
      if (out < 0 || inp < 0) continue;
      links.push({ from: from.id, out, to: to.id, inp, type: from.outs[out][1], outName: c.output, inName: c.parameter, disabled: false, expression: true });
    }
  }
  for (const u of doc.uses || []) {
    const target = byId.get(u.instance);
    for (const f of u.froms || []) {
      const from = byId.get(f.block);
      const out = from ? outIndex(from, f.output) : -1;
      const inp = target?.ins.findIndex((q) => q[0] === f.input) ?? -1;
      if (from && target && out >= 0 && inp >= 0) links.push({ from: from.id, out, to: target.id, inp, type: from.outs[out][1], outName: f.output, inName: f.input });
    }
  }
  const effectTypes = new Set(['eq', 'filter', 'compressor', 'duck', 'distortion', 'delay', 'reverb', 'volume']);
  for (const node of nodes) {
    if (!node.outs.some((port) => port[1] === 'audio')) continue;
    node.effectChain = connectedEffectChain(node.id, nodes, links, BUILTIN_EFFECT_TYPES);
    node.renderChain = connectedEffectChain(node.id, nodes, links, BUILTIN_EFFECT_TYPES, 'render');
  }
  return { nodes, links };
}

/** Lists the ordered effect nodes reached from an audio block through audio outputs. */
export function connectedEffectChain(block, nodes, links, effectTypes, streamType = 'audio') {
  const byId = new Map(nodes.map((node) => [node.id, node]));
  const chain = [];
  const seen = new Set([block]);
  const visit = (source) => {
    for (const link of links) {
      if (link.disabled || link.from !== source || link.type !== streamType) continue;
      const target = byId.get(link.to);
      if (!target || !effectTypes.has(target.tpl) || seen.has(target.id)) continue;
      seen.add(target.id);
      chain.push(target);
      visit(target.id);
    }
  };
  visit(block);
  return chain;
}

/**
 * The nodes and links of one container: 'root' or a group id. A link is [a, outIndex, b, inIndex, flatLink?];
 * flatLink is present only when both ends are real blocks (those links can be deleted one by one).
 * Groups only exist in the view (the language has no inner graphs yet): `groups` maps
 * id to { id, title, members, x, y, expanded }.
 */
export function containerView(flat, groups, cid = 'root') {
  const groupOf = new Map();
  for (const g of Object.values(groups)) for (const m of g.members) groupOf.set(m, g.id);
  const ports = new Map(Object.values(groups).map((g) => [g.id, { ins: [], outs: [], inner: [] }]));
  for (const g of Object.values(groups)) {
    const P = ports.get(g.id);
    for (const e of g.exposedIns || []) P.ins.push({ key: `bind:${e.block}:${e.input}`, name: e.input, type: e.type, bound: e });
    for (const e of g.exposedOuts || []) P.outs.push({ key: `${e.block}:${e.out}`, name: e.name, type: e.type, bound: e });
  }
  const rootLinks = [];
  const seen = new Set();
  for (const l of flat.links) {
    const ga = groupOf.get(l.from), gb = groupOf.get(l.to);
    const real = [l.from, l.out, l.to, l.inp, l];
    if (ga && ga === gb) { ports.get(ga).inner.push(real); continue; }
    if (!ga && !gb) { rootLinks.push(real); continue; }
    const key = `${l.from}:${l.out}`;
    let a = l.from, ap = l.out, b = l.to, bp = l.inp;
    if (ga) {
      const P = ports.get(ga);
      let k = P.outs.findIndex((p) => p.key === key);
      if (k < 0) { P.outs.push({ key, name: l.outName, type: l.type }); k = P.outs.length - 1; }
      P.inner.push([l.from, l.out, 'out', k]);
      a = ga; ap = k;
    }
    if (gb) {
      const P = ports.get(gb);
      // a line that was added by hand to this input of the block inside takes the link
      let k = P.ins.findIndex((p) => p.bound && p.bound.block === l.to && p.bound.input === l.inName);
      if (k < 0) k = P.ins.findIndex((p) => p.key === key);
      if (k < 0) { P.ins.push({ key, name: l.inName, type: l.type }); k = P.ins.length - 1; }
      P.inner.push(['in', k, l.to, l.inp]);
      b = gb; bp = k;
    }
    const sig = `${a}|${ap}|${b}|${bp}`;
    if (!seen.has(sig)) { seen.add(sig); rootLinks.push([a, ap, b, bp]); }
  }
  // the owner can give the lines of a group a name (a hint of what comes out of it): g.labels maps the line to its name
  // without a name of their own the lines show the name of the block behind them (and the line too when one block has several lines on that side)
  const labelOf = (g, p, side) => {
    if (g.labels?.[p.key]) return g.labels[p.key];
    const block = p.bound?.block;
    if (!block) return p.name;
    return ports.get(g.id)[side].filter((q) => q.bound?.block === block).length > 1 ? `${block} · ${p.name}` : block;
  };
  // a group that has no place of its own in the song (written by hand, by a script or by another tool) sits at the middle of its members; a place that is not a number never reaches the canvas
  const placeOf = (g, axis) => {
    if (Number.isFinite(g[axis])) return g[axis];
    const at = flat.nodes.filter((n) => g.members.includes(n.id) && Number.isFinite(n[axis])).map((n) => n[axis]);
    return at.length ? Math.round(at.reduce((s, v) => s + v, 0) / at.length) : 0;
  };
  const groupNode = (g) => ({
    id: g.id, title: g.title, tpl: 'group', cls: 'stable', ver: '1.0', dyn: false, params: {}, flags: [], isGroup: true, expanded: !!g.expanded,
    x: placeOf(g, 'x'), y: placeOf(g, 'y'), ins: ports.get(g.id).ins.map((p) => [labelOf(g, p, 'ins'), p.type]), outs: ports.get(g.id).outs.map((p) => [labelOf(g, p, 'outs'), p.type]),
    outKeys: ports.get(g.id).outs.map((p) => p.key), inKeys: ports.get(g.id).ins.map((p) => p.key), inBound: ports.get(g.id).ins.map((p) => p.bound || null),
  });
  if (cid === 'root') {
    return { nodes: [...flat.nodes.filter((n) => !groupOf.has(n.id)), ...Object.values(groups).map(groupNode)], links: rootLinks };
  }
  const g = groups[cid];
  if (!g) return { nodes: [], links: [] };
  const members = flat.nodes.filter((n) => g.members.includes(n.id));
  // the cards of the inputs and outputs stand a card's width (220) and 40 beside the members, wherever on the board those are
  const edge = (pick, axis) => (members.length ? pick(...members.map((n) => n[axis])) : 0);
  const minX = edge(Math.min, 'x'), maxX = edge(Math.max, 'x'), minY = edge(Math.min, 'y'), beside = 260;
  const P = ports.get(cid);
  const proxy = (id, title, x, more) => ({
    id, proxy: true, groupId: cid, flags: [], title, x: g.proxyPos?.[id]?.x ?? x, y: g.proxyPos?.[id]?.y ?? minY, ins: [], outs: [], ...more,
  });
  const named = (side) => P[side].map((p) => [labelOf(g, p, side), p.type]);
  const keys = (side) => P[side].map((p) => p.key), bound = (side) => P[side].map((p) => p.bound || null);
  return {
    nodes: [
      proxy('in', 'inputs', minX - beside, { outs: named('ins'), inKeys: keys('ins'), bound: bound('ins') }),
      proxy('out', 'outputs', maxX + beside, { ins: named('outs'), outKeys: keys('outs'), bound: bound('outs') }),
      ...members,
    ],
    links: P.inner,
  };
}

/** Drops members that no longer exist (a block was deleted or renamed in the source) and groups with fewer than two members. */
export function pruneGroups(groups, flat) {
  const names = new Set(flat.nodes.map((n) => n.id));
  const out = {};
  for (const g of Object.values(groups)) {
    const members = g.members.filter((m) => names.has(m));
    if (members.length >= 2) out[g.id] = { ...g, members };
  }
  return out;
}

/** The inputs a block shows: all of them, except a mixer, which shows as many lanes as its `inputs` says (2 to 512), and never fewer than the highest one in use. The template lists 16; the lanes above are made here, as WideTemplates does in C#. */
export function visibleInputs(block, template) {
  if (block.type !== 'mixer' && block.type !== 'bus') {
    const steered = (template.controlInputs || []).filter((q) => regionReveal.control || (block.froms || []).some((f) => f.input === q.name) || (block.controlRefs || []).some((c) => c.parameter === q.name));
    return steered.length ? [...template.inputs, ...steered] : template.inputs;
  }
  const used = Math.max(0, ...(block.froms || []).map((f) => Number(/^in(\d+)$/.exec(f.input)?.[1]) || 0));
  const asked = Number((block.parameters || []).find((p) => p.name === 'inputs')?.value) || 4;
  const lanes = Math.max(2, Math.min(MOST_INPUTS, Math.max(asked, used)));
  const more = Array.from({ length: Math.max(0, lanes - template.inputs.length) }, (_, i) => ({ ...template.inputs.at(-1), name: `in${template.inputs.length + i + 1}` }));
  return [...template.inputs.slice(0, lanes), ...more];
}
