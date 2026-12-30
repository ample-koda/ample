// The screens the Studio has a frame of its own for. One definition for the code and the style sheets: the page writes the answer in body[data-frame] and the
// sheets select on that, so a second media query cannot drift from this one.
export const LOW_TOUCH = '(pointer: coarse) and (max-height: 500px)';   // a phone lying down
export const NARROW = '(max-width: 700px)';
/** A tablet that has no room for columns beside the work: the side panels come in over it, as on a phone. */
export const TABLET = '(pointer: coarse) and (max-width: 1200px)';
/** A tablet lying down: the bottom panel starts folded, else the board is a slot. */
export const LOW_TABLET = '(pointer: coarse) and (max-height: 900px)';

/** 'rail' (low touch screen: views at the left), 'bar' (narrow: views at the bottom) or '' (the layout of the desktop). matches(query) is matchMedia's answer. */
export const frameOf = (matches) => (matches(LOW_TOUCH) ? 'rail' : matches(NARROW) ? 'bar' : '');
