// Traces of another player next to ours: one line per tick (T) and per voice (V), as tools/tracker-oracle/native/ample_trace.inc writes them, and the
// tolerances of plan/tracker/TEST-MATRIX-core.md section 4. The tool that makes the traces and the test that reads them use the same rules.
import { TrackerPlayer } from '../tracker/index.mjs';
import { TrackerFormat } from '../tracker/model/enums.mjs';
import { TrackerLimitsK } from '../tracker/model/limits.mjs';
import { Engine } from '../tracker/playing/engine.mjs';
import { G, V, W } from '../tracker/playing/layout.g.mjs';
import { TrackerTicks, trackerPlayOptions } from '../tracker/playing/options.mjs';
import { silentMoveGo } from '../tracker/playing/silent-move.mjs';
import { VoiceReader } from '../tracker/playing/voice-reader.mjs';

export const TRACE_RATE = 48000;
export const traceOptions = trackerPlayOptions({ sampleRate: TRACE_RATE, tail: 0 });
// The options of a case that the other player has as well.
const SAME_OPTIONS = ['tempoFactor', 'pitchFactor', 'repeats', 'startOrder', 'maxFrames', 'endOrder', 'endRow'];
export const isTraced = (one) => Object.keys(one.options ?? {}).every((name) => SAME_OPTIONS.includes(name));
// An end that the person chose is not in the other player: it goes on, and the ticks after our end are left away.
export const endsEarly = (one) => ['maxFrames', 'endOrder', 'endRow'].some((name) => name in (one.options ?? {}));
const FLAGS = { back: 1, off: 2, fades: 4, filter: 8, surround: 16 };

// { tick, order, pattern, row, speed, tempo, frames, voices: [{ channel, owner, sample, position, hertz, volume, pan, cutoff, resonance, flags }] } per tick.
export function parseTrace(text) {
  const ticks = [];
  for (const line of text.split('\n')) {
    if (line === '') continue;
    const [kind, ...n] = line.split(' '), v = n.map(Number);
    if (kind === 'T' && v.length === 7) {
      ticks.push({ tick: v[0], order: v[1], pattern: v[2], row: v[3], speed: v[4], tempo: v[5], frames: v[6], voices: [] });
    } else if (kind === 'V' && v.length === 10 && ticks.length > 0) {
      ticks.at(-1).voices.push({ channel: v[0], owner: v[1], sample: v[2], position: v[3], hertz: v[4], volume: v[5], pan: v[6], cutoff: v[7], resonance: v[8], flags: v[9] });
    } else throw new Error(`This is no line of a trace: ${line.slice(0, 80)}`);
  }
  return ticks;
}

// The same of our own player, with ticks as long as those of the other one.
export function ownTrace(module, options, most = Infinity) {
  const plan = TrackerPlayer.prepare(module, { ...options, ticks: TrackerTicks.OpenMpt }, TrackerLimitsK.Default, null), { score } = plan, engine = new Engine(score, null, null, false);
  const reader = new VoiceReader(engine), { gi, vi, vd } = engine, ticks = [], struck = new Map();
  // The channels of an Amiga stand wholly at one side; the other player has that as a setting (SNDMIX_MAXDEFAULTPAN) that libopenmpt leaves off.
  const panOf = (pan) => (module.profile.format !== TrackerFormat.Mod ? pan : pan === 0 ? 0.25 : pan === 1 ? 0.75 : pan);
  engine.passes = plan.passes;
  // at the end the song would go round: the plan knows how many ticks it has
  const count = Math.min(most, plan.ticks.filter((frame) => frame < plan.songFrames).length);
  while (ticks.length < count) {
    engine.beginTick();
    if (gi[G.Ended] !== 0) break;
    const now = {
      tick: gi[G.Tick], order: gi[G.Order], pattern: gi[G.Pattern], row: gi[G.Row], speed: gi[G.Speed], tempo: gi[G.Tempo] / 10000, frames: gi[G.Left], voices: [],
    };
    for (let c = 0; c < score.voices; c++) {
      const v = c * V.Size, w = c * W.Size;
      if (vi[v + V.Length] === 0 || vi[v + V.Sounding] === 0) continue;
      if (struck.get(c)?.count !== vi[v + V.Struck]) struck.set(c, { count: vi[v + V.Struck], frame: engine.frame });
      now.voices.push({
        channel: c + 1, owner: c < score.channels ? 0 : vi[v + V.Owner], sample: vi[v + V.Sample], position: vi[v + V.Pos] + vd[w + W.Frac] / 2 ** 32,
        hertz: vd[w + W.Frequency], // the other player takes the volume of a muted channel away, ours only its sound
        volume: vi[v + V.Muted] !== 0 ? 0 : vd[w + W.Level], pan: vi[v + V.RealPan] / 256, pan2: panOf(vi[v + V.RealPan] / 256), cutoff: vi[v + V.Cutoff], resonance: vi[v + V.Resonance],
        flags: (vi[v + V.Backward] ? FLAGS.back : 0) | (vi[v + V.KeyOff] ? FLAGS.off : 0) | (vi[v + V.Fading] ? FLAGS.fades : 0) | (vi[v + V.Filter] ? FLAGS.filter : 0)
          | (vi[v + V.Surround] ? FLAGS.surround : 0),
        seconds: (engine.frame - struck.get(c).frame) / score.rate, loop: vi[v + V.Loop] ? vi[v + V.LoopEnd] - vi[v + V.LoopStart] : 0,
        fm: vi[v + V.Opl] !== 0 || score.samples[vi[v + V.Sample]].isOpl,
      });
    }
    ticks.push(now);
    while (gi[G.Left] > 0) {
      if (engine.nextOutside <= engine.frame) engine.strikeInside();
      silentMoveGo(engine, reader);
    }
  }
  return ticks;
}

const isHeard = (voice) => voice.volume > 2 / 16384;

// What differs between our voice and the other's; '' when nothing does. The fields of free (volume, pan) are not looked at.
export function voiceDifference(own, other, free = []) {
  if (own.sample !== other.sample) return `sample ${own.sample}, not ${other.sample}`;
  if (!free.includes('volume') && Math.abs(own.volume - other.volume) > 2 / 16384) return `volume ${own.volume}, not ${other.volume}`;
  if (((own.flags ^ other.flags) & FLAGS.surround) !== 0) return `surround ${own.flags & 16}, not ${other.flags & 16}`;
  const besides = Math.min(Math.abs(own.pan - other.pan), Math.abs((own.pan2 ?? own.pan) - other.pan));
  const placed = (own.flags & FLAGS.surround) === 0;
  // an FM voice that has no channel of the chip (any more) shows exactly the middle there, whatever its pan is (OPL::Pan, OPL.cpp)
  const nowhere = own.fm && other.pan === 0.5;
  if (!free.includes('pan') && placed && !nowhere && besides > 1 / 256) return `pan ${own.pan}, not ${other.pan}`;
  if (Math.abs(own.hertz - other.hertz) > 1 / 16 + Math.abs(other.hertz) * 2e-6) return `${own.hertz} Hz, not ${other.hertz}`;
  if ((own.flags & 15) !== (other.flags & 15)) return `flags ${own.flags}, not ${other.flags}`;
  if ((own.flags & FLAGS.filter) !== 0 && (own.cutoff !== other.cutoff || own.resonance !== other.resonance)) {
    return `filter ${own.cutoff}/${own.resonance}, not ${other.cutoff}/${other.resonance}`;
  }
  let far = Math.abs(own.position - other.position);
  if (own.loop > 0) far = Math.min(far % own.loop, own.loop - far % own.loop);
  return far > 0.01 + 0.1 * own.seconds ? `place ${own.position}, not ${other.position}` : '';
}

// The first place where two traces differ, or null. Voices of the channels are compared one by one, voices in the background by their channel and nearest sound.
export function traceProblem(own, other, channels, free = []) {
  const count = Math.min(own.length, other.length);
  for (let i = 0; i < count; i++) {
    const a = own[i], b = other[i], where = `tick ${i} (order ${b.order}, row ${b.row}, tick ${b.tick})`;
    for (const field of ['order', 'row', 'tick', 'speed', 'frames']) if (a[field] !== b[field]) return `${where}: ${field} ${a[field]}, not ${b[field]}`;
    if (Math.abs(a.tempo - b.tempo) > 1e-4) return `${where}: tempo ${a.tempo}, not ${b.tempo}`;
    for (let c = 1; c <= channels; c++) {
      const mine = a.voices.find((v) => v.channel === c), its = b.voices.find((v) => v.channel === c);
      if (!mine && !its) continue;
      if (!mine || !its) {
        if (isHeard(mine ?? its)) return `${where}: channel ${c} ${mine ? 'sounds and must not' : 'is silent and must not be'}`;
        continue;
      }
      const wrong = voiceDifference(mine, its, free);
      if (wrong) return `${where}: channel ${c}: ${wrong}`;
    }
    const mine = a.voices.filter((v) => v.channel > channels && isHeard(v)), its = b.voices.filter((v) => v.channel > channels && isHeard(v));
    if (mine.length !== its.length) return `${where}: ${mine.length} voices in the background, not ${its.length}`;
    for (const voice of its) {
      const at = mine.findIndex((v) => v.owner === voice.owner && voiceDifference(v, voice, free) === '');
      if (at < 0) return `${where}: no voice in the background of channel ${voice.owner} is like sample ${voice.sample}, volume ${voice.volume}, ${voice.hertz} Hz`;
      mine.splice(at, 1);
    }
  }
  return own.length === other.length ? null : `${own.length} ticks, not ${other.length}`;
}
