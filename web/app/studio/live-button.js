// The Live button of an Advanced window: the built sounds that lead to this block loop through every effect and mixer on the way, so the block is heard in its place while its
// knobs turn (the Fuse chain, live-chain.js). It sits in the toolbar beside Play, that plays only this one effect on its input. While the chain runs A/B bypasses the block in it.
// @ample:studio-live-button
import { el } from '../ui.js';
import { chainState, onChain, setChainBypass, startChain, stopChain } from '../live-chain.js';

const TITLE = 'Hear this block in its place in the song while you turn its knobs: the built sounds that lead to it loop through every effect and mixer on the way, '
  + 'and a bar at the bottom shows them. Approximate, the build is the truth.';
const STOP_TITLE = 'Stop the live sound', CANCEL_TITLE = 'Do not start the live sound';

/** The effect as it is in the chain that plays now, or null. */
const effectInChain = (block) => chainState().items.find((item) => item.id === block && item.kind === 'effect') ?? null;

/** A/B of a window whose block is in the chain that plays: takes it out of the sound or puts it back. False when it is not in it. */
export function bypassInChain(block) {
  const item = effectInChain(block);
  if (item) setChainBypass(block, !item.bypassed);
  return Boolean(item);
}

/**
 * The button for the window `state`, and dispose() for when the toolbar is drawn again. A start that is still busy is kept on the window, so the new button shows it too.
 * started() runs when the chain plays, stopped() when it ends.
 */
export function liveButton(state, block, { started, stopped }) {
  const button = el('button', { type: 'button', className: 'studio-live' });
  let playing = false, inChain = false;
  const paint = () => {
    const chain = chainState(), busy = Boolean(state.liveStart), item = effectInChain(block);
    const now = chain.active && chain.target === block, on = now && !busy;
    button.textContent = busy ? '■ Cancel live' : on ? '■ Stop live' : 'Live';
    button.title = busy ? CANCEL_TITLE : on ? STOP_TITLE : TITLE;
    button.classList.toggle('on', on);
    button.setAttribute('aria-pressed', String(on));
    if (item || inChain) {
      state.ab.setAttribute('aria-pressed', String(Boolean(item?.bypassed)));
      state.ab.classList.toggle('on', Boolean(item?.bypassed));
    }
    inChain = Boolean(item);
    if (now !== playing) { playing = now; (now ? started : stopped)(); }
  };
  button.onclick = async () => {
    if (state.liveStart || button.classList.contains('on')) { state.liveStart = null; stopChain(); state.paintLive(); return; }
    const start = state.liveStart = {};
    state.paintLive();
    try { await startChain(block); }   // a refusal says why itself
    finally { if (state.liveStart === start) state.liveStart = null; state.paintLive(); }
  };
  state.paintLive = paint;
  const off = onChain(paint);
  return { button, paint, dispose: off };
}
