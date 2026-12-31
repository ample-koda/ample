// The instruments of the browser on the clock of a song with later tempos or meters (render-clock.mjs): the plain synth and the bass render the span of their block as
// ONE bar. This is the one function that the live chain, the preview and the conformance vectors (tools/gen-tempo-map-vectors.mjs) share. Node-safe.
import { renderSynthNotes } from './synth-core.mjs';
import { renderBassOnClock } from './bass-core.mjs';
import { liveSpan } from './render-clock.mjs';
import { renderDX10Range } from './clientside-mda-dx10.mjs';
import { physicalOnClock } from './physical-on-clock.mjs';
import { renderMacroRange } from './clientside-macro.mjs';
import { renderModalRange } from './clientside-modal.mjs';
import { renderEPianoRange } from './clientside-mda-epiano.mjs';
import { blockSectionsAsRead } from './synth-editing.mjs';
import { floatAll } from './float-all.mjs';
import { tieFramesOf } from './note-frames.mjs';
import { clickOnClock } from './clientside-click.mjs';
import { renderSequenceChannels, sequencePreviewPlan } from './clientside-sequencer.mjs';
import { renderSampler2Channels } from './clientside-sampler-two.mjs';
import { renderOplRange } from './tracker-host/opl-block.mjs';

/**
 * Renders a block of a song with later tempos or meters.
 * block: { tpl, params }; notes: its notes with bars counted from the bar where it starts; clock: the SongClock from that bar; bars: its bars.
 * The synth sees its bars as one bar (RenderClock.Prepare); the bass asks the clock for the beats of every bar itself, as the build does (BarGrid).
 * The opl needs its sound (oplSoundOf) besides its params, the sampler its block text and files (`sampler`). Returns { sampleRate, channels } (as many bars as the
 * clock gives, as one), or null when the notes cannot be put on the clock.
 */
export function renderOnClock({ tpl, params = {}, notes, clock, bars, rate, seed, sound, sampler, songVersion = 4 }) {
  if (tpl === 'bass') {
    if (notes.some((n) => n.curves)) return null;
    return { sampleRate: rate, channels: [renderBassOnClock(notes, { sampleRate: rate, clock, bars: Math.max(1, bars), gain: params.gain ?? '', float: floatAll() })] };
  }
  const span = liveSpan(clock, bars, notes);
  if (!span) return null;
  const { samplesPerBar, beatsPerBar, firstBar } = span;
  if (tpl === 'synth') {
    const [left, right] = renderSynthNotes(span.notes, params, rate, firstBar, 1, samplesPerBar, beatsPerBar);
    return { sampleRate: rate, channels: [left, right] };
  }
  // the mda instruments of the preview, with the span of the block as one bar (the waves of the ePiano and the samples of the modal are set before: setWaves, setSamples)
  const job = { params, notes: span.notes, rate, firstBar, bars: 1, samplesPerBar, beatsPerBar, songBars: 1, tieFrames: tieFramesOf(params), float: floatAll() };
  if (tpl === 'mda-dx10') return renderDX10Range(job);
  if (tpl === 'mda-epiano') return renderEPianoRange(job);
  if (tpl === 'sampler') {
    // a block without sections is a 1.x sampler in the build: the 2.0 twin in its plain form (no patch) is that render to the sample. sampler: { lines, header, block, specs, files, seed }
    if (!sampler) return null;
    // a block with sections is a 2.0 sampler: its patch is read with the tempo and the beats of the first bar of the block (OneShotSampler.cs: BaseTempo, BaseBeats), the voice with the span
    const sections = blockSectionsAsRead(sampler.lines, sampler.header), two = sections.length > 0;
    // a voice lfo, a note value or a curve in a section counts beats or bars: the build moves it onto the clock (RenderClock.OnClock), which is not made here, so that block plays its take
    if (two && /lfo|sync|\w\(|\b\d+\/\d+/i.test(JSON.stringify(sections))) return null;
    const out = renderSampler2Channels({ ...sampler, plain: !two, ...(two ? { readBpm: clock.tempoAt(0), readBeats: Math.trunc(clock.beatsInBar(1)) } : {}),
      onSpan: true, wide: floatAll(), notes: span.notes, rate, firstBar, bars: 1, samplesPerBar, beatsPerBar });
    const mono = out.left.every((v, i) => v === out.right[i]);   // a mono file gives one channel, as the build's take
    return { sampleRate: rate, channels: mono ? [out.left] : [out.left, out.right] };
  }
  if (tpl === 'opl') return sound ? renderOplRange({ ...job, sound }) : null;   // the sound of the block (preset, file, sections: oplSoundOf), read before
  if (tpl === 'physical') return seed === undefined ? null : physicalOnClock({ params, notes: span.notes, rate, samplesPerBar, beatsPerBar, seed, version: songVersion, float: floatAll() });
  if (tpl === 'macro') return seed === undefined ? null : renderMacroRange({ ...job, seed: String(seed) });   // the tables are set before (setTables)
  if (tpl === 'modal') return seed === undefined ? null : renderModalRange({ ...job, seed: String(seed) });   // the seed of the block (renderSeed), as a number text
  return null;
}

/**
 * Renders a click or a sequencer of a song with later tempos or meters: block { tpl, params }; clock from the bar where it starts; bars; port: the output of a sequencer (mix, lane1 ...).
 * Returns { sampleRate, channels }, or null when the block cannot be made on the clock (a sequence the twin does not play, a curve on the gain). M: the maths of the block, for bent notes.
 */
export async function renderSourceOnClock({ tpl, params = {}, clock, bars, rate, signal = new AbortController().signal, port = 'mix', M = null, silent = null }) {
  if (tpl === 'click') return { sampleRate: rate, channels: [clickOnClock(params, clock, Math.max(1, bars), rate)] };
  if (tpl !== 'sequencer' || String(params.gain ?? '').includes('(')) return null;
  const plan = sequencePreviewPlan(params.sequence, params.lanes ?? '', 1, Math.max(1, bars), 4, null, '', silent);
  if (!plan || (floatAll() && plan.channels.some((c) => c.notes.some((n) => n.bend)))) return null;   // a bent note of a float take plays the take
  // a sequence counts its bars from its block (the build plays a clip at bar 3 of a block at bar 3 in silence), so its first bar is 1
  const made = await renderSequenceChannels(plan, params, rate, 1, Math.max(1, bars), clock.frames(1, Math.max(1, bars)), signal, M, clock);
  return made[port] ?? null;
}
