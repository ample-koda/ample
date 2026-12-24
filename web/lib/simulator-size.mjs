// The sizes and the place of the display simulator (M25): whole steps of enlargement, so that every pixel of the display is the same square of pixels of the monitor. Pure.
export const LEAST_STEP = 2, MOST_STEP = 10;
const clamp = (value, low, high) => Math.max(low, Math.min(high, value));

/** The step for a width in CSS pixels: `pixels` of the display, `scale` pixels of the monitor per CSS pixel. */
export const stepOf = (width, pixels, scale) => clamp(Math.floor((width * scale) / pixels + 0.5), LEAST_STEP, MOST_STEP);
/** A chosen step, or the largest one below it that fits a page of `room` CSS pixels (with 24 for the frame); never below one pixel per pixel. */
export const fittingStep = (step, pixels, room, scale) => Math.max(1, Math.min(step, Math.floor(((room - 24) * scale) / pixels)));
/** A place where the head of the panel can be reached. */
export const clampPlace = (left, top, width, height, roomWidth, roomHeight) => ({
  left: clamp(left, Math.min(0, 60 - width), Math.max(0, roomWidth - 60)), top: clamp(top, 0, Math.max(0, roomHeight - 40)),
});
