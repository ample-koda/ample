// The twin of src/Ample.Tracker/Editing/SampleEdits.cs: the same names, the same order of work, the same bits.
import { instrumentEditsAdd, instrumentEditsInCells, instrumentEditsSayUses, instrumentEditsSwapInCells, instrumentEditsSwapped } from './instrument-edits.mjs';
import { editRunIsLine, editRunParsed } from './run.mjs';
import { statementsIsAway } from './statements.mjs';
import { xmReaderRateOf } from '../formats/xm-reader.mjs';
import { logsLog2 } from '../foundations/logs.mjs';
import { numInt } from '../foundations/num.mjs';
import { OplPatches, oplPatch, oplPatchesWith } from '../foundations/opl-patch.mjs';
import { TrackerFormat, TrackerPlaceK, TrackerSeverity, trackerIssue } from '../model/enums.mjs';
import { ModelLimits } from '../model/limits.mjs';
import { LoopKind, SampleEncoding, TrackerSampleK, trackerLoop } from '../model/sample.mjs';
import { soundWriterSample } from '../text/sound-writer.mjs';
import { wavFileRead } from '../text/wav-file.mjs';

// Changes the samples of a module: their files, settings, loops and cue points.
export const SampleEdits = {
  // The most cue points of a sample.
  MostCues: 9,
  // The most parts of one cut.
  MostParts: 256,
  // How many frames on each side of a loop point are compared.
  Near: 16,
  // A plain tone: the bytes of an FM sound that starts from nothing.
  PlainTone: Uint8Array.of(0x21, 0x21, 0x1F, 0x00, 0xF2, 0xF2, 0x25, 0x25, 0x00, 0x00, 0x00, 0x00),
  // The fields that a person can set.
  Fields: ['name', 'file-name', 'rate', 'transpose', 'finetune', 'volume', 'global', 'pan', 'vibrato', 'stored'],
};

export function sampleEditsIsNothing(s) { return soundWriterSample(1, s, s.textPath,
  false) === 'sample 1 empty' && !statementsIsAway(s); }

// Puts a sample at a free number, or behind the last; its number, or 0 and refused.
export function sampleEditsPut(state, s, at) {
  let count = state.now.samples.length, number = at ?? (count + 1);
  if (number < 1 || number > ModelLimits.Samples) {
    state.over(`Samples have the numbers 1 to ${ModelLimits.Samples}.`);
    return 0;
  }

  if (number <= count && !sampleEditsIsNothing(state.now.samples[number - 1])) {
    state.bad(`Sample ${number} is there already.`);
    return 0;
  }

  let all = [...state.now.samples];
  while (all.length < number) all.push(TrackerSampleK.Empty);
  all[number - 1] = s;
  state.now = ({ ...state.now, samples: [...all] });
  return number;
}

// Adds a sample file of the project.
export function sampleEditsAdd(state, path, name, at) {
  if (!editRunIsLine(state, 'A name', name)) return;
  let s = state.take(path, name);
  if (s !== null) sampleEditsPut(state, sampleEditsTuned(state.format, s, s.c5Rate), at);
}

// A sample whose middle C plays at a rate. The programs with a transpose and a finetune of their own play by those, not by the rate.
export function sampleEditsTuned(format, s, rate) {
  if (format !== TrackerFormat.Xm) return ({ ...s, c5Rate: rate });
  let steps = (Math.floor(logsLog2(rate / 8363.0) * 1536 + 0.5) | 0), transpose = (Math.floor((steps + 64) / 128.0) | 0);
  transpose = Math.min(127, Math.max(-128, transpose));
  return ({ ...s, c5Rate: rate, relativeNote: (transpose << 24 >> 24), finetune: (Math.min(127, Math.max(-128,
    steps - transpose * 128)) << 24 >> 24) });
}

export function sampleEditsCut(loop, frames) { return loop === null || loop.start >= frames ? null : ({ ...loop, end: Math.min(loop.end,
  frames) }); }

export function sampleEditsCutCues(s, frames) {
  let cues = [];
  for (const cue of s.cues) cues.push(Math.min(cue, frames));
  return Int32Array.from([...cues]);
}

// Puts another file behind a sample and keeps its settings; loops and cue points are cut to the new length.
export function sampleEditsReplace(state, sample, path) {
  if (state.sample(sample) === null || !state.load(sample, true)) return;
  let old = state.now.samples[sample - 1];
  let file = state.take(path, old.name);
  if (file === null) return;
  let made = ({ ...file, fileName: old.fileName, volume: old.volume, globalVolume: old.globalVolume, pan: old.pan, vibrato: old.vibrato,
    source: old.source, cues: [...sampleEditsCutCues(old, file.frames)] });
  if (old.frames > 0 || old.loop !== null || old.sustain !== null) {
    made = ({ ...made, c5Rate: old.c5Rate, relativeNote: old.relativeNote, finetune: old.finetune, loop: sampleEditsCut(old.loop,
      file.frames), sustain: sampleEditsCut(old.sustain, file.frames) });
    if (sampleEditsShorter(old.loop, made.loop) || sampleEditsShorter(old.sustain, made.sustain)) {
      state.issues.push(trackerIssue('AMP7094', TrackerSeverity.Warning,
        `${path} has ${file.frames} frames: the loop of sample ${sample} is cut to them.`, TrackerPlaceK.None));
    }
  } else {
    made = sampleEditsTuned(state.format, made, file.c5Rate);
  }

  state.setSample(sample, sampleEditsBare(state, made));
}

export function sampleEditsShorter(old, made) { return old !== null && (made === null || made.end !== old.end); }

// A sample without a loop, whose file has one: the text cannot say that there is none, so the sound goes to a file of its own.
export function sampleEditsBare(state, s) {
  if (s.loop !== null || s.sustain !== null || s.textPath.length === 0) return s;
  let file = state.file(s.textPath);
  if (file === null) return s;
  let wav = wavFileRead(file.wav.slice());
  return wav.loop === null && wav.sustain === null ? s : state.write(s, s.textPath);
}

export function sampleEditsPlays(i, sample) {
  for (let k = 0; k < i.map.length; k++) {
    if (i.map[k].sample === sample) return true;
  }

  return false;
}

// Empties a sample number.
export function sampleEditsDelete(state, sample) {
  if (state.sample(sample) === null) return;
  let uses = 0;
  for (const i of state.now.instruments) uses += sampleEditsPlays(i, sample) ? 1 : 0;
  if (uses > 0) {
    state.stillUsed(`${uses} ${(uses === 1 ? 'instrument plays' : 'instruments play')} sample ${sample}, which is empty now.`);
  }
  if (!instrumentEditsInCells(state.now)) instrumentEditsSayUses(state, 'sample', sample);
  state.setSample(sample, TrackerSampleK.Empty);
}

// Adds a copy behind the last; both play the same file.
export function sampleEditsDuplicate(state, sample) {
  if (state.sample(sample) === null || !state.load(sample)) return;
  sampleEditsPut(state, state.now.samples[sample - 1], null);
}

// Swaps two sample numbers, in the maps of the instruments and, where cells name samples, in the cells.
export function sampleEditsMove(state, sample, to) {
  let a = state.sample(sample), b = state.sample(to);
  if (a === null || b === null || sample === to) return;
  state.move('sample', instrumentEditsSwapped(state.now.samples.length, sample, to));
  state.setSample(sample, b);
  state.setSample(to, a);
  for (let n = 1; n <= state.now.instruments.length; n++) {
    let i = state.now.instruments[n - 1];
    if (!sampleEditsPlays(i, sample) && !sampleEditsPlays(i, to)) continue;
    let map = [...i.map];
    for (let k = 0; k < map.length; k++) {
      if (map[k].sample === sample) map[k] = ({ ...map[k], sample: (to & 65535) });
      else if (map[k].sample === to) map[k] = ({ ...map[k], sample: (sample & 65535) });
    }

    state.setInstrument(n, ({ ...i, map: [...map] }));
  }

  if (!instrumentEditsInCells(state.now)) instrumentEditsSwapInCells(state, sample, to);
}

// The rate that stands in the file of a sample.
export function sampleEditsFileRate(state, s) {
  let file = s.textPath.length === 0 ? null : state.file(s.textPath);
  if (file === null) return 8363;
  let wav = wavFileRead(file.wav.slice());
  return wav.error.length > 0 ? 8363 : Math.max(1, wav.rate);
}

// Sets one field with the words of the text; an empty value puts the default back.
export function sampleEditsSet(state, sample, field, value) {
  if (state.sample(sample) === null || state.choice('The field', field, SampleEdits.Fields) < 0) return;
  if ((field === 'name' || field === 'file-name') && !editRunIsLine(state, 'A name', value)) return;
  if (!state.load(sample)) return;
  let s = state.now.samples[sample - 1];
  if (field === 'name' || field === 'file-name') {
    state.setSample(sample, field === 'name' ? ({ ...s, name: value }) : ({ ...s, fileName: value }));
    return;
  }

  let word = value.trim();
  let r = editRunParsed(state, 'sample', word.length === 0 ? 'sample 1' : `sample 1 ${field} ${word}`);
  if (r === null) return;
  let said = r.sample.sample;
  let made = (field === 'rate' ? sampleEditsTuned(state.format, s, word.length === 0 ? sampleEditsFileRate(state,
    s) : said.c5Rate) : field === 'transpose' ? ({ ...s, relativeNote: said.relativeNote }) : field === 'finetune' ? ({ ...s,
    finetune: said.finetune }) : field === 'volume' ? ({ ...s, volume: said.volume }) : field === 'global' ? ({ ...s,
    globalVolume: said.globalVolume }) : field === 'pan' ? ({ ...s, pan: said.pan }) : field === 'vibrato' ? ({ ...s,
    vibrato: said.vibrato }) : ({ ...s, source: said.source }));
  if (state.format === TrackerFormat.Xm && (field === 'transpose' || field === 'finetune')) made = ({ ...made,
    c5Rate: xmReaderRateOf(made.relativeNote, made.finetune) });
  state.setSample(sample, made);
}

// The sound of a sample that has one in frames; null and refused for an empty one and for FM.
export function sampleEditsSound(state, sample) {
  if (state.sample(sample) === null || !state.load(sample)) return null;
  let s = state.now.samples[sample - 1];
  if (s.opl !== null) state.bad(`Sample ${sample} is an FM sound: it has no frames.`);
  else if (s.frames === 0) state.bad(`Sample ${sample} has no sound.`);
  return state.refused ? null : s;
}

// Sets the loop or the sustain loop; an end of 0 takes it away.
export function sampleEditsSetLoop(state, sample, start, end, pingPong, sustain, firstWhole) {
  let s = sampleEditsSound(state, sample);
  if (s === null) return;
  if (end === 0) {
    state.setSample(sample, sampleEditsBare(state, sustain ? ({ ...s, sustain: null }) : ({ ...s, loop: null })));
    return;
  }

  if (!state.within('The start of a loop', start, 0, s.frames - 1) || !state.within('The end of a loop', end, start + 1,
    s.frames)) return;
  let loop = trackerLoop(start, end, pingPong ? LoopKind.PingPong : LoopKind.Forward, firstWhole);
  state.setSample(sample, sustain ? ({ ...s, sustain: loop }) : ({ ...s, loop }));
}

// Both sides of a sound together, a value for each frame.
export function sampleEditsTogether(s) {
  let data = s.data;
  let sum = new Int32Array(s.frames);
  for (let i = 0; i < sum.length; i++) sum[i] = s.channels === 2 ? data[i * 2] + data[i * 2 + 1] : data[i];
  return sum;
}

// The frame where the sound comes up through zero, nearest to a frame; -1 when there is none that near.
export function sampleEditsRising(sound, at, within) {
  for (let d = 0; d <= within; d++) {
    for (let side = -1; side <= 1; side += 2) {
      let i = at + d * side;
      if (i === 0 || (i > 0 && i < sound.length && sound[i - 1] < 0 && sound[i] >= 0)) return i;
    }
  }

  return -1;
}

// The frame where the sound stands stillest, nearest to a frame first: a ping-pong loop turns there without a corner.
export function sampleEditsStillest(sound, at, within, low, high) {
  let best = at, least = 2147483647;
  for (let d = 0; d <= within; d++) {
    for (let side = -1; side <= 1; side += 2) {
      let i = at + d * side;
      if (i < low || i > high || i < 1 || i >= sound.length) continue;
      let step = Math.abs(sound[i] - sound[i - 1]);
      if (step >= least) continue;
      least = step;
      best = i;
    }
  }

  return best;
}

// How much the sound round one frame differs from that round another: the sum of the squares over the frames that both have.
// Stops when it is more than another pair of frames had.
export function sampleEditsDiffers(sound, start, end, most) {
  let sum = 0;
  for (let k = -SampleEdits.Near; k < SampleEdits.Near; k++) {
    if (start + k < 0 || end + k >= sound.length) continue;
    let d = sound[start + k] - sound[end + k];
    sum += d * d;
    if (sum > most) return sum;
  }

  return sum;
}

export function sampleEditsCompared(length, start, end) { return SampleEdits.Near + Math.min(SampleEdits.Near, start) - Math.max(0,
  end + SampleEdits.Near - length); }

// Moves both ends of a loop to a better place near them.
export function sampleEditsFindLoop(state, sample, within, method, sustain) {
  let s = sampleEditsSound(state, sample);
  if (s === null || state.choice('The method', method, ['match', 'zero']) < 0 || !state.within('The number of frames to look in',
    within, 1, 2048)) return;
  let old = sustain ? s.sustain : s.loop;
  if (old === null) {
    state.notThere(`${(sustain ? 'sustain loop' : 'loop')} in sample ${sample}`);
    return;
  }

  let loop = old;
  let sound = sampleEditsTogether(s);
  let half = Math.max(1, Math.trunc((loop.end - loop.start) / 2));
  if (method === 'zero') {
    let start = sampleEditsRising(sound, loop.start, within), end = sampleEditsRising(sound, loop.end, within);
    if (start < 0 || end < 0 || end - start < half) {
      state.bad(`There is no crossing of zero within ${within} frames of both ends of the loop.`);
      return;
    }

    loop = ({ ...loop, start, end });
  } else if (loop.kind === LoopKind.PingPong) {
    let start = sampleEditsStillest(sound, loop.start, within, 0, loop.end - half), end = sampleEditsStillest(sound, loop.end, within,
      start + half, s.frames);
    loop = ({ ...loop, start, end });
  } else {
    loop = sampleEditsBestMatch(sound, loop, within, half);
  }

  state.setSample(sample, sustain ? ({ ...s, sustain: loop }) : ({ ...s, loop }));
}

// The two frames near the ends of a loop round which the sound is most alike; the least moved of equals.
export function sampleEditsBestMatch(sound, loop, within, half) {
  let bestStart = loop.start, bestEnd = loop.end, bestCount = Math.max(1, sampleEditsCompared(sound.length, bestStart, bestEnd)),
    bestMoved = 0;
  let best = sampleEditsDiffers(sound, bestStart, bestEnd, Number.MAX_VALUE);
  for (let start = Math.max(0, loop.start - within); start <= loop.start + within; start++) {
    for (let end = Math.max(start + half, loop.end - within); end <= Math.min(sound.length, loop.end + within); end++) {
      let count = sampleEditsCompared(sound.length, start, end), moved = Math.abs(start - loop.start) + Math.abs(end - loop.end);
      if (count < SampleEdits.Near) continue;
      let most = best * count / bestCount, now = sampleEditsDiffers(sound, start, end, most);
      if (now > most || (now === most && moved >= bestMoved)) continue;
      best = now;
      bestCount = count;
      bestMoved = moved;
      bestStart = start;
      bestEnd = end;
    }
  }

  return ({ ...loop, start: bestStart, end: bestEnd });
}

// Sets the cue points; none puts the default back.
export function sampleEditsSetCues(state, sample, cues) {
  let s = sampleEditsSound(state, sample);
  if (s === null) return;
  if (cues.length > SampleEdits.MostCues) {
    state.over(`A sample has at most ${SampleEdits.MostCues} cue points.`);
    return;
  }

  for (const cue of cues) {
    if (!state.within('A cue point', cue, 0, s.frames)) return;
  }

  state.setSample(sample, ({ ...s, cues: [...cues] }));
}

// Where a sample is cut, without its start and end; null and refused when that cannot be.
export function sampleEditsCuts(state, s, at, parts) {
  let cuts = [];
  if (at.length > 0) {
    for (const frame of at) {
      if (!state.within('A frame to cut at', frame, 1, s.frames - 1)) return null;
      if (!cuts.includes(frame)) cuts.push(frame);
    }

    cuts.sort((a, b) => a - b);
  } else if (state.within('The number of parts', parts, 2, Math.min(SampleEdits.MostParts, s.frames))) {
    for (let i = 1; i < parts; i++) cuts.push(Math.trunc(s.frames * i / parts));
  }

  if (cuts.length >= SampleEdits.MostParts) state.over(`One cut makes at most ${SampleEdits.MostParts} parts.`);
  return state.refused ? null : cuts;
}

// Cuts a sample at frames, or in equal parts, into samples, instruments or cue points. The sample itself stays.
export function sampleEditsSlice(state, sample, at, parts, to) {
  let s = sampleEditsSound(state, sample);
  if (s === null || state.choice('What it becomes', to, ['samples', 'instruments', 'cues']) < 0) return;
  let cuts = sampleEditsCuts(state, s, at, parts);
  if (cuts === null) return;
  if (to === 'cues') {
    sampleEditsSetCues(state, sample, [...cuts]);
    return;
  }

  if (to === 'instruments' && !instrumentEditsInCells(state.now)) {
    state.bad('The cells of this module name samples: make it a module with instruments first.');
    return;
  }

  cuts.push(s.frames);
  let from = 0, number = 0;
  for (const end of cuts) {
    number++;
    let part = ({ ...s, name: s.name.length > 0 ? `${s.name} ${number}` : '', data: s.data.subarray(from * s.channels,
      from * s.channels + (end - from) * s.channels), frames: end - from, loop: null, sustain: null, cues: [] });
    from = end;
    let made = sampleEditsPut(state, state.write(part, s.textPath), null);
    if (made > 0 && to === 'instruments') instrumentEditsAdd(state, part.name, made, null);
    if (state.refused) return;
  }
}

// Sets the bytes or one named value of an FM sound; an empty number becomes one.
export function sampleEditsSetOpl(state, sample, field, value) {
  let count = state.now.samples.length;
  if (sample === count + 1 && count < ModelLimits.Samples) sampleEditsPut(state, TrackerSampleK.Empty, null);
  if (state.sample(sample) === null) return;
  let s = state.now.samples[sample - 1];
  if (s.opl === null && !sampleEditsIsNothing(s)) {
    state.bad(`Sample ${sample} has a sound of frames: an FM sound needs a number of its own.`);
    return;
  }

  let patch = s.opl === null ? oplPatch([...SampleEdits.PlainTone]) : s.opl;
  if (field === 'bytes') {
    let r = editRunParsed(state, 'sample', `sample 1 opl ${value.trim()}`);
    if (r === null) return;
    if (r.sample.sample.opl === null) {
      state.bad('An FM sound is 12 bytes of two hex digits, or 24 for four operators.');
      return;
    }

    patch = r.sample.sample.opl;
  } else {
    let most = -1;
    for (const f of OplPatches.Fields) {
      if (f.name === field) most = f.max;
    }

    if (most < 0) {
      state.bad(`"${field}" is no value of an FM sound.`);
      return;
    }

    if (!state.within(field, numInt(value.trim(), -1), 0, most)) return;
    patch = oplPatchesWith(patch, field, numInt(value.trim(), 0));
  }

  state.setSample(sample, ({ ...s, encoding: SampleEncoding.Opl, opl: patch }));
}
