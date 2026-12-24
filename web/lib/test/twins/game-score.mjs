// The levels of a game score (native: GameScoreLevels.cs).
import { levelIn, levelProblemIn, scoreText, withLevel } from '../../game-score-model.mjs';

export default {
  level: ({ score, state, layer }) => levelIn(score, state, layer),
  problem: ({ score, state, layer, value }) => levelProblemIn(score, state, layer, Number(value)),
  withLevel: ({ score, state, layer, value }) => scoreText(withLevel(score, state, layer, value)),
};
