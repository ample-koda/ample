// How far the board of blocks zooms out and in: the two settings "Board zoom out to (%)" and "Board zoom in to (%)" (1 to 200, 20 and 200 by default) as zoom factors.
// The same rule as the native Studio. Pure, so node --test can check it. @ample:canvas

export const MIN_PERCENT = 1;
export const MAX_PERCENT = 200;
export const DEFAULT_OUT_PERCENT = 20;
export const DEFAULT_IN_PERCENT = 200;
export const FIT_CEILING = 1.5;   // Fit never zooms in past this, whatever the limit

export const SETTINGS = [
  { id: 'out', title: 'Board zoom out to (%)', min: MIN_PERCENT, max: MAX_PERCENT, fallback: DEFAULT_OUT_PERCENT,
    doc: 'How far the board of blocks zooms out (the wheel, the minus button and Fit). Lower shows more of a big song at once but draws many more cards, '
      + 'which can make the Studio slower. 1 to 200; 20 by default.' },
  { id: 'in', title: 'Board zoom in to (%)', min: MIN_PERCENT, max: MAX_PERCENT, fallback: DEFAULT_IN_PERCENT,
    doc: 'How far the board of blocks zooms in (the wheel and the plus button). 1 to 200; 200 by default.' },
];

const percent = (value, fallback) => {
  const v = Number(value);
  return Math.min(MAX_PERCENT, Math.max(MIN_PERCENT, Number.isFinite(v) ? Math.round(v) : fallback));
};

/** The limits as factors: both percentages within 1 to 200 and the smaller one first (swapped settings are put in order). */
export function zoomLimits(outPercent = DEFAULT_OUT_PERCENT, inPercent = DEFAULT_IN_PERCENT) {
  const low = percent(outPercent, DEFAULT_OUT_PERCENT), high = percent(inPercent, DEFAULT_IN_PERCENT);
  return { min: Math.min(low, high) / 100, max: Math.max(low, high) / 100 };
}

export const clampZoom = (k, limits) => Math.min(limits.max, Math.max(limits.min, k));

/** The highest zoom Fit may choose: 150 % at most, and never outside the limits. */
export const fitCeiling = (limits, ceiling = FIT_CEILING) => Math.max(limits.min, Math.min(ceiling, limits.max));
