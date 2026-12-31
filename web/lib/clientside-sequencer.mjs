import { isHeard, parseLanes, parseSeq, rowsOf, sourceBar } from './seq-model.mjs';
import { placedBar } from './clip-places.mjs';
import { sequencerSwing, swungNote } from './sequencer-swing.mjs';
import { pause } from './yield-slice.mjs';
import { gainCurvePlan } from './gain-curve.mjs';
import { floatAll } from './float-all.mjs';
import { hundredths } from './drum-kit-play.mjs';
import { gainFromCentiDb, phaseIncrement } from './fixed-math.mjs';
import { bendNotes } from './pitch-bend.mjs';
import { saysOldReading } from './sound-words.mjs';

const MAX_NOTES = 20000;
const MAX_FRAMES = 16 * 1024 * 1024;
/** Sequencer.PlayTone's timing: the first frame of a note from bar firstBar and its held length (at least 10 ms); the release (50 ms) follows. */
const toneFrames = (note, firstBar, samplesPerBar, rate, barMicro) => ({
  start: (note.bar - firstBar) * samplesPerBar + Math.trunc(note.beatMicro * samplesPerBar / barMicro),
  length: Math.max(Math.trunc(rate / 100), Math.trunc(note.lengthMicro * samplesPerBar / barMicro)),
});
/** The micro-beats of a bar of `quarters` quarters (sequencerBarBeats): there is no default, a caller that forgets the bar must not play four quarters. */
function barMicroOf(quarters) {
  if (!(quarters > 0 && quarters <= 32)) throw new Error('The sequencer needs the quarters of a bar (sequencerBarBeats).');
  return Math.round(quarters * 1_000_000);
}
/**
 * The same on the clock of a song with later tempos or meters (SeqClock.Note): the bar of a note is the bar of the song it plays in, a note past the line of a shorter bar is
 * not played (null), and the end of a note is the frame of its end place, held to the end of the block. `clock` runs from the first bar of the block.
 */
function toneOnClock(note, firstBar, rate, clock, frames) {
  const bar = note.bar - firstBar + 1;
  if (note.beatMicro >= Math.round(clock.beatsInBar(bar) * 1_000_000)) return null;
  const start = clock.frameOf(bar, note.beatMicro);
  return { start, length: Math.max(Math.trunc(rate / 100), Math.min(frames, clock.frameOf(bar, note.beatMicro + note.lengthMicro)) - start) };
}
const toneRelease = (rate) => Math.max(1, Math.trunc(rate * 50 / 1000));

/**
 * The first bar to plan for a range from firstBar: back as far as the longest note of the patterns, with its release, can still sound at the range start
 * (a note is timed as renderSequenceChannels plays it; quarters: sequencerBarBeats). The range render starts there and cuts the range out (#1813).
 */
export function sequencePlanFirst(text, firstBar, samplesPerBar, rate, quarters, swing = '') {
  // a swung note ends later, at most 60 % of a sixteenth
  const barMicro = barMicroOf(quarters), late = swing || /\sswing=/.test(text) ? 150_000 : 0;
  const parsed = parseSeq(text);
  if (parsed.error) return firstBar;
  let reach = 0;
  for (const pattern of parsed.seq.patterns) {
    for (const row of Object.values(rowsOf(parsed.seq, pattern))) {
      for (const token of String(row).trim().split(/\s+/)) {
        const match = /^\d+:(\d+(?:\.\d{1,6})?):(\d+(?:\.\d{1,6})?):/.exec(token);
        if (!match) continue;
        const { start, length } = toneFrames({ bar: 1, beatMicro: micro(match[1]) + late, lengthMicro: micro(match[2]) }, 1, samplesPerBar, rate, barMicro);
        reach = Math.max(reach, Math.floor((start + length + toneRelease(rate)) / samplesPerBar));
      }
    }
  }
  return Math.max(1, firstBar - reach);
}

/** places: the placements of a block that begins again at each (clip-places.mjs), or null; swing: the swing of the block as written (sequencer-swing.mjs). */
export function sequencePreviewPlan(text, laneText, firstBar, bars, quarters, places = null, swing = '', silent = null) {
  const barMicro = barMicroOf(quarters);
  const parsed = parseSeq(text);
  if (parsed.error || !parsed.seq.channels.length || !parsed.seq.clips.length) return null;
  const { seq } = parsed;
  if (seq.channels.some((channel) => !['notes', 'bass', 'piano'].includes(channel.type) || channel.settings.set?.includes('/') || channel.settings.sample || channel.settings.file)) return null;
  const lanes = parseLanes(laneText, seq.channels);
  const rows = new Map(seq.patterns.map((pattern) => [pattern.name, rowsOf(seq, pattern)]));
  const channels = [];
  for (const channel of seq.channels) {
    if (!isHeard(seq, channel)) continue;
    if (channel.settings.ppq !== undefined) return null;   // rows in ticks of an imported MIDI file: built by the server
    const shift = Number(channel.settings.shift ?? (channel.type === 'bass' ? '-12' : '0'));
    const pan = Number(channel.settings.pan ?? '0');
    const volume = Number.parseFloat(String(channel.settings.vol ?? '0').replace(/dB/gi, ''));
    if (!Number.isInteger(shift) || !Number.isFinite(pan) || !Number.isFinite(volume)) return null;
    const amount = sequencerSwing(swing, channel.settings.swing);
    if (amount === null) return null;   // the build says what is wrong with it
    const notes = [];
    for (let bar = firstBar; bar < firstBar + bars; bar++) {
      if (silent?.(bar)) continue;   // silent: the bars without a clip of the block (gapBars)
      const begun = placedBar(places, bar), songBar = begun && sourceBar(seq, begun);
      for (const clip of seq.clips) {
        if (songBar < clip.at || songBar >= clip.at + clip.bars) continue;
        const pattern = seq.patterns.find((item) => item.name === clip.pattern);
        if (!pattern) return null;
        const patternBar = (songBar - clip.at) % pattern.bars;
        const row = rows.get(pattern.name)?.[channel.name] || '';
        for (const token of row.trim().split(/\s+/).filter(Boolean)) {
          // a note may carry a bend (;bend=cents): the channel is bent after its notes play (PitchBend.Notes); any other mark is built by the server
          const match = /^(\d+):(\d+(?:\.\d{1,6})?):(\d+(?:\.\d{1,6})?):(\d+):(\d+)(?:;bend=([+-]?\d{1,6}))?$/.exec(token);
          if (!match) return null;
          const [, noteBar, beat, beats, pitch, velocity, bend] = match;
          if (Number(noteBar) !== patternBar + 1) continue;
          const swung = swungNote(micro(beat), micro(beats), amount, barMicro);
          notes.push({
            bar, beat: swung.at / 1e6, beats: Number(beats), pitch: Number(pitch) + shift, velocity: Number(velocity), pan: Math.round(Math.max(-32, Math.min(32, pan)) * 100 / 32),
            beatMicro: swung.at, lengthMicro: micro(beats), ...(bend ? { bend: Number(bend) } : {}),
          });
          if (notes.length > MAX_NOTES) return null;
        }
      }
    }
    channels.push({ channel, notes, lanes: Object.entries(lanes).filter(([, names]) => names.includes(channel.name)).map(([lane]) => Number(lane)) });
  }
  return channels.length ? { channels, lanes: Object.keys(lanes).map(Number), barMicro } : null;
}

export function sequencerWorkingSetBytes(frames, laneCount) {
  return Math.ceil(frames) * Float32Array.BYTES_PER_ELEMENT * 2 * (laneCount + 2);
}

/**
 * The audio of a sequence of built-in tone channels, sample for sample as the build makes it (Sequencer.cs RenderAsync, RenderChannel, PlayTone, Encode):
 * every channel is a 16-bit mono buffer of integer waves, panned and scaled by its vol in Q15, summed, then scaled by the block gain and clipped to 16 bits.
 * Outputs are { mix, lane1.. }, each { sampleRate, channels } with the 16-bit values / 32768.
 */
export async function renderSequenceChannels(plan, params, sampleRate, firstBar, bars, samplesPerBar, signal, M = null, clock = null) {
  // clock: a song with later tempos or meters; the block is `bars` bars of that clock and its samplesPerBar is not used (curves are in bars and stay with the build)
  const frames = clock ? clock.frames(1, bars) : bars * samplesPerBar;
  if (!(plan.barMicro > 0)) throw new Error('The plan of the sequencer has no bar length.');
  if (frames > MAX_FRAMES || sequencerWorkingSetBytes(frames, plan.lanes.length) > 128 * 1024 * 1024) throw new Error('The local sequencer preview exceeds its memory budget.');
  // a curve on the gain: the channels play at the default gain and the curve scales every output (GainCurve.cs); a flat curve is its value
  if (clock && String(params.gain ?? '').includes('(')) throw new Error('A curve on the gain of a sequencer is not made on the clock of the song.');
  const gainPlan = gainCurvePlan('sequencer', params, { samplesPerBar, rate: sampleRate, firstBar, length: frames });
  params = gainPlan.params;
  const step = saysOldReading('tone-level', params) ? 90 : 45;   // ToneLevel: what one step of velocity adds
  const float = floatAll();   // ample 3: the sums are doubles, no integer step and no clip (Sequencer.cs, floating)
  const Sum = float ? Float64Array : Int32Array;
  const outputs = new Map([['mix', [new Sum(frames), new Sum(frames)]]]);
  for (const lane of plan.lanes) outputs.set(`lane${lane}`, [new Sum(frames), new Sum(frames)]);
  for (const { channel, notes, lanes } of plan.channels) {
    signal.throwIfAborted();
    if (!notes.length) continue;
    const wave = channel.settings.wave || (channel.type === 'bass' ? 'saw' : channel.type === 'piano' ? 'triangle' : 'square');
    // a bent note keeps the 16-bit tone (the bend works on 16 bits); the float tone of the build is a double sum (Sequencer.PlayTone with Wide); it was the 16-bit
    // tone of the twin here until 2026-12-23
    const wide = float && !plan.channels.some((c) => c.notes.some((n) => n.bend));
    let mono = wide ? new Float64Array(frames) : new Int16Array(frames);
    const bends = [];
    for (const note of notes) {
      // a note planned before the range (sequencePlanFirst) starts before 0: playTone runs its phase from the note start and writes only the range
      const place = clock ? toneOnClock(note, firstBar, sampleRate, clock, frames) : toneFrames(note, firstBar, samplesPerBar, sampleRate, plan.barMicro);
      if (!place) continue;
      const { start, length } = place;
      playTone(mono, wave, Math.max(0, Math.min(127, note.pitch)), note.velocity, start, length, sampleRate, wide, step);
      if (note.bend) bends.push({ start, length, bend: note.bend });
      await pause();
    }
    // M: the maths of the block (its math line, else its song version), needed only when a note bends
    if (!wide) mono = bendNotes(mono, sampleRate, bends, M);
    const gain = gainFromCentiDb(Math.max(-6000, Math.min(1200, hundredths(channel.settings.vol, 0))));
    const pan = Math.max(-3200, Math.min(3200, hundredths(channel.settings.pan, 0)));
    const left = Math.floor(gain * panGain(PAN_TABLE.left, pan) / 32768), right = Math.floor(gain * panGain(PAN_TABLE.right, pan) / 32768);
    for (const name of ['mix', ...lanes.map((lane) => `lane${lane}`)]) {
      const target = outputs.get(name);
      if (!target) throw new Error(`The local sequencer has no buffer for output “${name}”.`);
      for (let begin = 0; begin < frames; begin += 32768) {
        signal.throwIfAborted();
        const end = Math.min(frames, begin + 32768);
        for (let i = begin; i < end; i++) {
          if (mono[i] === 0) continue;
          if (float) {
            target[0][i] += mono[i] * left / 32768; target[1][i] += mono[i] * right / 32768;
          } else {
            target[0][i] += Math.floor(mono[i] * left / 32768); target[1][i] += Math.floor(mono[i] * right / 32768);
          }
        }
        await pause();
      }
    }
  }
  const master = gainFromCentiDb(Math.max(-6000, Math.min(1200, hundredths(params.gain ?? '', 0))));
  const encode = (sum) => Float32Array.from(sum, (v) => (float ? Math.fround(v * master / 32768 / 32768) : clip16(Math.floor(v * master / 32768)) / 32768));
  const count = params.channels === 'mono' ? 1 : 2;
  const made = (channels) => (count === 1 ? [Float32Array.from(channels[0], (value, index) => (value + channels[1][index]) * 0.5)] : channels);
  return Object.fromEntries([...outputs].map(([name, channels]) => [name, { sampleRate, channels: gainPlan.apply(made(channels.map(encode))) }]));
}

// --- the integer helpers of the build (FixedAudio, PanTable in Audio.cs and PanTable.cs) ---

const micro = (text) => { const [whole, part = ''] = String(text).split('.'); return Number(whole) * 1_000_000 + Number(part.padEnd(6, '0')); };
const clip16 = (v) => (v > 32767 ? 32767 : v < -32768 ? -32768 : v);
const roundAway = (x) => Math.sign(x) * Math.floor(Math.abs(x) + 0.5);
const STEP = 1.1220184543019634355910389464;
// BuildGains: the build sums these in decimal; the doubles give the same whole numbers (every entry checked against the build)
// sample-math-ok: whole numbers; each value is at least 0.0054 from a rounding edge against the exact decimal powers (#2515), so any pow gives them
const GAINS = Array.from({ length: 109 }, (_, i) => roundAway(32768 * STEP ** (i - 60)));
const PAN_TABLE = (() => {
  const isqrt = (value) => { let x = 0n; for (let bit = 1n << 30n; bit > 0n; bit >>= 1n) if ((x + bit) * (x + bit) <= value) x += bit; return Number(x); };
  const left = [], right = [];
  for (let i = 0; i <= 64; i++) { left.push(isqrt(BigInt(64 - i) << 24n)); right.push(isqrt(BigInt(i) << 24n)); }
  return { left, right };
})();

/** FixedAudio.Increment: the 32-bit phase step of a MIDI note at a rate (the cast to uint wraps). */
export { phaseIncrement };

export { gainFromCentiDb } from './fixed-math.mjs';

/** PanTable.LeftGainCenti / RightGainCenti. */
export function panGain(table, centiPan) {
  const at = Math.max(-3200, Math.min(3200, centiPan)) + 3200, low = Math.floor(at / 100), part = at % 100;
  return part === 0 ? table[low] : table[low] + Math.trunc((table[low + 1] - table[low]) * part / 100);
}
export { PAN_TABLE };

/** Sequencer.PlayTone: a built-in wave with a 4 ms attack and a 50 ms release, added into the 16-bit buffer with clipping. */
function playTone(buf, wave, midi, velocity, start, length, rate, wide, step) {
  const inc = phaseIncrement(midi, rate), attack = Math.max(1, Math.trunc(rate * 4 / 1000)), release = toneRelease(rate), total = length + release;
  const amp = Math.max(1, Math.min(127, velocity)) * step;
  let phase = 0;
  for (let i = 0; i < total && start + i < buf.length; i++) {
    phase = (phase + inc) % 4294967296;
    if (start + i < 0) continue;
    const x = Math.floor(phase / 65536);
    const shape = wave === 'saw' ? x - 32768 : wave === 'triangle' ? (x < 32768 ? x * 2 - 32768 : (65535 - x) * 2 - 32768) : phase < 0x80000000 ? 20000 : -20000;
    const env = i < attack ? Math.trunc(i * 32768 / attack) : i < length ? 32768 : Math.trunc((total - i) * 32768 / release);
    // wide (ample 3, on the clock of a song with later tempos): the sum is a double, no integer step and no clip (Sequencer.PlayTone with Wide)
    if (wide) buf[start + i] += shape * amp / 32768 * env / 32768 * 4;
    else buf[start + i] = clip16(buf[start + i] + Math.trunc(Math.floor(shape * amp / 32768) * env / 32768) * 4);
  }
}
