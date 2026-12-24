// The levels of a game score (game/score.json, docs/game-score.md) as the States view edits them: pure, so the browser and the native Studio
// (src/Ample.Serendipity/GameScoreLevels.cs) are held together by spec-tests/twins/game-score.json. @ample:playlist-states

/** The level of a layer in a state (0 when the state does not name it). */
export const levelIn = (def, state, layer) => Number(def?.states?.find((s) => s.id === state)?.levels?.[layer] ?? 0);

/** The reason a level is not allowed, or null: a number from 0 to 1, for a layer and a state that exist. */
export function levelProblemIn(def, state, layer, value) {
  if (!def?.states?.some((s) => s.id === state)) return `There is no state "${state}" in the score.`;
  if (!def.layers?.some((l) => l.id === layer)) return `There is no layer "${layer}" in the score.`;
  if (!Number.isFinite(value) || value < 0 || value > 1) return 'A level is a number from 0 to 1.';
  return null;
}

/** A copy of the score with one level changed, rounded to hundredths; 0 takes the level away. */
export function withLevel(def, state, layer, value) {
  const next = structuredClone(def);
  const target = next.states.find((s) => s.id === state);
  target.levels = target.levels || {};
  if (value === 0) delete target.levels[layer]; else target.levels[layer] = Math.round(value * 100) / 100;
  return next;
}

/** The text of the file: two-space indent, the keys in their own order. */
export const scoreText = (def) => `${JSON.stringify(def, null, 2)}\n`;
