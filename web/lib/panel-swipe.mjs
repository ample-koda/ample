// Swipe for the panels at the sides (D6): where a swipe may start, when a movement is one, and whether the panel ends open. Pure, so it is tested without a browser.

/** The strip just inside each edge of the work area where a swipe may start over the view; the handle itself is a start too. */
export const EDGE = 40;
const SLOP = 10, FLICK = 0.4, ENOUGH = 0.4;   // px before it is a gesture; px per ms that decide alone; share of the width that decides

/** 'L', 'R' or '' for a finger that goes down at x in a work area from left to right. */
export function edgeAt(x, left, right) {
  if (x <= left + EDGE) return 'L';
  return x >= right - EDGE ? 'R' : '';
}

/** 'wait' while too little has moved, 'yes' for a swipe to the side the gesture needs (+1 right, -1 left), 'no' for anything else. */
export function claim(dx, dy, direction) {
  if (Math.abs(dx) < SLOP && Math.abs(dy) < SLOP) return 'wait';
  return Math.abs(dx) > Math.abs(dy) && Math.sign(dx) === direction ? 'yes' : 'no';
}

/** How far the panel is out, 0 to width. travel is the finger's way towards open (negative towards closed). */
export const outBy = (travel, width, wasOpen) => Math.max(0, Math.min(width, (wasOpen ? width : 0) + travel));

/** Does the panel end open? A flick decides by its direction, otherwise how far it is out; speed is towards open in px per ms. */
export function endsOpen({ out, width, speed, wasOpen }) {
  if (speed > FLICK) return true;
  if (speed < -FLICK) return false;
  return wasOpen ? out > width * (1 - ENOUGH) : out > width * ENOUGH;
}
