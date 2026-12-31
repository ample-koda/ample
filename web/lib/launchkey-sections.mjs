// What the encoders turn in a block with sections: the options that block reads, by their paths (filter1.cutoff). The twin of
// Ample.Serendipity LaunchkeySections.cs, SectionRows.IsFlatReplaced and the rows of SectionRows.Of. Pure.
// node: { id, tpl, params, sections: blockSections(...) }; template: the server's template with its sections.
import { sectionCurve } from './automation-model.mjs';
import { withUnit } from './numfield-model.js';

const ORDER = {
  synth: 'filter1.cutoff filter1.resonance amp.attack amp.decay amp.sustain amp.release osc1.unison.detune|osc1.fine gain',
  sampler: 'filter1.cutoff filter1.resonance amp.attack amp.decay amp.sustain amp.release gain tracking.tune',
  opl: 'gain op1.level op2.level op1.attack op1.decay op2.attack op2.decay op2.release',
  reverb: 'room.time room.predelay room.damping mix room.dry room.diffusion nectar.decay nectar.size nectar.damping nectar.predelay nectar.colour nectar.wet nectar.dry '
    + 'freeverb.room-size freeverb.damping freeverb.width freeverb.wet freeverb.dry',
  delay: 'time taps.gain-step taps.pan-step taps.pitch-step feedback mix echo.dry loop.low-cut loop.high-cut loop.saturation duck.amount',
  chorus: 'depth period mix stereo-ensemble.depth stereo-ensemble.level voices.delay feedback.amount stereo.spread tone.low-cut tone.high-cut',
  compressor: 'threshold ratio attack release makeup output.mix curve.range detector.link',
  limiter: 'input.gain ceiling release clip.amount output.mix lookahead',
  gate: 'threshold attack hold release curve.range curve.ratio output.mix',
  eq: 'low|low.gain mid|mid.gain high|high.gain low_hz|low.hz high_hz|high.hz output.gain',
  width: 'image.width image.mid image.side image.mono-below',
  distortion: 'drive tone level mix',
  bitcrusher: 'bits downsample mix',
  tracker: 'speed pitch separation tail gain',
  drums: 'swing humanize nudge',
  'drum-voice': 'swing humanize nudge',
  'plugin-effect': 'mix',
};
// after those: the options of each kind of section, in this order. An instrument has too many to give them all; an effect gives every number it has
const KINDS = [
  ['filter', 'cutoff resonance drive env-amount type'], ['osc', 'level fine pan pulse-width wave'], ['osc.unison', 'detune spread blend'],
  ['op', 'level output feedback attack decay sustain release'], ['amp', 'attack decay sustain release'], ['env', 'attack decay sustain release'],
  ['lfo', 'rate'], ['mod', 'amount'], ['macro', 'value'], ['shaper', 'drive mix'], ['tracking', 'tune'], ['channel', 'gain pan cutoff'],
];
const INSTRUMENTS = new Set(['synth', 'sampler', 'opl', 'tracker']);
// an old name of a flat option and where it is now; the first one the block has
const HOMES = {
  'synth.cutoff': 'filter1.cutoff', 'synth.attack': 'amp.attack', 'synth.decay': 'amp.decay', 'synth.sustain': 'amp.sustain', 'synth.release': 'amp.release',
  'synth.detune': 'osc1.unison.detune',   // never osc1.fine: an old mapping would put the oscillator out of tune
  'synth.wave': 'osc1.wave', 'sampler.release': 'amp.release', 'width.width': 'image.width', 'reverb.decay': 'nectar.decay|room.time',
  'reverb.size': 'nectar.size|freeverb.room-size', 'reverb.mix': 'nectar.wet|freeverb.wet|kcybercity.dry-wet|alien-spaceship.wet',
  'chorus.depth': 'stereo-ensemble.depth', 'chorus.mix': 'stereo-ensemble.level', 'eq.low': 'low.gain', 'eq.mid': 'mid.gain', 'eq.high': 'high.gain',
  'eq.low_hz': 'low.hz', 'eq.high_hz': 'high.hz',
};
const ONE = {
  synth: 'wave attack decay sustain release detune cutoff'.split(' '), sampler: ['release'], reverb: ['decay', 'rounding', 'size'], width: ['width'],
};
const REVERB_MODELS = ['nectar', 'freeverb', 'kcybercity', 'alien-spaceship'];

const clean = (value) => String(value ?? '').trim().replace(/^"+|"+$/g, '').trim();
const all = (sections) => (sections ?? []).flatMap((s) => [s, ...all(s.sections)]);
const find = (node, path) => all(node.sections).find((s) => s.path === path) ?? null;
const written = (section, name) => clean(section?.params.findLast((p) => p.name === name)?.value);
const optionOf = (node, path, name) => written(find(node, path), name);
const top = (node, kind) => (node.sections ?? []).findLast((s) => s.kind === kind);
const flat = (node, name) => clean(node.params?.[name]);
const numberIn = (text) => { const m = /^[-+]?(?:\d+(?:\.\d+)?|\.\d+)/.exec(text); return m ? Number(m[0]) : NaN; };

const reverbModel = (node) => (node.tpl === 'reverb' && REVERB_MODELS.includes(written(top(node, 'room'), 'model')) ? written(top(node, 'room'), 'model') : null);
const ensemble = (node) => node.tpl === 'chorus' && written(top(node, 'voices'), 'model') === 'stereo-ensemble';
function sectionModel(node, type, kind) {
  const model = node.tpl === type ? written(top(node, kind), 'model') : '';
  return model && model !== 'ample' ? model : null;
}

// an option that is read until a section writes the same value
function takenOver(node, option) {
  const has = (path, name) => !['', 'default'].includes(optionOf(node, path, name));
  if (node.tpl === 'chorus') return ensemble(node) ? ['depth', 'period', 'mix'].includes(option) : option === 'period' && has('lfo', 'rate');
  if (node.tpl === 'delay') {
    const taps = numberIn(optionOf(node, 'taps', 'count')) > 0;
    if (option === 'feedback') return taps;
    return (option === 'time' || option === 'sync') && (taps ? has('taps', 'time') : has('echo', 'left') && has('echo', 'right'));
  }
  if (node.tpl === 'eq') {
    if (['low', 'mid', 'high'].includes(option)) return has(option, 'gain');
    return (option === 'low_hz' || option === 'high_hz') && has(option.slice(0, -3), 'hz');
  }
  return node.tpl === 'peq' && option.startsWith('band') && option[5] === '_' && has(option.slice(0, 5), option.slice(6));
}

/** Whether a flat option does nothing in the block as it is: the block has sections, and they replace it. */
export function isDead(node, option) {
  if (!node?.sections?.length && !node?.hasSections) return false;
  if (ONE[node.tpl]?.includes(option)) return true;
  if (reverbModel(node) && (option === 'size' || option === 'mix')) return true;
  if (sectionModel(node, 'distortion', 'saturation') && ['drive', 'mode', 'tone', 'level', 'mix', 'oversample'].includes(option)) return true;
  if (sectionModel(node, 'bitcrusher', 'crusher') && ['bits', 'downsample', 'mix'].includes(option)) return true;
  return takenOver(node, option);
}

// the type a peq band has: its own, else the flat option of bands 1 to 6, else the default of the band
function peqType(node, section) {
  const own = written(section, 'type');
  if (own && own !== 'auto' && own !== 'default') return own;
  const band = Number(section.label), given = flat(node, `band${band}_type`);
  if (band >= 1 && band <= 6) return given || (band === 1 ? 'lowshelf' : band === 6 ? 'highshelf' : 'peak');
  return 'peak';
}

// a dynamic band's detector options work only with dynamic above or below; slope only on a cut or a band-pass
function enabled(node, section, name) {
  if (node.tpl !== 'peq' || section.kind !== 'band') return true;
  if (['threshold', 'ratio', 'attack', 'release'].includes(name)) return ['above', 'below'].includes(written(section, 'dynamic'));
  return name !== 'slope' || ['lowcut', 'highcut', 'bandpass'].includes(peqType(node, section));
}

// what holds for an option the section does not write
function standard(node, template, section, option) {
  if (node.tpl === 'peq' && section.kind === 'band' && Number(section.label) <= 6 && ['type', 'hz', 'gain', 'q', 'enabled'].includes(option.name)) {
    const key = `band${Number(section.label)}_${option.name}`;
    const value = flat(node, key) || clean(template.parameters?.find((p) => p.name === key)?.default);
    if (value) return value;
  }
  if (node.tpl === 'chorus' && section.kind === 'voices' && option.name === 'dry') {
    const mix = numberIn(flat(node, 'mix') || clean(template.parameters?.find((p) => p.name === 'mix')?.default ?? '50'));
    return Number.isFinite(mix) ? `${Number(Math.max(0, Math.min(100, 100 - mix)).toFixed(2))} %` : '';
  }
  return clean(option.default);
}

// whether the block, as it is set, reads the section: of the models only the one that is chosen, and nothing a mode refuses
function reads(node, path) {
  const kind = path.split('.')[0];
  if (node.tpl === 'synth' && path.includes('.unison.')) return numberIn(optionOf(node, `${kind}.unison`, 'voices')) > 1;
  if (node.tpl === 'reverb') { const room = reverbModel(node); return room ? kind === room || path === 'room.model' : !REVERB_MODELS.includes(kind); }
  if (node.tpl === 'chorus') return ensemble(node) === (kind === 'stereo-ensemble');
  if (node.tpl === 'distortion') return kind === sectionModel(node, 'distortion', 'saturation');
  if (node.tpl === 'bitcrusher') return kind === sectionModel(node, 'bitcrusher', 'crusher');
  if (node.tpl === 'delay') return numberIn(optionOf(node, 'taps', 'count')) > 0 ? kind === 'taps' || path === 'echo.dry' : kind !== 'taps';
  if (node.tpl === 'compressor' && flat(node, 'mode') === 'nectar') return kind === 'key' || kind === 'output';
  return true;
}

// the options in the sections of a block; an envelope that a synth or a sampler does not write is there too: it plays its defaults
function rows(node, template) {
  const found = [];
  const walk = (sections, specs) => {
    for (const section of sections) {
      const spec = (specs ?? []).find((s) => s.kind === section.kind);
      for (const option of spec?.options ?? []) {
        const path = `${section.path}.${option.name}`, value = written(section, option.name);
        if (!enabled(node, section, option.name) || !reads(node, path)) continue;
        const range = option.min == null && option.max == null && !option.options ? sectionCurve(node.tpl, path) : null;
        found.push({ section: section.path, kind: section.path.split('.').map((part) => part.replace(/\d+$/, '')).join('.'), name: option.name, path,
          value, standard: standard(node, template, section, option), options: option.options,
          min: range?.min ?? option.min, max: range?.max ?? option.max, unit: option.unit ?? (range?.unit || undefined) });
      }
      walk(section.sections ?? [], spec?.sections);
    }
  };
  const sections = [...node.sections];
  if ((node.tpl === 'synth' || node.tpl === 'sampler') && sections.length && !sections.some((s) => s.kind === 'amp')) sections.push({ kind: 'amp', path: 'amp', params: [], sections: [] });
  const model = reverbModel(node);
  if (model && !sections.some((s) => s.kind === model)) sections.push({ kind: model, path: model, params: [], sections: [] });
  walk(sections, template.sections);
  return found;
}

const isLog = (r) => !r.options && r.max > 0 && (r.min ?? 0) >= 0 && (['ms', 's', 'Hz'].includes(r.unit) || (r.name === 'ratio' && r.max >= 10));
const unit = (r) => (r.unit !== r.name ? r.unit : '');   // the name of the option is a label, not a unit

// the places of an option are those of its knob on the card of the Studio
function made(node, r) {
  const now = r.value || r.standard;
  if (/\(|^=/.test(now)) return null;   // a curve or a control: left alone, as the flat ones
  const at = (text, extra) => ({ text, write: { block: node.id, name: r.path, value: text }, ...extra });
  if (r.options) {
    if (r.options.length < 2) return null;
    const onOff = r.options.length === 2 && r.options.includes('on') && r.options.includes('off'), words = onOff ? ['off', 'on'] : r.options;
    return { norm: Math.max(0, words.indexOf(now)) / (words.length - 1), text: now, at: (norm) => at(words[Math.floor(Math.max(0, Math.min(1, norm)) * (words.length - 1) + 0.5)]) };
  }
  const lo = r.min ?? 0, hi = r.max ?? 1, log = isLog(r);
  if (!log && !(r.min != null && r.max != null && hi - lo > 0 && hi - lo <= 20000)) return null;
  const nearest = (value) => { const v = Math.max(r.min ?? -Infinity, Math.min(r.max ?? Infinity, value)); return Number(v.toFixed(Math.abs(v) >= 100 ? 0 : 2)) || 0; };
  const place = (value) => {
    if (!log) return hi > lo ? Math.max(0, Math.min(1, (value - lo) / (hi - lo))) : 0;
    const v = Math.max(lo, Math.min(hi, value));
    // sample-math-ok: the place of a knob on its scale, never a sample
    return v <= 0 ? 0 : Math.max(0, Math.min(1, 1 + Math.log10(v / hi) / 5));
  };
  const valueAt = (p) => (!log ? lo + p * (hi - lo) : p <= 0 ? lo : Math.max(lo, Math.min(hi, hi * 10 ** (5 * (p - 1)))));
  const given = numberIn(now), start = Number.isFinite(given) ? nearest(given) : lo;
  return { norm: place(start), text: withUnit(start, unit(r)), at: (norm) => at(withUnit(nearest(valueAt(Math.max(0, Math.min(1, Number(norm) || 0)))), unit(r))) };
}

/** The options in the sections of a block that an encoder turns, as the parameters of blockParameters. */
export function sectionParameters(node, template) {
  if (!node?.sections?.length || node.tpl === 'drums' || node.tpl === 'drum-voice') return [];
  const list = rows(node, template);
  let chosen;
  if (INSTRUMENTS.has(node.tpl)) {
    chosen = KINDS.flatMap(([kind, options]) => [...new Set(list.filter((r) => r.kind === kind).map((r) => r.section))]
      .flatMap((section) => options.split(' ').flatMap((name) => list.filter((r) => r.section === section && r.name === name))));
  } else chosen = list.filter((r) => !r.options && r.name !== 'count');
  return chosen.flatMap((r) => {
    if (!r.value && !r.standard) return [];   // what it plays without the option is not one number
    const one = made(node, r);
    return one ? [{ key: `parameter\n${node.id}\n${r.path}`, title: node.title || node.id, name: r.path, ...one }] : [];
  });
}

const firstOf = (names, has) => names.split('|').find((name) => has.has(name)) ?? null;

/** The first encoders of a block with sections, from the names it has. */
export function firstOfSections(type, names) {
  const has = new Set(names);
  const order = type === 'peq' ? Array.from({ length: 8 }, (_, i) => [`band${i + 1}_gain|band${i + 1}.gain`, `band${i + 1}_hz|band${i + 1}.hz`]).flat()
    : (Object.hasOwn(ORDER, type) ? ORDER[type].split(' ') : []);
  return order.map((one) => firstOf(one, has)).filter(Boolean);
}

/** Where a flat option is in a block whose sections replace it: the name itself when the block reads that; null when nothing is in its place. */
export function homeOf(node, template, name) {
  if (!node?.sections?.length || !template || !isDead(node, name)) return name;
  const home = node.tpl === 'peq' ? name.replace('_', '.') : HOMES[`${node.tpl}.${name}`];
  return home ? firstOf(home, new Set(rows(node, template).map((r) => r.path))) : null;
}
