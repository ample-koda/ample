// Pure logic of the Studio-style layout of Remix (no DOM): the hint line, the run state, the time display, the fold order of the transport bar and the themes.

export const THEMES = ['neon', 'dark'];
export const THEME_KEY = 'ample-remix.theme';

/** The theme to use for a stored value: anything unknown is Neon. */
export const themeOf = (value) => (THEMES.includes(value) ? value : 'neon');

/** The first line of a text (a title or an aria-label can hold several). */
export const firstLine = (text) => String(text ?? '').split(/\r?\n/)[0].trim();

const CONTROLS = new Set(['BUTTON', 'A', 'INPUT', 'SELECT', 'TEXTAREA', 'LABEL', 'SUMMARY']);
const CONTROL_ROLES = /^(button|slider|tab|menuitem|menuitemradio|checkbox|switch|combobox|link)$/;

/** Whether an element is a control: its aria-label then counts as a hint (the label of a region or of the editor does not). */
const isControl = (element) => CONTROLS.has(String(element.tagName ?? '').toUpperCase()) || CONTROL_ROLES.test(element.getAttribute('role') ?? '');

/** The help for an element: its data-hint, else the first line of its title, else (for a control) of its aria-label; '' when it has none. */
export const hintOf = (element) => {
  if (!element?.getAttribute) return '';
  return firstLine(element.getAttribute('data-hint')) || firstLine(element.getAttribute('title')) || (isControl(element) ? firstLine(element.getAttribute('aria-label')) : '');
};

/**
 * The hint to show for an element that the mouse or the focus is on: the nearest element up the tree that has one.
 * @param {Element|null} start
 * @param {Element|null} root the hint is looked for inside this element only
 */
export const hintFrom = (start, root) => {
  for (let element = start; element && element.getAttribute; element = element.parentElement) {
    const hint = hintOf(element);
    if (hint) return hint;
    if (element === root) break;
  }
  return '';
};

/**
 * The run state of the page as a short text: Not built, Ready · 1:22, Building · 52 %, Starting, Playing or Paused.
 * length: the seconds of the sound that was built (0: none); song: the text of the song, for its tempo and meter while nothing is built.
 */
export const runText = ({ building = false, progress = null, starting = false, playing = false, paused = false, note = '', builtIn = '', length = 0, song = '' } = {}) => {
  const built = builtIn ? ` · built in ${builtIn} s` : '';
  if (starting) return 'Starting';
  if (building) return Number.isFinite(progress) && progress > 0 ? `Building · ${Math.round(Math.min(1, progress) * 100)} %` : 'Building';
  if (playing) return `Playing${built}`;
  if (paused) return `Paused${built}`;
  // a message of the page (the build did not work, a click is needed) shows while nothing runs; the old progress lines of a build do not
  if (note && !/^(Building|Sending|Waiting|Playing|Paused|Ready)/.test(note)) return note;
  if (Number.isFinite(length) && length > 0) return `Ready · ${clock(length)}`;
  const facts = songFacts(song);
  return ['Not built', facts.tempo && `${facts.tempo} BPM`, facts.meter].filter(Boolean).join(' · ');
};

/** m:ss.mmm for the display (seconds may be NaN or negative: 0:00.000). */
export const lcdTime = (seconds) => {
  const t = Number.isFinite(seconds) && seconds > 0 ? seconds : 0;
  const whole = Math.floor(t), ms = Math.min(999, Math.floor((t - whole) * 1000));
  return `${Math.floor(whole / 60)}:${String(whole % 60).padStart(2, '0')}.${String(ms).padStart(3, '0')}`;
};

/** m:ss for the length. */
export const clock = (seconds) => {
  const s = Math.max(0, Math.floor(Number.isFinite(seconds) ? seconds : 0));
  return `${Math.floor(s / 60)}:${String(s % 60).padStart(2, '0')}`;
};

/** The second line of the display: the length of the sound, or a dash when nothing is built (the tempo is in the status line). */
export const lcdInfo = (length) => (Number.isFinite(length) && length > 0 ? `/ ${lcdTime(length)}` : '/ —');

/** Tempo and meter from the composition line of a song; null for what it does not write. */
export const songFacts = (text) => {
  const head = /^[ \t]*composition\b[^\n{]*\{([^}\n]*)\}/m.exec(String(text ?? ''))?.[1] ?? '';
  const tempo = /\btempo\s+(\d+(?:\.\d+)?)/.exec(head)?.[1] ?? null;
  const meter = /\bmeter\s+(\d+\/\d+)/.exec(head)?.[1] ?? null;
  return { tempo, meter };
};

/** What the big play button of a phone says: what a press does now. fresh: the sound that was built is still the song (a press plays it). */
export const playLabel = ({ building = false, progress = null, playing = false, fresh = false, live = false } = {}) => {
  if (building) return Number.isFinite(progress) && progress > 0 ? `Building · ${Math.round(Math.min(1, progress) * 100)} %` : 'Building';
  if (live) return 'Stop';   // the loop of Live has no pause
  if (playing) return 'Pause';
  return fresh ? 'Play' : 'Build & play';
};

/** A phone held upright, a phone on its side, and either of them (the compact layouts of index.html; the same numbers as studio.css and lite.css). */
export const PHONE_QUERY = '(max-width: 760px)';
export const SHORT_QUERY = '(min-width: 761px) and (max-height: 500px)';
export const COMPACT_QUERY = `${PHONE_QUERY}, ${SHORT_QUERY}`;

/** The zones of the transport bar that fold into the » menu, in this order. */
export const FOLD_ORDER = ['views', 'toggles', 'meter'];

/**
 * How many zones fold (0 to 3): the fewest for which the rest fits.
 * @param {number} available the width of the bar
 * @param {number} fixed the width of everything that never folds, with the gaps
 * @param {{views:number,toggles:number,meter:number}} widths the width of each foldable zone
 * @param {number} chevron the width of the » button, which is there as soon as one zone folds
 */
export const foldCount = (available, fixed, widths, chevron = 36) => {
  let used = fixed + FOLD_ORDER.reduce((sum, name) => sum + (widths[name] ?? 0), 0);
  if (used <= available) return 0;
  used += chevron;
  for (let n = 1; n <= FOLD_ORDER.length; n++) {
    used -= widths[FOLD_ORDER[n - 1]] ?? 0;
    if (used <= available) return n;
  }
  return FOLD_ORDER.length;
};

/** The CSS width of the build segment's fill for a progress of 0 to 1 (nothing when it is not a number). */
export const fillPercent = (progress) => `${Math.round(Math.max(0, Math.min(1, Number.isFinite(progress) ? progress : 0)) * 100)}%`;

export const PANEL_KEY = 'ample-remix.panel-height';
export const EDITOR_MIN = 120;

/** The bottom panel height kept between its tab row (min) and what leaves the editor area its minimum (max). A bad value gives null (the default). */
export const clampPanel = (height, { min, total }) => {
  const value = Number(height);
  if (height === null || height === undefined || height === '' || !Number.isFinite(value)) return null;
  return Math.round(Math.max(min, Math.min(Math.max(min, total - EDITOR_MIN), value)));
};
