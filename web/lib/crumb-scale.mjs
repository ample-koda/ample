// The title chip and the breadcrumb levels of the board: each has 330 px of room (half more than the 220 px it had), and a longer name is drawn smaller so it shows
// whole, down to 60 % of its size; only past that it ends in an ellipsis. The same rule as the native board. Pure. @ample:canvas

export const CRUMB_ROOM = 330;
export const MIN_CRUMB_SCALE = 0.6;

/** How much smaller a crumb of this natural width is drawn: 1 when it fits, else just small enough to fit, never below 60 %. */
export const crumbScale = (naturalWidth, room = CRUMB_ROOM) => Math.min(1, Math.max(MIN_CRUMB_SCALE, room / Math.max(1, naturalWidth)));
