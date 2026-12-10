// The tip of a block type in the Remix editor as a card: what the language server sends next to the hover text (`ampleBlock`, Queries.BlockCardAt),
// made ready to draw. First the head (title, type and version, category, the first sentence, inputs and outputs); kept under the pointer it grows with
// the parameters and the rest of the description. Pure, so node --test checks it.

/** How many parameters the grown card lists at first; a button shows the rest. */
export const VALUE_CHARS = 18;

/** A value as the card shows it: at most VALUE_CHARS characters, a longer one (the notes of a clip) cut with an ellipsis. */
export const shortValue = (text) => (text.length > VALUE_CHARS ? `${text.slice(0, VALUE_CHARS - 1).trimEnd()}…` : text);
export const PARAM_ROWS = 12;

/** The first sentence of a description, and the rest. A sentence ends at ". ", "! " or "? " before a capital, a quote or a bracket. */
export function splitDescription(text) {
  const s = String(text ?? '').trim();
  const m = /^(.+?[.!?])\s+(?=[A-Z"'(])/s.exec(s);
  return m ? { summary: m[1], rest: s.slice(m[0].length).trim() } : { summary: s, rest: '' };
}

/** The categories of the palette (spec/templates "category") that are plural, as one item for the badge; the others keep their name. */
const ONE = { Instruments: 'Instrument', Effects: 'Effect', 'MIDI effects': 'MIDI effect', Voices: 'Voice', Sources: 'Source' };

/** The category of the palette as the badge: "Instruments" becomes "Instrument", "Mix" stays "Mix"; none for "Other". */
export function badgeOf(category) {
  const c = String(category ?? '').trim();
  if (!c || c === 'Other') return null;
  return ONE[c] ?? c;
}

/** A block that gives notes and no sound (a midi-clip) has the badge "Notes", whatever its palette category says. */
export const makesOnlyNotes = (block) => (block.outputs ?? []).length > 0 && (block.outputs ?? []).every(([, type]) => type === 'midi');

/** A port as a chip: "notes · midi", or only the name when it is the type ("audio"); a numbered name is compared without its number ("audio3"). */
export const portLabel = ([name, type]) => (!type || name === type || name.replace(/\d+(–\d+)?$/, '') === type ? name : `${name} · ${type}`);

/** Ports with one base name and type numbered in a row (audio1, audio2, ... audio16) become one port "audio1–16"; others stay as they are. */
export function groupPorts(list) {
  const out = [];
  for (const [name, type] of list ?? []) {
    const m = /^(.*?)(\d+)$/.exec(name), last = out.at(-1);
    if (m && last?.run && last.base === m[1] && last.type === type && last.to + 1 === Number(m[2])) { last.to++; continue; }
    out.push(m ? { run: true, base: m[1], from: Number(m[2]), to: Number(m[2]), type } : { name, type });
  }
  const ports = [];
  for (const p of out) {
    if (!p.run) ports.push([p.name, p.type]);
    else if (p.to - p.from >= 2) ports.push([`${p.base}${p.from}–${p.to}`, p.type]);
    else for (let n = p.from; n <= p.to; n++) ports.push([`${p.base}${n}`, p.type]);
  }
  return ports;
}

/**
 * The card of a block type: { title, type, version, badge, summary, rest, ins, outs, params, more }. ins and outs: { label, type } for the colour of the chip.
 * params: { name, value, set, fallback }: the parameters the block writes first (set, with the value it writes; fallback is the default), then the others with
 * their default, in the order of the template (all of them); more: how many come after the first PARAM_ROWS.
 */
export function blockCard(block) {
  if (!block?.id || !block.title) return null;
  const { summary, rest } = splitDescription(block.description);
  const ports = (list) => groupPorts(list).map((p) => ({ label: portLabel(p), type: p[1] ?? '' }));
  const written = new Map((block.set ?? []).map(([name, value]) => [name, value ?? '']));
  const all = (block.parameters ?? []).map(([name, fallback]) => {
    const full = written.get(name) ?? fallback ?? '';
    return { name, value: shortValue(full), full, set: written.has(name), fallback: shortValue(fallback ?? '') };
  });
  const ordered = [...all.filter((p) => p.set), ...all.filter((p) => !p.set)];
  return {
    title: block.title, type: block.id, version: block.version ?? '', badge: makesOnlyNotes(block) ? 'Notes' : badgeOf(block.category), summary, rest,
    ins: ports(block.inputs), outs: ports(block.outputs), params: ordered, more: Math.max(0, ordered.length - PARAM_ROWS),
  };
}
