// Walks through whole songs for the players of sound-worker.js, in a worker of its own: that takes seconds for a long song, and meanwhile the old music plays on.
// The page gives both workers the same state with the same number; the sound worker asks here for the plan of what it wants to play next.
import { WalkMaker } from './walk-maker.mjs';

const makers = new Map();
globalThis.onmessage = ({ data }) => {
  if (data.open) { makers.set(data.id, new WalkMaker(data.port, data.rate)); return; }
  const maker = makers.get(data.id);
  if (!maker) return;
  if (data.close) { maker.close(); makers.delete(data.id); } else maker.take(data.v, data.state);
};
