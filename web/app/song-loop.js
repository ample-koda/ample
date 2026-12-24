// The loop of the song in the page: whole bars, on the loop region that the player already has, so ⟳ Loop shows it and switches it off. It stays for the next Play. @ample:launchkey
import { S, flat } from './store.js';
import { masterTakeOf } from '../lib/transport-model.mjs';
import { onPlayer, playerState, setLoopRegion } from './player.js';
import { barBeats } from '../lib/meter.mjs';
import { loopPart, movedLoop } from '../lib/song-loop.mjs';

let loop = null, applied = false;
const barSeconds = () => (barBeats() * 60) / (Number(S.doc?.project?.tempo) || 120);
const firstBar = () => S.build.master?.range?.firstBar ?? 1;
const isMaster = (st) => st.take !== null && st.take === masterTakeOf(S.build.takes || {}, flat().nodes.map((n) => n.id), flat().nodes);
function apply() {
  const st = playerState(), part = isMaster(st) ? loopPart(loop, { firstBar: firstBar(), barSeconds: barSeconds(), duration: st.duration }) : null;
  if (!part) return;
  applied = true;
  setLoopRegion(part);
}
/** Moves the start or the end by whole bars; the text for a display. */
export function moveSongLoop(edge, bars) {
  loop = movedLoop(loop, edge, bars, firstBar() + playerState().time / barSeconds());
  apply();
  return `Bar ${edge === 'end' ? loop.end : loop.start}`;
}
export const songLoop = () => loop;
onPlayer((st) => {
  if (!loop) return;
  if (!st.playing || !isMaster(st)) { applied = false; return; }
  if (!applied) apply();
  else if (!st.loopRegion) { loop = null; applied = false; }   // the Loop button took it away
});
document.addEventListener('ample:song-opened', () => { loop = null; applied = false; });
