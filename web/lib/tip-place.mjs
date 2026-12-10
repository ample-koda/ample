// Where a tooltip or hover popup of an editor goes (owner rule 2026-12-08): never over the hovered line or the hovered token.
// 1. below the hovered line; 2. above it; 3. when neither fits: the side with more room, capped to that room less the edge (it scrolls inside). Never beside
// the line, where a tall popup would cover it. One too wide is capped too. Horizontal shifting is fine. Twin of src/Ample.Serendipity/TipPlacement.cs; the shared table
// spec-tests/tip-placement/cases.json runs both. @ample:tip-place

/** The space kept between a popup and the edge of the view. */
export const EDGE = 8;

/**
 * size { w, h } of the popup; line { top, bottom } of the hovered line; token { left, right, top, bottom }; view { left, top, right, bottom } (all in the same
 * pixels). gap: between the line and the popup.
 * Returns { left, top, side: 'below' | 'above', maxWidth: number | null, maxHeight: number | null }.
 */
export function placeTip({ size, line, token, view, gap = 4 }) {
  const width = Math.min(size.w, view.right - view.left - 2 * EDGE), maxWidth = width < size.w ? width : null;
  const left = Math.max(view.left + EDGE, Math.min(token.left, view.right - EDGE - width));
  const below = view.bottom - EDGE - (line.bottom + gap), above = line.top - gap - (view.top + EDGE);
  if (size.h <= below) return { left, top: line.bottom + gap, side: 'below', maxWidth, maxHeight: null };
  if (size.h <= above) return { left, top: line.top - gap - size.h, side: 'above', maxWidth, maxHeight: null };
  return below >= above
    ? { left, top: line.bottom + gap, side: 'below', maxWidth, maxHeight: Math.max(0, below) }
    : { left, top: view.top + EDGE, side: 'above', maxWidth, maxHeight: Math.max(0, above) };
}

/** Whether two boxes { left, top, right, bottom } overlap (touching edges do not). */
export const overlaps = (a, b) => a.left < b.right && b.left < a.right && a.top < b.bottom && b.top < a.bottom;
