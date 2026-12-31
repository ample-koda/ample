// What the encoders of a Launchkey turn in a song, in the browser (M25, LK8): the parameters of a block, the volumes and the sends of the mixer lanes. Pure.
// Each is { key, title, name, norm (0 to 1), text, at(norm) -> { write, text } }; `write` says what goes into the song. A parameter that follows a curve or a
// control is left out: an encoder would write one number over it.
import { denormalize, keepsDecimals, knobPrecision, normalize } from './studio-math.js';
import { laneCount, laneOf, sendOf } from './mixer-lanes.mjs';
import { isDead, sectionParameters } from './launchkey-sections.mjs';
import { withUnit } from './numfield-model.js';

const LOW_DB = -60, HIGH_DB = 12, OFF_DB = -60;
const clean = (value) => String(value ?? '').trim().replace(/^"+|"+$/g, '').trim();
const moves = (text) => text.includes('(') || text.startsWith('=');
const limit = (norm) => Math.max(0, Math.min(1, Number(norm) || 0));
const tenth = (db) => String(Number((Math.round(db * 10) / 10).toFixed(1)) || 0);
const number = (text) => { const m = /^[-+]?(?:\d+(?:\.\d+)?|\.\d+)/.exec(text); return m ? Number(m[0]) : NaN; };

function numeric(node, p, written) {
  const { min, max } = p, log = min > 0 && max / min >= 50;   // a frequency or a time: every turn the same ratio
  const unit = p.unit && !/\s/.test(p.unit) && p.unit !== p.name ? p.unit : '';   // "GM program" or the name of the parameter is a label, not a unit
  const precision = knobPrecision(p.unit ?? '', min, p.step, keepsDecimals(node.tpl, p.name));
  const textOf = (value) => withUnit(Number(value.toFixed(precision.commit)) || 0, unit);   // "%" right after the number, as every writer of the Studio and the page
  const now = [written, clean(p.default)].map(number).find(Number.isFinite) ?? min;
  return {
    norm: normalize(now, min, max, log ? 'log' : 'linear'),
    text: written || textOf(now),
    at(norm) {
      let value = denormalize(limit(norm), min, max, log ? 'log' : 'linear');
      if (p.step > 0) value = Math.round(value / p.step) * p.step;
      const text = textOf(Math.max(min, Math.min(max, value)));
      return { text, write: { block: node.id, name: p.name, value: text } };
    },
  };
}
function choice(node, p, written) {
  const words = p.options, now = written || clean(p.default), index = Math.max(0, words.indexOf(now));
  return {
    norm: index / (words.length - 1),
    text: now,
    at(norm) { const word = words[Math.floor(limit(norm) * (words.length - 1) + 0.5)]; return { text: word, write: { block: node.id, name: p.name, value: /\s/.test(word) ? `"${word}"` : word } }; },
  };
}

/** The parameters of a block: numbers that can follow a curve first, then the other numbers, then what its sections have, then the choices; each in the order of the template. */
export function blockParameters(node, template) {
  if (!node || !template) return [];
  const found = [];
  for (const p of template.parameters ?? []) {
    if (p.affectsOutput === false || p.name.endsWith('seed') || (p.name === 'inputs' && ['mixer', 'bus'].includes(node.tpl))) continue;
    if (p.options?.some((word) => word.includes('legacy'))) continue;   // how an old song sounded: not something to play with
    if (isDead(node, p.name)) continue;   // its sections replace it: a turn would not be heard
    const written = clean(node.params?.[p.name]);
    if (moves(written)) continue;
    const isNumber = p.kind === 'number' && Number.isFinite(p.min) && p.max > p.min, isChoice = p.kind === 'choice' && p.options?.length > 1;
    if (!isNumber && !isChoice) continue;
    const made = isNumber ? numeric(node, p, written) : choice(node, p, written);
    found.push({ rank: isChoice ? 3 : p.automatable ? 0 : 1, key: `parameter\n${node.id}\n${p.name}`, title: node.title || node.id, name: p.label || p.name, ...made });
  }
  found.push(...sectionParameters(node, template).map((one) => ({ rank: 2, ...one })));
  return found.sort((a, b) => a.rank - b.rank);
}

/** The lanes of every mixer and bus that something feeds. */
const lanes = (graph) => graph.nodes.filter((n) => n.tpl === 'mixer' || n.tpl === 'bus')
  .flatMap((node) => Array.from({ length: laneCount(node) }, (_, index) => ({ node, index, lane: laneOf(graph, node.id, index) })).filter((l) => l.lane));

/** The volume of every lane. */
export function volumes(graph) {
  return lanes(graph).flatMap(({ node, index, lane }) => {
    const list = clean(node.params.gains);
    if (moves(list)) return [];
    const items = list.split(/\s+/).filter((i) => i && i.toLowerCase() !== 'db');
    while (items.length <= index) items.push('0');
    const db = number(items[index]);
    if (!Number.isFinite(db)) return [];
    return [{
      key: `volume\n${node.id}\n${index}`, title: node.title || node.id, name: lane.source?.title || lane.source?.id || `Input ${index + 1}`,
      norm: limit((db - LOW_DB) / (HIGH_DB - LOW_DB)), text: `${tenth(db)} dB`,
      at(norm) {
        const level = tenth(LOW_DB + limit(norm) * (HIGH_DB - LOW_DB)), next = [...items];
        next[index] = level;
        return { text: `${level} dB`, write: { block: node.id, name: 'gains', value: next.length > 1 ? `"${next.join(' ')}"` : next[0] } };
      },
    }];
  });
}

/** The sends of every mixer lane: to the reverb for each lane, then to the delay for each lane. */
export function sends(graph) {
  return ['reverb', 'delay'].flatMap((kind) => lanes(graph).filter(({ node, lane }) => node.tpl === 'mixer' && lane.straight).map(({ node, index, lane }) => {
    const db = sendOf(graph, lane, kind)?.level ?? OFF_DB, textOf = (level) => (level <= OFF_DB ? 'Off' : `${tenth(level)} dB`);
    return {
      key: `send\n${node.id}\n${index}\n${kind}`, title: node.title || node.id, name: `${lane.source?.title || lane.source?.id || `Input ${index + 1}`} ${kind}`,
      norm: (db - OFF_DB) / -OFF_DB, text: textOf(db),
      at(norm) { const level = Math.round(OFF_DB * (1 - limit(norm))) || 0; return { text: textOf(level), write: { send: { mixer: node.id, lane: index, kind, level } } }; },
    };
  }));
}
