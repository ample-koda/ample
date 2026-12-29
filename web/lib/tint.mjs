// The tint of a block (the tint parameter, any block type): only a colour of its card, never part of the sound. The names are the ones the language accepts (AMP2022). @ample:tint
export const TINTS = {
  red: '#e5484d', orange: '#f08a24', yellow: '#e2c744', green: '#46c28e', teal: '#2bb5b0', blue: '#4c9bff', purple: '#a07cf0', pink: '#ec6ab2',
  lightcoral: '#f08080', sandybrown: '#f4a460', khaki: '#f0e68c', lightgreen: '#90ee90', paleturquoise: '#afeeee', lightskyblue: '#87cefa', plum: '#dda0dd', lightpink: '#ffb6c1',
  firebrick: '#b22222', saddlebrown: '#8b4513', darkgoldenrod: '#b8860b', seagreen: '#2e8b57', darkcyan: '#008b8b', royalblue: '#4169e1', rebeccapurple: '#663399', mediumvioletred: '#c71585',
};

/** The colour of a tint: a name, or a colour of one's own (#rrggbb). */
export const tintColour = (tint) => TINTS[tint] ?? tint;

/** A tint as it is written in a block: a colour of one's own stands in quotes, because a # begins a comment. */
export const tintWritten = (tint) => (tint.startsWith('#') ? `"${tint}"` : tint);

const WORDS = {
  lightcoral: 'Light coral',
  sandybrown: 'Sandy brown',
  lightgreen: 'Light green',
  paleturquoise: 'Pale turquoise',
  lightskyblue: 'Light sky blue',
  lightpink: 'Light pink',
  saddlebrown: 'Saddle brown',
  darkgoldenrod: 'Dark goldenrod',
  seagreen: 'Sea green',
  darkcyan: 'Dark cyan',
  royalblue: 'Royal blue',
  rebeccapurple: 'Rebecca purple',
  mediumvioletred: 'Medium violet red',
};
/** The name of a tint for the person: Light coral. */
export const tintLabel = (name) => name[0] === '#' ? name.toUpperCase() : WORDS[name] ?? name[0].toUpperCase() + name.slice(1);

/** The tint of a block's parameters: a name or #rrggbb ('' when there is none or it is not a known colour). */
export const tintOf = (params) => {
  const name = String(params?.tint ?? '').trim().replace(/^#(\S*).*$/, '#$1').replace(/^"([^"]*)".*$/, '$1').replace(/\s+#.*$/, '').trim().replace(/^"|"$/g, '').trim();
  return Object.hasOwn(TINTS, name) ? name : /^#[0-9a-f]{6}$/i.test(name) ? name.toLowerCase() : '';
};
