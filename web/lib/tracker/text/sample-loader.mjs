// The twin of src/Ample.Tracker/Text/SampleLoader.cs: the same names, the same order of work, the same bits.
import { sampleCodingFit } from '../formats/sample-coding.mjs';
import { TrackerSeverity, trackerIssue } from '../model/enums.mjs';
import { hashingOfSamples } from '../model/hashing.mjs';
import { SampleEncoding } from '../model/sample.mjs';
import { wavFileRead } from './wav-file.mjs';
import { WordCursor } from './word-cursor.mjs';

// Gives a sample of a text its sound.

// Asks for the file once; what it says is kept with the sample.
export function sampleLoaderLoad(text, t, samples) {
  if (t.loaded !== null) return t.loaded;
  t.loaded = t.path.length === 0 ? t.sample : sampleLoaderSound(text, t, samples);
  return t.loaded;
}

export function sampleLoaderPut(text, t, code, severity, message, fix = null) { t.issues.push(trackerIssue(code, severity, message,
  WordCursor.placeOf(text, t.at.start, t.at.end), fix)); }

export function sampleLoaderSound(text, t, samples) {
  let s = ({ ...t.sample, textPath: t.path });
  let file = samples(t.path);
  if (file === null) {
    sampleLoaderPut(text, t, 'AMP7021', TrackerSeverity.Error, `The sample file ${t.path} is not there.`,
      'put the file back, or choose another one');
    return ({ ...s, missing: true });
  }

  // The caller knows that it is not there and goes on without it.
  if (file.wav.length === 0) return ({ ...s, missing: true });
  let wav = wavFileRead(file.wav.slice());
  if (wav.error.length > 0) {
    sampleLoaderPut(text, t, 'AMP7024', TrackerSeverity.Error, `${t.path} cannot be used: ${wav.error}.`);
    return ({ ...s, missing: true });
  }

  if (wav.rounded) {
    sampleLoaderPut(text, t, 'AMP7022', TrackerSeverity.Info, `${t.path} has more than 16 bits; it is rounded to 16.`);
  }
  let wide = t.bits === 0 ? wav.wide : t.bits === 16;
  let data = wav.data;
  if (wide !== wav.wide) {
    data = new Int16Array(wav.data.length);
    for (let i = 0; i < data.length; i++) data[i] = ((wide ? wav.data[i] * 256 : wav.data[i] >> 8) << 16 >> 16);
  }

  let frames = Math.trunc(data.length / wav.channels);
  let hash = hashingOfSamples(data);
  if (t.hash.length > 0 && t.hash !== hash) {
    sampleLoaderPut(text, t, 'AMP7025', TrackerSeverity.Error,
      `${t.path} is not the sound that this text was made with: its fingerprint is ${hash}.`, 'remove the sha256 to take the new sound');
  }

  s = ({ ...s, missing: false, encoding: wide ? SampleEncoding.Pcm16 : SampleEncoding.Pcm8, channels: wav.channels, frames, data,
    sha256: hash, c5Rate: t.hasRate ? s.c5Rate : Math.max(1, wav.rate) });
  if (!t.hasLoop && (wav.loop !== null || wav.sustain !== null)) {
    sampleLoaderPut(text, t, 'AMP7023', TrackerSeverity.Info, `${t.path} has a loop of its own, and the text names none: it is used.`);
    return ({ ...s, loop: wav.loop, sustain: wav.sustain });
  }

  if (sampleLoaderOutside(s.loop, frames) || sampleLoaderOutside(s.sustain, frames)) {
    sampleLoaderPut(text, t, 'AMP7003', TrackerSeverity.Error,
      `A loop of this sample goes on behind its end: ${t.path} has ${frames} frames.`);
    return ({ ...s, loop: sampleLoaderFit(s.loop, frames), sustain: sampleLoaderFit(s.sustain, frames) });
  }

  return s;
}

export function sampleLoaderOutside(loop, frames) { return loop !== null && (loop.end > frames || loop.start >= loop.end); }

export function sampleLoaderFit(loop, frames) { return loop === null ? null : sampleCodingFit(loop.start, loop.end, frames, loop.kind); }
