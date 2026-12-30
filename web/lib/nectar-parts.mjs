// The four parts of the lanes view (channel rack, playlist, mixer, sounds): which are open and how big. No DOM. @ample:layout

export const PARTS = Object.freeze(['rack', 'playlist', 'mixer', 'browser']);
export const PART_TITLES = Object.freeze({ rack: 'Channel rack', playlist: 'Playlist', mixer: 'Mixer', browser: 'Sounds' });
export const FIRST_PARTS = Object.freeze({ rack: true, playlist: true, mixer: true, browser: true, rackShare: 0.5, mixerHeight: 272, browserWidth: 260, active: 'rack', one: 'rack' });

const within = (value, low, high, first) => (Number.isFinite(value) ? Math.min(high, Math.max(low, value)) : first);

/** What was kept, held to values that can be drawn (it comes out of the browser's store). */
export function cleanParts(kept) {
  const from = kept && typeof kept === 'object' ? kept : {}, clean = { ...FIRST_PARTS };
  for (const part of PARTS) if (typeof from[part] === 'boolean') clean[part] = from[part];
  clean.rackShare = within(from.rackShare, 0.2, 0.8, FIRST_PARTS.rackShare);
  clean.mixerHeight = Math.round(within(from.mixerHeight, 120, 2000, FIRST_PARTS.mixerHeight));
  clean.browserWidth = Math.round(within(from.browserWidth, 160, 560, FIRST_PARTS.browserWidth));
  if (PARTS.includes(from.active)) clean.active = from.active;
  if (PARTS.includes(from.one)) clean.one = from.one;
  return clean;
}

/**
 * The key of a part (F5, F6, F9): a part that is in view goes away, also when another one had the keys; a hidden one comes back where it was and gets the keys (issue 28). The last of
 * the rack, the playlist and the mixer stays: it only gets the keys. The same as LanesLayout.Toggle of the Studio.
 */
export function toggledPart(state, part) {
  if (!state[part]) return { ...state, [part]: true, active: part, one: part };
  if (part !== 'browser' && !PARTS.some((p) => p !== 'browser' && p !== part && state[p])) return { ...state, active: part, one: part };
  const next = { ...state, [part]: false };
  if (state.active === part) next.active = PARTS.find((p) => p !== 'browser' && next[p]) ?? 'browser';
  return next;
}

/**
 * Whether the parts take turns: one has the room and the row above it changes the part. So on a phone, in a narrow window, where the rack stands above the playlist and
 * three rows of parts do not fit, and on a tablet lying down that is too low for two rows with buttons for a finger.
 */
export const onePartIn = ({ width, height, touch = false }) => width > 0 && (width < 700 || (width < STACK_BELOW && height < 1000) || (touch && height < 620));
/** Below this width the rack stands above the playlist. */
export const STACK_BELOW = 1000;

/** The least height of the rack and the playlist: the title and four rows. */
export const LEAST_TOP = 28 + (4 * 34) + 30;
/** How high the mixer may be in a room of this height, so four rows of the rack stay in view. */
export const mixerHeightIn = (state, room) => Math.max(120, Math.min(state.mixerHeight, room - LEAST_TOP));
