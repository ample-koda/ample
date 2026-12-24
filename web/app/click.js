// The sound of the metronome in the browser (M25): every click is planned on the clock of the audio, a little ahead, so a busy page does not move it. Which clicks: web/lib/metronome.mjs.
// @ample:virtual-keyboard
import { liveAudioContext } from './live-play.js';
import { playbackOutput } from './playback-volume.js';
import { clickDb } from './song-click.js';
import { beatsLeft, createClickPlan, heardAt } from '../lib/metronome.mjs';

const AHEAD = 0.15, EVERY_MS = 25, SOON = 0.06;   // seconds that are planned ahead; seconds before the first click

export function createMetronome() {
  let timer = 0, plan = null, zero = 0, tempoNow = 120, planned = [];
  const sound = ({ at, accent }) => {
    const ctx = liveAudioContext(), osc = ctx.createOscillator(), gain = ctx.createGain();
    osc.frequency.value = accent ? 1500 : 1000;
    gain.gain.setValueAtTime(0.0001, at); gain.gain.linearRampToValueAtTime(10 ** (clickDb() / 20), at + 0.002); gain.gain.exponentialRampToValueAtTime(0.0001, at + 0.04);
    osc.connect(gain).connect(playbackOutput(ctx)); osc.start(at); osc.stop(at + 0.06);
    planned.push(osc);
    osc.onended = () => { planned = planned.filter((one) => one !== osc); gain.disconnect(); };
  };
  const turn = () => { const now = liveAudioContext().currentTime; for (const click of plan.due(now + AHEAD, now - 0.01)) sound(click); };
  const stop = () => {
    clearInterval(timer); timer = 0; plan = null;
    for (const osc of planned) { try { osc.stop(); } catch { /* it ended */ } }
    planned = [];
  };
  return {
    stop,
    /** Starts at once on beat `from` (minus the beats of a count-in); the last click is before beat `until`. Gives when beat 0 is heard, in ms of performance.now(). */
    start({ tempo, beatsPerBar, from = 0, until = Infinity }) {
      stop();
      const ctx = liveAudioContext();
      tempoNow = tempo; zero = ctx.currentTime + SOON - (from * 60) / tempo;
      plan = createClickPlan({ tempo, beatsPerBar, zero, from, until });
      turn(); timer = setInterval(turn, EVERY_MS);
      return heardAt(zero, { stamp: ctx.getOutputTimestamp?.(), contextNow: ctx.currentTime, now: performance.now(), latency: (ctx.baseLatency || 0) + (ctx.outputLatency || 0) });
    },
    /** The beats left before beat 0. */
    left: () => (plan ? beatsLeft(zero, liveAudioContext().currentTime, tempoNow) : 0),
  };
}
