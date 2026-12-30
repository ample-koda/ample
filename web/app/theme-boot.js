// The theme of the Studio. A plain script, so that index.html runs it before the first paint (no flash of other colours).
// ui.js imports it too and exports what is here. Only a choice of a person is stored.
(() => {
  if (globalThis.ampleTheme) return;
  const KEY = 'ample.theme';
  // the values and names of StudioTheme.Choices, then the three of the web Studio that are there for reading
  const THEMES = Object.freeze([
    ['metal', 'AMPLE Metal'], ['neon', 'AMPLE Neon'], ['dark', 'AMPLE Dark'], ['light', 'Light'], ['high-contrast', 'High contrast'], ['auto', 'Follow the system'],
  ].map(([value, label]) => Object.freeze({ value, label })));
  const NATIVE = ['metal', 'neon', 'dark'];
  const BAR = { metal: '#2e2a35', neon: '#34274b', dark: '#2d2d30', light: '#ffffff', 'high-contrast': '#000000' };
  // classic and studio-dark are not offered: they are the looks of before, which pages and tests can still ask for
  const known = (name) => name === 'classic' || name === 'studio-dark' || THEMES.some((theme) => theme.value === name);
  const systemLight = globalThis.matchMedia?.('(prefers-color-scheme: light)');
  let chosen = 'metal';

  function show(name) {
    chosen = name;
    const shown = name === 'auto' ? (systemLight?.matches ? 'light' : 'metal') : name;
    const root = document.documentElement;
    root.dataset.theme = shown;
    root.toggleAttribute('data-native', NATIVE.includes(shown));   // the look of Serendipity (themes/native.css)
    document.querySelector('meta[name="theme-color"]')?.setAttribute('content', BAR[shown] ?? BAR.dark);
    document.dispatchEvent(new CustomEvent('ample:theme', { detail: { theme: chosen, shown } }));
  }

  function set(name) {
    if (!known(name)) throw new RangeError('Unknown theme');
    try { localStorage.setItem(KEY, name); } catch { /* storage may be blocked: the choice is for this visit */ }
    show(name);
  }

  let stored = null;
  try { stored = localStorage.getItem(KEY); } catch { /* as above */ }
  // 'studio-dark' was written at every start for everybody, so a stored one was never a choice
  show(known(stored) && stored !== 'studio-dark' ? stored : 'metal');
  systemLight?.addEventListener?.('change', () => { if (chosen === 'auto') show('auto'); });
  globalThis.addEventListener?.('storage', (event) => { if (event.key === KEY && known(event.newValue)) show(event.newValue); });
  globalThis.ampleTheme = Object.freeze({ THEMES, set, current: () => chosen });
})();
