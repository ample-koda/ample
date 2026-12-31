import { blend, curveOf, fadeWeights, loopFade, loopPart, loopWeights, placeLoop, samplesOf, secondsOf as seconds, splitSeam } from './loop-place.mjs';
import { roundEven } from './fixed-math.mjs';
import { mathIsExact } from './ample-steps.mjs';
import { readsOldStart } from './file-start.mjs';
import { withLoopEnds } from './sound-file.mjs';

/** The shift of `offset` in samples (twin of ImportAudio.TakeOf): seconds ("1.5", "1.5s") or beats ("2 beats"), quotes and all; not a number gives 0. */
export function signedOffset(text, samplesPerBar, sampleRate, beatsPerBar = 4) {
  const shift = String(text ?? '').trim().replace(/^"+|"+$/g, '');
  const number = /^[\d.+-]*/.exec(shift)[0];
  if (!/^[+-]?(\d+\.?\d*|\.\d+)$/.test(number)) return 0;
  const amount = Number(number);
  return /beats?$/i.test(shift) ? roundEven(amount * samplesPerBar / beatsPerBar) : roundEven(amount * sampleRate);
}

/**
 * Places decoded project audio on the song timeline the way ImportAudioRenderer does: crop, offset, and a loop with the crossfade, its curve and the intro and outro of loop_start and loop_end (issue 79).
 * `places` (clip-places.mjs, `placements restart`): the file begins again at each, counted from `partAt`. @ample:placements
 * Two places that overlap: the first goes over into the second for as long as both play, with `crossfade_curve`. @ample:clip-crossfade
 * `audio.deep`: the build plays this file at full depth, where ample 3 counted the offset the other way (file-start.mjs; not for a file at
 * another rate, `audio.moved`); `firstAt` is the bar of the earliest placement, `partAt` that of the first
 * written one. @ample:file-start
 * Returns the whole sound as `audio` and `seam`, a 1 at every sample that was blended (the seam of the loop); `importedPort` turns that into the ports of the block.
 */
export function placeImportedPorts(audio, params, samplesPerBar, totalBars, range, partAt, sampleRate, beatsPerBar = 4, onClock = null, places = null, firstAt = partAt) {
  if (!audio.channels.length || audio.channels.some((channel) => channel.length !== audio.channels[0].length)) throw new Error('The imported audio channels are not aligned.');
  const firstBar = range?.firstBar || 1, bars = range?.bars || totalBars;
  // on the clock of a song with later tempos (ImportAudio.cs: length of the span, the block starts at BarStart): samplesPerBar and beatsPerBar are the first bar's,
  // for the beats of offset and crossfade
  const length = Math.max(0, onClock ? onClock.frames : samplesPerBar * bars), inputLength = audio.channels[0].length;
  const from = Math.min(inputLength, roundEven((seconds(params.start) || 0) * sampleRate));
  const requestedEnd = seconds(params.end), to = requestedEnd && requestedEnd > 0 ? Math.min(inputLength, roundEven(requestedEnd * sampleRate)) : inputLength;
  const keptLength = Math.max(from, to) - from;
  const loop = params.loop === 'on';
  const crossfade = loop ? Math.min(samplesOf(params.crossfade, sampleRate, samplesPerBar, beatsPerBar) ?? 0, 10 * sampleRate) : 0;
  // loop_start and loop_end (seconds in the file): what lies before repeats never (an intro), what lies after plays once at the end of the block
  const loopStart = seconds(params.loop_start), loopEnd = seconds(params.loop_end);
  const loopFrom = loopStart === null ? 0 : Math.min(keptLength, Math.max(0, roundEven(loopStart * sampleRate) - from));
  const rawTo = loopEnd && loopEnd > 0 ? Math.min(keptLength, Math.max(0, roundEven(loopEnd * sampleRate) - from)) : -1;
  const loopTo = rawTo > loopFrom ? rawTo : -1;
  // a file at another rate: near an end of the loop the filter hears what is played there (sound-file.mjs); @ample:file-read
  const body = loop && audio.file && keptLength > 0 ? loopPart(keptLength, crossfade, loopFrom, loopTo) : null;
  const read = body ? withLoopEnds(audio.file, audio.channels, { from: from + body.from, to: from + body.to, fade: body.fade }) : audio.channels;
  const source = read.map((channel) => channel.subarray(from, from + keptLength));
  const written = signedOffset(params.offset, samplesPerBar, sampleRate, beatsPerBar);
  const old = Boolean(audio.deep) && !audio.moved && readsOldStart(params) && !loop && !crossfade, shift = old ? -written : written;
  // the frame of the block where this sound begins, and the frames from there to the first written placement
  const begun = onClock ? -onClock.startFrames : (firstBar - firstAt) * samplesPerBar, begin = onClock ? 0 : (partAt - firstAt) * samplesPerBar;
  const offset = begun + (old ? begin : -begin) - shift;
  const seam = new Uint8Array(length), curve = curveOf(params.crossfade_curve), exact = mathIsExact(params);
  const weights = loop ? loopWeights(curve, loopFade(keptLength, crossfade, loopFrom, loopTo), exact) : null;   // once for every placement and channel
  const placed = (channel, how) => placeLoop(channel, { loop, crossfade, curve, loopFrom, loopTo, exact, weights, ...how });
  if (places && !onClock) {
    // one placement of its own length each time (the outro of a loop ends each of them), and silence between them. Only the samples of the range are made, and only what is left of the
    // places before it is cleared: a song with hundreds of short clips costs what it plays, not the length of the song for each of them
    const channels = source.map((channel, index) => {
      const out = new Float32Array(length);
      let heard = 0;   // the frame after the last one that a place wrote
      places.forEach((place, k) => {
        const at = (partAt + place.offset - firstBar) * samplesPerBar, frames = place.bars * samplesPerBar, first = Math.max(0, -at), end = Math.min(frames, length - at);
        const before = places[k - 1], next = places[k + 1];
        if (before) {   // what is left of the place before it is not heard any more
          const cut = Math.min(length, Math.max(0, at));
          if (heard > cut) {
            out.fill(0, cut, heard);
            if (index === 0) seam.fill(0, cut, heard);
          }

          heard = Math.min(heard, cut);
        }

        if (end <= first) return;
        const joins = index === 0 ? new Uint8Array(end - first) : null, one = placed(channel, { offset: -shift, length: frames, first, last: end, seam: joins });
        const shared = before ? Math.max(0, Math.min(before.offset + before.bars, place.offset + place.bars, next ? next.offset : Infinity) - place.offset) * samplesPerBar : 0;
        const over = Math.min(shared, end);
        if (over > first) {
          // the place before it goes on as it sounds by itself, not as it was mixed with the one before that
          const lead = (place.offset - before.offset) * samplesPerBar;
          const old = placed(channel, { offset: -shift, length: before.bars * samplesPerBar, first: lead + first, last: lead + over });
          for (let i = first; i < over; i++) {
            const w = fadeWeights(curve, (i + 0.5) / shared, exact), j = i - first;
            one[j] = audio.deep && !loop && !crossfade ? old[j] * w.out + one[j] * w.in : blend(old[j], one[j], w);
            if (joins) joins[j] = 0;
          }
        }

        out.set(one, at + first);
        if (joins) seam.set(joins, at + first);
        heard = at + end;
      });
      return out;
    });
    return { audio: { sampleRate, channels }, seam };
  }

  const channels = source.map((channel, index) => placed(channel, { offset, length, seam: index === 0 ? seam : null }));
  if (old && begun < 0) for (const channel of channels) channel.fill(0, 0, Math.min(length, -begun));   // before the block there is no sound, however much of the file is cut off
  return { audio: { sampleRate, channels }, seam };
}

/** Places decoded project audio on the song timeline: the whole sound (the `audio` port of the block). */
export const placeImportedAudio = (...args) => placeImportedPorts(...args).audio;

/** One output of an import-audio block from what `placeImportedPorts` made: `audio` (the whole loop), `body` (the loop with its seam silent) or `region` (only the seam, silent elsewhere). */
export function importedPort(placed, port) {
  if (port === 'body' || port === 'region') return { sampleRate: placed.audio.sampleRate, channels: splitSeam(placed.audio.channels, placed.seam)[port] };
  return placed.audio;
}
