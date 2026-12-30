import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { contrastRatio, validateThemePairs } from '../theme-contrast.mjs';

const stylesheet = readFileSync(new URL('../../styles/tokens.css', import.meta.url), 'utf8');
const valuesOf = (body) => Object.fromEntries([...body.matchAll(/--([\w-]+):\s*([^;\s]+)/g)].map((match) => [`--${match[1]}`, match[2]]));
const color = (value) => value.replace(/^#([\da-f])([\da-f])([\da-f])$/i, '#$1$1$2$2$3$3');
const tokenBlock = (selector) => {
  const match = stylesheet.match(new RegExp(`${selector}\\s*\\{([^}]*)\\}`));
  assert.ok(match, `Missing theme token block: ${selector}`);
  return valuesOf(match[1]);
};
const base = tokenBlock(':root');
const light = tokenBlock(':root\\[data-theme="light"\\]');
const highContrast = tokenBlock(':root\\[data-theme="high-contrast"\\]');
const classic = tokenBlock(':root\\[data-theme="classic"\\]');
// The themes of Serendipity have a file each in styles/themes; 'auto' shows one of metal and light.
const themeFile = (name) => {
  const sheet = readFileSync(new URL(`../../styles/themes/${name}.css`, import.meta.url), 'utf8');
  return { ...base, ...valuesOf(sheet.match(/:root\[data-theme="[\w-]+"\]\s*\{([^}]*)\}/)[1]) };
};
const themes = [
  ['studio-dark', base],
  ['metal', themeFile('metal')],
  ['neon', themeFile('neon')],
  ['dark', themeFile('dark')],
  ['light', { ...base, ...light }],
  ['high-contrast', { ...base, ...highContrast }],
  ['classic', { ...base, ...classic }],
];

test('every shipped theme text token contrasts against every app surface', () => {
  const foregrounds = ['--text', '--dim', '--hi'];
  const backgrounds = ['--bg', '--panel', '--panel2', '--panel3'];
  for (const [name, theme] of themes) {
    const pairs = foregrounds.flatMap((foreground) => backgrounds.map((background) => ({ foreground: color(theme[foreground]), background: color(theme[background]) })));
    assert.equal(validateThemePairs(pairs, 4.5), true, `${name} theme must meet WCAG AA`);
  }
});

test('contrast ratio rejects malformed colors', () => {
  assert.throws(() => contrastRatio('not-a-color', '#ffffff'), TypeError);
});

// A chosen state (.on, aria-pressed, aria-selected) must keep its text readable in every theme: the text colour comes from a theme token,
// never a fixed colour chosen against one theme (the Source tab of the view switch was pale green on pale green in the light theme).
const styleDir = new URL('../../styles/', import.meta.url);
const sheetNames = ['app.css', 'extra.css', 'studio.css', 'nectar-1.css', 'nectar-2.css', 'nectar-3.css', 'nectar-4.css', 'menu.css'];
const sheets = sheetNames.map((name) => readFileSync(new URL(name, styleDir), 'utf8'));
const chosenSelector = /\.on\b|aria-pressed="true"|aria-selected=true|aria-selected="true"/;
const chosenRules = sheets.flatMap((sheet) => [...sheet.matchAll(/([^{}]+)\{([^{}]*)\}/g)]
  .filter(([, selector]) => chosenSelector.test(selector) && !/:hover|:focus/.test(selector))
  .map(([, selector, body]) => ({ selector: selector.trim().split('\n').pop().trim(), body })));
const withoutFallback = (value) => value.replace(/,\s*#[\da-f]+\)$/i, ')');
const resolve = (theme, value) => {
  const token = value.match(/^var\((--[\w-]+)(?:,[^)]*)?\)$/);
  return color(token ? theme[token[1]] : value);
};
const channel = (hex, index) => parseInt(hex.slice(index, index + 2), 16);
const mix = (a, b, percent) => '#' + [1, 3, 5]
  .map((i) => Math.round(channel(a, i) * percent / 100 + channel(b, i) * (100 - percent) / 100).toString(16).padStart(2, '0'))
  .join('');
const fixedTextColour = /(?:^|;)\s*color:\s*(#[\da-f]{3,8}|white|black)\s*(?:;|$)/i;
// the sheet of the three themes of Serendipity: its fills are tokens of a theme and can be gradients, so every colour in one counts
const native = ['native', 'views'].map((name) => readFileSync(new URL(`themes/${name}.css`, styleDir), 'utf8')).join('\n')
  .replace(/\/\*[\s\S]*?\*\//g, '');
const nativeThemes = themes.filter(([name]) => ['metal', 'neon', 'dark'].includes(name));

test('chosen keys and tabs of Metal, Neon and Dark keep 4.5:1 on every colour of their face', () => {
  const failures = [];
  let checked = 0;
  for (const [, selector, body] of native.matchAll(/([^{}]+)\{([^{}]*)\}/g)) {
    const fill = body.match(/(?:^|;)\s*background:\s*var\((--[\w-]+)\)/)?.[1], text = body.match(/(?:^|;)\s*color:\s*var\((--[\w-]+)\)/)?.[1];
    if (!fill || !text) continue;
    checked++;
    for (const [name] of nativeThemes) {
      const sheet = readFileSync(new URL(`themes/${name}.css`, styleDir), 'utf8');
      const value = sheet.match(new RegExp(`${fill}:\\s*([^;]+);`))?.[1];
      const theme = themeFile(name);
      for (const stop of value?.match(/#[\da-f]{6}\b/gi) ?? [theme[fill]]) {
        const ratio = contrastRatio(color(theme[text]), color(stop));
        // the two light stops at the top of the Metal tab are its bevel, above the text
        if (ratio < 4.5 && !(name === 'metal' && fill === '--tab-face' && ['#f991ba', '#e4628f'].includes(stop))) {
          failures.push(`${selector.trim().split('\n').pop()} in ${name}: ${text} on ${stop} is ${ratio.toFixed(2)}:1`);
        }
      }
    }
  }
  assert.ok(checked > 10, 'the rules of the themes must be found');
  assert.deepEqual(failures, []);
});

const tokenFill = /(?:^|;)\s*background:\s*(var\([^;]+?\)|color-mix\(in srgb,\s*var\((--[\w-]+)\)\s*(\d+)%,\s*var\((--[\w-]+)\)\))\s*(?:;|$)/;

test('chosen-state rules never set a fixed text colour', () => {
  const studioMetal = ['.studio-power.on'];   // an icon on the dark metal strip of the studio chrome, dark in every theme
  // a fill that is fixed too looks the same in every theme: then the two are compared with each other (the red Record button)
  const onOwnFill = (body) => {
    const fill = body.match(/(?:^|;)\s*background:\s*(#[\da-f]{3,6})\s*(?:;|$)/i)?.[1], text = body.match(fixedTextColour)?.[1];
    return !!fill && !!text && text.startsWith('#') && contrastRatio(color(text), color(fill)) >= 4.5;
  };
  const fixed = chosenRules
    .filter(({ selector, body }) => !studioMetal.includes(selector) && !onOwnFill(body))
    .filter(({ body }) => fixedTextColour.test(body))
    .map(({ selector }) => selector);
  assert.deepEqual(fixed, [], 'use a text token (--hi, --on-accent, --on-warn) so every theme keeps 4.5:1');
});

test('chosen-state rules with a token fill keep 4.5:1 in every theme', () => {
  const checked = [];
  const failures = [];
  for (const { selector, body } of chosenRules) {
    const text = body.match(/(?:^|;)\s*color:\s*([^;]+)/)?.[1].trim();
    const fill = body.match(tokenFill);
    if (!text || !fill) continue;
    for (const [name, theme] of themes) {
      const background = fill[2]
        ? mix(resolve(theme, `var(${fill[2]})`), resolve(theme, `var(${fill[4]})`), Number(fill[3]))
        : resolve(theme, withoutFallback(fill[1]));
      const foreground = resolve(theme, withoutFallback(text));
      const ratio = contrastRatio(foreground, background);
      if (ratio < 4.5) failures.push(`${selector} in ${name}: ${foreground} on ${background} is ${ratio.toFixed(2)}:1`);
    }
    checked.push(selector);
  }
  assert.deepEqual(failures, []);
  assert.ok(checked.includes('#vswitch button.on'), 'the view switch must be among the checked rules');
});

test('every fill token keeps 4.5:1 with the text token that goes on it, in every theme', () => {
  const pairs = [['--acc', '--on-accent'], ['--ok', '--on-ok'], ['--warn', '--on-warn'], ['--bad', '--on-accent'],
    ['--data', '--on-data'], ['--fill', '--on-fill']];
  const failures = [];
  for (const [name, theme] of themes) {
    for (const [fill, text] of pairs) {
      if (!theme[fill]) continue;   // --fill is of the themes of Serendipity
      const ratio = contrastRatio(color(theme[text]), color(theme[fill]));
      if (ratio < 4.5) failures.push(`${text} on ${fill} in ${name}: ${ratio.toFixed(2)}:1`);
    }
  }
  assert.deepEqual(failures, []);
});

test('the song log follows the theme: its surface is a token, not a fixed dark colour', () => {
  // #slog shared a fixed #171a1f with the dark build console, so its dim text was 2.34:1 in the light theme
  const extra = sheets[sheetNames.indexOf('extra.css')];
  const rule = extra.match(/(?:^|\n)#slog\{([^}]*)\}/)?.[1] ?? '';
  const fill = rule.match(/background:\s*var\((--[\w-]+)\)/)?.[1];
  assert.ok(fill, '#slog needs its own rule with a token background');
  for (const [name, theme] of themes) {
    for (const text of ['--text', '--dim']) {
      const ratio = contrastRatio(color(theme[text]), color(theme[fill]));
      assert.ok(ratio >= 4.5, `${text} on ${fill} in ${name} is ${ratio.toFixed(2)}:1`);
    }
  }
});
