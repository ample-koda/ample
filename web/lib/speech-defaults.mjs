// What the speech block does when a parameter is not written, as the speech panel shows it on its knobs. The knobs start from the written
// value; without this table an unwritten parameter would show the bottom of the knob (rate 0.1, gain -60 dB) instead of what the block really does.
// The values are those of spec/templates/speech.json (a node test compares them); the flite voice sits lower and has its own pitch.

import { quoteLiteral } from './string-literal.mjs';

/** The default of each knob of the speech panel, as the text the source would hold. */
export const SPEECH_DEFAULTS = {
  rate: '1', gain: '0 dB', pitch_hz: '105 Hz', pitch_range: '11 Hz', fit_max_rate: '2', reference_midi: '60', reference_hz: '105 Hz',
  pause_scale: '1', brightness: '0 dB',
};

/** The loudness choice of a block that does not write a level (a node test compares it with the template). */
export const LEVEL_DEFAULT = 'matched';

/** The pitch of the flite voice when the block does not write one. */
export const FLITE_PITCH_DEFAULT = '95 Hz';

/** The clustergen voices of the flite engine: they speak text only (no phonemes, no words mode). */
export const FLITE_CG_VOICES = ['slt', 'rms', 'awb'];

/** The pitch and the pitch range of each voice of the flite engine when the block does not write them: the mean and the standard deviation of the F0 of its recording
 * (a C# test compares these numbers with the data of the voices). */
export const FLITE_VOICE_DEFAULTS = {
  kal16: { pitch_hz: '95 Hz', pitch_range: '11 Hz' },
  slt: { pitch_hz: '172 Hz', pitch_range: '27 Hz' },
  rms: { pitch_hz: '98 Hz', pitch_range: '24 Hz' },
  awb: { pitch_hz: '132 Hz', pitch_range: '25 Hz' },
};

/** The pitch range in Hz that words mode sings with each voice of the flite engine (measured, plan/speech/flite/x1a-pitch-range.md and cg-words.md; a C# test compares these numbers
 * with the engine): a note outside it is sung the same note an octave or more away. */
export const FLITE_WORDS_RANGE = { kal16: [50, 480], slt: [74, 650], rms: [55, 450], awb: [114, 486] };

/** The defaults to show for an engine (and, for flite, its voice); the written parameters win over them. */
export function speechShown(params, engine, voice = 'kal16') {
  const own = engine === 'flite' ? FLITE_VOICE_DEFAULTS[voice] ?? FLITE_VOICE_DEFAULTS.kal16 : {};
  return { ...SPEECH_DEFAULTS, ...own, ...params };
}

/** The text without the tags that only the flite engine reads (pitch, rate, range, emph, break). */
export const withoutTags = (text) => String(text).replace(/<\/?(pitch|rate|range|emph|break)(?![A-Za-z0-9])[^<>]*>/g, '');

/** The written lines that only the flite engine takes: they go when another engine is chosen. */
export function linesToDrop(engine, params) {
  if (engine === 'flite') return [];
  return ['voice', 'pitch_range', 'lead_trim', 'pause_scale', 'brightness', 'lexicon', 'spell'].filter((name) => params?.[name] !== undefined);
}

const remove = (name) => ({ name, remove: true });

/**
 * What a choice of voice writes: [{ name, value } | { name, remove: true }]. The key is the engine, with the voice behind it for a clustergen voice of flite (flite:slt);
 * plain flite is kal16. The lines that the new voice refuses go, and so does a pitch that only said the pitch of the other voice.
 */
export function voiceChanges(key, params, usePhonemes = false, textDraft = '') {
  const [engine, voice = 'kal16'] = String(key).split(':'), flite = engine === 'flite', clustergen = flite && FLITE_CG_VOICES.includes(voice);
  const pitch = Number.parseFloat(String(params.pitch_hz ?? '')), range = Number.parseFloat(String(params.pitch_range ?? ''));
  const items = [{ name: 'engine', value: quoteLiteral(engine) }];
  if (clustergen) {
    items.push({ name: 'voice', value: quoteLiteral(voice) });
    // a clustergen voice has the pitch and the range of its recording
    if (pitch === 95 || pitch === 105) items.push(remove('pitch_hz'));
    if (range === 11) items.push(remove('pitch_range'));
    if (usePhonemes) items.push(...withoutPhonemes(textDraft));   // it speaks text and sings words, but has no phonemes
    return items;
  }
  if (flite) {
    if (params.voice !== undefined) items.push(remove('voice'));   // kal16 is what a block without one has
    if (!Number.isFinite(pitch) || pitch === 105) items.push({ name: 'pitch_hz', value: FLITE_PITCH_DEFAULT });   // it sits lower than the other engines
    return items;
  }
  if (pitch === 95) items.push({ name: 'pitch_hz', value: SPEECH_DEFAULTS.pitch_hz });
  items.push(...linesToDrop(engine, params).map(remove));
  // the tags in the text belong to flite as well: the words stay, the tags go
  if (params.text !== undefined && withoutTags(params.text) !== String(params.text)) items.push({ name: 'text', value: withoutTags(params.text) });
  return items;
}

/** What a choice of mode writes: phonemes exist in text mode only, so words mode takes their line out and brings the text back. */
export const modeChanges = (mode, usePhonemes, textDraft = '') => [{ name: 'mode', value: quoteLiteral(mode) }, ...(mode === 'words' && usePhonemes ? withoutPhonemes(textDraft) : [])];

/** What the text field writes: the field in use, and the other one goes (the renderer refuses both). An empty field takes only its own line out. */
export function fieldChanges(usePhonemes, value) {
  const [used, other] = usePhonemes ? ['phonemes', 'text'] : ['text', 'phonemes'];
  return value === '' ? [remove(used)] : [{ name: used, value: quoteLiteral(value) }, remove(other)];
}

const withoutPhonemes = (textDraft) => [remove('phonemes'), ...(textDraft === '' ? [] : [{ name: 'text', value: quoteLiteral(textDraft) }])];
