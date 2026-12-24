// The small map of the board: what it shows, the part of the board that is in view on it, and where the board goes after a press on it. Pure rules, no DOM.
// The twin of src/Ample.Serendipity/MiniMap.cs; both are held to spec-tests/twins/mini-map.json.

const MARGIN = 300;

/** How the board fits in a map of this size: `{ x0, y0, s }` (its corner and its scale), or null when there is nothing to show. `bounds` is `{ x0, y0, x1, y1 }`. */
export function miniFit(bounds, width, height) {
  if (!bounds || !(width > 0) || !(height > 0)) return null;
  const x0 = bounds.x0 - MARGIN, y0 = bounds.y0 - MARGIN;
  return { x0, y0, s: Math.min(width / (bounds.x1 + MARGIN - x0), height / (bounds.y1 + MARGIN - y0)) };
}

/** The part of the board that is in view: `{ x, y, width, height }`; `view` is `{ x, y, k }` (the pan and the zoom). */
export const visibleBoard = (view, width, height) => ({
  x: -view.x / view.k, y: -view.y / view.k, width: Math.max(0, width) / view.k, height: Math.max(0, height) / view.k,
});

/** The pan that puts a place of the board in the middle of the view. */
export const centredOn = (place, zoom, width, height) => ({ x: width / 2 - place.x * zoom, y: height / 2 - place.y * zoom });
