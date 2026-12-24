// Plays a song without sound and keeps what every voice does at every tick (Tracer.cs and CaseFiles.cs do the same in C#).
import assert from 'node:assert/strict';
import { trackerText } from '../tracker/index.mjs';
import { TrackerLimitsK } from '../tracker/model/limits.mjs';
import { Engine } from '../tracker/playing/engine.mjs';
import { G, V, W } from '../tracker/playing/layout.g.mjs';
import { trackerPlayOptions } from '../tracker/playing/options.mjs';
import { TrackerPlayer } from '../tracker/playing/player.mjs';
import { silentMoveGo } from '../tracker/playing/silent-move.mjs';
import { VoiceReader } from '../tracker/playing/voice-reader.mjs';
import { corpusJson } from './tracker-fixtures.mjs';

export const caseIndex = corpusJson('cases/index.json');
export const caseOf = (name) => corpusJson(`cases/${name}.json`);

// A mono WAV file of 16 bits; the values come round until there are enough frames.
function waveOf({ values, frames }) {
  const wav = Buffer.alloc(44 + frames * 2);
  wav.write('RIFF', 0, 'latin1');
  wav.writeInt32LE(wav.length - 8, 4);
  wav.write('WAVEfmt ', 8, 'latin1');
  [16, 0x00010001, 8363, 8363 * 2, 0x00100002].forEach((word, i) => wav.writeInt32LE(word, 16 + i * 4));
  wav.write('data', 36, 'latin1');
  wav.writeInt32LE(frames * 2, 40);
  for (let i = 0; i < frames; i++) wav.writeInt16LE(values[i % values.length], 44 + i * 2);
  return new Uint8Array(wav);
}

const waves = new Map(Object.entries(caseIndex.waves).map(([path, wave]) => [path, { wav: waveOf(wave), sha256: '' }]));

export function moduleOfText(text, where) {
  const read = trackerText.parse(text, (path) => waves.get(path) ?? null);
  const said = read.issues.map((i) => `${i.code} ${i.place.line}:${i.place.column} ${i.message}`).join('\n');
  assert.ok(read.module && read.issues.every((i) => i.severity !== 2), `${where}\n${said}`);
  return read.module;
}

export const moduleOfCase = (one, name) => moduleOfText(`${one.text.join('\n')}\n`, name);

export function optionsOfCase(one) {
  const given = { tail: 0, ...one.options };
  for (const name of ['tempoFactor', 'pitchFactor']) {
    if (given[name]) given[name] = { numerator: given[name][0], denominator: given[name][1] };
  }
  return trackerPlayOptions(given);
}

export function near(field, wanted) {
  return field === 'level' ? 1e-6 : field === 'hertz' ? 1 / 16 + Math.abs(wanted) * 2e-6 : 0;
}

export function traceOf(module, options, most) {
  const plan = TrackerPlayer.prepare(module, options, TrackerLimitsK.Default, null), { score } = plan;
  const engine = new Engine(score, null, null, false), reader = new VoiceReader(engine), kept = new Map();
  engine.endFrame = plan.songFrames;
  engine.passes = plan.passes;
  const put = (name, value) => {
    if (!kept.has(name)) kept.set(name, []);
    kept.get(name).push(value);
  };
  const struck = new Array(score.channels).fill(0), { gi, vi, vd } = engine;
  let ticks = 0;
  while (ticks < most && engine.frame < plan.lengthFrames) {
    engine.beginTick();
    if (gi[G.Ended] !== 0) break;
    const song = {
      frame: engine.frame, order: gi[G.Order], pattern: gi[G.Pattern], row: gi[G.Row], tick: gi[G.Tick], pass: gi[G.Pass], speed: gi[G.Speed],
      tempo: gi[G.Tempo] / 10000, global: gi[G.GlobalVolume], voices: 0,
    };
    for (let c = 0; c < score.voices; c++) {
      const v = c * V.Size;
      if (vi[v + V.Length] !== 0 && (vi[v + V.Fading] === 0 || vi[v + V.Fade] !== 0)) song.voices++;
    }
    for (const [name, value] of Object.entries(song)) put(name, value);
    for (let c = 0; c < score.channels; c++) {
      const v = c * V.Size, w = c * W.Size, there = vi[v + V.Length] !== 0 && vi[v + V.Period] !== 0;
      const one = {
        level: there ? vd[w + W.Level] : 0, hertz: there ? vd[w + W.Frequency] : 0, volume: vi[v + V.Volume] / 4, pan: vi[v + V.RealPan],
        surround: vi[v + V.Surround], sample: vi[v + V.Sample], instrument: vi[v + V.Instr], note: vi[v + V.Note], position: vi[v + V.Pos],
        backward: vi[v + V.Backward], cutoff: vi[v + V.Cutoff], resonance: vi[v + V.Resonance], filter: vi[v + V.Filter],
        new: vi[v + V.Struck] !== struck[c] ? 1 : 0, off: vi[v + V.KeyOff], 'volume-tick': vi[v + V.VolPos], 'pan-tick': vi[v + V.PanPos],
        'pitch-tick': vi[v + V.PitchPos],
      };
      for (const [name, value] of Object.entries(one)) put(`${name}/${c + 1}`, value);
      struck[c] = vi[v + V.Struck];
    }
    ticks++;
    while (gi[G.Left] > 0) {
      if (engine.nextOutside <= engine.frame) engine.strikeInside();
      silentMoveGo(engine, reader);
    }
  }
  return { plan, ticks, kept, of: (channel, field) => kept.get(channel === 0 ? field : `${field}/${channel}`) ?? [] };
}

// The first difference between two traces, or null.
export function traceDifference(a, b) {
  if (a.ticks !== b.ticks) return `${a.ticks} ticks and ${b.ticks}`;
  for (const [name, values] of a.kept) {
    const others = b.kept.get(name), t = values.findIndex((value, i) => value !== others[i]);
    if (t >= 0) return `${name} at tick ${t}: ${values[t]} and ${others[t]}`;
  }
  return null;
}
