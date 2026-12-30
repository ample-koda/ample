// One drag on an element, from the press of the main button to its end. Every place that follows a pointer over a ruler or a waveform uses this, so that
// each of them stops in the same way: at the release, when the browser cancels the pointer (a scroll, a second finger, a dialog) or takes its capture away.

/**
 * Follows drags with the main button on `element`. `start(event)` begins one and may return false to refuse it; `move(event)` is called while it lasts;
 * `end(event, cancelled)` once: cancelled is true when the pointer was cancelled or lost its capture, and the place it had then says nothing.
 * Another button, another pointer and a move without a drag do nothing. A move that says the main button is up ends the drag: as a release when the
 * pointer is captured (another button is still held, so the browser sends no pointerup), as cancelled when it is not (the release came outside the element).
 */
export function primaryDrag(element, { start, move, end }) {
  let held = null;   // the pointer that drags
  let loose = false;   // it could not be captured: its release outside the element never comes here
  const stop = (event, cancelled) => {
    if (held === null || event.pointerId !== held) return;
    held = null;
    loose = false;
    element.onpointermove = element.onpointerup = element.onpointercancel = element.onlostpointercapture = null;
    end?.(event, cancelled);
  };
  element.onpointerdown = (down) => {
    if (down.button) return;   // the right button asks for the menu
    if (held !== null && !loose) return;   // a second finger does not take the drag over
    if (held !== null) stop({ pointerId: held }, true);   // a drag without capture whose release was missed: it ends here, and this press begins
    if (start?.(down) === false) return;
    held = down.pointerId;
    element.onpointermove = (event) => {
      if (event.pointerId !== held) return;
      if (typeof event.buttons === 'number' && !(event.buttons & 1)) stop(event, loose);   // the main button is up
      else move?.(event);
    };
    element.onpointerup = (event) => stop(event, false);
    element.onpointercancel = (event) => stop(event, true);
    element.onlostpointercapture = (event) => stop(event, true);
    try { element.setPointerCapture(held); } catch { loose = true; }   // the pointer is gone already: the drag goes on while it stays over the element
  };
}
