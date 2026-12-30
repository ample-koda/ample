// The panels at the sides come in under the finger (D6). A drag that belongs to the view wins: over the board, a note, a knob, a fader, a text or a list that
// scrolls sideways nothing starts here, so the handles and their strips are the way in there. Setting "Swipe for panels". @ample:mobile-ui
import { $ } from './ui.js';
import { behaviour } from './workflow.js';
import { claim, edgeAt, endsOpen, outBy } from '../lib/panel-swipe.mjs';

const OWN_DRAG = 'canvas, .node, .port, input, textarea, select, [role="slider"], [role="separator"], .knob, .cm-editor, .grip';

// something that can be dragged is picked up by holding it; in an open panel a quick swipe over it closes, over the view it is left alone
function ownsDrag(node, inPanel) {
  if (node.closest(OWN_DRAG) || (!inPanel && node.closest('[draggable="true"]'))) return true;
  for (let at = node; at && at !== document.body; at = at.parentElement) {
    const style = getComputedStyle(at);
    if (/^(none|pan-y)/.test(style.touchAction)) return true;   // the view takes sideways movements itself
    if (/auto|scroll/.test(style.overflowX) && at.scrollWidth > at.clientWidth + 1) return true;
  }
  return false;
}

// px per ms over the last tenth of a second before the finger lifted; a finger that rested there has none and only the place counts
function speedOf(trail, now) {
  const [lastX, lastAt] = trail[trail.length - 1];
  if (now - lastAt > 100) return 0;
  const [x, at] = trail.find(([, time]) => lastAt - time <= 100);
  return lastAt > at ? (lastX - x) / (lastAt - at) : 0;
}

/** drawers: { on(), open() -> 'L'|'R'|'', set(side) } from the layout. */
export function initPanelSwipe(drawers) {
  let gesture = null, settling = null;
  const panelOf = (side) => $(side === 'L' ? '#left' : '#right');
  const still = () => matchMedia('(prefers-reduced-motion: reduce)').matches;

  // the one way a swipe ends: the panel goes open or shut (animated or at once), its inline style is taken away, and an earlier settling is done first
  const settleNow = () => { if (!settling) return; const done = settling; settling = null; clearTimeout(done.timer); done.settle(); };
  const finish = (done, open, animate) => {
    settleNow();
    const panel = panelOf(done.side);
    const settle = () => { panel.style.transition = ''; panel.style.transform = ''; if (!open) drawers.set(''); };
    if (!animate || still()) { settle(); return; }
    panel.style.transition = 'transform .16s ease-out';
    panel.style.transform = open ? 'translateX(0px)' : `translateX(${-done.width * done.inward}px)`;
    settling = { settle, timer: setTimeout(settleNow, 170) };
  };
  // a second finger, a cancelled touch or a turned screen: the panel goes back to where it was before the swipe
  const giveUp = () => {
    const done = gesture;
    gesture = null;
    if (done?.following) finish(done, done.wasOpen, false);
  };

  const start = (event) => {
    giveUp();
    settleNow();
    if (event.touches.length !== 1 || !drawers.on() || behaviour('panels.swipe') !== 'on' || document.querySelector('dialog[open]')) return;
    const { clientX: x, clientY: y } = event.touches[0], target = event.target;
    const open = drawers.open();
    const handle = target.closest('#lip-left, #lip-right');
    let side = open;
    if (open) {
      if (!target.closest('#left, #right, #drawer-back') || ownsDrag(target, true)) return;
    } else {
      const work = $('#work').getBoundingClientRect();
      if (handle) side = handle.id === 'lip-left' ? 'L' : 'R';
      else if (y >= work.top && y <= work.bottom) side = edgeAt(x, work.left - 14, work.right + 14);
      if (!side || (!handle && ownsDrag(target))) return;
    }
    const inward = side === 'L' ? 1 : -1;
    gesture = { side, wasOpen: Boolean(open), inward, x, y, at: event.timeStamp, trail: [[x, event.timeStamp]], following: false, width: 0, out: 0 };
  };

  const move = (event) => {
    if (!gesture) return;
    const { clientX: x, clientY: y } = event.touches[0];
    if (!gesture.following) {
      const verdict = claim(x - gesture.x, y - gesture.y, gesture.wasOpen ? -gesture.inward : gesture.inward);
      if (verdict === 'no' || event.touches.length > 1 || event.timeStamp - gesture.at > 500) gesture = null;   // held first: a drag of its own (not followed yet)
      if (verdict !== 'yes' || !gesture) return;
      gesture.following = true;
      if (!gesture.wasOpen) drawers.set(gesture.side);
      gesture.width = panelOf(gesture.side).getBoundingClientRect().width;
      panelOf(gesture.side).style.transition = 'none';
    }
    event.preventDefault();
    gesture.trail.push([x, event.timeStamp]);
    gesture.out = outBy((x - gesture.x) * gesture.inward, gesture.width, gesture.wasOpen);
    panelOf(gesture.side).style.transform = `translateX(${(gesture.out - gesture.width) * gesture.inward}px)`;
  };

  const end = (event) => {
    if (event.type === 'touchcancel') { giveUp(); return; }
    const done = gesture;
    gesture = null;
    if (!done?.following) return;
    done.speed = speedOf(done.trail, event.timeStamp) * done.inward;
    finish(done, endsOpen(done), true);
  };

  document.addEventListener('touchstart', start, { passive: true });
  document.addEventListener('touchmove', move, { passive: false });
  document.addEventListener('touchend', end);
  document.addEventListener('touchcancel', end);
  document.addEventListener('ample:frame', () => { giveUp(); settleNow(); });
  addEventListener('orientationchange', () => { giveUp(); settleNow(); });
}
