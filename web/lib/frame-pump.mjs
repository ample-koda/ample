// Brings pictures to one screen at the pace of that screen (M25): only the newest state waits, never a queue; a screen that says when it took a frame gets the next
// one after that. Until its first answer, and after one that stayed away, the frames go on a clock: no answer does not mean that it does not draw.
// The twin of FramePump (src/Ample.Serendipity/Screens/FramePump.cs); both are held to spec-tests/twins/screen-director.json.
import { PixelCanvas } from './pixel-canvas.mjs';
import { drawScreen, drawTextScreen } from './device-screens.mjs';

/** The most frames in a second (how many a device can take is only known from its answers), and how long a screen may take to say that it is ready (ms). */
export const MOST_PER_SECOND = 20, ANSWER_MS = 500;
/** The time between two frames for a screen that could answer and does not (ms). */
export const CLOCK_MS = 100;
const FRAME_MS = 1000 / MOST_PER_SECOND;

/**
 * output: { width, height, ownText (it writes text itself), answers (it calls ready()), refreshMs (the same picture goes again after this; 0 or left out: never),
 *   send(canvas) -> false when it is gone, clear(),
 *   over(canvas): the same frame, tried over what the device shows by itself (may be left out) }; now(): milliseconds; wake(): tick() has something to do.
 * show(model, paint, text): the newest state; paint is 'none', 'picture' or 'text', text is { title, name, value }. The model is not changed after it is given.
 * tick(): sends the next frame when it is time; returns after how many milliseconds to call again, or -1 for not before wake().
 */
export function createFramePump({ output, now, wake = () => {} }) {
  let canvas = new PixelCanvas(output.width, output.height), sent = new PixelCanvas(output.width, output.height);
  let next = null, shown = false, everSent = false, sentAt = 0, waiting = false, closed = false, count = 0;
  let onClock = output.answers === true, late = 0, answered = 0, answerMs = -1, resend = false, splashSent = -1, splashOf = -1, splashAt = -1, freshSent = 0, overSent = 0;
  const refreshMs = output.refreshMs ?? 0, seeSplash = (at) => { if (splashSent >= 0 && splashSent !== splashOf) { splashOf = splashSent; splashAt = at; } };
  const takeAway = () => { if (shown) { shown = false; output.clear(); } };
  return {
    ownText: output.ownText === true,
    /** Whether the frames go on a clock: the screen could answer and did not yet, or stopped. */
    get onClock() { return onClock; },
    get sent() { return count; },
    answers: output.answers === true,
    /** How many frames were answered, how many were late, how long the last answer took (ms), and when the first frame of the last logo was taken (-1: not yet). */
    get answered() { return answered; }, get late() { return late; }, get lastAnswerMs() { return answerMs; }, get splashAt() { return splashAt; },
    show(model, paint, text) { next = { model, paint, text }; wake(); },
    ready() {
      if (waiting) { const at = now(); answerMs = at - sentAt; answered++; seeSplash(at); }
      waiting = false; onClock = false; wake();
    },
    tick() {
      if (closed || !next) return -1;
      const at = now();
      if (waiting && !onClock) {
        const left = ANSWER_MS - (at - sentAt);
        if (left > 0) return left;
        late++;
        onClock = true; resend = true;
      }
      const pace = onClock ? CLOCK_MS : FRAME_MS;
      if (everSent && at - sentAt < pace) return pace - (at - sentAt);
      const { model, paint, text } = next;
      if (paint === 'none') { resend = false; takeAway(); return -1; }
      const age = Math.max(0, at - model.since);
      let change = -1;   // a text or a sign that moves: the picture changes without a new state
      if (paint === 'text') drawTextScreen(canvas, text.title, text.name, text.value); else change = drawScreen(canvas, model, age);
      const rest = refreshMs > 0 ? refreshMs - (at - sentAt) : -1;   // until the same picture goes again
      if (shown && !resend && (model.fresh ?? 0) === freshSent && canvas.same(sent) && (refreshMs === 0 || rest > 0)) {
        return change === 0 ? pace : change < 0 ? rest : rest < 0 ? change : Math.min(change, rest);
      }
      resend = false;
      [canvas, sent] = [sent, canvas];
      sentAt = at; everSent = true; freshSent = model.fresh ?? 0; splashSent = paint === 'picture' && model.kind === 'splash' ? model.since : -1;
      waiting = output.answers === true;   // before it is sent: the answer can come at once
      if (output.send(sent) === false) { closed = true; return -1; }
      if ((model.over ?? 0) !== overSent) { overSent = model.over; output.over?.(sent); }
      shown = true; count++;
      if (!output.answers || onClock) seeSplash(at);
      return output.answers && !onClock ? ANSWER_MS : pace;
    },
    /** Ends: the picture is taken away, and nothing is sent after this. */
    close() { if (!closed) takeAway(); closed = true; },
  };
}

/** Runs a pump with timers of the page; returns the pump. It sleeps while nothing changes. */
export function runFramePump({ output, now, after = setTimeout, cancel = clearTimeout }) {
  let timer = 0, ended = false;
  const turn = () => { timer = 0; const wait = pump.tick(); if (wait >= 0 && !ended && !timer) timer = after(turn, wait); };
  const pump = createFramePump({ output, now, wake: () => { if (!ended) { cancel(timer); timer = after(turn, 0); } } });
  const close = pump.close;
  pump.close = () => { ended = true; cancel(timer); close(); };
  return pump;
}
