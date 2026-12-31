// The level and the pan of one input of a mixer or bus as parameters of their own: gain2 and pan2 belong to audio2 and go before the second item of the lists gains and pan; level2 of a send does
// the same for levels. They can follow a curve
// (auto, lfo, env), an item of a list cannot. Twin of MixChannels.cs (the names) and ChannelCurves.cs (the sound): the points are Q15 gains, joined by straight lines in whole numbers.
// The cases both sides must give: spec-tests/nectar/channel-curves.json.
import { gainFromCentiDb, hundredths } from './fixed-math.mjs';
import { panGainsQ15, panPoints } from './live-pan-auto.mjs';
import { bareExpression, looksLikeExpression } from './control-expression.mjs';
import { faderGain, volumeCurve } from './volume-auto.mjs';

/** The most inputs a mixer or bus has (MixChannels.Most); the templates list the first LISTED_INPUTS (MixChannels.Listed). */
export const MOST_INPUTS = 512;
export const LISTED_INPUTS = 16;
const bare = (text) => String(text ?? '').trim().replace(/^"(.*)"$/s, '$1').trim();
const CURVE = /^(auto|lfo|env|fadein|fadeout)\(/;

/** What a parameter name says: { kind: 'gain' | 'pan' | 'level', input } (1 for audio1), or null for any other name. */
export function channelOf(name) {
  const m = /^(gain|pan|level)([1-9]\d{0,2})$/.exec(String(name ?? ''));
  return m && Number(m[2]) <= MOST_INPUTS ? { kind: m[1], input: Number(m[2]) } : null;
}
/**
 * Whether a list of the parameters of a block should name one: every other name, and of the 32 of a mixer those that are written or whose input has a cable.
 * inputs: the connected ones, 1 for audio1.
 */
export function channelShown(name, params, inputs = []) {
  const channel = channelOf(name);
  return !channel || channelOwn(params, channel.kind, channel.input) !== null || inputs.includes(channel.input);
}
/** The own parameter of an input, or null when it is not written. */
export const channelOwn = (params, kind, input) => bare(params?.[`${kind}${input}`]) || null;
/** The first value of a curve, as text: what a control shows while the song stands still. */
export const firstCurveValue = (text) => /^(?:auto\([^:,)]*:|lfo\([^,)]*,|env\((?:[^,)]*,){4})\s*([+-]?[\d.]+)/.exec(bare(text))?.[1] ?? '0';
/** Whether a text is a curve and no plain value. */
export const isChannelCurve = (text) => CURVE.test(bare(text));
/** Whether an input of a mixer, a bus or a send follows a curve. */
export const channelsMove = (params) => Object.entries(params ?? {}).some(([name, value]) => channelOf(name) && isChannelCurve(value));

/** Whether a control moves the level or pan of an input (all of them, or one: name): an expression that reads one, or a cable into it. Twin of MixChannels.Steered. */
export const channelSteered = (params, links, id, name = null) => Object.entries(params ?? {}).some(([key, value]) => (name === null ? channelOf(key) : key === name) && looksLikeExpression(bareExpression(value)))
  || (links ?? []).some((l) => l.to === id && l.type === 'control' && !l.disabled && (name === null ? channelOf(l.inName) : l.inName === name));

/** The items of a list as the build counts them, without its quotes. */
const LIST = { gain: 'gains', pan: 'pan', level: 'levels' }, STILL = { gain: '0', pan: 'c', level: '-12' };
export const channelItems = (list) => bare(list).split(/[\s,]+/).filter(Boolean);
/** What counts for an input: its own parameter, else its item in the list, else 0 dB or the centre. */
export function channelText(params, kind, input) {
  return channelOwn(params, kind, input) ?? channelItems(params?.[LIST[kind]])[input - 1] ?? STILL[kind];
}
/**
 * What a knob writes: { name, value }. An input of a mixer without a parameter of its own changes its item in the list; every other knob is its own parameter. The Studio: KnobValues.ListWith.
 */
export function knobWrite(params, name, number, unit = '') {
  const channel = channelOf(name), text = String(Number(number.toFixed(4)));
  if (!channel || channelOwn(params, channel.kind, channel.input) !== null) return { name, value: unit ? `${text} ${unit}` : text };
  const list = LIST[channel.kind], items = channelItems(params?.[list]);
  while (items.length < channel.input) items.push(STILL[channel.kind]);
  items[channel.input - 1] = text;
  return { name: list, value: `"${items.join(' ')}"` };
}
/** The names a knob may have been heard under: its own, and the list of an input of a mixer. */
export const heardNames = (name) => [name, ...(channelOf(name) ? [LIST[channelOf(name).kind]] : [])];
/**
 * The items of a list with the plain own parameters in their places: what a mix that stands still reads. An input that follows a curve gives 0 dB or the centre here.
 * Without own parameters it is the list as it is written.
 */
export function channelList(params, kind) {
  const items = channelItems(params?.[LIST[kind]]), still = STILL[kind];
  // the own parameters of this kind, by input (the keys that are there, not every input a mixer could have)
  const owns = [];
  for (const name of Object.keys(params ?? {})) {
    const channel = channelOf(name);
    if (channel?.kind === kind) owns.push(channel.input);
  }
  owns.sort((a, b) => a - b);
  for (const input of owns) {
    const own = channelOwn(params, kind, input);
    if (own === null) continue;
    while (items.length < input) items.push(still);
    items[input - 1] = isChannelCurve(own) ? still : own;
  }
  return items;
}

/** A value at sample i of a mix that starts at bar firstBar, from points in whole numbers; cheap to call in order. */
function alongPoints(points, valueOf, origin) {
  const samples = points.map((p) => p.sample), values = points.map((p) => valueOf(p.value));
  let segment = 0;
  return (i) => {
    const absolute = origin + i;
    if (segment > 0 && absolute < samples[segment]) segment = 0;
    while (segment + 1 < samples.length && absolute >= samples[segment + 1]) segment++;
    if (absolute < samples[0]) return values[0];
    if (segment + 1 >= samples.length) return values[values.length - 1];
    const from = samples[segment], to = samples[segment + 1];
    return values[segment] + Math.trunc((values[segment + 1] - values[segment]) * (absolute - from) / Math.max(1, to - from));
  };
}

// a send whose sounds begin later than the loop counts from its own first bar, so the loop begins before bar 1 of the curve (0 and lower)
const originOf = (timing) => ((timing.firstBar ?? 1) - 1) * timing.samplesPerBar;
/** The points of the curve of an input, or null when it follows none; a fade or a text that is no curve the build reads throws, as the build refuses it. */
function curvePoints(params, kind, input, timing, rate) {
  const text = channelOwn(params, kind, input);
  if (text === null || !isChannelCurve(text)) return null;
  if (/^fade(in|out)/.test(text)) throw new Error(`${kind}${input} '${text}' is a level of one input: write auto(bar:value, ...), not a fade.`);
  const points = panPoints(text, timing.samplesPerBar, rate, true);
  if (!points) throw new Error(`${kind}${input} '${text}' must look like auto(1:0, 5:-6).`);
  return points;
}

/**
 * The curves of one input: { gain, left, right }, each a function of the sample of the mix that gives Q15, or null when that value stands still. Null when neither moves.
 * timing: { samplesPerBar, firstBar }. A fade or a text that is no curve the build reads throws, as the build refuses it.
 */
export function channelCurves(params, input, timing, rate) {
  const read = (kind) => curvePoints(params, kind, input, timing, rate);
  const levels = read('gain'), places = read('pan');
  if (!levels && !places) return null;
  const origin = originOf(timing);
  return {
    gain: levels && alongPoints(levels, (db) => gainFromCentiDb(hundredths(String(db), 0)), origin),
    left: places && alongPoints(places, (pan) => panGainsQ15(pan, true).left, origin),
    right: places && alongPoints(places, (pan) => panGainsQ15(pan, true).right, origin),
  };
}
/** The Q15 level of a send for hundredths of a decibel: nothing at -60 dB and lower, 12 dB at most (ChannelCurves.SendLevel). */
export const sendLevelQ15 = (centi) => (centi <= -6000 ? 0 : gainFromCentiDb(Math.min(centi, 1200)));
/** The level of an input of a send in Q15: a function of the sample of the take when it follows a curve, else the number that holds. */
export function sendLevel(params, input, timing, rate) {
  const points = curvePoints(params, 'level', input, timing, rate);
  return points ? alongPoints(points, (db) => sendLevelQ15(hundredths(String(db), 0)), originOf(timing)) : sendLevelQ15(hundredths(channelText(params, 'level', input), -1200));
}
/**
 * The gain of the whole mix in Q15 as a function of its sample when the gain of a bus or the fader of a mixer or bus follows a curve, else null (twin
 * of MixMotion.Whole). params.gain counts for a bus only.
 */
export function wholeCurve(params, bus, timing, rate) {
  const first = Math.max(1, timing.firstBar || 1), text = bus ? bare(params?.gain) : '';
  const gain = isChannelCurve(text) ? volumeCurve(text, timing.samplesPerBar, rate, first) : null;
  if (isChannelCurve(text) && !gain) throw new Error(`The gain '${text}' must look like auto(1:-12, 5:0).`);
  const fader = faderGain(params?.fader, params?.['fader-curve'], timing.samplesPerBar, rate, first);
  if (!gain && typeof fader !== 'function') return null;
  const still = bus ? gainFromCentiDb(hundredths(text || '0', 0)) : 32768;
  return (i) => Math.trunc((gain ? Math.round(gain(i) * 32768) : still) * (typeof fader === 'function' ? fader(i) : fader ?? 32768) / 32768);
}
/** Whether the pan of an input follows a curve: then the mix is stereo. */
export const panMoves = (params) => Object.entries(params ?? {}).some(([name, value]) => channelOf(name)?.kind === 'pan' && isChannelCurve(value));
