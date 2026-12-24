// The twin of src/Ample.Tracker/Playing/TrackerDependencies.cs: the same names, the same order of work, the same bits.
import { sampleCodingFit } from '../formats/sample-coding.mjs';
import { hashingOfSamples } from '../model/hashing.mjs';
import { TrackerPluginK } from '../model/plugin.mjs';
import { SampleEncoding } from '../model/sample.mjs';
import { BuiltIn, BuiltInKind } from './built-in.mjs';
import { trackerExternalSample, trackerPluginNeed } from './plugin-contract.mjs';
import { trackerSampleBytesOf } from '../text/options.mjs';
import { wavFileRead } from '../text/wav-file.mjs';

export function trackerDependenciesSamples(module) {
  let found = [];
  for (let i = 0; i < module.samples.length; i++) {
    let path = module.samples[i].externalPath ?? '';
    if (path.length > 0) found.push(trackerExternalSample(i + 1, path, trackerDependenciesSafeName(path)));
  }

  return found;
}

export function trackerDependenciesPlugins(module) {
  let found = [];
  for (const p of module.plugins) {
    if (p.id === 0 && p.magic === 0) continue;
    let kind = BuiltIn.kindOf(p);
    let format = p.magic === TrackerPluginK.Dmo ? 'dmo' : kind !== BuiltInKind.None
      ? 'builtin' : p.magic === TrackerPluginK.Vst2 ? 'vst2' : 'unknown';
    let plays = false;
    for (const i of module.instruments) plays = plays || i.plugin === p.slot;
    found.push(trackerPluginNeed(p.slot, format, trackerDependenciesLetters(p.magic), p.id, p.name, p.library, plays,
      trackerDependenciesUses(module, p.slot)));
  }

  return found;
}

export function trackerDependenciesWithSample(module, sample, bytes) {
  if (sample < 1 || sample > module.samples.length) throw new RangeError(`There is no sample ${sample}.`);
  let old = module.samples[sample - 1];
  let wav = wavFileRead(trackerSampleBytesOf(bytes).wav.slice());
  if (wav.error.length > 0) throw new RangeError(`The file cannot be used: ${wav.error}.`);
  let frames = Math.trunc(wav.data.length / wav.channels);
  if (old.frames > 0 && old.frames < frames) frames = old.frames;
  let data = wav.data.subarray(0, frames * wav.channels).slice();
  let made = ({ ...old, encoding: wav.wide ? SampleEncoding.Pcm16 : SampleEncoding.Pcm8, channels: wav.channels, frames, data,
    sha256: hashingOfSamples(data), missing: false, loop: trackerDependenciesInside(old.loop, frames),
    sustain: trackerDependenciesInside(old.sustain, frames) });
  let all = module.samples.with(sample - 1, made);
  return ({ ...module, samples: all });
}

export function trackerDependenciesInside(loop, frames) {
  if (loop === null) return null;
  let l = loop;
  return sampleCodingFit(l.start, l.end, frames, l.kind);
}

// The places that lead sound or notes to a slot: channels, instruments, the sum, and slots before it that are used themselves.
export function trackerDependenciesUses(module, slot) {
  let uses = 0;
  for (const c of module.channels) {
    if (c.plugin === slot) uses++;
  }

  for (const i of module.instruments) {
    if (i.plugin === slot) uses++;
  }

  for (const p of module.plugins) {
    if (p.slot === slot && (p.routing & 1) !== 0) uses++;
    if (p.output === slot && p.slot < slot && trackerDependenciesUses(module, p.slot) > 0) uses++;
  }

  return uses;
}

// The four letters of a number, the high byte first.
export function trackerDependenciesLetters(magic) {
  let text = [];
  for (let i = 0; i < 4; i++) {
    let letter = ((((magic >>> (24 - i * 8)) & 255) >>> 0) | 0);
    text.push(letter >= 32 && letter < 127 ? String.fromCharCode(letter) : '_');
  }

  return text.join('');
}

// Whether Windows takes a name for a device (CON, LPT1), also with an ending behind it.
export function trackerDependenciesIsDevice(name) {
  let dot = name.indexOf('.');
  let first = (dot < 0 ? name : name.slice(0, dot)).trim().toUpperCase();
  if (first === 'CON' || first === 'PRN' || first === 'AUX' || first === 'NUL') return true;
  return first.length === 4 && (first.startsWith('COM') || first.startsWith('LPT')) && first[3] >= '1' && first[3] <= '9';
}

// The last part of a path, with only what a file name can have on every system; it can never lead to another folder.
export function trackerDependenciesSafeName(path) {
  let from = 0;
  for (let i = 0; i < path.length; i++) {
    if (path[i] === '/' || path[i] === '\\' || path[i] === ':') from = i + 1;
  }

  let name = path.slice(from, from + (path.length - from)).trim();
  let safe = [];
  for (let i = 0; i < name.length && safe.length < 120; i++) {
    let c = name[i];
    safe.push(c < ' ' || c === '"' || c === '<' || c === '>' || c === '|' || c === '*' || c === '?' ? '_' : c);
  }

  let text = safe.join('');
  while (text.endsWith('.') || text.endsWith(' ')) text = text.slice(0, text.length - 1);
  if (text.length === 0 || text[0] === '.') return 'sample' + text;
  return trackerDependenciesIsDevice(text) ? 'sample-' + text : text;
}
