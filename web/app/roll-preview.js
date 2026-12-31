import { getToken } from './api.js';
import { parseEffectiveGranularSeed } from '../lib/clientside-granular.mjs';
import { S, flat } from './store.js';
import { resolveRollInstrument, rollConsumers, rollVoiceKey } from '../lib/roll-instrument.mjs';
import { renderSynthChannels } from '../lib/clientside-synth.mjs';
import { synthLive } from './synth-live.js';
import { pianoLive } from './piano-live.js';
import { followWorklet, liveExpression } from './live-expression.js';
import { liveInstrumentOf } from './live-instruments.js';
import { cacheFile, cacheable, cachedVelocity, sampleKey, sharedSampleCache } from '../lib/sf-sample-cache.mjs';
import { rollSynth2 } from '../lib/clientside-synth2.mjs';
import { renderSeed } from '../lib/stable-rng.mjs';
import { PREVIEW_COST_LIMIT_S } from '../lib/preview-cost.mjs';
import { renderPianoChannels } from '../lib/clientside-piano.mjs';
import { renderBassChannels } from '../lib/clientside-bass.mjs';
import { renderSamplerChannels } from '../lib/clientside-sampler.mjs';
import { createSectionsKeys, rollSampler2 } from '../lib/clientside-sampler-two.mjs';
import { playedNode } from '../lib/ample-steps.mjs';
import { tiesRestrike } from '../lib/note-frames.mjs';
import { joinPieces, tiedPieces } from '../lib/live-synth.mjs';
import { llamaVersion as versionOf } from '../lib/clientside-delay-llama.mjs';
// the version a llama block is read as: its limit follows it when it has no limit line (LlamaLimit)
const llamaVersion = (node) => versionOf(node, S.doc?.project);
import { transposeMidiEvents } from '../lib/clientside-midi-transpose.mjs';
import { chordMidiEvents } from '../lib/clientside-midi-chord.mjs';
import { quantizeMidiEvents } from '../lib/clientside-midi-quantize.mjs';
import { humanizeMidiEvents } from '../lib/clientside-midi-humanize.mjs';
import { strumMidiEvents } from '../lib/clientside-midi-strum.mjs';
import { arpeggiateMidiEvents } from '../lib/clientside-midi-arpeggiator.mjs';
import { marblesMidiEvents } from '../lib/clientside-midi-marbles.mjs';
import { createNoteCache, foldChannels, selectPreviewVoice } from '../lib/clientside-note-preview.mjs';
import { previewGuitar, previewPitchedSampleSet } from './clientside-preview.js';
import { liveAudioContext } from './live-play.js';
import { llamaLive, llamaTweaks, onLlamaTweak } from './llama-live.js';
import { physicalLive } from './physical-live.js';
import { withTuning } from '../lib/physical-stream.mjs';
import { llamaSettings } from '../lib/clientside-delay-llama.mjs';
import { absolute, parse } from '../lib/notes-model.mjs';
import { barBeats } from '../lib/meter.mjs';
import { ticksOfClip } from './song-time.js';
import { mathOf } from '../lib/sample-math.mjs';

/** One roll owns its bounded, cancellable voice cache. Cold voices use the audible sketch fallback. */
/** Whether a MIDI effect of the chain needs the effective seed of its block (humanize, a random arpeggio, a loose strum). */
const usesSeed = (effect) => effect.params.enabled !== 'off' && (effect.tpl === 'midi-humanize'
  || (effect.tpl === 'strum' && effect.params.loose === 'on')
  || (effect.tpl === 'arpeggiator' && effect.params.pattern === 'random') || effect.tpl === 'marbles');

export function createRollPreview(clipId, ppq, onStatus) {
  const controller = new AbortController(), cache = createNoteCache(), pending = new Map(), failures = new Set(), waiting = [];
  // the block that sounds this clip while it is worked on (when it feeds more than one): picked in the window, remembered per clip in this browser
  const pickKey = 'ample.roll.voice:' + (S.project?.id || '') + ':' + clipId;
  let pick = null;
  try { pick = localStorage.getItem(pickKey) || null; } catch { /* storage can be blocked */ }
  // a knob of the llama window turned while it plays: the live voice takes it at once
  let lastLlama = null;
  const stopTweaks = onLlamaTweak((block, patch) => { if (lastLlama && route?.node.id === block) lastLlama.set(llamaSettings({ ...route.node.params, ...patch }, llamaVersion(route.node))); });
  let route = null, seeds = {}, signature = '', generation = 0, active = 0, disposed = false;
  let preparing = null, lastChoice = { kind: 'fallback', local: false, reason: 'no-instrument' };
  const announce = (ready) => onStatus(ready ? `${route.node.title} · instrument preview (approximate)` : `${route?.node.title || 'No connected instrument'} · sketch preview (approximate)`);
  async function prepare() {
    // the instrument and the effects as the build plays them (AmpleVersions.ForBuild), so nothing below reads the version of the song for a value
    const found = resolveRollInstrument(flat(), clipId, pick), played = (node) => playedNode(node, S.doc?.project);
    const next = found && { node: played(found.node), chain: found.chain.map(played) };
    const seeded = next?.chain.some(usesSeed);
    const synth2 = next?.node.tpl === 'synth' && next.node.hasSections;
    const key = JSON.stringify({ route: next, source: seeded ? S.doc?.text : null });
    if (key === signature) { if (preparing) { try { await preparing; } catch { return; } } failures.clear(); return; }
    route = next; signature = key; seeds = {}; generation++;
    cache.clear(); failures.clear(); announce(false);
    const mine = generation;
    preparing = (async () => {
      for (const effect of (next?.chain || []).filter(usesSeed)) {
        const result = await fetch(`/api/control/seed?${new URLSearchParams({ path: S.path, block: effect.id })}`, { headers: { 'X-Ample-Token': getToken() }, signal: controller.signal });
        const seed = result.ok ? parseEffectiveGranularSeed(await result.text()) : null;
        if (seed === null) throw new Error('Effective preview seed is unavailable.');
        if (mine === generation) seeds[effect.id] = seed;
      }
      // a Delay Llama is sung live by its worklet: it is loaded here, nothing is rendered in advance
      if (next?.node.tpl === 'delay-llama') await llamaLive(liveAudioContext());
      if (next?.node.tpl === 'physical') await physicalLive(liveAudioContext()).catch(() => {});   // the STK models play live too
      if (next?.node.tpl === 'piano') await pianoLive(liveAudioContext()).catch(() => {});
      if (liveInstrumentOf(next?.node.tpl)) await liveInstrumentOf(next.node.tpl).live(liveAudioContext()).catch(() => {});   // a live instrument: its worklet is ready first
      if (next?.node.tpl === 'synth' && !synth2) await synthLive(liveAudioContext()).catch(() => {});   // the synth worklet is ready before the first note
    })();
    try { await preparing; } catch { if (mine === generation) { route = null; signature = ''; announce(false); } }
    finally { if (mine === generation) preparing = null; }
  }
  // the MIDI effects of the route count in bars of one length: in a song with later meters each stretch of equal bars goes through them on its own
  // rows are those of the notes text: a note over a bar line is its pieces, which go through the effects as in the build and are one note after them, unless the
  // instrument strikes every piece again (a sampler, a piano and a bass of ample 1, or ties restrike)
  function transform(rows) {
    const notes = throughEffects(tiedPieces(rows));
    return tiesRestrike(route?.node.params) ? notes : joinPieces(notes, ppq / 10000);
  }
  function throughEffects(rows) {
    const time = ticksOfClip(flat().nodes.find((n) => n.id === clipId), ppq);
    if (time.even) return transformStretch(rows, time.stretches[0].length);
    return time.stretches.flatMap((stretch, i) => {
      const end = time.stretches[i + 1]?.start ?? Infinity, own = rows.filter((note) => note.at >= stretch.start && note.at < end);
      const moved = own.map((note) => ({ ...note, at: note.at - stretch.start }));
      return transformStretch(moved, stretch.length).map((note) => ({ ...note, at: note.at + stretch.start }));
    });
  }
  function transformStretch(rows, barTicks) {
    const bar = barTicks / ppq;
    let notes = rows.map((note) => ({ ...note, bar: Math.floor(note.at / barTicks) + 1, beat: (note.at % barTicks) / ppq, beats: note.length / ppq }));
    for (const effect of route?.chain || []) {
      const input = { notes }, params = effect.params;
      if (effect.tpl === 'transpose') notes = transposeMidiEvents(input, params).notes;
      else if (effect.tpl === 'chord') notes = chordMidiEvents(input, params).notes;
      else if (effect.tpl === 'quantize') notes = quantizeMidiEvents(input, params, bar).notes;
      else if (effect.tpl === 'midi-humanize') notes = humanizeMidiEvents(input, params, seeds[effect.id] || '0', bar).notes;
      else if (effect.tpl === 'strum') notes = strumMidiEvents(input, params, seeds[effect.id] || '0', bar).notes;
      else if (effect.tpl === 'arpeggiator') notes = arpeggiateMidiEvents(input, params, seeds[effect.id] || '0', bar).notes;
      else if (effect.tpl === 'marbles') notes = marblesMidiEvents(input, params, seeds[effect.id] || '0', bar).notes;
    }
    return notes.map((note) => ({ ...note, at: ((note.bar - 1) * bar + note.beat) * ppq, length: Math.max(1, note.beats * ppq) }));
  }
  // the header of a block with sections in the open song, and the text of its sections for the cache key (read once per song text)
  const sections = createSectionsKeys();
  const sectionHeader = (node) => (node?.hasSections ? S.doc?.blocks?.find((b) => b.name === (node.title || node.id))?.line : undefined);
  const sectionsKey = (node) => { const header = sectionHeader(node); return header === undefined ? undefined : sections.key(S.doc.text, header); };
  // the text that the twin of a block with sections reads. It is taken together with the key: a render can wait for its turn, and the song can change meanwhile.
  const sectionSource = (node) => {
    const header = sectionHeader(node), specs = S.tpl?.[node.tpl]?.sections;
    return header === undefined || !specs ? null : { lines: sections.lines(S.doc.text), header, specs };
  };
  // a file that the sections of a block name
  async function loadFile(name) {
    const response = await fetch(`/api/project/audio?path=${encodeURIComponent(name)}`, { headers: { 'X-Ample-Token': getToken() }, signal: controller.signal });
    if (!response.ok || Number(response.headers.get('content-length')) > 32 * 1024 * 1024) throw new Error(`the file ${name} cannot be loaded`);
    return new Uint8Array(await response.arrayBuffer());
  }
  async function render(ctx, note, bpm, target, source) {
    const params = target.params, sampleRate = ctx.sampleRate, samplesPerBar = Math.floor(barBeats() * 60 * sampleRate * 1000 / Math.round(bpm * 1000));
    const beats = note.length / ppq, bars = Math.ceil((beats + Math.max(2, Math.min(5, Number(params.release || 0) / 1000)) * bpm / 60) / 4);
    if (bars * samplesPerBar * 16 > 128 * 1024 * 1024) throw new Error('Preview voice exceeds its memory budget.');
    const notes = [{ ...note, bar: 1, beat: 0, beats }];
    const choice = selectPreviewVoice({ node: target }, note);
    if (choice.kind === 'fallback') throw new Error(`This voice needs the full renderer (${choice.reason}).`);
    let channels;
    if (choice.kind === 'gm') {
      // The bounded audition endpoint renders at 120 BPM; convert duration instead of changing playback rate/pitch.
      const ticks = Math.round(beats * 120 / bpm * 1_000_000);
      if (ticks < 1 || ticks > 4_000_000) throw new Error('This SoundFont sustain exceeds the bounded audition window.');
      const body = { file: String(params.file || 'pack:musescore-general').replace(/^"|"$/g, ''), bank: note.bank ?? Number(params.bank || 0), program: note.program ?? Number(params.program || 0), channel: note.channel ?? Number(params.channel || 0), gain: Number(params.gain || 0), limiter: params.limiter || 'soft', notes: [{ bar: 1, tick: 0, ticks, ppq: 1_000_000, pitch: note.pitch, velocity: note.velocity }] };
      // the browser twin of the build's SoundFont player (sf2-twin-*.mjs) plays the note the audition would render, sample for sample: the same
      // request (44.1 kHz, 88200 samples a bar, two bars) on a subset of the font with only this preset (/api/soundfont/subset); the server renders
      // it when the viewer opted out (localStorage ample.sf2.local = 0) or the font is not sent (24-bit, SF3)
      let localOn = true; try { localOn = localStorage.getItem('ample.sf2.local') !== '0'; } catch { /* no storage */ }
      if (localOn) {
        try {
          const [{ loadSubset, presetOf }, { auditionBuffer }] = await Promise.all([import('../lib/sf2-twin-load.mjs'), import('../lib/sf2-twin-render.mjs')]);
          const font = await loadSubset(body.file, [presetOf(body)], getToken());
          const [l, r] = auditionBuffer(font, body);
          const buffer = ctx.createBuffer(r ? 2 : 1, l.length, 44100);
          buffer.copyToChannel(l, 0); if (r) buffer.copyToChannel(r, 1);
          return buffer;
        } catch { /* the font is not sent to the browser: the server renders it */ }
      }
      // a pack's note rendered before is kept in the browser (IndexedDB, velocity in four layers, length in 50 ms steps): no round trip the next time, also in another session
      const cached = cacheable(body.file) ? await cacheFile(body.file, async (folder) => { const r = await fetch(`/api/project/tree?path=${encodeURIComponent(folder)}&depth=0`, { headers: { 'X-Ample-Token': getToken() } }); return r.ok ? (await r.json()).children || [] : []; }).catch(() => null) : null, cacheKey = cached ? sampleKey({ file: cached, bank: body.bank, program: body.program, channel: body.channel, pitch: note.pitch, velocity: note.velocity, ticks }) : null, cache = cacheKey ? await sharedSampleCache() : null;
      const stored = cache && await cache.get(cacheKey).catch(() => null);
      if (stored) return ctx.decodeAudioData(stored.slice(0));
      if (cacheKey) { body.notes[0].velocity = cachedVelocity(note.velocity); body.notes[0].ticks = Math.max(1, Math.round(ticks / 50_000)) * 50_000; }   // render what the key says, so a later hit sounds the same
      const result = await fetch('/api/gm/audition', { method: 'POST', headers: { 'X-Ample-Token': getToken(), 'Content-Type': 'application/json' }, body: JSON.stringify(body), signal: controller.signal });
      if (!result.ok) throw new Error('The configured SoundFont could not be auditioned.');
      const wav = await result.arrayBuffer();
      if (cache) cache.put(cacheKey, wav.slice(0)).catch(() => {});
      return ctx.decodeAudioData(wav);
    }
    if (choice.kind === 'llama') {
      // the Delay Llama sings the note in the browser with the voice of the engine
      const { llamaNotes, llamaSettings, renderLlama, llamaNumberCurves } = await import('../lib/clientside-delay-llama.mjs');
      const sung = renderLlama(llamaNotes(notes, 1, samplesPerBar), llamaSettings(params, llamaVersion(target)), sampleRate, bars * samplesPerBar, 1,
        llamaNumberCurves(params, 1, samplesPerBar, sampleRate, bars * samplesPerBar));
      channels = [sung.left, sung.right];
    } else if (choice.kind === 'synth') channels = await renderSynthChannels(notes, params, sampleRate, 1, bars, samplesPerBar, controller.signal);
    else if (choice.kind === 'piano') channels = [await renderPianoChannels(notes, sampleRate, 1, bars, samplesPerBar, controller.signal, null, mathOf(params, llamaVersion(target)))];
    else if (choice.kind === 'bass') channels = [await renderBassChannels(notes, sampleRate, 1, bars, samplesPerBar, controller.signal, params)];
    else if (choice.kind === 'sampler') {
      const response = await fetch(`/api/project/audio?path=${encodeURIComponent(String(params.file || ''))}`, { headers: { 'X-Ample-Token': getToken() }, signal: controller.signal });
      if (!response.ok || Number(response.headers.get('content-length')) > 32 * 1024 * 1024) throw new Error('Sample is unavailable or exceeds the preview budget.');
      const data = await response.arrayBuffer();
      if (data.byteLength > 32 * 1024 * 1024) throw new Error('Sample exceeds the preview budget.');
      const decoded = await ctx.decodeAudioData(data);
      const sampleChannels = Array.from({ length: decoded.numberOfChannels }, (_, i) => decoded.getChannelData(i).slice());
      channels = await renderSamplerChannels(sampleChannels, decoded.sampleRate, notes, params, sampleRate, 1, bars, samplesPerBar, controller.signal);
    } else if (choice.kind === 'sampler2') {
      // a sampler 2.0 plays what this key plays in the song: its slice or its zone, through the twin of the 2.0 engine (owner 2026-12-07)
      if (!source) throw new Error('The sampler 2.0 block is not in the open song.');
      channels = await rollSampler2({ load: loadFile, ...source, block: target.title, note, beats,
        rate: sampleRate, samplesPerBar, beatsPerBar: barBeats(), bars, channels: params.channels });
    } else if (choice.kind === 'synth2') {
      // a synth 2.0 plays the key through the twin of the 2.0 engine, as the song preview does
      const gainDb = Number.parseFloat(params.gain ?? '-6');
      if (!source) throw new Error('The synth 2.0 block is not in the open song.');
      channels = await rollSynth2({ load: loadFile, ...source, block: target.title, note, beats,
        rate: sampleRate, samplesPerBar, beatsPerBar: barBeats(), bpm, gainDb: Number.isFinite(gainDb) ? gainDb : -6, seed: renderSeed(target.tpl),   // of the build: a synth is seed-free
        signal: controller.signal, costLimit: PREVIEW_COST_LIMIT_S });
    } else if (choice.kind === 'guitar' || choice.kind === 'pitched-set') {
      const renderSet = choice.kind === 'guitar' ? previewGuitar : previewPitchedSampleSet;
      const result = await renderSet({ ...target, parts: [] }, ctx, controller.signal, { firstBar: 1, bars }, bars, async () => notes);
      channels = result.channels;
    } else throw new Error('No local instrument renderer.');
    channels = foldChannels(channels, params.channels);
    const buffer = ctx.createBuffer(channels.length, channels[0].length, sampleRate);
    channels.forEach((channel, i) => buffer.copyToChannel(channel, i));
    return buffer;
  }
  async function warm(ctx, note, bpm) {
    if (!route || disposed) return null;
    note = voiceNote(note);
    if (route.node.tpl === 'physical') return null;   // played live (physical-worklet.mjs), nothing to render
    if ((route.node.tpl === 'synth' || route.node.tpl === 'piano') && route.node.params.enabled !== 'off' && ctx.audioWorklet && ['synth', 'piano'].includes(selectPreviewVoice(route, note).kind)) return null;   // played live, nothing to render
    const key = rollVoiceKey(route, seeds, note, bpm, ctx.sampleRate, sectionsKey(route.node));
    if (cache.has(key)) return cache.get(key);
    if (failures.has(key)) return null;
    if (pending.has(key)) return pending.get(key);
    const mine = generation, target = route.node, source = sectionSource(target);
    // two renders run at a time and the others wait their turn (they used to be dropped: a clip with many different notes then kept playing the sketch voice for most of them)
    const job = (async () => {
      while (active >= 2) { await new Promise((resolve) => waiting.push(resolve)); if (disposed || generation !== mine) return null; }
      active++;
      try {
        const buffer = await render(ctx, note, bpm, target, source);
        if (disposed || generation !== mine) return null;
        return cache.set(key, buffer) ? buffer : null;
      } catch { if (mine === generation) failures.add(key); return null; } finally { active--; waiting.shift()?.(); }
    })().finally(() => { pending.delete(key); });
    pending.set(key, job); return job;
  }
  const voiceNote = (note) => ({ pitch: note.pitch, velocity: note.velocity, length: Math.max(1, Math.round(note.length)), channel: note.channel, bank: note.bank, program: note.program, pan: note.pan, fine: note.fine, rel: note.rel, cut: note.cut, slide: note.slide, port: note.port });
  function schedule(ctx, output, event, at, bpm) {
    if (route?.node.tpl === 'physical' && route.node.params.enabled !== 'off' && ctx.audioWorklet) {
      // the physical block plays the note live with the model of the build: its start and its end go to the worklet on the clock of the audio context
      lastChoice = { kind: 'physical', local: true };
      event.tail = 2;
      physicalLive(ctx).then((voice) => {
        voice.connect(output);
        if (event.live) followWorklet(ctx, voice.node);
        voice.set(withTuning(route.node.params, llamaVersion(route.node)));   // the tuning of its version (PhysicalTuning)
        voice.noteOn(event.pitch, event.velocity ?? 96, at, event.fine || 0);
        voice.noteOff(event.pitch, at + event.duration);
      }).catch(() => {});
      announce(true);
      return true;
    }
    if (route?.node.tpl === 'delay-llama' && route.node.params.enabled !== 'off') {
      // the llama sings the note live: its start and its end are sent to the worklet on the clock of the audio context
      lastChoice = { kind: 'llama', local: true };
      llamaLive(ctx).then((voice) => {
        lastLlama = voice;
        voice.connect(output);
        if (event.live) liveExpression(ctx).join(voice);
        voice.set(llamaSettings({ ...route.node.params, ...llamaTweaks(route.node.id) }, llamaVersion(route.node)));
        voice.noteOn(event.pitch, event.velocity ?? 96, at, event.fine || 0);
        voice.noteOff(event.pitch, at + event.duration);
      });
      announce(true);
      return true;
    }
    const instrument = liveInstrumentOf(route?.node.tpl);
    if (instrument && route.node.params.enabled !== 'off' && ctx.audioWorklet) {
      // a live instrument (live-instruments.js) plays the note with the engine of the build in a worklet; its start and end go on the audio clock
      lastChoice = { kind: 'live', block: route.node.tpl, local: true };
      event.tail = instrument.tail;   // the release rings on
      instrument.live(ctx).then((voice) => {
        voice.connect(output);
        voice.set(route.node.params, undefined, route.node);
        if (event.live) followWorklet(ctx, voice.node);
        voice.noteOn(event.pitch, event.velocity ?? 96, at); voice.noteOff(event.pitch, at + event.duration);
      }).catch(() => {});
      announce(true);
      return true;
    }
    const note = voiceNote({ ...event, length: event.duration * bpm / 60 * ppq });
    if (route?.node.tpl === 'synth' && route.node.params.enabled !== 'off' && selectPreviewVoice(route, note).kind === 'synth' && ctx.audioWorklet) {
      // the synth block plays the note live with the voice of the render (synth-core.mjs in a worklet): no render in advance, no latency
      lastChoice = { kind: 'synth', local: true };
      event.tail = 3;   // live-play keeps the output connected this long after the note, for the release
      if (event.live) synthLive(ctx).then((voice) => followWorklet(ctx, voice.node)).catch(() => {});
      synthLive(ctx).then((voice) => { voice.connect(output); voice.set(route.node.params); voice.noteOn({ pitch: event.pitch, velocity: event.velocity ?? 96, duration: event.duration, pan: event.pan || 0, fine: event.fine || 0 }, at); }).catch(() => {});
      announce(true);
      return true;
    }
    if (route?.node.tpl === 'piano' && route.node.params.enabled !== 'off' && selectPreviewVoice(route, note).kind === 'piano' && ctx.audioWorklet) {
      // the felt piano plays the note live with the voice of the render (piano-core.mjs in a worklet)
      lastChoice = { kind: 'piano', local: true };
      event.tail = .5;
      if (event.live) pianoLive(ctx).then((voice) => followWorklet(ctx, voice.node)).catch(() => {});
      pianoLive(ctx).then((voice) => { voice.connect(output); voice.noteOn({ pitch: event.pitch, duration: event.duration,
        exact: mathOf(route.node.params, llamaVersion(route.node)).exact }, at); }).catch(() => {});
      announce(true);
      return true;
    }
    const key = route && rollVoiceKey(route, seeds, note, bpm, ctx.sampleRate, sectionsKey(route.node)), buffer = key && cache.get(key);
    lastChoice = selectPreviewVoice(route, note);
    if (!buffer) { warm(ctx, note, bpm); announce(false); return false; }
    const voice = ctx.createBufferSource(); voice.buffer = buffer; voice.connect(output);
    if (event.live) liveExpression(ctx).follow(voice.detune, voice);
    voice.start(at); announce(true); return true;
  }
  const consumers = () => rollConsumers(flat(), clipId).map((c) => ({ id: c.node.id, title: c.node.title || c.node.id, tpl: c.node.tpl }));
  const choose = (id) => { pick = id || null; try { if (pick) localStorage.setItem(pickKey, pick); else localStorage.removeItem(pickKey); } catch { /* storage can be blocked */ } };
  const chosen = () => (resolveRollInstrument(flat(), clipId, pick)?.node.id ?? null);
  return { prepare, transform, schedule, warm, consumers, choose, chosen, get choice() { return lastChoice; },
    cached: (ctx, note, bpm) => !!route && cache.has(rollVoiceKey(route, seeds, voiceNote(note), bpm, ctx.sampleRate, sectionsKey(route.node))),
    get revision() { return generation; }, dispose() {
    stopTweaks(); disposed = true; controller.abort(); cache.clear(); } };
}
