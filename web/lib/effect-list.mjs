// The effects the + of a mixer strip offers (issues 34, 76): every block that takes a sound and gives one, in groups, without those that need more than that. Pure. The Studio has the same list in
// EffectList.cs; spec-tests/nectar/effects.json holds both to it. A new effect that is in no group stands under Other.

/** The four that were always there: the quick choices, and the first favourites. */
export const QUICK = Object.freeze([['peq', 'EQ'], ['compressor', 'Compressor'], ['reverb', 'Reverb'], ['delay', 'Delay']]);
export const GROUPS = Object.freeze([
  ['Tone', ['eq', 'peq', 'filter', 'pitch', 'basskit', 'mda-subsynth', 'orbitkick']],
  ['Dynamics', ['compressor', 'limiter', 'gate', 'duck', 'deesser', 'normalize', 'mda-loudness']],
  ['Space and time', ['reverb', 'convolution', 'galactic', 'delay', 'width', 'pan', 'shift', 'stretch']],
  ['Movement', ['chorus', 'flanger', 'phaser', 'tremolo', 'ringmod', 'mda-leslie', 'scratch']],
  ['Colour', ['distortion', 'bitcrusher', 'tape', 'autotune', 'granular', 'denoise']],
  ['Cut and shape', ['chop', 'cut', 'trim', 'fade', 'reverse', 'rewind', 'meter']],
]);
/** Effects that cannot stand on a strip by themselves, and why. */
export const LEFT_OUT = Object.freeze({ talkbox: 'needs a second sound', vocoder: 'needs a second sound', 'plugin-effect': 'needs a plugin to be chosen first: add it from the library' });

const NOT_EFFECT = new Set(['mixer', 'bus', 'master', 'send', 'volume']);
const audio = (ports, key = false) => (ports ?? []).some((p) => p.type === 'audio' && (!key || p.name !== 'key'));
/** Whether the edit chain.add takes this block and it plays with one sound (EffectBlocks.IsEffect, and nothing else it must have). */
export const fitsStrip = (template) => template?.category === 'Effects' && !template.component && !NOT_EFFECT.has(template.id) && !LEFT_OUT[template.id] && audio(template.inputs, true) && audio(template.outputs)
  && (template.inputs ?? []).filter((p) => p.required).length <= 1;

/** [{ group, effects: [{ id, title, description, starred }] }]: the favourites first, then the groups; query: only names, types and explanations that have it. templates: S.tpl. */
export function effectGroups(templates, { query = '', favourites = QUICK.map(([id]) => id) } = {}) {
  const words = query.trim().toLowerCase().split(/\s+/).filter(Boolean), all = Object.values(templates ?? {}).filter(fitsStrip), stars = new Set(favourites);
  const shown = (t) => { const text = `${t.title} ${t.id}`.toLowerCase(); return words.every((w) => text.includes(w)); };
  const item = (t) => ({ id: t.id, title: t.title, description: t.description ?? '', starred: stars.has(t.id) });
  const byTitle = (a, b) => a.title.localeCompare(b.title, 'en'), known = new Set(GROUPS.flatMap(([, types]) => types));
  const groups = [
    ['Favourites', favourites.map((id) => templates?.[id]).filter((t) => t && fitsStrip(t))],
    ...GROUPS.map(([name, types]) => [name, all.filter((t) => types.includes(t.id)).sort(byTitle)]),
    ['Other', all.filter((t) => !known.has(t.id)).sort(byTitle)],
  ];
  return groups.map(([group, list]) => ({ group, effects: list.filter(shown).map(item) })).filter((g) => g.effects.length);
}
