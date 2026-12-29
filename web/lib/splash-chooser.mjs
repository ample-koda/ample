// Which splash the device screens show: the chosen one, another one every time, or an easter egg on its day, at night or at its start.
// The twin of SplashChooser and SplashLooks (src/Ample.Serendipity/Screens); both are held to spec-tests/twins/screen-director.json.

/** The splashes to choose from, and the easter eggs, which only come up when something calls them: [id, name]. */
export const SPLASHES = [
  ['logo', 'Logo'], ['cables', 'Cables'], ['steps', 'Steps'], ['falling', 'Falling notes'], ['line', 'One line'], ['cassette', 'Cassette'], ['fill', 'Fill'], ['voltage', 'Voltage'],
  ['grains', 'Grains'], ['hop', 'Koda jumps'],
];
export const EGGS = [
  ['night', 'Koda sleeps'], ['birthday', 'Birthday'], ['hundredth', '100th start'], ['dance', 'Dance floor'], ['run', 'Koda runs'],
  ['serendipity', 'Serendipity'], ['always', 'Always'], ['hatch', 'Egg'], ['balloons', 'Balloons'],
];
export const RANDOM = 'random';
export const isEgg = (look) => EGGS.some(([id]) => id === look);
/** A choice from storage: a known one, else random, which is also what there is without a choice. */
export const knownSplash = (id) => (id === RANDOM || SPLASHES.some(([known]) => known === id) ? id : RANDOM);

const NIGHT_ENDS = 5, STARTS = [100, 250, 500, 1000];
// the days that have an easter egg, as month-day; the first commit was on 2 October 2026
const DAYS = new Map([['10-2', 'birthday'], ['9-28', 'serendipity'], ['9-29', 'always'], ['5-19', 'hatch'], ['8-9', 'balloons']]);
const two = (number) => String(number).padStart(2, '0');

/** settings: { splash, easterEggs, starts, lastSplash, lastNight }, which it writes to; clock() -> Date; random(n) -> 0 to n - 1. */
export function createSplashChooser({ settings, clock, random }) {
  let counted = false;   // the splash of this start came already
  function egg(arrives) {
    if (!counted && STARTS.includes(settings.starts)) { counted = true; return { look: 'hundredth', count: settings.starts }; }
    const now = clock();
    const day = DAYS.get(`${now.getMonth() + 1}-${now.getDate()}`);
    if (day) return { look: day, count: 0 };
    const night = `${now.getFullYear()}-${two(now.getMonth() + 1)}-${two(now.getDate())}`;
    if (!arrives || now.getHours() >= NIGHT_ENDS || settings.lastNight === night) return null;
    settings.lastNight = night;
    return { look: 'night', count: 0 };
  }
  return {
    /** AMPLE started. Call it once. */
    countStart() { if (settings.starts < 2 ** 31 - 1) settings.starts++; counted = false; },
    /** arrives: a device was connected just now; busy: a song plays or a take is recorded, so no easter egg. Returns { look, count }. */
    next(arrives, busy) {
      const found = settings.easterEggs && !busy ? egg(arrives) : null;
      if (found) return found;
      const chosen = knownSplash(settings.splash);
      if (chosen !== RANDOM) return { look: chosen, count: 0 };
      const others = SPLASHES.map(([id]) => id).filter((id) => id !== settings.lastSplash);   // never the same twice
      settings.lastSplash = others[Math.max(0, Math.min(others.length - 1, random(others.length)))];
      return { look: settings.lastSplash, count: 0 };
    },
  };
}
